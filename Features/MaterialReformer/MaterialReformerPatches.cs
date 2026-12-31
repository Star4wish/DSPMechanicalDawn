using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 2705 物质重组炉的全部 Harmony 补丁：
    ///   · 行为补丁（投料/取货/needs/生产循环）是 `[HarmonyPatch]` 属性类，由 `Plugin.Awake` 的 `PatchAll` 统一挂载；
    ///   · **工厂私有段不再由本类挂 `FactorySystem.Export/Import`**，而是通过 `RegisterFactorySaveSection()`
    ///     注册到 `Core/FactorySaveSection` 统一容器（magic `MDSE`，本特性 featureMagic = `MRFN`）。
    ///     原因：每个特性各自 Postfix 时，2705/2706 的补丁注册时机不同，Export 追加顺序与 Import 读取顺序
    ///     不能保证一致，会读错段长度导致后续引擎数据整体错位（0.2.0 实测坏档）。
    ///
    /// 每个补丁都遵守两条铁律：
    /// 1. 配置开关 Features/EnableMaterialReformer 为 false 时，等价于补丁不存在（直接放行原逻辑）；
    /// 2. 任何异常都在补丁内部 try/catch 吞掉并放行原逻辑，绝不让本特性把工厂 tick / 存档搞崩。
    /// </summary>
    internal static class MaterialReformerPatches
    {
        private static void Warn(string where, Exception e)
        {
            try
            {
                Plugin.Log.LogError(MaterialReformerConsts.LogTag + " " + where + " 失败（已隔离，走原版逻辑）：" + e);
            }
            catch
            {
                // 日志本身失败也不能影响游戏
            }
        }

        // ────────────────────────────── 投料 ──────────────────────────────

        /// <summary>
        /// 实体投料重载（玩家手动塞料 / 部分逻辑调用）。
        /// 2705 没有配方 ⇒ 原版进到装配器分支后 recipeExecuteData == null 直接 return 0（不吃料）。
        /// </summary>
        [HarmonyPatch]
        internal static class PatchInsertIntoByEntity
        {
            // 带 out 参数的重载只能在运行时用 AccessTools 取（typeof(byte).MakeByRefType() 不是特性常量表达式）。
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(PlanetFactory), "InsertInto",
                    new Type[] { typeof(int), typeof(int), typeof(int), typeof(byte), typeof(byte), typeof(byte).MakeByRefType() });
            }

            private static bool Prefix(PlanetFactory __instance, int entityId, int itemId, byte itemCount, byte itemInc,
                ref byte remainInc, bool __runOriginal, ref int __result)
            {
                if (!__runOriginal)
                {
                    return true;
                }
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null)
                    {
                        return true;
                    }
                    if (!MaterialReformerLogic.IsReformerEntity(__instance, entityId))
                    {
                        return true;
                    }
                    int accepted;
                    bool ok = MaterialReformerLogic.TryInsert(__instance, entityId, itemId, itemCount, itemInc, out accepted);
                    __result = ok ? accepted : 0;
                    remainInc = ok ? (byte)0 : itemInc;
                    return false;
                }
                catch (Exception e)
                {
                    Warn("InsertInto(entityId)", e);
                    return true;
                }
            }
        }

        /// <summary>
        /// 注入器走的重载（ioTargetTypedId 高字节是 EFactoryIOTargetType，低 24 位是组件 id）。
        /// 2705 没有配方 ⇒ 原版 array2 == null 直接 return 0（注入器永远投不进去）。
        /// </summary>
        [HarmonyPatch]
        internal static class PatchInsertIntoByTypedId
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(PlanetFactory), "InsertInto",
                    new Type[] { typeof(uint), typeof(int), typeof(int), typeof(byte), typeof(byte), typeof(byte).MakeByRefType() });
            }

            private static bool Prefix(PlanetFactory __instance, uint ioTargetTypedId, int itemId, byte itemCount, byte itemInc,
                ref byte remainInc, bool __runOriginal, ref int __result)
            {
                if (!__runOriginal)
                {
                    return true;
                }
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null)
                    {
                        return true;
                    }
                    if ((EFactoryIOTargetType)(ioTargetTypedId & 0xFF000000u) != EFactoryIOTargetType.Assembler)
                    {
                        return true;
                    }
                    int assemblerId = (int)(ioTargetTypedId & 0xFFFFFF);
                    FactorySystem fs = __instance.factorySystem;
                    if (fs == null || fs.assemblerPool == null || assemblerId <= 0 || assemblerId >= fs.assemblerCursor)
                    {
                        return true;
                    }
                    int entityId = fs.assemblerPool[assemblerId].entityId;
                    if (!MaterialReformerLogic.IsReformerEntity(__instance, entityId))
                    {
                        return true;
                    }
                    int accepted;
                    bool ok = MaterialReformerLogic.TryInsert(__instance, entityId, itemId, itemCount, itemInc, out accepted);
                    __result = ok ? accepted : 0;
                    remainInc = ok ? (byte)0 : itemInc;
                    return false;
                }
                catch (Exception e)
                {
                    Warn("InsertInto(typedId)", e);
                    return true;
                }
            }
        }

        // ────────────────────────────── 取货 ──────────────────────────────

        /// <summary>实体取货重载：从 2705 的输出缓冲取 1 件。</summary>
        [HarmonyPatch]
        internal static class PatchPickFromByEntity
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(PlanetFactory), "PickFrom",
                    new Type[] { typeof(int), typeof(int), typeof(int), typeof(int[]), typeof(byte).MakeByRefType(), typeof(byte).MakeByRefType() });
            }

            private static bool Prefix(PlanetFactory __instance, int entityId, int filter, int[] needs,
                ref byte stack, ref byte inc, bool __runOriginal, ref int __result)
            {
                if (!__runOriginal)
                {
                    return true;
                }
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null)
                    {
                        return true;
                    }
                    if (!MaterialReformerLogic.IsReformerEntity(__instance, entityId))
                    {
                        return true;
                    }
                    FactorySystem fs = __instance.factorySystem;
                    if (fs == null || fs.assemblerPool == null)
                    {
                        return true;
                    }
                    int assemblerId = __instance.entityPool[entityId].assemblerId;
                    int picked = MaterialReformerLogic.TryPick(__instance, assemblerId, filter, needs);
                    stack = 1;
                    inc = 0;
                    __result = picked;
                    return false;
                }
                catch (Exception e)
                {
                    Warn("PickFrom(entityId)", e);
                    return true;
                }
            }
        }

        /// <summary>注入器走的取货重载。</summary>
        [HarmonyPatch]
        internal static class PatchPickFromByTypedId
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(PlanetFactory), "PickFrom",
                    new Type[] { typeof(uint), typeof(int), typeof(int), typeof(int[]), typeof(byte).MakeByRefType(), typeof(byte).MakeByRefType() });
            }

            private static bool Prefix(PlanetFactory __instance, uint ioTargetTypedId, int filter, int[] needs,
                ref byte stack, ref byte inc, bool __runOriginal, ref int __result)
            {
                if (!__runOriginal)
                {
                    return true;
                }
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null)
                    {
                        return true;
                    }
                    if ((EFactoryIOTargetType)(ioTargetTypedId & 0xFF000000u) != EFactoryIOTargetType.Assembler)
                    {
                        return true;
                    }
                    int assemblerId = (int)(ioTargetTypedId & 0xFFFFFF);
                    FactorySystem fs = __instance.factorySystem;
                    if (fs == null || fs.assemblerPool == null || assemblerId <= 0 || assemblerId >= fs.assemblerCursor)
                    {
                        return true;
                    }
                    int entityId = fs.assemblerPool[assemblerId].entityId;
                    if (!MaterialReformerLogic.IsReformerEntity(__instance, entityId))
                    {
                        return true;
                    }
                    int picked = MaterialReformerLogic.TryPick(__instance, assemblerId, filter, needs);
                    stack = 1;
                    inc = 0;
                    __result = picked;
                    return false;
                }
                catch (Exception e)
                {
                    Warn("PickFrom(typedId)", e);
                    return true;
                }
            }
        }

        // ────────────────────────────── 注入器 needs 放行 ──────────────────────────────

        /// <summary>
        /// 原版注入器对装配器/研究站等目标会 careNeeds（needs 为空就拒绝投料），
        /// 而 2705 没有配方 ⇒ entityNeeds 为空 ⇒ 传送带永远投不进去。
        /// 这里在"设置注入器投料目标"时把 careNeeds 关掉（只对 2705 生效）。
        /// 注意不能靠伪造 entityNeeds：那会连带影响传送带取货时的物品过滤（会卡死皮带）。
        /// </summary>
        [HarmonyPatch(typeof(FactorySystem), "SetInserterInsertTarget",
            new Type[] { typeof(int), typeof(int), typeof(int) })]
        internal static class PatchSetInserterInsertTarget
        {
            private static void Postfix(FactorySystem __instance, int inserterId, int insertTarget)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null || insertTarget <= 0)
                    {
                        return;
                    }
                    if (!MaterialReformerLogic.IsReformerEntity(__instance.factory, insertTarget))
                    {
                        return;
                    }
                    if (__instance.inserterPool == null || inserterId <= 0 || inserterId >= __instance.inserterPool.Length)
                    {
                        return;
                    }
                    if (__instance.inserterPool[inserterId].id != inserterId)
                    {
                        return;
                    }
                    if (__instance.inserterPool[inserterId].careNeeds)
                    {
                        __instance.inserterPool[inserterId].careNeeds = false;
                        if (MaterialReformerConfig.VerboseLog)
                        {
                            Plugin.Log.LogInfo(MaterialReformerConsts.LogTag +
                                " 注入器 " + inserterId + " → 2705（实体 " + insertTarget + "）：已放行 needs 过滤（careNeeds=false）。");
                        }
                    }
                }
                catch (Exception e)
                {
                    Warn("SetInserterInsertTarget", e);
                }
            }
        }

        // ────────────────────────────── 生产循环 ──────────────────────────────

        /// <summary>
        /// 逻辑帧后缀：接管 2705 的生产循环（原版因 recipeId == 0 完全跳过它）。
        /// 挂点说明（与 MassDriver 同因）：`FactorySystem.GameTick(long,bool)` 只在单线程工厂逻辑下被调用，
        /// 游戏默认多线程走 `FactorySystemFacilityGameTick_Parallel`，那个重载不会被调用（GameFull.cs:255707/255710/255714）。
        /// 因此改挂 `GameLogic.LogicFrame()`（GameFull.cs:255538，无参、每逻辑帧、主线程、两种线程模式都覆盖）。
        /// </summary>
        [HarmonyPatch(typeof(GameLogic), "LogicFrame", new Type[0])]
        internal static class PatchLogicFrame
        {
            private static void Postfix()
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled)
                    {
                        return;
                    }
                    GameData data = GameMain.data;
                    if (data == null || data.factories == null)
                    {
                        return;
                    }
                    long time = GameMain.gameTick;
                    int count = Math.Min(data.factoryCount, data.factories.Length);
                    for (int i = 0; i < count; i++)
                    {
                        PlanetFactory factory = data.factories[i];
                        if (factory == null || factory.factorySystem == null)
                        {
                            continue;
                        }
                        MaterialReformerLogic.Tick(factory.factorySystem, time);
                    }
                    if (MaterialReformerConfig.SelfHeal && (time & 0x3F) == 0)
                    {
                        MaterialReformerFeature.SelfHealPrefab();
                    }
                }
                catch (Exception e)
                {
                    Warn("LogicFrame", e);
                }
            }
        }

        // ────────────────────────────── 存档侧表（统一容器） ──────────────────────────────

        /// <summary>
        /// 向 Core/FactorySaveSection 注册 2705 的工厂私有段（featureMagic = `MRFN`）。
        /// 本类**不再**自己挂 FactorySystem.Export/Import：如果每个特性各自做 Postfix，补丁注册时机
        /// （PatchAll vs 运行时 harmony.Patch）不能保证 Export 追加顺序与 Import 读取顺序一致，
        /// 顺序一错就会把别的段当自己的数据读 → 后续引擎数据错位坏档（实测 0.2.0）。
        /// 容器固定注册顺序 + 读侧按 magic 分派，彻底消除该风险。
        /// 关闭特性时 write 回调直接返回 → 容器跳过该段；read 回调仍执行（与旧 Import 语义一致：
        /// 读到的状态先恢复，特性重新开启时还能用；字节由容器消费，不影响后续段）。
        /// </summary>
        internal static void RegisterFactorySaveSection()
        {
            try
            {
                FactorySaveSection.Register(
                    MaterialReformerConsts.SaveMagic,
                    "MaterialReformer(2705)",
                    delegate(BinaryWriter w, FactorySystem fs)
                    {
                        if (!MaterialReformerConfig.Enabled)
                        {
                            return;
                        }
                        MaterialReformerSave.Write(w, fs);
                    },
                    delegate(BinaryReader r, FactorySystem fs)
                    {
                        string reason;
                        bool ok = MaterialReformerSave.TryRead(r, fs, out reason);
                        if (ok)
                        {
                            if (MaterialReformerConfig.VerboseLog)
                            {
                                Plugin.Log.LogInfo(MaterialReformerConsts.LogTag + " 存档私有段已恢复：" + reason);
                            }
                            // 老存档里 careNeeds 是按原版规则存下来的（目标 2705 时可能为 true），
                            // 读档后不会重新调 SetInserterInsertTarget，所以这里扫一遍注入器自己修。
                            FixupInserterCareNeeds(fs);
                        }
                        else if (MaterialReformerConfig.VerboseLog)
                        {
                            Plugin.Log.LogInfo(MaterialReformerConsts.LogTag + " 存档私有段未读取（" + reason + "），按空状态启动。");
                        }
                    });
            }
            catch (Exception e)
            {
                Warn("RegisterFactorySaveSection", e);
            }
        }

        /// <summary>
        /// 老存档里 careNeeds 是按原版规则存下来的（目标 2705 时可能为 true），
        /// 读档后不会重新调 SetInserterInsertTarget，所以这里扫一遍注入器自己修。
        /// </summary>
        /// <summary>
        /// 旧存档迁移：速度科技从 1982 迁到 3994（升级页 3993 旁），按新口径（Level=1 起步）无损保留已完成等级。
        /// 同时兜底修正 3994 的异常状态（maxLevel/curLevel/hashNeeded）。
        /// 预览扫描（list_saves）导入存档时静默迁移，避免刷屏。
        /// </summary>
        [HarmonyPatch]
        internal static class PatchHistoryImportTechMigration
        {
            private static readonly MethodInfo s_setCurrentTech =
                AccessTools.PropertySetter(typeof(GameHistoryData), "currentTech");

            [HarmonyPatch(typeof(GameHistoryData), "Import")]
            [HarmonyPostfix]
            private static void Postfix(GameHistoryData __instance)
            {
                try
                {
                    if (__instance == null || __instance.techStates == null)
                    {
                        return;
                    }
                    int newId = MaterialReformerConsts.SpeedTechId;
                    int legacyId = MaterialReformerConsts.LegacySpeedTechId;
                    TechProto techProto = LDB.techs.Select(newId);
                    if (techProto == null)
                    {
                        return;
                    }
                    bool quiet = !GameMain.isRunning || DSPGame.IsMenuDemo;

                    TechState legacy;
                    bool hasLegacy = __instance.techStates.TryGetValue(legacyId, out legacy);
                    TechState ts;
                    bool hasNew = __instance.techStates.TryGetValue(newId, out ts);

                    if (hasLegacy)
                    {
                        int oldLegacyLevel = legacy.curLevel;
                        bool oldLegacyUnlocked = legacy.unlocked;
                        if (!hasNew)
                        {
                            ts = default(TechState);
                        }
                        if (legacy.unlocked && legacy.curLevel == 0)
                        {
                            // 旧版已“解锁”但等级为 0：计 1 个已完成等级，并允许继续研究。
                            ts.curLevel = Math.Max(ts.curLevel, 2);
                            ts.unlocked = false;
                        }
                        else
                        {
                            ts.curLevel = Math.Max(ts.curLevel, legacy.curLevel);
                        }
                        if (legacy.hashUploaded > ts.hashUploaded)
                        {
                            ts.hashUploaded = legacy.hashUploaded;
                        }
                        ts.maxLevel = MaterialReformerConsts.SpeedMaxLevel;
                        if (ts.curLevel < MaterialReformerConsts.SpeedTechBaseLevel)
                        {
                            ts.curLevel = MaterialReformerConsts.SpeedTechBaseLevel;
                        }
                        ts.hashNeeded = techProto.GetHashNeeded(ts.curLevel);
                        if (ts.hashUploaded >= ts.hashNeeded)
                        {
                            ts.hashUploaded = Math.Max(0L, ts.hashNeeded - 1L);
                        }
                        __instance.techStates[newId] = ts;
                        __instance.techStates.Remove(legacyId);

                        int[] queue = __instance.techQueue;
                        if (queue != null)
                        {
                            for (int i = 0; i < queue.Length; i++)
                            {
                                if (queue[i] == legacyId)
                                {
                                    queue[i] = newId;
                                }
                            }
                        }
                        if (__instance.currentTech == legacyId)
                        {
                            try
                            {
                                if (s_setCurrentTech != null)
                                {
                                    s_setCurrentTech.Invoke(__instance, new object[] { newId });
                                }
                            }
                            catch (Exception setEx)
                            {
                                Warn("PatchHistoryImportTechMigration (currentTech)", setEx);
                            }
                        }
                        if (!quiet)
                        {
                            Plugin.Log.LogInfo(string.Format(
                                "{0} 旧存档 1982 速度科技已迁移到 3994：curLevel {1}→{2}，unlocked {3}→{4}，" +
                                "maxLevel={5}，hashNeeded={6}，hashUploaded={7}",
                                MaterialReformerConsts.LogTag, oldLegacyLevel, ts.curLevel, oldLegacyUnlocked, ts.unlocked,
                                ts.maxLevel, ts.hashNeeded, ts.hashUploaded));
                        }
                        return;
                    }

                    if (!hasNew)
                    {
                        return;
                    }
                    if (ts.maxLevel >= MaterialReformerConsts.SpeedMaxLevel &&
                        ts.curLevel >= MaterialReformerConsts.SpeedTechBaseLevel)
                    {
                        return;
                    }

                    int oldLevel = ts.curLevel;
                    bool oldUnlocked = ts.unlocked;
                    ts.maxLevel = MaterialReformerConsts.SpeedMaxLevel;
                    if (ts.unlocked && ts.curLevel == 0)
                    {
                        ts.curLevel = 2;
                        ts.unlocked = false;
                    }
                    else if (!ts.unlocked && ts.curLevel < MaterialReformerConsts.SpeedTechBaseLevel)
                    {
                        ts.curLevel = MaterialReformerConsts.SpeedTechBaseLevel;
                    }
                    ts.hashNeeded = techProto.GetHashNeeded(ts.curLevel);
                    if (ts.hashUploaded >= ts.hashNeeded)
                    {
                        ts.hashUploaded = Math.Max(0L, ts.hashNeeded - 1L);
                    }
                    __instance.techStates[newId] = ts;
                    if (!quiet)
                    {
                        Plugin.Log.LogInfo(string.Format(
                            "{0} 旧存档 3994 速度科技已修正：curLevel {1}→{2}，unlocked {3}→{4}，" +
                            "maxLevel={5}，hashNeeded={6}，hashUploaded={7}",
                            MaterialReformerConsts.LogTag, oldLevel, ts.curLevel, oldUnlocked, ts.unlocked,
                            ts.maxLevel, ts.hashNeeded, ts.hashUploaded));
                    }
                }
                catch (Exception e)
                {
                    Warn("PatchHistoryImportTechMigration", e);
                }
            }
        }

        /// <summary>
        /// 3994 升级页功能描述：覆盖引擎默认解锁文本，显示每级 +10% 转化速度（中英双语）。
        /// </summary>
        [HarmonyPatch]
        internal static class PatchSpeedTechUnlockText
        {
            [HarmonyPatch(typeof(TechProto), "UnlockFunctionText")]
            [HarmonyPostfix]
            private static void Postfix(TechProto __instance, ref string __result)
            {
                try
                {
                    if (__instance != null && __instance.ID == MaterialReformerConsts.SpeedTechId)
                    {
                        __result = UiText.T("+10% 物质重组炉转化速度", "+10% Material Reformer conversion speed");
                    }
                }
                catch (Exception e)
                {
                    Warn("PatchSpeedTechUnlockText", e);
                }
            }
        }

        private static void FixupInserterCareNeeds(FactorySystem fs)
        {
            try
            {
                InserterComponent[] pool = fs.inserterPool;
                if (pool == null)
                {
                    return;
                }
                int fixedCount = 0;
                for (int i = 1; i < pool.Length; i++)
                {
                    if (pool[i].id != i)
                    {
                        continue;
                    }
                    int target = pool[i].insertTarget;
                    if (target <= 0 || !MaterialReformerLogic.IsReformerEntity(fs.factory, target))
                    {
                        continue;
                    }
                    if (pool[i].careNeeds)
                    {
                        pool[i].careNeeds = false;
                        fixedCount++;
                    }
                    if (pool[i].itemId > 0 && pool[i].itemCount > 0 && pool[i].stackCount > pool[i].itemCount)
                    {
                        int oldStack = pool[i].stackCount;
                        int oldInc = pool[i].itemInc;
                        pool[i].stackCount = pool[i].itemCount;
                        int maxInc = pool[i].itemCount * 4;
                        if (pool[i].itemInc > maxInc)
                        {
                            pool[i].itemInc = (short)maxInc;
                        }
                        Plugin.Log.LogInfo(string.Format(
                            "{0} 读档自愈卡死分拣器：inserter={1} target={2} item={3} count={4} stackCount {5}->{6} itemInc {7}->{8}",
                            MaterialReformerConsts.LogTag, i, target, pool[i].itemId, pool[i].itemCount,
                            oldStack, pool[i].stackCount, oldInc, pool[i].itemInc));
                    }
                }
                if (fixedCount > 0)
                {
                    Plugin.Log.LogInfo(MaterialReformerConsts.LogTag +
                        " 读档后修正 " + fixedCount + " 个注入器的 careNeeds（目标为 2705）。");
                }
            }
            catch (Exception e)
            {
                Warn("FixupInserterCareNeeds", e);
            }
        }
    }
}
