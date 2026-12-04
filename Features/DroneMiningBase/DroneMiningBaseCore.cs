using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.DroneMiningBase
{
    /// <summary>
    /// 无人机采矿基站（item 2714）——按《无人机采矿基站-可行性评估报告-v1.1》P0 实现。
    ///
    /// 骨架：克隆原版战场分析基站 3009（BattleBaseComponent + storage + construction/combat module）。
    /// 本特性只做「逻辑 + 数值 + 存档后重建」，不改战斗/建造模块本身：
    ///   - 100 m 半径内扫描 veinPool，按矿点分配无人机（每点最多 4 架，对齐原版 4 环）；
    ///   - 每架 180 /min（=3 ore/s），产出写入 battleBase.storage（200 格），同时扣 veinPool/veinGroups；
    ///   - 功耗随出动架数线性：待机 60 kW + 每架 1.26 MW（= 300% 大矿机能效等价）；
    ///   - 战斗模块保留但运行时 moduleEnabled=false；建造模块保留（自动建造照旧）。
    ///
    /// P0 明确不含：可见无人机（复用建造无人机 craft 属 P1）、自定义 UI（原版窗口 200 格会溢出，属 P2）。
    /// </summary>
    internal static class DroneMiningBaseConsts
    {
        internal const int ItemId = 2714;
        internal const int SourceItemId = 3009;

        /// <summary>采矿半径（米）。需求 100 m。</summary>
        internal const float Range = 100f;

        /// <summary>每台基站最大无人机数（需求 100）。</summary>
        internal const int MaxDrones = 100;

        /// <summary>每个矿点最多并发无人机数（对齐原版 4 个采矿环；可配置 1–6）。</summary>
        internal const int DronesPerVein = 4;

        /// <summary>单架产出：180 矿/分钟 = 3 矿/秒 = 0.05 矿/tick（60 逻辑帧/秒）。</summary>
        internal const double OrePerDronePerTick = 180.0 / 60.0 / 60.0;

        /// <summary>单架功耗 1.26 MW = 2,100,000 J/s ÷ 60 = 35,000 J/tick。</summary>
        internal const long EnergyPerDronePerTick = 35000L;

        /// <summary>基站待机功耗 60 kW = 1,000 J/tick（原版语义）。</summary>
        internal const long BaseIdleEnergyPerTick = 1000L;

        /// <summary>矿点剩余量阈值（对齐原版 kInsufficientVeinAmount）。</summary>
        internal const int MinVeinAmount = 1000;

        /// <summary>候选矿点缓存刷新间隔（逻辑帧）。</summary>
        internal const int ScanIntervalTicks = 60;
    }

    internal sealed class DroneVeinTarget
    {
        internal int VeinIndex;
        internal int Drones;
        /// <summary>本矿点累计未结算的小数矿量。</summary>
        internal double Carry;
    }

    internal sealed class DroneBaseState
    {
        internal PlanetFactory Factory;
        internal int EntityId;
        internal int BattleBaseId;
        internal int ScanCountdown;
        internal int ProductId;
        internal string ProductName = string.Empty;
        internal readonly List<DroneVeinTarget> Targets = new List<DroneVeinTarget>();
        internal int ActiveDrones;
        internal long Produced;
        internal long EnergyExtraPerTick;
        internal bool Powered = true;
        internal bool StorageFull;
        internal string Status = "初始化";
        internal bool CombatDisabled;
    }

    internal static class DroneMiningBaseCore
    {
        private static readonly Dictionary<PlanetFactory, Dictionary<int, DroneBaseState>> States =
            new Dictionary<PlanetFactory, Dictionary<int, DroneBaseState>>();

        private static int tickCounter;
        private static int firstTickLogs;

        internal static int ConfigDronesPerVein = DroneMiningBaseConsts.DronesPerVein;
        internal static double ConfigOrePerDronePerTick = DroneMiningBaseConsts.OrePerDronePerTick;
        internal static long ConfigEnergyPerDronePerTick = DroneMiningBaseConsts.EnergyPerDronePerTick;
        internal static float ConfigRange = DroneMiningBaseConsts.Range;
        internal static bool Enabled = true;

        internal static void ResetSession()
        {
            States.Clear();
            tickCounter = 0;
            firstTickLogs = 0;
        }

        /// <summary>每逻辑帧驱动：遍历所有已加载工厂的基站池。</summary>
        internal static void OnLogicFrame()
        {
            if (!Enabled)
            {
                return;
            }
            tickCounter++;
            try
            {
                GameData data = GameMain.data;
                if (data == null || data.factories == null)
                {
                    return;
                }
                for (int i = 0; i < data.factories.Length; i++)
                {
                    PlanetFactory factory = data.factories[i];
                    if (factory == null || factory.planet == null || !factory.planet.factoryLoaded || factory.defenseSystem == null)
                    {
                        continue;
                    }
                    TickFactory(factory);
                }
            }
            catch (Exception e)
            {
                if (firstTickLogs < 3)
                {
                    firstTickLogs++;
                    Plugin.Log.LogError("[DroneMining] OnLogicFrame 异常（已隔离）：" + e);
                }
            }
        }

        private static void TickFactory(PlanetFactory factory)
        {
            Dictionary<int, DroneBaseState> map;
            if (!States.TryGetValue(factory, out map))
            {
                map = new Dictionary<int, DroneBaseState>();
                States[factory] = map;
            }

            var pool = factory.defenseSystem.battleBases;
            if (pool == null || pool.buffer == null)
            {
                return;
            }
            int cursor = pool.cursor;
            var buffer = pool.buffer;
            for (int i = 1; i < cursor; i++)
            {
                BattleBaseComponent baseComp = buffer[i];
                if (baseComp == null || baseComp.id != i || baseComp.entityId <= 0)
                {
                    continue;
                }
                EntityData entity = factory.entityPool[baseComp.entityId];
                if (entity.id != baseComp.entityId || entity.protoId != (short)DroneMiningBaseConsts.ItemId)
                {
                    // 不是本建筑：清掉可能残留的状态
                    if (map.Remove(i))
                    {
                        Plugin.Log.LogInfo("[DroneMining] 移除基站状态 eid=" + baseComp.entityId);
                    }
                    continue;
                }

                DroneBaseState state;
                if (!map.TryGetValue(i, out state))
                {
                    state = new DroneBaseState
                    {
                        Factory = factory,
                        EntityId = baseComp.entityId,
                        BattleBaseId = i,
                        ScanCountdown = 0
                    };
                    map[i] = state;
                    Plugin.Log.LogInfo(string.Format(
                        "[DroneMining] 发现无人机采矿基站：eid={0} baseId={1} storageSize={2}（{3}×{4}）",
                        baseComp.entityId, i, baseComp.storage != null ? baseComp.storage.size : -1,
                        baseComp.storage != null ? baseComp.storage.size : -1, 1));
                }

                EnsureStorageAndCombat(state, baseComp);

                if (--state.ScanCountdown <= 0)
                {
                    state.ScanCountdown = DroneMiningBaseConsts.ScanIntervalTicks;
                    Rescan(factory, baseComp, state);
                }

                MineTick(factory, baseComp, state);
            }

            // 清理已不存在/已拆除基站的缓存
            if (map.Count > 0)
            {
                List<int> dead = null;
                foreach (KeyValuePair<int, DroneBaseState> kv in map)
                {
                    if (kv.Key >= buffer.Length || buffer[kv.Key] == null || buffer[kv.Key].id != kv.Key)
                    {
                        if (dead == null)
                        {
                            dead = new List<int>();
                        }
                        dead.Add(kv.Key);
                    }
                }
                if (dead != null)
                {
                    foreach (int id in dead)
                    {
                        map.Remove(id);
                    }
                }
            }
        }

        private static void EnsureStorageAndCombat(DroneBaseState state, BattleBaseComponent baseComp)
        {
            try
            {
                if (baseComp.storage != null)
                {
                    if (baseComp.storage.bans != 0)
                    {
                        baseComp.storage.SetBans(0);
                        Plugin.Log.LogInfo(string.Format(
                            "[DroneMining] 基站 eid={0} 解除仓储锁定：size={1} bans=0（可用 {1} 格）",
                            state.EntityId, baseComp.storage.size));
                    }
                }
                if (!state.CombatDisabled && baseComp.combatModule != null)
                {
                    baseComp.combatModule.moduleEnabled = false;
                    state.CombatDisabled = true;
                    Plugin.Log.LogInfo("[DroneMining] 基站 eid=" + state.EntityId + " 战斗模块已运行时禁用（保留组件）");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] EnsureStorageAndCombat 异常：" + e.Message);
            }
        }

        /// <summary>按 100 m 半径扫描矿点，锁定一种矿并分配无人机。</summary>
        private static void Rescan(PlanetFactory factory, BattleBaseComponent baseComp, DroneBaseState state)
        {
            state.Targets.Clear();
            state.ProductId = 0;
            state.ActiveDrones = 0;
            state.Status = "扫描中";

            VeinData[] veinPool = factory.veinPool;
            if (veinPool == null)
            {
                return;
            }
            int cursor = factory.veinCursor;
            if (cursor <= 0 || cursor > veinPool.Length)
            {
                cursor = veinPool.Length;
            }
            EntityData entity = factory.entityPool[state.EntityId];
            Vector3 center = entity.pos;
            float rangeSqr = ConfigRange * ConfigRange;

            // 1) 统计范围内可用矿点（amount > 阈值、productId 合法）并按矿种计数
            Dictionary<int, List<int>> byProduct = new Dictionary<int, List<int>>();
            for (int vi = 1; vi < cursor; vi++)
            {
                VeinData vein = veinPool[vi];
                if (vein.id != vi || vein.productId <= 0 || vein.amount < DroneMiningBaseConsts.MinVeinAmount)
                {
                    continue;
                }
                float dx = vein.pos.x - center.x;
                float dy = vein.pos.y - center.y;
                float dz = vein.pos.z - center.z;
                if (dx * dx + dy * dy + dz * dz > rangeSqr)
                {
                    continue;
                }
                List<int> list;
                if (!byProduct.TryGetValue(vein.productId, out list))
                {
                    list = new List<int>();
                    byProduct[vein.productId] = list;
                }
                list.Add(vi);
            }

            // 2) 选矿种最多的那一种（每基站锁定 1 种矿，避免混带堵死）
            int bestProduct = 0;
            int bestCount = 0;
            foreach (KeyValuePair<int, List<int>> kv in byProduct)
            {
                if (kv.Value.Count > bestCount)
                {
                    bestProduct = kv.Key;
                    bestCount = kv.Value.Count;
                }
            }
            if (bestProduct <= 0)
            {
                state.Status = "范围内无可用矿点";
                state.ScanCountdown = DroneMiningBaseConsts.ScanIntervalTicks;
                return;
            }

            // 3) 展开成「矿点 × 每点容量」的无人机槽，按需求量从多到少取
            List<int> candidates = byProduct[bestProduct];
            state.ProductId = bestProduct;
            ItemProto product = LDB.items.Select(bestProduct);
            state.ProductName = product != null ? product.name : bestProduct.ToString();

            int share = Mathf.Clamp(ConfigDronesPerVein, 1, 6);
            // 每个矿点分配 share 架；达到 MaxDrones 截止
            int left = DroneMiningBaseConsts.MaxDrones;
            for (int ci = 0; ci < candidates.Count && left > 0; ci++)
            {
                int use = Mathf.Min(share, left);
                state.Targets.Add(new DroneVeinTarget
                {
                    VeinIndex = candidates[ci],
                    Drones = use,
                    Carry = 0.0
                });
                left -= use;
            }
            state.ActiveDrones = DroneMiningBaseConsts.MaxDrones - left;
            state.Status = string.Format("采矿中：{0} ×{1} 架 / {2} 个矿点", state.ProductName, state.ActiveDrones, state.Targets.Count);
            if (firstTickLogs < 8)
            {
                firstTickLogs++;
                Plugin.Log.LogInfo(string.Format(
                    "[DroneMining] 扫描 eid={0}：半径 {1} m 内矿种={2}({3}) 候选矿点 {4} 个 → 出动 {5} 架（每点 {6} 架）",
                    state.EntityId, ConfigRange, state.ProductName, bestProduct, candidates.Count, state.ActiveDrones, share));
            }
        }

        /// <summary>每 tick 结算产出：按矿点累积，满 1 才写入仓储并扣矿量。</summary>
        private static void MineTick(PlanetFactory factory, BattleBaseComponent baseComp, DroneBaseState state)
        {
            state.StorageFull = false;
            if (state.Targets.Count == 0 || state.ActiveDrones <= 0)
            {
                return;
            }
            StorageComponent storage = baseComp.storage;
            if (storage == null)
            {
                state.Status = "仓储组件缺失";
                return;
            }
            if (storage.isFull)
            {
                state.StorageFull = true;
                state.Status = "仓储已满（停止采矿）";
                return;
            }
            if (!state.Powered)
            {
                state.Status = "电力不足（待机）";
                return;
            }

            VeinData[] veinPool = factory.veinPool;
            VeinGroup[] veinGroups = factory.veinGroups;
            double sum = 0.0;
            for (int ti = 0; ti < state.Targets.Count; ti++)
            {
                DroneVeinTarget target = state.Targets[ti];
                int veinIndex = target.VeinIndex;
                if (veinIndex <= 0 || veinIndex >= veinPool.Length)
                {
                    continue;
                }
                VeinData vein = veinPool[veinIndex];
                if (vein.id != veinIndex || vein.amount <= 0)
                {
                    continue;
                }
                target.Carry += target.Drones * ConfigOrePerDronePerTick;
                int whole = (int)Math.Floor(target.Carry);
                if (whole <= 0)
                {
                    continue;
                }
                int take = Math.Min(whole, vein.amount);
                if (take <= 0)
                {
                    continue;
                }

                int remainInc;
                int added = storage.AddItem(state.ProductId, take, 0, out remainInc);
                if (added <= 0)
                {
                    state.StorageFull = true;
                    state.Status = "仓储已满（停止采矿）";
                    break;
                }
                target.Carry -= added;
                sum += added;
                state.Produced += added;

                // 扣矿量：veinPool 与 veinGroups 同步
                vein.amount -= added;
                if (vein.amount < 0)
                {
                    vein.amount = 0;
                }
                veinPool[veinIndex] = vein;
                int groupIndex = vein.groupIndex;
                if (veinGroups != null && groupIndex >= 0 && groupIndex < veinGroups.Length)
                {
                    VeinGroup group = veinGroups[groupIndex];
                    group.amount -= added;
                    if (group.amount < 0)
                    {
                        group.amount = 0;
                    }
                    veinGroups[groupIndex] = group;
                }
                if (vein.amount < DroneMiningBaseConsts.MinVeinAmount)
                {
                    target.Drones = 0;
                }
            }

            if (sum > 0.0)
            {
                storage.NotifyStorageChange();
                // 有矿点枯竭/被抽空 → 立刻重新扫描以改派
                for (int ti = 0; ti < state.Targets.Count; ti++)
                {
                    if (state.Targets[ti].Drones == 0)
                    {
                        state.ScanCountdown = 1;
                        break;
                    }
                }
            }
        }

        // ---------------------------------------------------------------- 界面

        /// <summary>
        /// 原版 UIBattleBaseWindow 固定 6 行布局；本建筑 200 格（20 行）会溢出窗口（报告 R2）。
        /// P0 最小修复：打开本建筑窗口后把 storageGrid 等比缩放到可视区，交互/读写不受影响。
        /// </summary>
        internal static void OnBattleBaseWindowOpened(UIBattleBaseWindow window)
        {
            if (!Enabled || window == null)
            {
                return;
            }
            try
            {
                int baseId = window.battleBaseId;
                if (baseId <= 0)
                {
                    return;
                }
                DroneBaseState state = FindStateByBaseId(baseId);
                if (state == null)
                {
                    return; // 不是本 MOD 的基站：完全不碰原版窗口
                }
                if (window.storageGrid == null)
                {
                    return;
                }
                RectTransform rect = window.storageGrid.transform as RectTransform;
                if (rect == null)
                {
                    return;
                }
                const float scale = 0.30f;
                rect.localScale = new Vector3(scale, scale, 1f);
                // 让缩放后的网格左上角对齐窗口内存储区（模块行下方），避免盖住模块图标
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 1f);
                rect.anchoredPosition = new Vector2(16f, -198f);
                Plugin.Log.LogInfo(string.Format(
                    "[DroneMining] 200 格仓储 UI 缩放：battleBaseId={0} storageGrid scale={1} anchor=top-left pos=(16,-198)（20 行缩放到原窗口可视区）",
                    baseId, scale));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 窗口 UI 缩放异常：" + e.Message);
            }
        }

        private static DroneBaseState FindStateByBaseId(int baseId)
        {
            foreach (Dictionary<int, DroneBaseState> map in States.Values)
            {
                DroneBaseState state;
                if (map.TryGetValue(baseId, out state))
                {
                    return state;
                }
            }
            return null;
        }

        // ---------------------------------------------------------------- 电力接入

        /// <summary>SetPCState 后置：用「待机 + 架数 × 单架功耗」覆盖原版充电功率。</summary>
        internal static void OnSetPCState(BattleBaseComponent baseComp, PowerConsumerComponent[] pcPool)
        {
            if (!Enabled || baseComp == null || baseComp.entityId <= 0 || pcPool == null)
            {
                return;
            }
            try
            {
                if (baseComp.pcId <= 0 || baseComp.pcId >= pcPool.Length)
                {
                    return;
                }
                DroneBaseState state = FindStateAnywhere(baseComp.entityId, baseComp.id);
                if (state == null || state.Factory == null)
                {
                    return;
                }
                PlanetFactory factory = state.Factory;
                long extra = 0L;
                if (state.ActiveDrones > 0)
                {
                    extra = state.ActiveDrones * ConfigEnergyPerDronePerTick;
                }
                // 电量不足时原版 consumer 的 networkId 供电率决定是否停机
                int networkId = pcPool[baseComp.pcId].networkId;
                float serve = 1f;
                try
                {
                    if (factory.powerSystem != null && networkId > 0 && factory.powerSystem.networkServes != null && networkId < factory.powerSystem.networkServes.Length)
                    {
                        serve = factory.powerSystem.networkServes[networkId];
                    }
                }
                catch { }
                state.Powered = serve >= 0.1f;
                if (!state.Powered)
                {
                    extra = 0L;
                    state.Status = "电力不足（待机）";
                }
                state.EnergyExtraPerTick = extra;
                pcPool[baseComp.pcId].requiredEnergy = DroneMiningBaseConsts.BaseIdleEnergyPerTick + extra;
            }
            catch (Exception e)
            {
                if (firstTickLogs < 3)
                {
                    firstTickLogs++;
                    Plugin.Log.LogWarning("[DroneMining] SetPCState 后置异常：" + e.Message);
                }
            }
        }

        /// <summary>InternalUpdate 后置：把额外充电功率从电池扣回，保证电网看到稳态负载。</summary>
        internal static void OnInternalUpdate(BattleBaseComponent baseComp, float power)
        {
            if (!Enabled || baseComp == null || baseComp.entityId <= 0)
            {
                return;
            }
            DroneBaseState state = FindStateAnywhere(baseComp.entityId, baseComp.id);
            if (state == null || state.EnergyExtraPerTick <= 0L)
            {
                return;
            }
            long drain = (long)(state.EnergyExtraPerTick * Mathf.Clamp01(power));
            baseComp.energy -= drain;
            if (baseComp.energy < 0L)
            {
                baseComp.energy = 0L;
            }
        }

        private static DroneBaseState FindState(PlanetFactory factory, int baseId)
        {
            Dictionary<int, DroneBaseState> map;
            if (factory != null && States.TryGetValue(factory, out map))
            {
                DroneBaseState state;
                if (map.TryGetValue(baseId, out state))
                {
                    return state;
                }
            }
            return null;
        }

        private static DroneBaseState FindStateAnywhere(int entityId, int baseId)
        {
            foreach (Dictionary<int, DroneBaseState> map in States.Values)
            {
                DroneBaseState state;
                if (map.TryGetValue(baseId, out state) && state.EntityId == entityId)
                {
                    return state;
                }
            }
            return null;
        }

        // ---------------------------------------------------------------- 诊断

        internal static void Dump(StringBuilder sb, bool verbose)
        {
            int total = 0;
            sb.AppendLine("  [无人机采矿基站] item=" + DroneMiningBaseConsts.ItemId + " 克隆源=" + DroneMiningBaseConsts.SourceItemId
                + " 半径=" + ConfigRange + "m 最大架数=" + DroneMiningBaseConsts.MaxDrones
                + " 每点并发=" + ConfigDronesPerVein + " 单架=" + (ConfigOrePerDronePerTick * 60 * 60) + "/min"
                + " 单架功耗=" + (ConfigEnergyPerDronePerTick * 60 / 1000.0) + " kW");
            foreach (KeyValuePair<PlanetFactory, Dictionary<int, DroneBaseState>> pair in States)
            {
                PlanetFactory factory = pair.Key;
                if (factory == null || factory.planet == null)
                {
                    continue;
                }
                foreach (KeyValuePair<int, DroneBaseState> kv in pair.Value)
                {
                    DroneBaseState s = kv.Value;
                    total++;
                    BattleBaseComponent bc = factory.defenseSystem != null && factory.defenseSystem.battleBases != null && s.BattleBaseId < factory.defenseSystem.battleBases.buffer.Length
                        ? factory.defenseSystem.battleBases.buffer[s.BattleBaseId] : null;
                    long stored = 0;
                    int size = 0;
                    if (bc != null && bc.storage != null)
                    {
                        size = bc.storage.size;
                        try { stored = bc.storage.GetItemCount(s.ProductId); } catch { }
                    }
                    sb.AppendLine(string.Format(
                        "    planet={0} eid={1} baseId={2} 矿种={3}({4}) 状态=「{5}」架数={6}/{7} 目标矿点={8} 累计产出={9} 仓储格={10} 当前矿={11} 电力={12} 额外能耗={13}/tick",
                        factory.planet.id, s.EntityId, s.BattleBaseId, s.ProductName, s.ProductId, s.Status,
                        s.ActiveDrones, DroneMiningBaseConsts.MaxDrones, s.Targets.Count, s.Produced,
                        size, stored, s.Powered ? "正常" : "不足", s.EnergyExtraPerTick));
                    if (verbose)
                    {
                        for (int ti = 0; ti < s.Targets.Count; ti++)
                        {
                            DroneVeinTarget t = s.Targets[ti];
                            VeinData vd = factory.veinPool != null && t.VeinIndex > 0 && t.VeinIndex < factory.veinPool.Length ? factory.veinPool[t.VeinIndex] : default(VeinData);
                            sb.AppendLine(string.Format("      矿点[{0}] veinIndex={1} 架={2} 剩余={3} 位置=({4:0.0},{5:0.0},{6:0.0})",
                                ti, t.VeinIndex, t.Drones, vd.amount, vd.pos.x, vd.pos.y, vd.pos.z));
                        }
                    }
                }
            }
            if (total == 0)
            {
                sb.AppendLine("    当前没有已加载的无人机采矿基站（先在星球上放置 2714）");
            }
        }
    }
}
