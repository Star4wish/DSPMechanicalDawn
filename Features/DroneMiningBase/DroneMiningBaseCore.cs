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

        /// <summary>
        /// 矿点剩余量下限（历史阈值，0.9.1 起仅用于"接近枯竭"提示，不再作为筛选条件）。
        /// 原版语义里 1000 是"矿量不足"提示阈值，但稀有矿（如光栅石）每条矿脉只有 550，
        /// 用 1000 过滤会整簇排除 → 用户反馈"光栅石采不到"（0.9.1 修复）。
        /// </summary>
        internal const int MinVeinAmount = 1000;

        /// <summary>0.9.1：矿点可采集的最小剩余量（&gt; 0 即可采，枯竭才停）。</summary>
        internal const int MinMineableVeinAmount = 1;

        /// <summary>候选矿点缓存刷新间隔（逻辑帧）。</summary>
        internal const int ScanIntervalTicks = 60;

        /// <summary>
        /// 〔旧档残留清理〕每次 Rescan 最多清理的 0 储量矿脉条数。
        /// 旧版本（0.9.x 之前）采空但不移除的矿脉会残留在存档里；分批清理避免一次改池过多，
        /// 清理后 ScanCountdown=1，下一帧继续下一批，直至半径内无残留。
        /// </summary>
        internal const int SweepBatchLimit = 8;
    }

    internal sealed class DroneVeinTarget
    {
        internal int VeinIndex;
        /// <summary>该矿点的产物 item id（多矿种：每个矿点各自带矿种）。</summary>
        internal int ProductId;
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
        internal int ProductTypeCount;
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

        // ---- 〔issue#4〕采空矿脉移除：延迟列表 + 节流日志 ----

        /// <summary>
        /// 待统一移除的矿脉 id 延迟列表（两种来源共用）：
        ///   - MineTick：遍历 Targets 期间只记账（本 tick 被本基站采空）；
        ///   - Rescan：扫描半径内「旧档残留」0 储量矿脉时只记账（每批 ≤ <see cref="DroneMiningBaseConsts.SweepBatchLimit"/>）。
        /// 遍历结束后统一走 ProcessDepletedVeins → RemoveDepletedVein（原版枯竭流程），
        /// 绝不在遍历 veinPool / Targets 的过程中改池（原版流程会 SetNull + 回收 id）。
        /// </summary>
        private static readonly List<int> DepletedVeinIds = new List<int>(8);

        /// <summary>已提示过"采空但仍有原版采矿机占用"的矿脉（每矿脉每 session 一条，避免刷屏）。</summary>
        private static readonly HashSet<int> LoggedMinerVeinSkips = new HashSet<int>();

        private static int veinRemovalLogs;
        private static int veinErrorLogs;
        private static bool loggedInfiniteResourceSkip;
        private static int veinRemovedTotal;

        /// <summary>〔无限资源〕是否已提示过"无限模式下 2714 不扣矿脉储量"（每 session 一条）。</summary>
        private static bool loggedInfiniteResourceNoDrain;

        /// <summary>〔旧档残留清理〕本次会话累计清理条数（Dump 诊断）。</summary>
        private static int sweepRemovedTotal;

        /// <summary>〔旧档残留清理〕批次日志上限（避免每个 Rescan 都刷屏）。</summary>
        private static int sweepLogs;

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
            DepletedVeinIds.Clear();
            LoggedMinerVeinSkips.Clear();
            veinRemovalLogs = 0;
            veinErrorLogs = 0;
            loggedInfiniteResourceSkip = false;
            loggedInfiniteResourceNoDrain = false;
            veinRemovedTotal = 0;
            sweepRemovedTotal = 0;
            sweepLogs = 0;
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
                // 注意：不要在这里强制 SetBans(0)。
                // 原版战场分析基站在 NewBattleBaseComponent 之后会 SetBans(10)，bans 是玩家可调的
                // 「自动化容量分隔」滑条（UIBattleBaseWindow.bansSlider，值 = size - bans）。
                // 早期版本每帧把 bans 清 0，导致玩家一拖滑条就跳回 200（用户 0.8.5 反馈 #3）。
                // 采矿产出入库走 AddItem(..., useBan:false)，不受 bans 影响，因此保留玩家设置即可。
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

            // 1) 统计范围内可用矿点（amount > 阈值、productId 合法）并按矿种计数；
            //    同时收集〔旧档残留〕：范围内 amount<=0 且无原版矿机的矿脉（旧版本采空未移除的遗留），
            //    只记账不改池，扫描结束后统一走 ProcessDepletedVeins（每批上限 SweepBatchLimit）。
            bool infiniteResource = IsInfiniteResource();
            DepletedVeinIds.Clear(); // 防御：Rescan 先于 MineTick 执行，清掉上一帧异常中断的残留
            int sweepBatch = 0;
            Dictionary<int, List<int>> byProduct = new Dictionary<int, List<int>>();
            for (int vi = 1; vi < cursor; vi++)
            {
                VeinData vein = veinPool[vi];
                if (vein.id != vi)
                {
                    continue;
                }
                float dx = vein.pos.x - center.x;
                float dy = vein.pos.y - center.y;
                float dz = vein.pos.z - center.z;
                bool inRange = dx * dx + dy * dy + dz * dz <= rangeSqr;
                if (!inRange)
                {
                    continue;
                }
                if (vein.amount <= 0)
                {
                    // 〔旧档残留清理〕只记账；矿机/无限资源/id 等保护在 RemoveDepletedVein 内统一复核
                    if (!infiniteResource && sweepBatch < DroneMiningBaseConsts.SweepBatchLimit && !HasMinerOnVein(vein))
                    {
                        DepletedVeinIds.Add(vi);
                        sweepBatch++;
                    }
                    continue;
                }
                if (vein.productId <= 0 || vein.amount < DroneMiningBaseConsts.MinMineableVeinAmount)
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

            // 扫描结束后统一执行旧档残留移除（不在遍历中改 veinPool；RemoveDepletedVein 内部 try/catch + 全套保护）
            int swept = 0;
            if (DepletedVeinIds.Count > 0)
            {
                swept = ProcessDepletedVeins(factory, state, true);
                if (swept > 0 && sweepLogs < 8)
                {
                    sweepLogs++;
                    Plugin.Log.LogInfo(string.Format(
                        "[DroneMining] 旧档残留清理：eid={0} 本批移除 {1} 条 0 储量矿脉（每批上限 {2}；{3}）",
                        state.EntityId, swept, DroneMiningBaseConsts.SweepBatchLimit,
                        swept >= DroneMiningBaseConsts.SweepBatchLimit ? "可能还有残留，下一帧继续" : "本批已清完"));
                }
            }

            // 2) 按矿种分组；每种矿内部按到基站距离升序（近处先采，飞行更短）
            List<int> products = new List<int>();
            List<List<int>> groups = new List<List<int>>();
            foreach (KeyValuePair<int, List<int>> kv in byProduct)
            {
                kv.Value.Sort(delegate (int a, int b)
                {
                    float da = (veinPool[a].pos - center).sqrMagnitude;
                    float db = (veinPool[b].pos - center).sqrMagnitude;
                    return da.CompareTo(db);
                });
                products.Add(kv.Key);
                groups.Add(kv.Value);
            }
            if (products.Count == 0)
            {
                state.Status = "范围内无可用矿点";
                state.ScanCountdown = swept > 0 ? 1 : DroneMiningBaseConsts.ScanIntervalTicks;
                return;
            }

            // 3) 多矿种分配（用户 0.8.5 反馈 #4：采集范围内所有种类矿物）：
            //    a) 先保证每种矿至少分到 1 个矿点（每点 share 架），避免次要矿种永远排不到；
            //    b) 再在所有矿种之间轮转补足剩余架数，直到 100 架用满或矿点用完。
            int share = Mathf.Clamp(ConfigDronesPerVein, 1, 6);
            int left = DroneMiningBaseConsts.MaxDrones;
            state.Targets.Clear();
            state.ProductId = 0;
            state.ProductTypeCount = products.Count;
            int[] nextIndex = new int[groups.Count];
            for (int gi = 0; gi < groups.Count && left > 0; gi++)
            {
                int use = Mathf.Min(share, left);
                state.Targets.Add(new DroneVeinTarget
                {
                    VeinIndex = groups[gi][0],
                    ProductId = products[gi],
                    Drones = use,
                    Carry = 0.0
                });
                nextIndex[gi] = 1;
                left -= use;
            }
            bool progressed = true;
            while (left > 0 && progressed)
            {
                progressed = false;
                for (int gi = 0; gi < groups.Count && left > 0; gi++)
                {
                    if (nextIndex[gi] >= groups[gi].Count)
                    {
                        continue;
                    }
                    int use = Mathf.Min(share, left);
                    state.Targets.Add(new DroneVeinTarget
                    {
                        VeinIndex = groups[gi][nextIndex[gi]],
                        ProductId = products[gi],
                        Drones = use,
                        Carry = 0.0
                    });
                    nextIndex[gi]++;
                    left -= use;
                    progressed = true;
                }
            }
            state.ActiveDrones = DroneMiningBaseConsts.MaxDrones - left;
            state.ProductName = DescribeProducts(products);
            state.Status = string.Format("采矿中：{0} / {1} 个矿点 / {2} 架", state.ProductName, state.Targets.Count, state.ActiveDrones);
            if (firstTickLogs < 8)
            {
                firstTickLogs++;
                Plugin.Log.LogInfo(string.Format(
                    "[DroneMining] 扫描 eid={0}：半径 {1} m 内矿种 {2} 种（{3}）候选矿点 {4} 个 → 出动 {5} 架 / {6} 个矿点（每点 {7} 架，多矿种同时采集）",
                    state.EntityId, ConfigRange, products.Count, state.ProductName, TotalVeins(groups), state.ActiveDrones, state.Targets.Count, share));
            }
            if (swept > 0)
            {
                state.ScanCountdown = 1; // 旧档残留未清完 → 下一帧继续分批清理（不递归调用 Rescan）
            }
        }

        /// <summary>矿种列表转文案（最多列 4 种，其余“等 N 种”）。</summary>
        private static string DescribeProducts(List<int> products)
        {
            if (products.Count == 0)
            {
                return "无";
            }
            StringBuilder sb = new StringBuilder();
            int shown = Math.Min(products.Count, 4);
            for (int i = 0; i < shown; i++)
            {
                if (i > 0)
                {
                    sb.Append('/');
                }
                ItemProto proto = LDB.items.Select(products[i]);
                sb.Append(proto != null ? proto.name : products[i].ToString());
            }
            if (products.Count > shown)
            {
                sb.Append(" 等").Append(products.Count).Append("种");
            }
            return sb.ToString();
        }

        private static int TotalVeins(List<List<int>> groups)
        {
            int total = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                total += groups[i].Count;
            }
            return total;
        }

        /// <summary>每 tick 结算产出：按矿点累积，满 1 才写入仓储；有限模式同步扣矿量，无限模式只产出不扣量。</summary>
        private static void MineTick(PlanetFactory factory, BattleBaseComponent baseComp, DroneBaseState state)
        {
            // 防御：上一 tick 若异常中断，清掉可能残留的待移除列表（绝不能误删非本 tick 采空的矿脉）
            DepletedVeinIds.Clear();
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
            // 注意：不再用 storage.isFull 提前停车。isFull 的语义是"没有空格"，而部分格子还能叠加；
            // 且 bans（自动化容量分隔）由玩家控制，入库统一走 AddItem(..., useBan:true) 尊重该设置。
            if (!state.Powered)
            {
                state.Status = "电力不足（待机）";
                return;
            }

            VeinData[] veinPool = factory.veinPool;
            VeinGroup[] veinGroups = factory.veinGroups;
            // 〔无限资源〕对齐原版语义：手动采矿 full.cs 133587/133611 仅 !isInfiniteResource 才扣量；
            // 自动采矿机在 resourceMultiplier > 99.5 时把 miningRate 置 0（full.cs 98956-98968），
            // 但 MinerComponent.InternalUpdate 仍照常统计产出（full.cs 57306-57318）→ 产出照常、矿脉储量不减。
            bool infiniteResource = IsInfiniteResource();
            if (infiniteResource && !loggedInfiniteResourceNoDrain)
            {
                loggedInfiniteResourceNoDrain = true;
                Plugin.Log.LogInfo("[DroneMining] 无限资源模式（resourceMultiplier>=99.5）：2714 采矿照常产出入库，但不扣矿脉储量、不触发采空移除（对齐原版语义）");
            }
            double sum = 0.0;
            int blocked = 0;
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
                int added = storage.AddItem(target.ProductId, take, 0, out remainInc, true);
                if (added <= 0)
                {
                    blocked++;
                    continue;
                }
                target.Carry -= added;
                if (target.Carry < 0.0)
                {
                    target.Carry = 0.0;
                }
                if (target.Carry > 1000.0)
                {
                    target.Carry = 1000.0; // 仓储满时避免 Carry 无界增长
                }
                sum += added;
                state.Produced += added;

                // 扣矿量：veinPool 与 veinGroups 同步（仅有限资源模式）。
                // 〔无限资源〕不扣量、不改 veinPool/veinGroups、不派空、不记录采空移除（见上方原版证据）。
                if (!infiniteResource)
                {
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
                    if (vein.amount < DroneMiningBaseConsts.MinMineableVeinAmount)
                    {
                        target.Drones = 0;
                    }
                    if (vein.amount <= 0)
                    {
                        // 本 tick 被本基站采空 → 延迟到目标遍历结束后走原版枯竭流程移除
                        if (!DepletedVeinIds.Contains(veinIndex))
                        {
                            DepletedVeinIds.Add(veinIndex);
                        }
                    }
                }
            }

            if (sum > 0.0)
            {
                state.StorageFull = false;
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
            else if (blocked > 0)
            {
                state.StorageFull = true;
                state.Status = "仓储已满（停止采矿）";
            }

            // 延迟统一移除本 tick 采空的矿脉（原版自动采矿机同款枯竭流程；try/catch 在 RemoveDepletedVein 内部）
            if (DepletedVeinIds.Count > 0)
            {
                ProcessDepletedVeins(factory, state, false);
                // 立即重扫：Rescan 会剔除已移除矿点并改派剩余无人机
                state.ScanCountdown = 1;
                state.Status = "矿脉采空，重新扫描";
            }
        }

        // ---------------------------------------------------------------- 采空矿脉移除（issue#4）

        /// <summary>
        /// 统一处理延迟列表里的待移除矿脉（MineTick 本 tick 采空 / Rescan 旧档残留共用）；返回实际移除条数。
        /// </summary>
        private static int ProcessDepletedVeins(PlanetFactory factory, DroneBaseState state, bool legacySweep)
        {
            int removed = 0;
            for (int i = 0; i < DepletedVeinIds.Count; i++)
            {
                if (RemoveDepletedVein(factory, state, DepletedVeinIds[i], legacySweep))
                {
                    removed++;
                }
            }
            DepletedVeinIds.Clear();
            if (legacySweep && removed > 0)
            {
                sweepRemovedTotal += removed;
            }
            return removed;
        }

        /// <summary>
        /// 把矿脉按「原版自动采矿机」同款枯竭流程移除（full.cs 57286-57298）：
        ///   1) factory.RemoveVeinWithComponents(id)：移除 GPU 模型/碰撞体/矿机圈/战斗统计/hash，veinPool 置空并回收 id；
        ///   2) factory.RecalculateVeinGroup(groupIndex)：重算该矿脉组的 pos/count/amount；
        ///   3) factory.NotifyVeinExhausted(type, groupIndex, pos, false)：原版官方事件包装，
        ///      内部按玩家「矿脉枯竭提醒」偏好广播 EBroadcastVocal.MineralDepleted（油田走 OilSeepDepleted）、
        ///      统计图表 NotifyOnVeinExhausted、场景 NotifyOnVeinExhausted，且自带 try/catch。
        /// 保护：
        ///   - 仍有原版采矿机（minerCount/minerId0..3）的矿脉不动（原版矿机还在用，不能拆它的模型/统计）；
        ///   - 无限资源模式（resourceMultiplier >= 99.5）不删（原版语义下矿脉不应枯竭）；
        ///   - 同帧已被其它基站/系统移除（vein.id != veinIndex）或储量被回填（amount > 0）则跳过。
        /// 空组说明：RecalculateVeinGroup **不会**清空 count==0 的组；但原版自动采矿机路径同样不清理，
        ///   统计侧用 VeinGroup.isEmpty 过滤空组（VeinGroupStatPlan.isValid / AstroResourceStatPlan 等），
        ///   因此不需要额外调用 private RemoveEmptyVeinGroups（真要压缩数组可调 public RecalculateAllVeinGroups，
        ///   但那会全表重算 + 组重排 + 图表 plan 重映射，收益不值）。
        /// </summary>
        /// <param name="legacySweep">true = Rescan 旧档残留清理（日志标注来源，便于区分）；false = MineTick 本 tick 采空。</param>
        /// <returns>是否真正移除了该矿脉。</returns>
        private static bool RemoveDepletedVein(PlanetFactory factory, DroneBaseState state, int veinIndex, bool legacySweep)
        {
            try
            {
                if (factory == null || factory.veinPool == null)
                {
                    return false;
                }
                if (veinIndex <= 0 || veinIndex >= factory.veinPool.Length)
                {
                    return false;
                }
                VeinData vein = factory.veinPool[veinIndex];
                if (vein.id != veinIndex)
                {
                    return false; // 同帧已被移除（多基站共享矿点 / 其它系统）
                }
                if (vein.amount > 0)
                {
                    return false; // 只移除真正采空的矿脉
                }
                if (IsInfiniteResource())
                {
                    if (!loggedInfiniteResourceSkip)
                    {
                        loggedInfiniteResourceSkip = true;
                        Plugin.Log.LogInfo("[DroneMining] 无限资源模式：矿脉采空不删除（保留原版语义）");
                    }
                    return false;
                }
                if (HasMinerOnVein(vein))
                {
                    if (LoggedMinerVeinSkips.Count < 128 && LoggedMinerVeinSkips.Add(veinIndex))
                    {
                        Plugin.Log.LogInfo(string.Format(
                            "[DroneMining] 矿脉 {0} 已采空（eid={1} 基站半径内），但仍有原版采矿机占用（minerCount={2}），保留不删；本基站已停止向该点派机",
                            veinIndex, state != null ? state.EntityId : 0, vein.minerCount));
                    }
                    return false;
                }

                int groupIndex = vein.groupIndex;
                int veinType = (int)vein.type;
                Vector3 pos = vein.pos;
                factory.RemoveVeinWithComponents(veinIndex);
                factory.RecalculateVeinGroup(groupIndex);
                factory.NotifyVeinExhausted(veinType, groupIndex, pos, false);
                veinRemovedTotal++;
                if (veinRemovalLogs < 12)
                {
                    veinRemovalLogs++;
                    Plugin.Log.LogInfo(string.Format(
                        "[DroneMining] 采空矿脉已移除：vein={0} group={1} type={2} 位置=({3:0.0},{4:0.0},{5:0.0}) 基站 eid={6} 来源={7}（RemoveVeinWithComponents + RecalculateVeinGroup + NotifyVeinExhausted）",
                        veinIndex, groupIndex, veinType, pos.x, pos.y, pos.z, state != null ? state.EntityId : 0,
                        legacySweep ? "旧档残留" : "采空"));
                }
                return true;
            }
            catch (Exception e)
            {
                if (veinErrorLogs < 3)
                {
                    veinErrorLogs++;
                    Plugin.Log.LogWarning("[DroneMining] 移除采空矿脉异常（已隔离，不影响采矿主循环）：" + e.Message);
                }
                return false;
            }
        }

        /// <summary>矿脉上是否挂着原版采矿机（minerCount / minerId0..3）；有则绝不移除。</summary>
        private static bool HasMinerOnVein(VeinData vein)
        {
            return vein.minerCount > 0 || vein.minerId0 > 0 || vein.minerId1 > 0 || vein.minerId2 > 0 || vein.minerId3 > 0;
        }

        /// <summary>是否无限资源模式（resourceMultiplier >= 99.5）：该模式下矿脉不应被移除。</summary>
        private static bool IsInfiniteResource()
        {
            try
            {
                GameData data = GameMain.data;
                return data != null && data.gameDesc != null && data.gameDesc.isInfiniteResource;
            }
            catch
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- 界面

        /// <summary>
        /// 〔0.8.6〕200 格仓储 UI 已迁移到 <see cref="DroneMiningBaseUi"/>（居中 + 滚动条，stencil 裁剪）。
        /// 本方法保留为兼容入口，不再修改 storageGrid 的 transform —— 旧版 0.30 缩放/左上锚点
        /// 会在 UI 模块布局之后执行（Harmony postfix 顺序）并破坏新布局，故置空。
        /// </summary>
        internal static void OnBattleBaseWindowOpened(UIBattleBaseWindow window)
        {
            // 旧方案已删除；新布局由 DroneMiningBaseUi 接管。
        }

        // ---------------------------------------------------------------- 视觉模块只读查询（drone-visual-dev 使用）

        /// <summary>供视觉模块读取的单个采矿目标快照（矿点位置/矿种/围住架数）。</summary>
        internal sealed class DroneTargetView
        {
            internal int VeinIndex;
            internal int ProductId;
            internal Vector3 Position;
            internal int Drones;
        }

        /// <summary>把所有基站正在采矿的目标快照写入 output（返回是否有任何在采目标）。</summary>
        internal static bool TryGetMiningSnapshot(int entityId, List<DroneTargetView> output)
        {
            output.Clear();
            DroneBaseState state = FindStateByEntity(entityId);
            if (state == null || state.Factory == null || state.Targets.Count == 0)
            {
                return false;
            }
            VeinData[] veinPool = state.Factory.veinPool;
            if (veinPool == null)
            {
                return false;
            }
            for (int i = 0; i < state.Targets.Count; i++)
            {
                DroneVeinTarget t = state.Targets[i];
                if (t.Drones <= 0 || t.VeinIndex <= 0 || t.VeinIndex >= veinPool.Length)
                {
                    continue;
                }
                VeinData vein = veinPool[t.VeinIndex];
                if (vein.id != t.VeinIndex)
                {
                    continue;
                }
                output.Add(new DroneTargetView
                {
                    VeinIndex = t.VeinIndex,
                    ProductId = vein.productId,
                    Position = vein.pos,
                    Drones = t.Drones
                });
            }
            return output.Count > 0;
        }

        /// <summary>返回某基站的出动架数（没有该基站返回 0）。</summary>
        internal static int GetActiveDroneCount(int entityId)
        {
            DroneBaseState state = FindStateByEntity(entityId);
            return state != null ? state.ActiveDrones : 0;
        }

        /// <summary>返回某基站的当前状态文案（供视觉/诊断复用）。</summary>
        internal static string GetStatus(int entityId)
        {
            DroneBaseState state = FindStateByEntity(entityId);
            return state != null ? state.Status : string.Empty;
        }

        private static DroneBaseState FindStateByEntity(int entityId)
        {
            foreach (Dictionary<int, DroneBaseState> map in States.Values)
            {
                foreach (DroneBaseState state in map.Values)
                {
                    if (state.EntityId == entityId)
                    {
                        return state;
                    }
                }
            }
            return null;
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
            string resourceMode = IsInfiniteResource() ? "无限" : "有限";
            sb.AppendLine("  [无人机采矿基站] item=" + DroneMiningBaseConsts.ItemId + " 克隆源=" + DroneMiningBaseConsts.SourceItemId
                + " 半径=" + ConfigRange + "m 最大架数=" + DroneMiningBaseConsts.MaxDrones
                + " 每点并发=" + ConfigDronesPerVein + " 单架=" + (ConfigOrePerDronePerTick * 60 * 60) + "/min"
                + " 单架功耗=" + (ConfigEnergyPerDronePerTick * 60 / 1000.0) + " kW"
                + " 资源模式=" + resourceMode);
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
                    int bans = 0;
                    if (bc != null && bc.storage != null)
                    {
                        size = bc.storage.size;
                        bans = bc.storage.bans;
                        try
                        {
                            // 多矿种：按目标去重后逐个统计库存
                            var counted = new HashSet<int>();
                            for (int ti = 0; ti < s.Targets.Count; ti++)
                            {
                                int pid = s.Targets[ti].ProductId;
                                if (pid > 0 && counted.Add(pid))
                                {
                                    stored += bc.storage.GetItemCount(pid);
                                }
                            }
                        }
                        catch { }
                    }
                    sb.AppendLine(string.Format(
                        "    planet={0} eid={1} baseId={2} 矿种={3}（{4} 种） 状态=「{5}」架数={6}/{7} 目标矿点={8} 累计产出={9} 仓储格={10} bans={11} 当前库存={12} 电力={13} 额外能耗={14}/tick 资源模式={15}",
                        factory.planet.id, s.EntityId, s.BattleBaseId, s.ProductName, s.ProductTypeCount >= 0 ? s.ProductTypeCount : 0, s.Status,
                        s.ActiveDrones, DroneMiningBaseConsts.MaxDrones, s.Targets.Count, s.Produced,
                        size, bans, stored, s.Powered ? "正常" : "不足", s.EnergyExtraPerTick, resourceMode));
                    if (verbose)
                    {
                        for (int ti = 0; ti < s.Targets.Count; ti++)
                        {
                            DroneVeinTarget t = s.Targets[ti];
                            VeinData vd = factory.veinPool != null && t.VeinIndex > 0 && t.VeinIndex < factory.veinPool.Length ? factory.veinPool[t.VeinIndex] : default(VeinData);
                            ItemProto tp = LDB.items.Select(t.ProductId);
                            sb.AppendLine(string.Format("      矿点[{0}] veinIndex={1} 矿种={2}({3}) 架={4} 剩余={5} 位置=({6:0.0},{7:0.0},{8:0.0})",
                                ti, t.VeinIndex, tp != null ? tp.name : "?", t.ProductId, t.Drones, vd.amount, vd.pos.x, vd.pos.y, vd.pos.z));
                        }
                    }
                }
            }
            sb.AppendLine("    采空移除：本次会话累计移除 " + veinRemovedTotal + " 条矿脉"
                + (sweepRemovedTotal > 0 ? "（其中旧档残留清理 " + sweepRemovedTotal + " 条）" : "")
                + (LoggedMinerVeinSkips.Count > 0 ? "；因原版采矿机占用保留 " + LoggedMinerVeinSkips.Count + " 条" : "")
                + "（原版流程 RemoveVeinWithComponents + RecalculateVeinGroup + NotifyVeinExhausted）");
            if (total == 0)
            {
                sb.AppendLine("    当前没有已加载的无人机采矿基站（先在星球上放置 2714）");
            }
        }
    }
}
