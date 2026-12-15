using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.DroneMiningBase
{
    /// <summary>
    /// 无人机采矿基站（2714）的「可见无人机飞行采矿」渲染层。
    ///
    /// 路线 A（《无人机采矿基站-可行性评估报告-v1.1》§3.6）：不新建 craft、不做美术资源，
    /// 直接复用原版建造无人机 craft（<c>ECraftProto.ConstructionDrone</c>，模型 454）：
    ///   - 这些 craft 由 <c>ConstructionSystem.NewConstructionModuleComponent</c> →
    ///     <c>ConstructionModuleComponent.CreateDrones</c> → <c>PlanetFactory.CreateConstructionDroneFinally</c> 创建，
    ///     数量 = <c>PrefabDesc.constructionDroneCount</c>（2714 克隆自 3009 战场分析基站，自带建造无人机）；
    ///   - <c>ConstructionSystem.UpdateDrones</c> 只在 <c>DroneComponent.stage != 0</c> 时写 <c>craft.pos/rot</c>；
    ///     而它后半段的 GPU 同步块（instPool ← craft.pos/rot）对**所有** drone 无条件执行。
    ///     因此空闲（stage == 0）craft 的位姿完全由本层控制，写入后当帧即被上传 GPU。
    ///
    /// 生命周期结论（详见 _analysis/drone-fix/visual-plan.md）：
    ///   - 拆除基站：RemoveConstructionModuleComponent → RemoveModuleDrones → RemoveCraftDeferred，craft 自动回收；
    ///     本层只按 id 查引用，不持有对象，不会悬空。
    ///   - 存档：ConstructionSystem.Export/Import 会连 drones 一起存/还原，craftId 由 PlanetFactory 存档恢复；
    ///     本层状态是纯视觉、每帧重建，读档后自动重新接管，不落盘、不残留。
    ///   - 原版自动建造优先：本层只在「无建造/修理目标」时驱动空闲无人机；一旦 drone.stage != 0
    ///     或 module 出现建造/修理目标，立刻放手（返航交还），由原版 ConstructionSystem 接管。
    ///
    /// 补丁点：<c>ConstructionSystem.GameTick</c> 前缀（主线程、每工厂每逻辑帧一次）。
    /// 选它而不是 GameLogic.LogicFrame 后置的原因：GameTick 内部紧接着就是 UpdateDrones 的 GPU 同步，
    /// 前缀写入可以让同一帧就生效，视觉无 1 帧滞后。找不到该方法时自动退化为 LogicFrame 后置。
    /// </summary>
    internal static class DroneMiningBaseVisual
    {
        // ---------------------------------------------------------------- 常量

        private const int StateIdle = 0;
        private const int StateOutbound = 1;
        private const int StateMining = 2;
        private const int StateReturn = 3;

        /// <summary>逻辑帧时长（GameLogic 固定 60 逻辑帧/秒）。</summary>
        private const float LogicDt = 1f / 60f;

        /// <summary>单基站视觉状态字典的定期清理间隔（逻辑帧）。</summary>
        private const int PurgeIntervalFrames = 600;

        // ---------------------------------------------------------------- 配置（[DroneMiningBase] 节）

        private static bool enabled = true;
        private static int cfgVisualCount = 20;
        private static float cfgFlightSpeed = 40f;
        private static float cfgMiningHold = 1.5f;
        private static float cfgHoverHeight = 2.5f;
        private static float cfgArcHeight = 6f;
        private static bool configRead;
        private static bool installed;

        /// <summary>true = ConstructionSystem.GameTick 前缀（同帧）；false = GameLogic.LogicFrame 后置（滞后 1 帧）。</summary>
        private static bool useTickEntry = true;

        /// <summary>
        /// 〔0.9.1〕GPU 渲染态覆盖：原版 UpdateDrones 在 stage==0（空闲）时把 extraPool[modelId].x 写成 0、
        /// craftAnimPool[craftId].state 写成 0，shader 视作"收起"态 → 只写 craft.pos/rot 画不出来。
        /// 这里在 GameTick 后置把已接管 craft 的渲染态覆盖成"飞行态"。
        /// 0 = 关闭（回到旧行为）；1..4 = 伪装的出动阶段（默认 2）。
        /// </summary>
        private static int cfgRenderStage = 2;

        /// <summary>craftAnimPool[craftId].state 覆盖值（0 = 不覆盖）。</summary>
        private static int cfgAnimState = 2;

        private static readonly HashSet<int> loggedRenderBases = new HashSet<int>();
        private static bool loggedNoRenderer;

        // ---------------------------------------------------------------- 运行时状态

        /// <summary>单架视觉无人机的飞行状态（纯视觉，不参与存档）。</summary>
        private sealed class VisDrone
        {
            internal int DroneId;           // ConstructionSystem.drones 组件 id
            internal int CraftId;            // PlanetFactory.craftPool 索引
            internal int ModuleId;           // 所属建造模块 id
            internal int BaseEntityId;       // 所属 2714 基站实体 id
            internal int State;              // StateIdle/Outbound/Mining/Return
            internal bool WantActive;        // false = 正在退役（先返航再释放）
            internal Vector3 FromPos;        // 当前航段起点（球面插值用）
            internal Vector3 ToPos;          // 当前航段终点
            internal Vector3 MinePos;        // 采矿悬停点（含绕矿点环位偏移）
            internal float Prog;             // 航段进度 0..1（按球面角速度推进）
            internal float Hold;             // 矿点停留剩余秒数
            internal float IdleWait;         // 起飞前错峰等待秒数
            internal float SpeedScale;       // 0.88–1.12 速度抖动，避免整齐划一
            internal float Phase;            // 悬浮相位（弧度）
            internal int TargetVein;         // 当前目标矿点 veinIndex
        }

        private static readonly Dictionary<PlanetFactory, Dictionary<int, VisDrone>> visDrones =
            new Dictionary<PlanetFactory, Dictionary<int, VisDrone>>();

        /// <summary>当前基站的目标快照（TryGetMiningSnapshot 会 Clear，因此同一时间只处理一个基站）。</summary>
        private static readonly List<DroneMiningBaseCore.DroneTargetView> snapshot =
            new List<DroneMiningBaseCore.DroneTargetView>();

        private static readonly List<int> candidates = new List<int>(64);
        private static readonly List<int> releaseIds = new List<int>(16);
        private static readonly List<PlanetFactory> deadFactories = new List<PlanetFactory>(4);
        private static readonly HashSet<int> loggedBaseEids = new HashSet<int>();

        private static int frameCounter;
        private static int purgeCountdown = PurgeIntervalFrames;
        private static int errorLogs;
        private static bool loggedNoBase;

        // ================================================================ 安装 / 配置

        internal static void Install(Harmony harmony)
        {
            if (installed)
            {
                return;
            }
            installed = true;
            ReadConfig();
            if (!enabled || cfgVisualCount <= 0)
            {
                Plugin.Log.LogInfo("[DroneMining] 可见无人机：VisualEnabled=" + enabled + " VisualDroneCount=" + cfgVisualCount + "，视觉层停用（采矿逻辑不受影响）");
                return;
            }
            try
            {
                MethodInfo tick = AccessTools.Method(typeof(ConstructionSystem), "GameTick",
                    new Type[] { typeof(long), typeof(bool), typeof(bool) });
                if (tick == null)
                {
                    tick = AccessTools.Method(typeof(ConstructionSystem), "GameTick");
                }
                MethodInfo prefix = typeof(DroneMiningBaseVisual).GetMethod(
                    nameof(ConstructionGameTickPrefix), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo tickPostfix = typeof(DroneMiningBaseVisual).GetMethod(
                    nameof(ConstructionGameTickPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                if (tick != null && prefix != null)
                {
                    harmony.Patch(tick, prefix: new HarmonyMethod(prefix),
                        postfix: tickPostfix != null ? new HarmonyMethod(tickPostfix) : null);
                    useTickEntry = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[DroneMining] 可见无人机已挂载 ConstructionSystem.GameTick 前缀+后置（同帧写 craft.pos/rot + GPU 渲染态覆盖 extra.x={0}）：每基站最多 {1} 架 / 速度 {2:0} m/s / 矿点停留 {3:0.0} s / 悬停 {4:0.0} m / 弧高 {5:0.0} m",
                        cfgRenderStage, cfgVisualCount, cfgFlightSpeed, cfgMiningHold, cfgHoverHeight, cfgArcHeight));
                    return;
                }

                Plugin.Log.LogWarning("[DroneMining] 可见无人机：找不到 ConstructionSystem.GameTick（游戏版本漂移？），退化为 GameLogic.LogicFrame 后置（视觉滞后 1 逻辑帧）");
                MethodInfo logicFrame = AccessTools.Method(typeof(GameLogic), "LogicFrame");
                MethodInfo postfix = typeof(DroneMiningBaseVisual).GetMethod(
                    nameof(LogicFramePostfix), BindingFlags.Static | BindingFlags.NonPublic);
                if (logicFrame != null && postfix != null)
                {
                    harmony.Patch(logicFrame, postfix: new HarmonyMethod(postfix));
                    useTickEntry = false;
                    Plugin.Log.LogInfo("[DroneMining] 可见无人机已挂载 GameLogic.LogicFrame 后置（备用入口）");
                    return;
                }
                Plugin.Log.LogWarning("[DroneMining] 可见无人机：两个入口都不可用，视觉层停用（采矿逻辑不受影响）");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 可见无人机安装失败（视觉停用，采矿逻辑不受影响）：" + e);
            }
        }

        /// <summary>诊断：返回当前可见无人机状态概要（供 DevConsole dronebase 输出）。</summary>
        internal static string Describe()
        {
            try
            {
                if (!installed)
                {
                    return "  [可见无人机] 未安装";
                }
                if (!enabled || cfgVisualCount <= 0)
                {
                    return "  [可见无人机] 已停用（VisualEnabled=" + enabled + " VisualDroneCount=" + cfgVisualCount + "）";
                }
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append("  [可见无人机] 入口=").Append(useTickEntry ? "ConstructionSystem.GameTick前缀" : "LogicFrame后置")
                  .Append(" 视觉上限=").Append(cfgVisualCount)
                  .Append(" 渲染态覆盖extra.x=").Append(cfgRenderStage)
                  .Append(" anim.state=").Append(cfgAnimState)
                  .Append(" 基站数=").Append(visDrones.Count).AppendLine();
                foreach (KeyValuePair<PlanetFactory, Dictionary<int, VisDrone>> kv in visDrones)
                {
                    int idle = 0;
                    int outbound = 0;
                    int mining = 0;
                    int returning = 0;
                    int released = 0;
                    foreach (VisDrone d in kv.Value.Values)
                    {
                        if (!d.WantActive) { released++; continue; }
                        switch (d.State)
                        {
                            case StateOutbound: outbound++; break;
                            case StateMining: mining++; break;
                            case StateReturn: returning++; break;
                            default: idle++; break;
                        }
                    }
                    sb.Append("    planet=").Append(kv.Key != null && kv.Key.planet != null ? kv.Key.planet.id : -1)
                      .Append(" 无人机=").Append(kv.Value.Count)
                      .Append("（Idle=").Append(idle).Append(" 去程=").Append(outbound)
                      .Append(" 采矿=").Append(mining).Append(" 返航=").Append(returning)
                      .Append(" 退役=").Append(released).Append("）").AppendLine();
                }
                return sb.ToString();
            }
            catch (Exception e)
            {
                return "  [可见无人机] 诊断异常：" + e.Message;
            }
        }

        /// <summary>
        /// 〔0.9.1 诊断〕运行期切换 GPU 渲染态覆盖，用于 A/B 验证无人机是否可见：
        /// stage=0 关闭覆盖（回到原版 stage==0 隐藏行为），stage=1..4 伪装成出动阶段。
        /// </summary>
        internal static string SetRenderStageForDev(int stage, int anim)
        {
            cfgRenderStage = Mathf.Clamp(stage, 0, 4);
            cfgAnimState = Mathf.Clamp(anim, 0, 4);
            loggedRenderBases.Clear();
            loggedNoRenderer = false;
            return "  [dronerender] 渲染态覆盖 extra.x=" + cfgRenderStage + " anim.state=" + cfgAnimState
                + "（0=不覆盖；下一 GameTick 生效）";
        }

        private static void ReadConfig()
        {
            if (configRead)
            {
                return;
            }
            configRead = true;
            try
            {
                BepInEx.Configuration.ConfigFile config = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (config == null)
                {
                    return;
                }
                enabled = config.Bind("DroneMiningBase", "VisualEnabled", true,
                    "可见无人机飞行采矿渲染总开关（关闭后仅剩逻辑采矿，不影响产出）。").Value;
                cfgVisualCount = Mathf.Clamp(config.Bind("DroneMiningBase", "VisualDroneCount", 20,
                    "每基站最多同时可见的无人机数（同时不超过该基站实际建造无人机 craft 数；逻辑仍是 100 架）。").Value, 0, 64);
                cfgFlightSpeed = Mathf.Clamp(config.Bind("DroneMiningBase", "VisualFlightSpeed", 40f,
                    "可见无人机飞行速度（米/秒，单程距离 100 m 时约 2.5 s）。").Value, 5f, 200f);
                cfgMiningHold = Mathf.Clamp(config.Bind("DroneMiningBase", "VisualMiningHoldSeconds", 1.5f,
                    "到达矿点后停留作业的秒数（含每架次 ±20% 抖动）。").Value, 0.2f, 10f);
                cfgHoverHeight = Mathf.Clamp(config.Bind("DroneMiningBase", "VisualHoverHeight", 2.5f,
                    "采矿时悬停在矿点上方的米数。").Value, 0.5f, 20f);
                cfgArcHeight = Mathf.Clamp(config.Bind("DroneMiningBase", "VisualArcHeight", 6f,
                    "去程/回程弧线最高抬升（米），避免贴地穿地形。").Value, 0f, 40f);
                cfgRenderStage = Mathf.Clamp(config.Bind("DroneMiningBase", "VisualRenderStage", 2,
                    "建造无人机 GPU 渲染态覆盖：0=不覆盖（原版写 stage，空闲=0 不可见），1..4=伪装成该出动阶段（默认 2=飞行）。").Value, 0, 4);
                cfgAnimState = Mathf.Clamp(config.Bind("DroneMiningBase", "VisualAnimState", 2,
                    "craftAnimPool[craftId].state 覆盖值（0=不覆盖）。").Value, 0, 4);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 可见无人机配置读取失败（使用默认值）：" + e.Message);
            }
        }

        // ================================================================ 补丁入口

        /// <summary>GameTick 前缀：主线程、每工厂每逻辑帧一次；只处理本地加载的星球。</summary>
        private static void ConstructionGameTickPrefix(ConstructionSystem __instance)
        {
            if (!enabled || __instance == null)
            {
                return;
            }
            try
            {
                PlanetFactory factory = ResolveLocalFactory(__instance);
                if (factory == null)
                {
                    return;
                }
                TickFactory(factory);
                ApplyRenderOverrides(factory);
            }
            catch (Exception e)
            {
                LogErrorOnce(e);
            }
        }

        /// <summary>
        /// GameTick 后置：在 UpdateDrones 把 extraPool.x 写成 stage(=0) 之后，把已接管 craft 的
        /// GPU 渲染态覆盖成"飞行态"，否则 stage==0 的建造无人机在 shader 里是收起/不可见。
        /// </summary>
        private static void ConstructionGameTickPostfix(ConstructionSystem __instance)
        {
            if (!enabled || cfgRenderStage <= 0 || __instance == null)
            {
                return;
            }
            try
            {
                PlanetFactory factory = ResolveLocalFactory(__instance);
                if (factory == null)
                {
                    return;
                }
                ApplyRenderOverrides(factory);
            }
            catch (Exception e)
            {
                LogErrorOnce(e);
            }
        }

        /// <summary>
        /// 覆盖已接管 craft 的渲染态（extraPool.x / craftAnimPool.state）并做一次性诊断。
        /// 后置在 UpdateDrones 的 GPU 同步之后、渲染（LateUpdate → SyncInstBuffer）之前生效，当帧可见。
        /// </summary>
        private static void ApplyRenderOverrides(PlanetFactory factory)
        {
            if (!enabled || cfgRenderStage <= 0 || factory == null || factory.planet == null)
            {
                return;
            }
            Dictionary<int, VisDrone> map;
            if (!visDrones.TryGetValue(factory, out map) || map.Count == 0)
            {
                return;
            }
            FactoryModel factoryModel = factory.planet.factoryModel;
            if (factoryModel == null)
            {
                return;
            }
            GPUInstancingManager gpui = factoryModel.gpuiManager;
            ObjectRenderer[] renderers = gpui != null ? gpui.objectRenderers : null;
            AnimData[] anim = factory.craftAnimPool;
            if (renderers == null || anim == null)
            {
                return;
            }
            float stageVal = cfgRenderStage;
            foreach (KeyValuePair<int, VisDrone> kv in map)
            {
                VisDrone vis = kv.Value;
                if (!vis.WantActive)
                {
                    continue;
                }
                int craftId = vis.CraftId;
                if (craftId <= 0 || craftId >= factory.craftPool.Length)
                {
                    continue;
                }
                CraftData craft = factory.craftPool[craftId];
                if (craft.id != craftId)
                {
                    continue;
                }
                int mi = craft.modelIndex;
                if (mi <= 0 || mi >= renderers.Length)
                {
                    continue;
                }
                DynamicRenderer dr = renderers[mi] as DynamicRenderer;
                if (dr == null)
                {
                    if (!loggedNoRenderer)
                    {
                        loggedNoRenderer = true;
                        Plugin.Log.LogWarning("[DroneMining] 可见无人机：模型 " + mi + " 的 renderer 不是 DynamicRenderer（"
                            + (renderers[mi] != null ? renderers[mi].GetType().Name : "null")
                            + "），无法写入 GPU 实例；可见性修复需改走独立 craft 池/自建渲染层（见 drone-craft-render-research.md §3.4）");
                    }
                    continue;
                }
                int modelId = craft.modelId;
                if (modelId <= 0)
                {
                    // R2 自救：实例缺失时补建（读档/展示组件缺失的兜底）
                    try
                    {
                        int built = gpui.AddModel(mi, craftId, ToVec3(craft.pos), craft.rot);
                        if (built > 0)
                        {
                            factory.craftPool[craftId].modelId = built;
                            modelId = built;
                        }
                    }
                    catch
                    {
                    }
                }
                if (modelId <= 0 || modelId >= dr.instPool.Length || modelId >= dr.extraPool.Length)
                {
                    continue;
                }
                // ★ 覆盖渲染态：UpdateDrones 刚写入了 extra.x = drone.stage(=0)，这里改成"飞行态"
                dr.extraPool[modelId].x = stageVal;
                if (cfgAnimState > 0 && craftId < anim.Length)
                {
                    anim[craftId].state = (uint)cfgAnimState;
                    anim[craftId].power = 1f;
                }
                int eid = vis.BaseEntityId;
                if (!loggedRenderBases.Contains(eid) && loggedRenderBases.Count < 16)
                {
                    loggedRenderBases.Add(eid);
                    try
                    {
                        ref GPUOBJECT g = ref dr.instPool[modelId];
                        Plugin.Log.LogInfo(string.Format(
                            "[DroneMining] 可见无人机渲染诊断 eid={0}：renderer={1} modelIndex={2} modelId={3} inst.objId={4} inst.pos=({5:0.0},{6:0.0},{7:0.0}) craft.pos=({8:0.0},{9:0.0},{10:0.0}) → 已覆盖 extra.x={11} anim.state={12}",
                            eid, dr.GetType().Name, mi, modelId, g.objId,
                            g.posx, g.posy, g.posz, craft.pos.x, craft.pos.y, craft.pos.z,
                            stageVal, cfgAnimState));
                    }
                    catch
                    {
                    }
                }
            }
        }

        /// <summary>备用入口：GameLogic.LogicFrame 后置（视觉滞后 1 帧）。</summary>
        private static void LogicFramePostfix()
        {
            if (!enabled)
            {
                return;
            }
            try
            {
                GameData data = GameMain.data;
                if (data == null || data.localLoadedPlanetFactory == null)
                {
                    return;
                }
                TickFactory(data.localLoadedPlanetFactory);
            }
            catch (Exception e)
            {
                LogErrorOnce(e);
            }
        }

        private static PlanetFactory ResolveLocalFactory(ConstructionSystem instance)
        {
            GameData data = GameMain.data;
            if (data == null)
            {
                return null;
            }
            PlanetFactory factory = data.localLoadedPlanetFactory;
            if (factory == null || factory.constructionSystem == null)
            {
                return null;
            }
            if (!object.ReferenceEquals(factory.constructionSystem, instance))
            {
                return null;
            }
            return factory;
        }

        // ================================================================ 每帧驱动

        private static void TickFactory(PlanetFactory factory)
        {
            frameCounter++;
            if (factory.planet == null || factory.entityPool == null || factory.craftPool == null)
            {
                return;
            }
            ConstructionSystem cs = factory.constructionSystem;
            DataPool<DroneComponent> drones = cs != null ? cs.drones : null;
            ObjectPool<ConstructionModuleComponent> modules = cs != null ? cs.constructionModules : null;
            DefenseSystem defense = factory.defenseSystem;
            if (drones == null || drones.buffer == null || modules == null || modules.buffer == null
                || defense == null || defense.battleBases == null || defense.battleBases.buffer == null)
            {
                return;
            }

            Dictionary<int, VisDrone> map;
            if (!visDrones.TryGetValue(factory, out map))
            {
                map = new Dictionary<int, VisDrone>();
                visDrones[factory] = map;
            }

            ObjectPool<BattleBaseComponent> bases = defense.battleBases;
            int cursor = bases.cursor;
            bool anyBase = false;
            for (int i = 1; i < cursor; i++)
            {
                BattleBaseComponent baseComp = bases.buffer[i];
                if (baseComp == null || baseComp.id != i || baseComp.entityId <= 0)
                {
                    continue;
                }
                if (baseComp.entityId >= factory.entityPool.Length)
                {
                    continue;
                }
                EntityData entity = factory.entityPool[baseComp.entityId];
                if (entity.id != baseComp.entityId || entity.protoId != (short)DroneMiningBaseConsts.ItemId)
                {
                    continue;
                }
                anyBase = true;
                try
                {
                    ProcessBase(factory, baseComp, modules, drones, map);
                }
                catch (Exception e)
                {
                    LogErrorOnce(e);
                }
            }

            if (!anyBase)
            {
                if (map.Count > 0)
                {
                    map.Clear();
                }
                if (!loggedNoBase && frameCounter > 1200)
                {
                    loggedNoBase = true;
                    Plugin.Log.LogInfo("[DroneMining] 可见无人机：尚未发现已放置的 2714 基站（放置后会自动开始飞行动画）");
                }
            }

            if (--purgeCountdown <= 0)
            {
                purgeCountdown = PurgeIntervalFrames;
                Purge(factory, map);
            }
        }

        private static void ProcessBase(PlanetFactory factory, BattleBaseComponent baseComp,
            ObjectPool<ConstructionModuleComponent> modules, DataPool<DroneComponent> drones,
            Dictionary<int, VisDrone> map)
        {
            int eid = baseComp.entityId;
            ConstructionModuleComponent module = baseComp.constructionModule;
            int moduleId = baseComp.constructionModuleId;
            if (module == null && moduleId > 0 && moduleId < modules.buffer.Length)
            {
                module = modules.buffer[moduleId];
            }
            if (module == null || module.id != moduleId)
            {
                return;
            }

            Vector3 home = ResolveHome(factory, baseComp, module);

            // 1) 释放已经不该归我们驱动的记录（原版抢走 / 拆除 / 读档后 id 失效）
            releaseIds.Clear();
            foreach (KeyValuePair<int, VisDrone> kv in map)
            {
                if (kv.Value.BaseEntityId != eid)
                {
                    continue;
                }
                if (!IsStillOurs(factory, drones, module, kv.Key, kv.Value))
                {
                    releaseIds.Add(kv.Key);
                }
            }
            for (int r = 0; r < releaseIds.Count; r++)
            {
                map.Remove(releaseIds[r]);
            }

            // 2) 取 Core 只读快照；电力/仓储受限或原版有活时暂停飞行动画（让位）
            snapshot.Clear();
            bool hasTargets = DroneMiningBaseCore.TryGetMiningSnapshot(eid, snapshot);
            int active = DroneMiningBaseCore.GetActiveDroneCount(eid);
            bool blocked = IsBlockedStatus(DroneMiningBaseCore.GetStatus(eid));
            bool vanillaWork = HasVanillaWork(module);
            bool shouldFly = hasTargets && active > 0 && !blocked && !vanillaWork;

            // 3) 收集本模块当前空闲（stage==0）的 craft
            candidates.Clear();
            int cursor = drones.cursor;
            for (int d = 1; d < cursor; d++)
            {
                DroneComponent comp = drones.buffer[d];
                if (comp.id != d || comp.owner != module.id || comp.stage != 0)
                {
                    continue;
                }
                candidates.Add(d);
            }

            int craftLimit = module.droneCount > 0 ? module.droneCount : candidates.Count;
            int want = shouldFly ? Mathf.Clamp(Mathf.Min(cfgVisualCount, Mathf.Min(craftLimit, candidates.Count)), 0, 256) : 0;

            if (!loggedBaseEids.Contains(eid) && loggedBaseEids.Count < 32)
            {
                loggedBaseEids.Add(eid);
                Plugin.Log.LogInfo(string.Format(
                    "[DroneMining] 可见无人机接管基站 eid={0} baseId={1} moduleId={2}：建筑自带建造无人机 {3} 架，当前空闲 {4} 架，逻辑出动 {5}/{6} 架，采矿目标 {7} 个 → 视觉无人机 {8} 架（{9}；驱动入口={10}）",
                    eid, baseComp.id, module.id, module.droneCount, candidates.Count, active,
                    DroneMiningBaseConsts.MaxDrones, snapshot.Count, want, DescribeMode(hasTargets, active, blocked, vanillaWork),
                    useTickEntry ? "ConstructionSystem.GameTick 前缀（同帧 GPU 同步）" : "GameLogic.LogicFrame 后置（滞后 1 帧）"));
                if (module.droneCount <= 0)
                {
                    Plugin.Log.LogWarning("[DroneMining] 基站 eid=" + eid + " 的建造模块没有建造无人机 craft（constructionDroneCount=0）：" +
                        "路线 A 无 craft 可复用，可见无人机无法显示（需评估 B 方案：独立创建 craft 池，见 visual-plan.md §8）");
                }
            }

            // 4) 分配 / 驱动
            for (int k = 0; k < candidates.Count; k++)
            {
                int droneId = candidates[k];
                VisDrone vis;
                bool ours = map.TryGetValue(droneId, out vis) && vis.BaseEntityId == eid && vis.ModuleId == module.id;
                if (k < want)
                {
                    if (!ours)
                    {
                        vis = TryAcquire(factory, drones, module, eid, droneId, home);
                        if (vis == null)
                        {
                            continue;
                        }
                        map[droneId] = vis;
                    }
                    vis.WantActive = true;
                    if (UpdateDrone(factory, home, vis, shouldFly))
                    {
                        map.Remove(droneId);
                    }
                }
                else if (ours)
                {
                    vis.WantActive = false;
                    if (UpdateDrone(factory, home, vis, false))
                    {
                        map.Remove(droneId);
                    }
                }
            }
        }

        /// <summary>驱动单架视觉无人机；返回 true 表示应从状态表移除（已退役且回到基站）。</summary>
        private static bool UpdateDrone(PlanetFactory factory, Vector3 home, VisDrone vis, bool shouldFly)
        {
            ref CraftData craft = ref factory.craftPool[vis.CraftId];
            float planetRadius = factory.planet != null ? factory.planet.realRadius : 200f;
            if (planetRadius < 1f)
            {
                planetRadius = 200f;
            }
            float t = frameCounter * LogicDt;
            float speed = cfgFlightSpeed * vis.SpeedScale;

            if (!vis.WantActive && vis.State != StateIdle && vis.State != StateReturn)
            {
                BeginReturn(factory, home, vis);
            }

            switch (vis.State)
            {
                case StateIdle:
                {
                    craft.pos = ToLf3(home);
                    craft.vel = Vector3.zero;
                    if (vis.IdleWait > 0f)
                    {
                        vis.IdleWait -= LogicDt;
                        return false;
                    }
                    if (!vis.WantActive)
                    {
                        return true;
                    }
                    if (!shouldFly)
                    {
                        return false;
                    }
                    int veinIndex;
                    Vector3 minePos;
                    if (!TryPickTarget(vis.DroneId, out veinIndex, out minePos))
                    {
                        return false;
                    }
                    vis.TargetVein = veinIndex;
                    vis.MinePos = minePos;
                    vis.FromPos = home;
                    vis.ToPos = minePos;
                    vis.Prog = 0f;
                    vis.State = StateOutbound;
                    return false;
                }

                case StateOutbound:
                {
                    if (!shouldFly)
                    {
                        BeginReturn(factory, home, vis);
                        return false;
                    }
                    RefreshOutboundTarget(factory, vis);
                    if (vis.ToPos.sqrMagnitude < 0.01f)
                    {
                        BeginReturn(factory, home, vis);
                        return false;
                    }
                    float t1 = AdvanceLeg(vis, speed, planetRadius);
                    Vector3 pos1 = ArcPos(vis.FromPos, vis.ToPos, t1, cfgArcHeight);
                    Vector3 move1 = pos1 - ToVec3(craft.pos);
                    craft.pos = ToLf3(pos1);
                    if (move1.sqrMagnitude > 1e-8f)
                    {
                        craft.rot = SafeSlerp(craft.rot, FlightRotation(move1, pos1.normalized), 0.35f);
                        craft.vel = move1.normalized * speed;
                    }
                    else
                    {
                        craft.vel = Vector3.zero;
                    }
                    if (t1 >= 1f)
                    {
                        vis.State = StateMining;
                        vis.Hold = cfgMiningHold * (0.78f + Rand01(vis.DroneId * 23 + frameCounter) * 0.44f);
                        ApplyMiningPose(ref craft, vis, t, home);
                    }
                    return false;
                }

                case StateMining:
                {
                    if (!shouldFly)
                    {
                        BeginReturn(factory, home, vis);
                        return false;
                    }
                    vis.Hold -= LogicDt;
                    ApplyMiningPose(ref craft, vis, t, home);
                    if (vis.Hold <= 0f)
                    {
                        BeginReturn(factory, home, vis);
                    }
                    return false;
                }

                case StateReturn:
                {
                    Vector3 cur = ToVec3(craft.pos);
                    if ((home - cur).sqrMagnitude <= 0.25f)
                    {
                        craft.pos = ToLf3(home);
                        craft.vel = Vector3.zero;
                        vis.State = StateIdle;
                        vis.IdleWait = 0.25f + Rand01(vis.DroneId * 53 + frameCounter) * 0.6f;
                        return !vis.WantActive;
                    }
                    float t3 = AdvanceLeg(vis, speed, planetRadius);
                    Vector3 pos3 = ArcPos(vis.FromPos, vis.ToPos, t3, cfgArcHeight);
                    Vector3 move3 = pos3 - cur;
                    craft.pos = ToLf3(pos3);
                    if (move3.sqrMagnitude > 1e-8f)
                    {
                        craft.rot = SafeSlerp(craft.rot, FlightRotation(move3, pos3.normalized), 0.35f);
                        craft.vel = move3.normalized * speed;
                    }
                    else
                    {
                        craft.vel = Vector3.zero;
                    }
                    if (t3 >= 1f)
                    {
                        craft.pos = ToLf3(home);
                        craft.vel = Vector3.zero;
                        vis.State = StateIdle;
                        vis.IdleWait = 0.25f + Rand01(vis.DroneId * 53 + frameCounter) * 0.6f;
                        return !vis.WantActive;
                    }
                    return false;
                }
            }
            return false;
        }

        /// <summary>推进当前航段进度（按球面角速度），返回 0..1。</summary>
        private static float AdvanceLeg(VisDrone vis, float speed, float planetRadius)
        {
            Vector3 a = vis.FromPos.normalized;
            Vector3 b = vis.ToPos.normalized;
            float angleRad = Mathf.Max(0.0005f, Vector3.Angle(a, b) * Mathf.Deg2Rad);
            vis.Prog += (speed / planetRadius) * LogicDt / angleRad;
            float t = Mathf.Clamp01(vis.Prog);
            if (t >= 1f)
            {
                vis.Prog = 1f;
            }
            return t;
        }

        private static void BeginReturn(PlanetFactory factory, Vector3 home, VisDrone vis)
        {
            if (vis.CraftId <= 0 || vis.CraftId >= factory.craftPool.Length)
            {
                return;
            }
            Vector3 cur = ToVec3(factory.craftPool[vis.CraftId].pos);
            vis.State = StateReturn;
            vis.FromPos = cur;
            vis.ToPos = home;
            vis.Prog = 0f;
            vis.MinePos = Vector3.zero;
        }

        /// <summary>去程中目标矿点变化（枯竭/重启扫描）时无跳变地换点。</summary>
        private static void RefreshOutboundTarget(PlanetFactory factory, VisDrone vis)
        {
            int veinIndex;
            Vector3 minePos;
            if (!TryPickTarget(vis.DroneId, out veinIndex, out minePos))
            {
                vis.ToPos = Vector3.zero;
                return;
            }
            if (veinIndex != vis.TargetVein)
            {
                Vector3 cur = ToVec3(factory.craftPool[vis.CraftId].pos);
                vis.TargetVein = veinIndex;
                vis.MinePos = minePos;
                vis.FromPos = cur;
                vis.ToPos = minePos;
                vis.Prog = 0f;
            }
            else
            {
                vis.MinePos = minePos;
                vis.ToPos = minePos;
            }
        }

        /// <summary>采矿姿态：矿点上方悬浮 + 轻微上下浮动 + 小幅绕圈，机头缓慢偏航并略微俯视。</summary>
        private static void ApplyMiningPose(ref CraftData craft, VisDrone vis, float t, Vector3 home)
        {
            Vector3 n = vis.MinePos.normalized;
            if (n.sqrMagnitude < 0.5f)
            {
                n = home.sqrMagnitude > 1f ? home.normalized : Vector3.up;
            }
            Vector3 tangent = Vector3.Cross(n, Vector3.up);
            if (tangent.sqrMagnitude < 0.0001f)
            {
                tangent = Vector3.Cross(n, Vector3.right);
            }
            tangent = tangent.normalized;

            float bob = Mathf.Sin(t * 3.4f + vis.Phase) * 0.32f;
            Vector3 sway = Quaternion.AngleAxis(Mathf.Sin(t * 0.9f + vis.Phase) * 14f, n) * tangent * 0.85f;
            Vector3 pos = vis.MinePos + n * bob + sway;
            craft.pos = ToLf3(pos);
            craft.vel = Vector3.zero;

            float yaw = Mathf.Repeat(t * 70f + vis.Phase * 57.29578f, 360f);
            Vector3 forward = Quaternion.AngleAxis(yaw, n) * tangent;
            forward = (forward - n * 0.22f).normalized;
            Quaternion targetRot = Quaternion.LookRotation(forward, n);
            craft.rot = SafeSlerp(craft.rot, targetRot, 0.18f);
        }

        // ================================================================ 查询 / 校验

        private static bool IsStillOurs(PlanetFactory factory, DataPool<DroneComponent> drones,
            ConstructionModuleComponent module, int droneId, VisDrone vis)
        {
            if (droneId <= 0 || drones.buffer == null || droneId >= drones.buffer.Length)
            {
                return false;
            }
            DroneComponent drone = drones.buffer[droneId];
            if (drone.id != droneId || drone.owner != module.id || drone.stage != 0)
            {
                return false;
            }
            if (vis.CraftId <= 0 || vis.CraftId >= factory.craftPool.Length)
            {
                return false;
            }
            CraftData craft = factory.craftPool[vis.CraftId];
            return craft.id == vis.CraftId && craft.droneId == droneId;
        }

        private static VisDrone TryAcquire(PlanetFactory factory, DataPool<DroneComponent> drones,
            ConstructionModuleComponent module, int eid, int droneId, Vector3 home)
        {
            DroneComponent drone = drones.buffer[droneId];
            int craftId = drone.craftId;
            if (craftId <= 0 || craftId >= factory.craftPool.Length)
            {
                return null;
            }
            CraftData craft = factory.craftPool[craftId];
            if (craft.id != craftId || craft.droneId != droneId)
            {
                return null;
            }
            VisDrone vis = new VisDrone
            {
                DroneId = droneId,
                CraftId = craftId,
                ModuleId = module.id,
                BaseEntityId = eid,
                State = StateIdle,
                WantActive = true,
                IdleWait = Rand01(droneId * 7 + 13) * 2.0f,
                SpeedScale = 0.88f + Rand01(droneId * 31 + 7) * 0.24f,
                Phase = Rand01(droneId * 17 + 3) * 6.2831853f
            };
            // 读档/重开视觉层时 craft 可能停在半空：先平滑返航，避免瞬移回基站
            Vector3 craftPos = ToVec3(craft.pos);
            if ((craftPos - home).sqrMagnitude > 9f)
            {
                vis.State = StateReturn;
                vis.FromPos = craftPos;
                vis.ToPos = home;
                vis.Prog = 0f;
            }
            return vis;
        }

        /// <summary>读取当前基站的采矿目标快照，并按 droneId 哈希为每架无人机分配矿点/矿点环位。</summary>
        private static bool TryPickTarget(int droneId, out int veinIndex, out Vector3 minePos)
        {
            veinIndex = 0;
            minePos = Vector3.zero;
            int count = snapshot.Count;
            if (count <= 0)
            {
                return false;
            }
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                total += Mathf.Max(1, snapshot[i].Drones);
            }
            if (total <= 0)
            {
                return false;
            }
            int bucket = PickBucket(droneId, total);
            int index = count - 1;
            int acc = 0;
            for (int i = 0; i < count; i++)
            {
                acc += Mathf.Max(1, snapshot[i].Drones);
                if (bucket < acc)
                {
                    index = i;
                    break;
                }
            }

            DroneMiningBaseCore.DroneTargetView view = snapshot[index];
            Vector3 veinPos = view.Position;
            float mag = veinPos.magnitude;
            if (mag < 1f)
            {
                return false;
            }
            Vector3 n = veinPos / mag;
            Vector3 tangent = Vector3.Cross(n, Vector3.up);
            if (tangent.sqrMagnitude < 0.0001f)
            {
                tangent = Vector3.Cross(n, Vector3.right);
            }
            tangent = tangent.normalized;
            Vector3 bitangent = Vector3.Cross(n, tangent);
            float angle = Mathf.Repeat(droneId * 2.3999632f, 6.2831853f);
            float radius = 1.1f + 0.4f * (droneId % 5);
            Vector3 ringOffset = (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)) * radius;

            veinIndex = view.VeinIndex;
            minePos = n * (mag + cfgHoverHeight) + ringOffset;
            return true;
        }

        private static int PickBucket(int droneId, int total)
        {
            unchecked
            {
                uint h = (uint)droneId * 2654435761u;
                h ^= h >> 16;
                return (int)(h % (uint)total);
            }
        }

        /// <summary>原版建造/修理目标存在时让位（不抢 craft）。</summary>
        private static bool HasVanillaWork(ConstructionModuleComponent module)
        {
            try
            {
                ConstructTarget[] buildTargets = module.buildTargets;
                if (buildTargets != null && buildTargets.Length > 0 && buildTargets[0].objectId != 0)
                {
                    return true;
                }
                ConstructTargetExtra[] repairTargets = module.repairTargets;
                if (repairTargets != null)
                {
                    for (int i = 0; i < repairTargets.Length; i++)
                    {
                        if (repairTargets[i].objectId != 0)
                        {
                            return true;
                        }
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>Core 未提供电力/仓储布尔量，用状态文案做保守判定（不足/已满时不飞）。</summary>
        private static bool IsBlockedStatus(string status)
        {
            if (string.IsNullOrEmpty(status))
            {
                return false;
            }
            return status.IndexOf("不足", StringComparison.Ordinal) >= 0
                || status.IndexOf("已满", StringComparison.Ordinal) >= 0;
        }

        private static string DescribeMode(bool hasTargets, int active, bool blocked, bool vanillaWork)
        {
            if (!hasTargets)
            {
                return "无采矿目标";
            }
            if (active <= 0)
            {
                return "逻辑未出动";
            }
            if (blocked)
            {
                return "电力不足/仓储已满（暂停飞行动画）";
            }
            if (vanillaWork)
            {
                return "原版建造/修理占用 craft（让位，暂停飞行动画）";
            }
            return "正常飞行采矿";
        }

        private static Vector3 ResolveHome(PlanetFactory factory, BattleBaseComponent baseComp, ConstructionModuleComponent module)
        {
            Vector3 home = module.baseEjectPos;
            if (home.sqrMagnitude < 0.01f)
            {
                home = baseComp.ejectPos;
            }
            if (home.sqrMagnitude < 0.01f)
            {
                EntityData entity = factory.entityPool[baseComp.entityId];
                home = entity.pos + entity.pos.normalized * 4f;
            }
            return home;
        }

        // ================================================================ 几何 / 工具

        /// <summary>球面插值飞行位置：方向 Slerp + 半径插值 + 弧线抬升，保证不穿地形。</summary>
        private static Vector3 ArcPos(Vector3 from, Vector3 to, float t, float arcHeight)
        {
            if (from.sqrMagnitude < 0.01f || to.sqrMagnitude < 0.01f)
            {
                return to;
            }
            t = Mathf.Clamp01(t);
            Vector3 dirA = from.normalized;
            Vector3 dirB = to.normalized;
            float angle = Vector3.Angle(dirA, dirB);
            if (angle < 0.05f)
            {
                return Vector3.Lerp(from, to, t) + dirA * (arcHeight * Mathf.Sin(Mathf.PI * t));
            }
            Vector3 dir = Vector3.Slerp(dirA, dirB, t);
            float radial = Mathf.Lerp(from.magnitude, to.magnitude, t) + arcHeight * Mathf.Sin(Mathf.PI * t);
            return dir * radial;
        }

        private static Quaternion FlightRotation(Vector3 dir, Vector3 upHint)
        {
            Vector3 up = upHint.normalized;
            if (up.sqrMagnitude < 0.5f)
            {
                up = Vector3.up;
            }
            Vector3 forward = dir.normalized;
            Vector3 tangent = forward - up * Vector3.Dot(forward, up);
            if (tangent.sqrMagnitude < 0.0001f)
            {
                tangent = Vector3.Cross(up, Vector3.right);
            }
            if (tangent.sqrMagnitude < 0.0001f)
            {
                return Quaternion.identity;
            }
            return Quaternion.LookRotation(tangent.normalized, up);
        }

        private static Quaternion SafeSlerp(Quaternion current, Quaternion target, float k)
        {
            float mag = current.x * current.x + current.y * current.y + current.z * current.z + current.w * current.w;
            if (mag < 1e-6f)
            {
                return target;
            }
            return Quaternion.Slerp(current, target, k);
        }

        private static float Rand01(int seed)
        {
            unchecked
            {
                uint x = (uint)seed * 2654435761u;
                x ^= x >> 15;
                x *= 2246822519u;
                x ^= x >> 13;
                return (x & 0xFFFF) / 65535f;
            }
        }

        private static Vector3 ToVec3(VectorLF3 v)
        {
            return new Vector3((float)v.x, (float)v.y, (float)v.z);
        }

        private static VectorLF3 ToLf3(Vector3 v)
        {
            return new VectorLF3(v.x, v.y, v.z);
        }

        // ================================================================ 清理 / 诊断

        private static void Purge(PlanetFactory factory, Dictionary<int, VisDrone> map)
        {
            try
            {
                if (map.Count > 0)
                {
                    DataPool<DroneComponent> drones = factory.constructionSystem != null ? factory.constructionSystem.drones : null;
                    if (drones == null || drones.buffer == null)
                    {
                        map.Clear();
                    }
                    else
                    {
                        releaseIds.Clear();
                        foreach (KeyValuePair<int, VisDrone> kv in map)
                        {
                            int id = kv.Key;
                            VisDrone vis = kv.Value;
                            bool alive = id > 0 && id < drones.buffer.Length
                                && drones.buffer[id].id == id
                                && drones.buffer[id].craftId == vis.CraftId;
                            if (alive)
                            {
                                alive = vis.CraftId > 0 && vis.CraftId < factory.craftPool.Length
                                    && factory.craftPool[vis.CraftId].id == vis.CraftId;
                            }
                            if (!alive)
                            {
                                releaseIds.Add(id);
                            }
                        }
                        for (int i = 0; i < releaseIds.Count; i++)
                        {
                            map.Remove(releaseIds[i]);
                        }
                    }
                }

                // 已卸载/释放的工厂：清掉其视觉状态，避免切星球后残留
                if (visDrones.Count <= 1)
                {
                    return;
                }
                deadFactories.Clear();
                foreach (KeyValuePair<PlanetFactory, Dictionary<int, VisDrone>> kv in visDrones)
                {
                    PlanetFactory f = kv.Key;
                    if (f == null || f.planet == null || f.constructionSystem == null
                        || f.constructionSystem.drones == null || f.constructionSystem.drones.buffer == null)
                    {
                        deadFactories.Add(f);
                    }
                }
                for (int i = 0; i < deadFactories.Count; i++)
                {
                    visDrones.Remove(deadFactories[i]);
                }
            }
            catch (Exception e)
            {
                LogErrorOnce(e);
            }
        }

        private static void LogErrorOnce(Exception e)
        {
            if (errorLogs >= 3)
            {
                return;
            }
            errorLogs++;
            Plugin.Log.LogWarning("[DroneMining] 可见无人机驱动异常（已隔离，采矿逻辑不受影响）：" + e.Message);
        }
    }
}
