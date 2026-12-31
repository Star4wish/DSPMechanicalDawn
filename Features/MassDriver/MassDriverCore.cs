using System;
using System.Collections.Generic;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 一台质量驱动器的运行期状态。
    /// 存档：字段经 <see cref="MassDriverSave"/> 写进 `FactorySystem.Export/Import` 的私有段（magic `MDRV`），
    /// 读档后按「工厂（星球）+ entityId」恢复（设计 §12.8.1）；下面的运行时辅助字段不落盘。
    /// </summary>
    internal sealed class DriverState
    {
        internal int PlanetId;
        internal int EntityId;
        internal int EjectorId;
        /// <summary>自定义太阳帆库存（0..20）。帆模式每发扣 20：1 张喂给原版弹射器（真消耗），19 张为推进剂；网模式每发扣 1。</summary>
        internal int SailCount;
        /// <summary>本次发射实际扣除的帆数（帆模式 20 / 网模式 1），用于超时退回。</summary>
        internal int SailCost;
        /// <summary>本次发射是否为减速网模式（true = 1 帆 + 1 网，false = 20 帆）。</summary>
        internal bool NetMode;
        /// <summary>已经预先从目标塔扣除的减速网物品 ID（0 = 未扣）。</summary>
        internal int NetItemId;
        internal int NetInc;
        /// <summary>是否已经预先扣了网（发射失败时要退回）。</summary>
        internal bool NetTaken;
        internal int CargoItemId;
        internal int CargoCount;
        internal int CargoInc;
        internal bool LaunchPending;
        /// <summary>〔0.5.0〕最后一次发射的逻辑 tick（旧语义「待发射开始 tick」已废弃）。</summary>
        internal long LaunchTick;
        internal long ReadyTick;
        internal bool PrevFired;
        internal long LastLogTick;
        internal long LastStatusLogTick;
        internal int TargetStationId;
        internal int TargetPlanetId;
        /// <summary>〔0.6.0 · #2〕上一次「解析结果」（自动选择时是最近塔；手选时=手选塔）。仅用于显示/日志，不落盘、
        /// 也不会反过来变成手选（自动模式必须每发重新解析）。</summary>
        internal int LastResolvedStationId;
        internal int LastResolvedPlanetId;
        /// <summary>〔0.5.0 · #11〕累计发射次数（#13 物流总览面板显示；写档时复用已废弃的 sailCount 槽位）。</summary>
        internal int LaunchCount;
        /// <summary>〔#10〕本体独立货物减速网缓冲数量（0..20，每发消耗 1）。</summary>
        internal int BrakeNetCount;
        /// <summary>
        /// 安装坐标系是否已核查（DevConsole/蓝图摆放的 entity.rot 的本地 Y 未必等于地表法线，
        /// 会导致原版 5°–60° 仰角判定失真；见 <see cref="EnsureLocalFrame"/>）。
        /// </summary>
        internal bool LocalFrameChecked;
        /// <summary>本次装填是否已经打过「未开始充能」warning（每个发射周期只打一次）。</summary>
        internal bool StallWarnedShort;
        /// <summary>本次装填是否已经打过「长时间未出膛」warning（每个发射周期只打一次）。</summary>
        internal bool StallWarnedLong;
        /// <summary>
        /// 读档专用：存档时处于「待发射」但 ejector.bulletCount 已经是 0（原版只在真开火时自减），
        /// 说明那一发在存档前已经真实出膛、只是没来得及交付 → 读档后补一次交付（这是观测补偿，不是伪发射）。
        /// 不落盘。
        /// </summary>
        internal bool PendingDeliveryAfterLoad;
        internal MassDriverStatus Status;
    }

    /// <summary>物流塔 + 其拥有星球。2103 行星物流塔的 station.planetId 恒为 0（原版只在 isStellarStation 时写入），
    /// 因此所有展示/投递都必须同时保留拥有星球，不能读 StationComponent.planetId。</summary>
    internal struct StationRef
    {
        internal PlanetData Planet;
        internal StationComponent Station;
    }

    /// <summary>
    /// 质量驱动器核心逻辑：
    /// 1) 输入拦截（分拣器 InsertInto 前缀）：帆进 SailCount，货物进 CargoItemId/CargoCount；
    /// 2) 每逻辑帧（GameLogic.LogicFrame 后缀，主线程）冷却/目标校验通过后只给原版弹射器喂 1 张帆
    ///    （bulletCount=1），由原版 InternalUpdate 完成充能、找轨道、AddBullet、consumeRegister 真实扣帆；
    /// 3) 观测到**真实发射**（fired 上升沿，或「待发射中 bulletCount 归零」这一硬证据）才把 CargoCount
    ///    交付到目标星际物流塔（AddItem），并进入冷却；等不到真发射只打 warning + 状态「等待发射窗口/受阻」，
    ///    绝不伪造交付（设计 §12.6）；
    /// 4) 运行态经 FactorySystem.Export/Import 私有段落盘（见 MassDriverSaveState.cs），读档按 planetId+entityId 恢复；
    ///    拆除/销毁返还缓冲（B），分拣器/devcmd 可取回缓冲（C）。
    /// 原则：任何前置失败都不扣料、不清货；不伪造发射。
    /// </summary>
    internal static class MassDriverCore
    {
        private static readonly Dictionary<long, DriverState> States = new Dictionary<long, DriverState>();
        private static readonly List<DriverState> Iteration = new List<DriverState>();
        private static long _lastErrorLogTick = -100000L;

        internal static int DriverCount
        {
            get { return States.Count; }
        }

        internal static long KeyOf(int planetId, int entityId)
        {
            return ((long)planetId << 32) | (uint)entityId;
        }

        /// <summary>本 MOD 的逻辑帧计数（存档里只存相对 tick，读档后按此重新换算）。</summary>
        internal static long CurrentTick
        {
            get { return _logicTick; }
        }

        /// <summary>按工厂/实体查已注册的运行态（不触发注册，补丁侧用）。</summary>
        /// <summary>〔0.6.0 · #1〕该 ejector 是否属于我们登记过的 2706（帧级守卫用，O(1)）。</summary>
        internal static bool IsDriverEjector(int planetId, int entityId)
        {
            if (planetId <= 0 || entityId <= 0)
            {
                return false;
            }
            lock (States)
            {
                return States.ContainsKey(KeyOf(planetId, entityId));
            }
        }

        internal static bool TryGetState(PlanetFactory factory, int entityId, out DriverState state)
        {
            state = null;
            if (factory == null || factory.planet == null || entityId <= 0)
            {
                return false;
            }
            return States.TryGetValue(KeyOf(factory.planet.id, entityId), out state) && state != null;
        }

        /// <summary>把某个星球的全部状态做成快照（存档写段用；遍历时先拷贝，避免集合被改）。</summary>
        internal static void SnapshotPlanet(int planetId, List<DriverState> list)
        {
            if (list == null || planetId <= 0)
            {
                return;
            }
            foreach (KeyValuePair<long, DriverState> kv in States)
            {
                if (kv.Value != null && kv.Value.PlanetId == planetId)
                {
                    list.Add(kv.Value);
                }
            }
        }

        /// <summary>
        /// 清空某个星球的全部状态（重新读档时用：同一进程内加载新档，旧 session 的残留状态必须先清掉，
        /// 否则实体 ID 恰好复用时会把旧缓冲接到新机器上）。
        /// </summary>
        internal static void ClearPlanet(int planetId)
        {
            if (planetId <= 0)
            {
                return;
            }
            List<long> remove = null;
            foreach (KeyValuePair<long, DriverState> kv in States)
            {
                if (kv.Value != null && kv.Value.PlanetId == planetId)
                {
                    if (remove == null)
                    {
                        remove = new List<long>();
                    }
                    remove.Add(kv.Key);
                }
            }
            if (remove == null)
            {
                return;
            }
            for (int i = 0; i < remove.Count; i++)
            {
                States.Remove(remove[i]);
            }
        }

        // ------------------------------------------------------------------
        // 注册 / 扫描
        // ------------------------------------------------------------------

        /// <summary>是 2706 且已有 ejector 组件时返回（必要时创建）状态；否则返回 null。</summary>
        internal static DriverState TryRegister(PlanetFactory factory, int entityId)
        {
            if (factory == null || factory.entityPool == null || factory.planet == null)
            {
                return null;
            }
            if (entityId <= 0 || entityId >= factory.entityCursor)
            {
                return null;
            }
            EntityData ent = factory.entityPool[entityId];
            if (ent.id != entityId || ent.protoId != (short)MassDriverConsts.DriverItemId)
            {
                return null;
            }
            FactorySystem fs = factory.factorySystem;
            if (fs == null || fs.ejectorPool == null)
            {
                return null;
            }
            int ejectorId = ent.ejectorId;
            if (ejectorId <= 0 || ejectorId >= fs.ejectorCursor || fs.ejectorPool[ejectorId].id != ejectorId)
            {
                return null;
            }
            long key = KeyOf(factory.planet.id, entityId);
            DriverState st;
            bool isNew = !States.TryGetValue(key, out st);
            if (isNew)
            {
                st = new DriverState();
                st.PlanetId = factory.planet.id;
                st.EntityId = entityId;
                st.EjectorId = ejectorId;
                st.Status = MassDriverStatus.Idle;
                States[key] = st;
                EjectorComponent ej = fs.ejectorPool[ejectorId];
                Plugin.Log.LogInfo(
                    "[MassDriver] 注册驱动器 planet=" + st.PlanetId + " entity=" + entityId
                    + " ejector=" + ejectorId + " bulletId=" + ej.bulletId
                    + " chargeSpend=" + ej.chargeSpend + " coldSpend=" + ej.coldSpend
                    + " orbitId=" + ej.orbitId + " autoOrbit=" + ej.autoOrbit);
                if (ej.bulletId != MassDriverConsts.SolarSailItemId)
                {
                    Plugin.Log.LogWarning(
                        "[MassDriver] entity=" + entityId + " 的 ejectorBulletId=" + ej.bulletId
                        + "，不是太阳帆 " + MassDriverConsts.SolarSailItemId + "；发射可能不消耗帆（见 NOTES.md 的 PrefabDesc 章节）");
                }
            }
            else
            {
                st.EjectorId = ejectorId;
            }
            // 读档恢复：TryRead 只把记录暂存在 FactorySystem 上，这里第一次扫到实体时再落到 DriverState
            //（此时才知道 ejectorId / 当前 tick；存档里有但实体已不在的记录会在 Scan 末尾统一丢弃并打日志）。
            DriverSaveEntry loaded;
            if (MassDriverSave.TryTakePending(fs, entityId, out loaded))
            {
                ApplySavedState(st, loaded, fs);
            }
            return st;
        }

        /// <summary>把一条读档记录落到运行态；所有数值都重新钳制，坏档不会把缓冲撑爆。</summary>
        private static void ApplySavedState(DriverState st, DriverSaveEntry e, FactorySystem fs)
        {
            if (st == null || e == null)
            {
                return;
            }
            long now = _logicTick;
            int cargoItemId = e.CargoItemId > 0 ? e.CargoItemId : 0;
            int cargoCount = cargoItemId > 0 ? ClampInt(e.CargoCount, 0, MassDriverConsts.CargoCapacity(cargoItemId)) : 0;
            st.CargoItemId = cargoCount > 0 ? cargoItemId : 0;
            st.CargoCount = cargoCount;
            st.CargoInc = cargoCount > 0 ? (e.CargoInc > 0 ? e.CargoInc : 0) : 0;
            // 〔0.5.0〕太阳帆不再参与发射；存档里已废弃的 sailCount 槽位改为承载「累计发射次数」。
            st.SailCount = 0;
            st.LaunchCount = ClampInt(e.SailCount, 0, 1000000);
            st.TargetPlanetId = e.TargetPlanetId > 0 ? e.TargetPlanetId : 0;
            st.TargetStationId = e.TargetStationId > 0 ? e.TargetStationId : 0;
            st.BrakeNetCount = ClampInt(e.BrakeNetCount, 0, MassDriverConsts.BrakeNetBufferMax);
            st.NetMode = false;
            long readyRemain = ClampInt(e.ReadyTicksRemaining, 0, MassDriverSaveConsts.MaxTicksField);
            st.ReadyTick = now + readyRemain;
            st.StallWarnedShort = false;
            st.StallWarnedLong = false;
            // 〔0.5.0〕旧版的「待发射」状态不再存在（现在是即时交付）：直接清掉，货留在货舱里下次照发，
            // 不补交付（避免读档复制物品），也不扣料。
            st.LaunchPending = false;
            st.SailCost = 0;
            st.NetTaken = false;
            st.NetItemId = 0;
            st.NetInc = 0;
            st.PendingDeliveryAfterLoad = false;
            st.PrevFired = false;
            st.Status = ClampStatus(e.Status);
            // 〔0.6.0 · #1〕读档后立刻把 ejector 清成「永不发射太阳帆」（旧档里可能残留
            // bulletCount=货舱数量 + autoOrbit=true，会打出 300 道帆）。
            SanitizeEjector(fs, st.EjectorId);
            Plugin.Log.LogInfo(
                "[MassDriver] entity=" + st.EntityId + " 读档恢复：货物=" + MassDriverConsts.ItemName(st.CargoItemId)
                + " x" + st.CargoCount + "（每发 " + MassDriverConsts.ShotStackSize(st.CargoItemId) + "）"
                + " 已发射=" + st.LaunchCount
                + " 目标=station " + st.TargetStationId + "@planet " + st.TargetPlanetId
                + " 冷却剩余=" + readyRemain + "tick"
                + (e.LaunchPending != 0 ? "（旧版待发射状态已迁移为即时发射）" : string.Empty));
        }

        /// <summary>
        /// 〔0.6.0 · #1〕把指定 ejector 清成「永不发射太阳帆」：帆数/轨道/自动找轨道/开火动画全部归零。
        /// 用于读档后立刻纠正旧档残留（避免原版打出 300 道帆光）。幂等、失败安全。
        /// </summary>
        private static void SanitizeEjector(FactorySystem fs, int ejectorId)
        {
            try
            {
                if (fs == null || fs.ejectorPool == null || ejectorId <= 0 || ejectorId >= fs.ejectorCursor
                    || ejectorId >= fs.ejectorPool.Length)
                {
                    return;
                }
                if (fs.ejectorPool[ejectorId].id != ejectorId)
                {
                    return;
                }
                ref EjectorComponent ej = ref fs.ejectorPool[ejectorId];
                ej.bulletCount = 0;
                ej.bulletInc = 0;
                ej.orbitId = 0;
                ej.runtimeOrbitId = 0;
                ej.findingOrbitId = 0;
                ej.autoOrbit = false;
                ej.fired = false;
                ej.direction = 0;
                ej.time = 0;
            }
            catch (Exception ex)
            {
                LogErrorThrottled(_logicTick, "SanitizeEjector", ex);
            }
        }

        private static bool TryGetEjectorBulletCount(FactorySystem fs, DriverState st, out int bulletCount)        {
            bulletCount = 0;
            if (fs == null || st == null || st.EjectorId <= 0 || fs.ejectorPool == null)
            {
                return false;
            }
            if (st.EjectorId >= fs.ejectorCursor || fs.ejectorPool[st.EjectorId].id != st.EjectorId)
            {
                return false;
            }
            bulletCount = fs.ejectorPool[st.EjectorId].bulletCount;
            return true;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }
            return value > max ? max : value;
        }

        private static MassDriverStatus ClampStatus(byte status)
        {
            int value = status;
            if (value < 0 || value > (int)MassDriverStatus.LaunchBlocked)
            {
                return MassDriverStatus.Idle;
            }
            return (MassDriverStatus)value;
        }

        internal static void Forget(DriverState st, string reason)
        {
            if (st == null)
            {
                return;
            }
            States.Remove(KeyOf(st.PlanetId, st.EntityId));
            Plugin.Log.LogInfo("[MassDriver] 注销驱动器 planet=" + st.PlanetId + " entity=" + st.EntityId + " 原因=" + reason);
        }

        // ------------------------------------------------------------------
        // 输入：分拣器 InsertInto 前缀
        // ------------------------------------------------------------------

        /// <summary>
        /// 返回 true = 已由本特性处理（调用方必须 return false 跳过原版）；false = 不是 2706，交给原版。
        /// </summary>
        internal static bool TryInsert(PlanetFactory factory, int entityId, int itemId, byte itemCount, byte itemInc, out byte remainInc, out int accepted)
        {
            remainInc = itemInc;
            accepted = 0;
            if (!MassDriverConfig.Enabled)
            {
                return false;
            }
            DriverState st = TryRegister(factory, entityId);
            if (st == null)
            {
                return false;
            }
            if (itemId <= 0 || itemCount <= 0)
            {
                return true;
            }
            // 〔#10〕启用减速网时，货物减速网（6188）优先并固定进入本体独立减速网槽（上限 20），不混入货舱。
            int netId = MassDriverConsts.BrakeNetItemId;
            if (MassDriverConfig.EnableBrakeNet && netId > 0 && itemId == netId)
            {
                InsertBrakeNet(st, itemCount, out remainInc, out accepted);
                return true;
            }
            // 其余物品进入货舱，发射时整堆送给目标物流塔。
            InsertCargo(st, itemId, itemCount, itemInc, out remainInc, out accepted);
            return true;
        }

        private static void InsertBrakeNet(DriverState st, byte itemCount, out byte remainInc, out int accepted)
        {
            remainInc = 0;
            accepted = 0;
            int space = MassDriverConsts.BrakeNetBufferMax - st.BrakeNetCount;
            if (space <= 0)
            {
                return;
            }
            int take = itemCount < space ? itemCount : space;
            if (take <= 0)
            {
                return;
            }
            st.BrakeNetCount += take;
            accepted = take;
            Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 减速网入库 +" + take
                + "（" + st.BrakeNetCount + "/" + MassDriverConsts.BrakeNetBufferMax + "）");
        }

        private static void InsertCargo(DriverState st, int itemId, byte itemCount, byte itemInc, out byte remainInc, out int accepted)
        {
            remainInc = itemInc;
            accepted = 0;
            if (st.CargoItemId != 0 && st.CargoItemId != itemId)
            {
                return;
            }
            int cap = MassDriverConsts.CargoCapacity(itemId);
            int used = st.CargoItemId == itemId ? st.CargoCount : 0;
            int space = cap - used;
            if (space <= 0)
            {
                return;
            }
            int take = itemCount < space ? itemCount : space;
            if (take <= 0)
            {
                return;
            }
            if (st.CargoItemId == 0)
            {
                st.CargoItemId = itemId;
            }
            st.CargoCount += take;
            if (take >= itemCount)
            {
                st.CargoInc += itemInc;
            }
            accepted = take;
            remainInc = take >= itemCount ? (byte)0 : itemInc;
            Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 货物入库 " + MassDriverConsts.ItemName(itemId) + " +" + take + "（" + st.CargoCount + "/" + cap + "）");
        }

        /// <summary>
        /// 〔0.5.0 · #11〕原版窗口里那格「货舱」（UIEjectorWindow.servingBox）被玩家手动修改
        /// （拖入物品 / 快速填充 filler / 取出）后，把结果同步回我们的货舱状态。
        /// 原版在 `OnManualServingContentChange` 里已经把格子的 count/inc 写进了 `ejector.bulletCount/bulletInc`，
        /// 我们这里按「格子内容 = 我们的货物」重新登记，保证 filler 填多少就能发多少。
        /// </summary>
        internal static void ApplyServingBox(PlanetFactory factory, int entityId, int itemId, int count, int inc)
        {
            if (factory == null || entityId <= 0)
            {
                return;
            }
            DriverState st = TryRegister(factory, entityId);
            if (st == null)
            {
                return;
            }
            if (count <= 0 || itemId <= 0)
            {
                if (st.CargoCount != 0 || st.CargoItemId != 0)
                {
                    st.CargoCount = 0;
                    st.CargoItemId = 0;
                    st.CargoInc = 0;
                    Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 玩家清空了货舱");
                }
                return;
            }
            int cap = MassDriverConsts.CargoCapacity(itemId);
            int n = count > cap ? cap : count;
            if (st.CargoItemId != itemId || st.CargoCount != n)
            {
                st.CargoItemId = itemId;
                st.CargoCount = n;
                st.CargoInc = 0;
                Plugin.Log.LogInfo(
                    "[MassDriver] entity=" + st.EntityId + " 货舱（来自窗口/快速填充）="
                    + MassDriverConsts.ItemName(itemId) + " x" + n + "/" + cap
                    + "，每发 " + MassDriverConsts.ShotStackSize(itemId));
            }
        }

        /// <summary>
        /// 新 DSPCore 面板「装填货物」：从玩家背包取货到质量驱动器缓冲。
        /// 语义等同于原版 servingBox 的拖入/快速填充（真实扣玩家背包、不凭空造货）；仅允许单一货物种类，
        /// 数量上限为 CargoCapacity(itemId)。成功时返回 true，moved 为实际转移数量。
        /// </summary>
        internal static bool TryLoadCargoFromPlayer(PlanetFactory factory, int entityId, int itemId, out int moved, out string message)
        {
            moved = 0;
            message = string.Empty;
            DriverState st;
            if (!TryGetState(factory, entityId, out st) || st == null)
            {
                message = UiText.T("找不到质量驱动器状态", "Cannot find the mass driver state");
                return false;
            }
            if (st.LaunchPending)
            {
                message = UiText.T("正在发射，请等待本次完成后再装填", "Launch in progress; wait for it to finish before loading");
                return false;
            }
            if (itemId <= 0)
            {
                message = UiText.T("未选择货物", "No cargo selected");
                return false;
            }
            if (st.CargoItemId != 0 && st.CargoItemId != itemId)
            {
                message = UiText.T(
                    "货舱已有 " + MassDriverConsts.ItemDisplayName(st.CargoItemId) + "，请先全部取回再装填其它物品",
                    "Cargo hold already contains " + MassDriverConsts.ItemDisplayName(st.CargoItemId) + "; return it all before loading other items");
                return false;
            }
            int cap = MassDriverConsts.CargoCapacity(itemId);
            int used = st.CargoItemId == itemId ? st.CargoCount : 0;
            int space = cap - used;
            if (space <= 0)
            {
                message = UiText.T("货舱已满（" + used + "/" + cap + "）", "Cargo hold full (" + used + "/" + cap + ")");
                return false;
            }
            Player player = GameMain.mainPlayer;
            StorageComponent package = player != null ? player.package : null;
            if (package == null)
            {
                message = UiText.T("玩家背包不可用", "Player inventory unavailable");
                return false;
            }
            int available = package.GetItemCount(itemId);
            if (available <= 0)
            {
                message = UiText.T("背包里没有 " + MassDriverConsts.ItemDisplayName(itemId),
                    "No " + MassDriverConsts.ItemDisplayName(itemId) + " in inventory");
                return false;
            }
            int want = Math.Min(space, available);
            int inc;
            moved = package.TakeItem(itemId, want, out inc);
            if (moved <= 0)
            {
                moved = 0;
                message = UiText.T("装填失败：背包物品未能取出", "Loading failed: could not take items from inventory");
                return false;
            }
            if (st.CargoItemId == 0)
            {
                st.CargoItemId = itemId;
            }
            st.CargoCount += moved;
            st.CargoInc = 0; // 与 ApplyServingBox 的货舱语义保持一致：玩家装填按全新货物计入。
            message = UiText.T(
                "已装填 " + MassDriverConsts.ItemDisplayName(itemId) + " ×" + moved
                    + "（货舱 " + st.CargoCount + "/" + cap + "，每发 " + MassDriverConsts.ShotStackSize(itemId) + "）",
                "Loaded " + MassDriverConsts.ItemDisplayName(itemId) + " ×" + moved
                    + " (hold " + st.CargoCount + "/" + cap + ", per shot " + MassDriverConsts.ShotStackSize(itemId) + ")");
            Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 面板装填 " + MassDriverConsts.ItemName(itemId)
                + " +" + moved + "（" + st.CargoCount + "/" + cap + "，来自玩家背包）");
            return true;
        }

        /// <summary>
        /// 〔#10〕从玩家背包快速装填货物减速网到本体独立槽位（上限 20）。
        /// </summary>
        internal static bool TryLoadBrakeNetFromPlayer(PlanetFactory factory, int entityId, out int moved, out string message)
        {
            moved = 0;
            message = string.Empty;
            DriverState st;
            if (!TryGetState(factory, entityId, out st) || st == null)
            {
                message = UiText.T("找不到质量驱动器状态", "Cannot find the mass driver state");
                return false;
            }
            int netId = MassDriverConsts.BrakeNetItemId;
            if (netId <= 0)
            {
                message = UiText.T("未找到货物减速网物品定义", "Cargo Braking Net item definition not found");
                return false;
            }
            int space = MassDriverConsts.BrakeNetBufferMax - st.BrakeNetCount;
            if (space <= 0)
            {
                message = UiText.T("减速网槽已满（" + st.BrakeNetCount + "/" + MassDriverConsts.BrakeNetBufferMax + "）",
                    "Brake net buffer full (" + st.BrakeNetCount + "/" + MassDriverConsts.BrakeNetBufferMax + ")");
                return false;
            }
            Player player = GameMain.mainPlayer;
            StorageComponent package = player != null ? player.package : null;
            if (package == null)
            {
                message = UiText.T("玩家背包不可用", "Player inventory unavailable");
                return false;
            }
            int available = package.GetItemCount(netId);
            if (available <= 0)
            {
                message = UiText.T("背包里没有货物减速网", "No Cargo Braking Net in inventory");
                return false;
            }
            int want = Math.Min(space, available);
            int inc;
            moved = package.TakeItem(netId, want, out inc);
            if (moved <= 0)
            {
                moved = 0;
                message = UiText.T("装填失败：无法从背包取出货物减速网", "Loading failed: could not take brake nets from inventory");
                return false;
            }
            st.BrakeNetCount += moved;
            message = UiText.T(
                "已装填货物减速网 ×" + moved + "（" + st.BrakeNetCount + "/" + MassDriverConsts.BrakeNetBufferMax + "）",
                "Loaded Cargo Braking Net ×" + moved + " (" + st.BrakeNetCount + "/" + MassDriverConsts.BrakeNetBufferMax + ")");
            Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 面板装填减速网 +" + moved
                + "（" + st.BrakeNetCount + "/" + MassDriverConsts.BrakeNetBufferMax + "）");
            return true;
        }

        /// <summary>
        /// 新 DSPCore 面板「全部取回」：把货舱实际货物退回玩家背包（背包满时按原版规则掉落在机器旁）。
        /// 正在发射的货物不可取回；分拣器自动输入的货物同样适用。
        /// </summary>
        internal static bool TryReturnCargoToPlayer(PlanetFactory factory, int entityId, out int returned, out string message)
        {
            returned = 0;
            message = string.Empty;
            DriverState st;
            if (!TryGetState(factory, entityId, out st) || st == null)
            {
                message = UiText.T("找不到质量驱动器状态", "Cannot find the mass driver state");
                return false;
            }
            if (st.LaunchPending)
            {
                message = UiText.T("正在发射，无法取回货物", "Launch in progress; cannot return cargo");
                return false;
            }
            if (st.CargoItemId <= 0 || st.CargoCount <= 0)
            {
                message = UiText.T("货舱为空，无需取回", "Cargo hold is empty; nothing to return");
                return false;
            }
            Player player = GameMain.mainPlayer;
            if (player == null)
            {
                message = UiText.T("玩家不存在，无法取回货物", "Player not found; cannot return cargo");
                return false;
            }
            int itemId = st.CargoItemId;
            int count = st.CargoCount;
            int inc = Math.Max(0, st.CargoInc);
            try
            {
                player.TryAddItemToPackage(itemId, count, inc, true, entityId);
            }
            catch (Exception ex)
            {
                message = UiText.T("取回货物失败：", "Returning cargo failed: ") + ex.Message;
                Plugin.Log.LogWarning("[MassDriver] entity=" + st.EntityId + " 面板取回货物异常：" + ex);
                return false;
            }
            st.CargoItemId = 0;
            st.CargoCount = 0;
            st.CargoInc = 0;
            st.Status = st.SailCount > 0 ? MassDriverStatus.WaitCargo : MassDriverStatus.Idle;
            returned = count;
            message = UiText.T("已取回 " + MassDriverConsts.ItemDisplayName(itemId) + " ×" + count + " 到背包",
                "Returned " + MassDriverConsts.ItemDisplayName(itemId) + " ×" + count + " to inventory");
            Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 面板取回货物 " + MassDriverConsts.ItemName(itemId)
                + " x" + count + "（退回玩家背包）");
            return true;
        }

        // ------------------------------------------------------------------
        // 每帧驱动入口（v0.3 修正）
        //
        // 为什么不挂 FactorySystem.GameTick(long,bool)：开启多线程工厂逻辑时（游戏默认），
        // GameLogic.OnGameLogicFrame 的 case 1601 只走 FactorySystemFacilityGameTick_Parallel
        // → _ejector_parallel（直接调 EjectorComponent.InternalUpdate），单线程的
        // FactorySystem.GameTick 根本不会被调用（GameFull.cs 255707/255710/259872/259634）。
        // 现在改为：
        //   • 主钩子 GameLogic.LogicFrame（GameFull.cs 255538）：每逻辑帧一次，主线程，
        //     单线程/多线程两种模式都覆盖；
        //   • 兜底 GameMain.FixedUpdate（GameFull.cs 350202）：每帧一次，若同一帧已被
        //     LogicFrame 处理过则跳过（避免重复处理同一逻辑帧）。
        // ------------------------------------------------------------------

        /// <summary>我们的逻辑帧计数（= 本 MOD 的 tick 基准；游戏中暂停时随 LogicFrame 一起停）。</summary>
        private static long _logicTick;
        /// <summary>本 FixedUpdate 周期内 LogicFrame 已经跑过的次数（用于兜底去重）。</summary>
        private static int _logicTicksSinceFixed;
        private static bool _startedLogged;
        private static bool _panelPrewarmed;

        /// <summary>GameLogic.LogicFrame 后缀：每逻辑帧处理一次全部工厂。</summary>
        internal static void OnLogicFrame()
        {
            try
            {
                if (!MassDriverConfig.Enabled || GameMain.data == null)
                {
                    return;
                }
                if (!_panelPrewarmed && UIRoot.instance != null && UIRoot.instance.uiGame != null)
                {
                    _panelPrewarmed = true;
                    MassDriverWindow.PrewarmPanel();
                }
                _logicTick++;
                _logicTicksSinceFixed++;
                // 〔0.4.1〕先推进在飞包裹（落地入库），再跑工厂逻辑。
                MassDriverFlight.Tick();
                ProcessAllFactories(_logicTick);
            }
            catch (Exception ex)
            {
                LogErrorThrottled(_logicTick, "OnLogicFrame", ex);
            }
        }

        /// <summary>GameMain.FixedUpdate 后缀：兜底。正常情况 LogicFrame 钩子已经处理过本帧。</summary>
        internal static void OnFixedUpdate()
        {
            try
            {
                if (!MassDriverConfig.Enabled || GameMain.data == null)
                {
                    return;
                }
                if (_logicTicksSinceFixed > 0)
                {
                    _logicTicksSinceFixed = 0;
                    return;
                }
                _logicTick++;
                ProcessAllFactories(_logicTick);
            }
            catch (Exception ex)
            {
                LogErrorThrottled(_logicTick, "OnFixedUpdate", ex);
            }
        }

        /// <summary>对 GameMain.data.factories 里所有已加载工厂跑一遍状态机。</summary>
        private static void ProcessAllFactories(long time)
        {
            GameData data = GameMain.data;
            PlanetFactory[] factories = data.factories;
            if (factories == null)
            {
                return;
            }
            int count = data.factoryCount;
            for (int i = 0; i < count && i < factories.Length; i++)
            {
                PlanetFactory factory = factories[i];
                if (factory == null || factory.factorySystem == null)
                {
                    continue;
                }
                try
                {
                    Tick(factory.factorySystem, time);
                }
                catch (Exception ex)
                {
                    LogErrorThrottled(time, "ProcessAllFactories", ex);
                }
            }
            if (!_startedLogged)
            {
                _startedLogged = true;
                Plugin.Log.LogInfo("[MassDriver] 逻辑帧驱动已启动（GameLogic.LogicFrame）：factories=" + count + " tick=" + time);
            }
        }

        // ------------------------------------------------------------------
        // 状态机（每逻辑帧）
        // ------------------------------------------------------------------

        internal static void Tick(FactorySystem fs, long time)
        {
            if (!MassDriverConfig.Enabled)
            {
                return;
            }
            PlanetFactory factory = fs.factory;
            if (factory == null || factory.entityPool == null || factory.planet == null)
            {
                return;
            }
            int planetId = factory.planet.id;
            if ((time % MassDriverConsts.ScanIntervalTicks) == 0)
            {
                Scan(fs, factory);
            }
            Iteration.Clear();
            foreach (KeyValuePair<long, DriverState> kv in States)
            {
                if (kv.Value.PlanetId == planetId)
                {
                    Iteration.Add(kv.Value);
                }
            }
            for (int i = 0; i < Iteration.Count; i++)
            {
                try
                {
                    UpdateDriver(fs, factory, Iteration[i], time);
                }
                catch (Exception ex)
                {
                    LogErrorThrottled(time, "UpdateDriver", ex);
                }
            }
            // 〔0.8.5〕原版电磁弹射器在「未指定轨道」待命时会显示闪烁的白色齿轮指示
            // （FactorySystem 把 entitySignPool[entityId].signType 设为 5）。质量驱动器
            // 不使用太阳帆轨道，这个图标会永久闪烁；每帧逻辑帧末尾清掉它。
            SuppressStandbySign(factory);
        }

        private static void SuppressStandbySign(PlanetFactory factory)
        {
            if (factory == null || factory.entitySignPool == null)
            {
                return;
            }
            for (int i = 0; i < Iteration.Count; i++)
            {
                DriverState st = Iteration[i];
                if (st == null || st.EntityId <= 0 || st.EntityId >= factory.entitySignPool.Length)
                {
                    continue;
                }
                // 手选锁定物流塔时给一个 UI 假锁定：即使货舱空/目标槽满，也隐藏原版
                // “未指定轨道”的白色闪烁齿轮；目标塔失效或解除锁定后自动恢复。
                bool manualLocked = st.TargetStationId > 0
                    && ResolveSelectedStation(st) != null;
                if (!manualLocked && !HasUsableTarget(factory, st))
                {
                    continue;
                }
                // 只清原版待命齿轮 signType=5，保留电力/堵塞等其它状态图标。
                if (factory.entitySignPool[st.EntityId].signType == 5u)
                {
                    factory.entitySignPool[st.EntityId].signType = 0;
                }
            }
        }

        /// <summary>当前货舱是否有「目标星球上可接收一个堆叠」的塔；没有则原版待命齿轮应显示。</summary>
        private static bool HasUsableTarget(PlanetFactory factory, DriverState st)
        {
            if (factory == null || st == null || st.CargoItemId <= 0 || st.CargoCount <= 0)
            {
                return false;
            }
            int perShot = MassDriverConsts.ShotStackSize(st.CargoItemId);
            if (perShot <= 0 || st.CargoCount < perShot)
            {
                return false;
            }
            bool manual;
            string reason;
            return ResolveTarget(factory, st, st.CargoItemId, perShot, out manual, out reason) != null;
        }

        private static void Scan(FactorySystem fs, PlanetFactory factory)
        {
            for (int e = 1; e < factory.entityCursor; e++)
            {
                if (factory.entityPool[e].protoId != (short)MassDriverConsts.DriverItemId)
                {
                    continue;
                }
                try
                {
                    TryRegister(factory, e);
                }
                catch (Exception ex)
                {
                    LogErrorThrottled(0, "Scan/Register", ex);
                }
            }
            int fixedInserters = 0;
            if (fs.inserterPool != null)
            {
                for (int i = 1; i < fs.inserterCursor; i++)
                {
                    InserterComponent ins = fs.inserterPool[i];
                    if (ins.id != i || ins.insertTarget <= 0 || ins.insertTarget >= factory.entityCursor)
                    {
                        continue;
                    }
                    if (factory.entityPool[ins.insertTarget].protoId != (short)MassDriverConsts.DriverItemId)
                    {
                        continue;
                    }
                    if (!ins.careNeeds)
                    {
                        continue;
                    }
                    fs.inserterPool[i].careNeeds = false;
                    fixedInserters++;
                }
            }
            if (fixedInserters > 0)
            {
                Plugin.Log.LogInfo("[MassDriver] 已放开 " + fixedInserters + " 个分拣器的 needs 过滤（目标为 2706），允许其输入货物与帆");
            }
            // 本轮注册结束：读档记录里仍没被认领的实体 = 存档里有但实体已不存在 → 丢弃并打日志
            MassDriverSave.DiscardUnconsumed(fs, factory.planet != null ? factory.planet.id : 0);
        }

        private static void UpdateDriver(FactorySystem fs, PlanetFactory factory, DriverState st, long time)
        {
            if (st.EntityId <= 0 || st.EntityId >= factory.entityCursor)
            {
                Forget(st, "实体索引越界");
                return;
            }
            EntityData ent = factory.entityPool[st.EntityId];
            if (ent.id != st.EntityId || ent.protoId != (short)MassDriverConsts.DriverItemId)
            {
                Forget(st, "实体已被拆除");
                return;
            }
            int ejectorId = ent.ejectorId;
            if (ejectorId <= 0 || ejectorId >= fs.ejectorCursor || fs.ejectorPool[ejectorId].id != ejectorId)
            {
                Forget(st, "实体没有可用的 ejector 组件（isEjector=false？）");
                return;
            }
            st.EjectorId = ejectorId;
            ref EjectorComponent ej = ref fs.ejectorPool[ejectorId];

            // 〔0.5.0 · #11〕不再依赖原版弹射器的三道门槛（仰角 5°–60° / runtimeOrbitId 必须有效 /
            // bulletCount>0）。做法：把原版弹射器**永久置于「不会自行开火」的状态**——帆数恒 0、
            // 不指定轨道、关掉自动找轨道。这样 InternalUpdate 里 `runtimeOrbitId==0 && !needFindNextOrbit`
            // 的分支只会做动画/冷却，绝不会 AddBullet 或消耗太阳帆；`fired` 仅剩「驱动 11 秒炮口动画」的
            // 作用，正好给我们当发射的视觉反馈（无任何副作用）。
            if (ej.bulletCount != 0)
            {
                ej.bulletCount = 0;
                ej.bulletInc = 0;
            }
            ej.autoOrbit = false;
            if (ej.orbitId != 0 || ej.runtimeOrbitId != 0 || ej.findingOrbitId != 0)
            {
                ej.orbitId = 0;
                ej.findingOrbitId = 0;
                ej.runtimeOrbitId = 0;
            }

            // 〔0.6.0 · #1〕货舱不再镜像到 ejector 的 bulletCount。
            // 原因：镜像会把「货舱 300 件」写进 ejector 存档；读档首帧原版先于我们运行，
            // 若 autoOrbit 残留就会真的把这 300 张帆打出去（= 用户看到的 300 道蓝光）。
            // 现在 bulletCount 恒 0（帧级守卫 MassDriverEjectorGuard 也会每帧强制清零），
            // 只保留 bulletId 用作货舱格子的图标；货物数量显示在窗口右栏「货物总数」。
            int displayCargo = st.CargoItemId > 0 ? st.CargoItemId : MassDriverConsts.SolarSailItemId;
            if (ej.bulletId != displayCargo)
            {
                ej.bulletId = displayCargo;
            }
            if (ej.bulletCount != 0)
            {
                ej.bulletCount = 0;
            }
            if (ej.bulletInc != 0)
            {
                ej.bulletInc = 0;
            }

            // 读档补交付（旧版存档残留；0.5.0 起不再产生新的待补交付）
            if (st.PendingDeliveryAfterLoad)
            {
                OnLoadedDelivery(factory, st, time);
            }

            // 〔0.5.0 · #11〕发射 = 一次性、无等待：货舱里有一种货物且够「一个堆叠」就发，发完进冷却。
            // 不再观察原版 fired / 等炮口动画结束，也不再需要帆；原版动画我们只借用（fired 会自然在 11 秒后
            // 被原版清掉），不参与任何判定，所以没有「超时取消」这一说了。
            if (!st.LaunchPending && time >= st.ReadyTick && st.CargoCount > 0)
            {
                TryStartLaunch(factory, st, ref ej, time);
            }

            if ((time - st.LastLogTick) >= MassDriverConsts.StatusLogIntervalTicks
                && (st.CargoCount > 0 || st.LaunchPending))
            {
                st.LastLogTick = time;
                Plugin.Log.LogInfo(
                    "[MassDriver] entity=" + st.EntityId + " 状态=" + st.Status
                    + " 货物=" + MassDriverConsts.ItemName(st.CargoItemId) + " x" + st.CargoCount
                    + "（每发 " + MassDriverConsts.ShotStackSize(st.CargoItemId) + "）"
                    + " 已发射=" + st.LaunchCount
                    + " 目标=" + (st.TargetStationId > 0 ? ("station " + st.TargetStationId + "@planet " + st.TargetPlanetId) : "自动")
                    + " 下次可发tick=" + st.ReadyTick);
            }
        }

        /// <summary>
        /// 〔0.5.0 · #11〕发射判定（极简，不再有帆/轨道/俯仰/等待窗口/终点动画）：
        ///   1) 货舱里有货物，且数量 ≥ 该物品**一个堆叠**（ItemProto.StackSize）；
        ///   2) 目标塔有效（玩家在下拉里选中的塔优先，未选则取同星系最近的可收塔）且有足够空槽；
        ///   3) 立即交付「一个堆叠」→ 扣库存 → 进入冷却。
        /// 任何一步不满足只更新状态码，**不扣料、不清货**。
        /// </summary>
        private static void TryStartLaunch(PlanetFactory factory, DriverState st, ref EjectorComponent ej, long time)
        {
            int cargoId = st.CargoItemId;
            if (cargoId <= 0 || st.CargoCount <= 0)
            {
                SetStatus(st, MassDriverStatus.WaitCargo, time, "[MassDriver] entity=" + st.EntityId + " 货舱为空");
                return;
            }
            int perShot = MassDriverConsts.ShotStackSize(cargoId);
            if (st.CargoCount < perShot)
            {
                SetStatus(st, MassDriverStatus.WaitCargo, time,
                    "[MassDriver] entity=" + st.EntityId + " 货物不足一堆叠：" + MassDriverConsts.ItemName(cargoId)
                    + " " + st.CargoCount + "/" + perShot + "（每次发射 = 该物品一个堆叠）");
                return;
            }

            int netId = MassDriverConsts.BrakeNetItemId;
            bool needNet = MassDriverConfig.EnableBrakeNet && netId > 0;
            if (needNet && st.BrakeNetCount < MassDriverConsts.BrakeNetPerShot)
            {
                SetStatus(st, MassDriverStatus.NoNet, time,
                    "[MassDriver] entity=" + st.EntityId + " 缺少货物减速网（当前 " + st.BrakeNetCount
                    + "/" + MassDriverConsts.BrakeNetBufferMax + "），暂停发射");
                return;
            }

            // 〔0.6.0 · #1/#2〕目标解析统一走 ResolveTarget：
            //   · 手选塔 = 严格使用玩家选中的那座，**绝不替换**成别的塔（修复“指向不正确”）；
            //   · 自动 = 同星系内「接受当前货物且余量足够」的**最近**物流塔；无候选则不发并提示。
            bool manual;
            string why;
            StationComponent target = ResolveTarget(factory, st, cargoId, perShot, out manual, out why);
            if (target == null)
            {
                // 当前没有可用目标：清掉上一次解析结果，供转向/待命齿轮判断使用。
                st.LastResolvedStationId = 0;
                st.LastResolvedPlanetId = 0;
                SetStatus(st, manual ? MassDriverStatus.NoSlot : MassDriverStatus.TargetMissing, time,
                    "[MassDriver] entity=" + st.EntityId + " 目标不可用（" + (manual ? "手选" : "自动选择") + "）：" + why
                    + "；货物 " + MassDriverConsts.ItemName(cargoId) + " x" + perShot + " 保留在货舱");
                return;
            }

            int before = st.CargoCount;
            int targetPlanetId = ResolveStationPlanetId(target, manual ? st.TargetPlanetId : 0);
            int added = DeliverCargo(factory, st, target, perShot, targetPlanetId);
            if (added <= 0)
            {
                SetStatus(st, MassDriverStatus.NoSlot, time,
                    "[MassDriver] entity=" + st.EntityId + " 交付失败：目标塔 station " + target.id
                    + " 拒收/已拆，货物保留 " + st.CargoCount);
                return;
            }

            // 〔0.6.0 · #2〕自动模式下**不写** TargetStationId（否则下一发会被当成手选、不再重新解析）；
            // 解析结果只记到 LastResolved*，供 UI/日志显示。
            if (needNet)
            {
                st.BrakeNetCount = Math.Max(0, st.BrakeNetCount - MassDriverConsts.BrakeNetPerShot);
            }
            st.LastResolvedStationId = target.id;
            st.LastResolvedPlanetId = targetPlanetId;
            if (manual)
            {
                st.TargetStationId = target.id;
                if (targetPlanetId > 0)
                {
                    st.TargetPlanetId = targetPlanetId;
                }
            }
            st.ReadyTick = time + MassDriverConsts.GetEffectiveIntervalTicks();
            st.LaunchCount++;
            st.LaunchTick = time;
            st.LaunchPending = false;
            st.Status = st.CargoCount > 0 ? MassDriverStatus.WaitWindow : MassDriverStatus.Idle;

            // 每次发射只借用原版炮口动画一次；先对齐到原版真实发射的动画时间 10f，
            // 再置 fired，这样原版只播放 10→11 的约 1 秒默认尾段，而不是从 0 播满 11 秒。
            try
            {
                if (factory.entityAnimPool != null && st.EntityId > 0
                    && st.EntityId < factory.entityAnimPool.Length)
                {
                    factory.entityAnimPool[st.EntityId].time = 10f;
                }
                ej.fired = true;
                ej.direction = 0;
                ej.time = 0;
            }
            catch
            {
            }

            Plugin.Log.LogInfo(
                "[MassDriver] entity=" + st.EntityId + " 发射 #" + st.LaunchCount + "（目标来源=" + (manual ? "手选" : "自动选择")
                + "，" + why + "）：货物 " + MassDriverConsts.ItemName(cargoId) + " 交付 " + added + "/" + perShot
                + "（一个堆叠）→ station " + target.id + "@planet " + targetPlanetId
                + "；货舱剩余 " + st.CargoCount + "/" + before
                + "，下次最早 tick=" + st.ReadyTick);
        }

        /// <summary>
        /// 观测到真发射（fired 上升沿，或「待发射中 bulletCount 归零」这一硬证据）后：交付货物、进入冷却。
        /// 设计 §12.6：只观察原版 InternalUpdate，绝不伪造 fired。
        /// </summary>
        private static void OnFired(PlanetFactory factory, DriverState st, ref EjectorComponent ej, long time, bool byBulletEvidence)
        {
            int cargoId = st.CargoItemId;
            int cargoCount = st.CargoCount;
            bool netMode = st.NetMode;
            st.LaunchPending = false;
            st.StallWarnedShort = false;
            st.StallWarnedLong = false;
            st.ReadyTick = time + MassDriverConfig.IntervalTicks;
            ej.bulletCount = 0;
            ej.bulletInc = 0;
            int delivered = DeliverCargo(factory, st);
            if (delivered <= 0 && netMode)
            {
                // 网已经扣了但货没交出去：把网退回目标塔（规格"交货失败把网退回"）
                RefundNet(st, "发射后交付失败");
            }
            st.Status = st.CargoCount > 0 ? MassDriverStatus.WaitWindow : MassDriverStatus.Idle;
            // 本次发射已结束：网若没被退回（成功/交付成功）就视为消耗掉，清掉记账避免下次误退
            st.NetTaken = false;
            st.NetItemId = 0;
            st.NetInc = 0;
            st.SailCost = 0;
            Plugin.Log.LogInfo(
                "[MassDriver] entity=" + st.EntityId + " 发射成功（真实观测：" + (byBulletEvidence ? "ejector.bulletCount 归零" : "fired 上升沿")
                + "；模式=" + (netMode ? "减速网 1帆+1网" : "全帆 1帆入轨+19帆推进剂")
                + "）：货物 " + MassDriverConsts.ItemName(cargoId) + " 交付 " + delivered + "/" + cargoCount
                + " 剩余 " + st.CargoCount + " 目标=station " + st.TargetStationId + "@planet " + st.TargetPlanetId
                + " 下次最早 tick=" + st.ReadyTick);
        }

        /// <summary>
        /// 读档补交付：存档时处于待发射、但 ejector.bulletCount 已经是 0（原版只在真开火时自减），
        /// 说明那一发已经真实出膛、只是没来得及交付。这是「补上漏掉的观测」，不是伪造发射。
        /// </summary>
        private static void OnLoadedDelivery(PlanetFactory factory, DriverState st, long time)
        {
            st.PendingDeliveryAfterLoad = false;
            int cargoId = st.CargoItemId;
            int cargoCount = st.CargoCount;
            bool netMode = st.NetMode;
            int delivered = DeliverCargo(factory, st);
            if (delivered <= 0 && netMode && st.NetTaken)
            {
                RefundNet(st, "读档补交付失败");
            }
            st.NetTaken = false;
            st.NetItemId = 0;
            st.NetInc = 0;
            st.SailCost = 0;
            st.Status = st.CargoCount > 0 ? MassDriverStatus.WaitWindow : MassDriverStatus.Idle;
            Plugin.Log.LogWarning(
                "[MassDriver] entity=" + st.EntityId + " 读档补交付：存档前那一发已真实出膛（ejector.bulletCount=0），"
                + "补交付货物 " + MassDriverConsts.ItemName(cargoId) + " " + delivered + "/" + cargoCount
                + "（不是伪造发射；剩余 " + st.CargoCount + "）");
        }

        private static void OnLaunchTimeout(PlanetFactory factory, DriverState st, ref EjectorComponent ej, long time)
        {
            // 防御：若这一帧正好已出膛（bulletCount 归零），按真发射交付，不能按"未发射"退回
            if (ej.bulletCount <= 0)
            {
                OnFired(factory, st, ref ej, time, true);
                return;
            }
            long waited = time - st.LaunchTick;
            int refundSails = st.SailCost;
            bool netMode = st.NetMode;
            bool netTaken = st.NetTaken;
            st.LaunchPending = false;
            st.StallWarnedShort = false;
            st.StallWarnedLong = false;
            // 取消：清掉原版弹体（那 1 张真帆并未被 consumeRegister 消耗，整组帆都退回缓冲）
            ej.bulletCount = 0;
            ej.bulletInc = 0;
            ej.direction = 0;
            ej.time = 0;
            st.PrevFired = ej.fired;
            if (refundSails > 0)
            {
                st.SailCount = ClampInt(st.SailCount + refundSails, 0, MassDriverConsts.SailBufferMax);
            }
            if (netTaken)
            {
                RefundNet(st, "发射超时");
            }
            st.SailCost = 0;
            st.NetMode = false;
            st.Status = MassDriverStatus.LaunchTimeout;
            st.ReadyTick = time + MassDriverConfig.IntervalTicks;
            Plugin.Log.LogWarning(
                "[MassDriver] entity=" + st.EntityId + " 发射超时（等待 " + waited + " tick 仍观测不到真实发射，多半是没电/轨道窗口不可用/遮挡）："
                + "取消本次发射并退回全部 " + refundSails + " 帆" + (netMode ? " + 减速网已退回目标塔" : string.Empty)
                + "（不伪造交付，货物仍保留在缓冲）；下次最早 tick=" + st.ReadyTick);
        }
        // ------------------------------------------------------------------
        // v0.4 轨道指定（真发射排障）
        // ------------------------------------------------------------------

        /// <summary>
        /// 选一条可用太阳帆轨道：优先 currentOrbitId，其次任意 enabled 轨道，最后自动新建一条
        /// （等价玩家在戴森球界面新建太阳帆轨道）。失败返回 0。
        /// </summary>
        private static int ResolveOrbit(PlanetFactory factory, int currentOrbitId)
        {
            try
            {
                var ds = factory.dysonSphere;
                if (ds == null)
                {
                    return 0;
                }
                var swarm = ds.swarm;
                if (swarm == null || swarm.orbits == null)
                {
                    return 0;
                }
                if (IsValidOrbit(swarm, currentOrbitId))
                {
                    return currentOrbitId;
                }
                for (int i = 1; i < swarm.orbitCursor && i < swarm.orbits.Length; i++)
                {
                    if (IsValidOrbit(swarm, i))
                    {
                        return i;
                    }
                }
                float radius = ds.defOrbitRadius;
                try
                {
                    ds.QuerySwarmRadius(ref radius);
                }
                catch
                {
                    // 老版本没有该方法时用默认半径
                }
                int created = swarm.NewOrbit(radius, UnityEngine.Quaternion.identity);
                if (created > 0)
                {
                    Plugin.Log.LogWarning(
                        "[MassDriver] swarm 里没有可用的太阳帆轨道，已自动新建 orbit=" + created
                        + " radius=" + radius.ToString("F0") + "（原版弹射器必须有 enabled 轨道才会开火）");
                }
                return created;
            }
            catch (Exception ex)
            {
                LogErrorThrottled(0, "ResolveOrbit", ex);
                return 0;
            }
        }

        private static bool IsValidOrbit(DysonSwarm swarm, int orbitId)
        {
            return orbitId > 0
                && orbitId < swarm.orbitCursor
                && orbitId < swarm.orbits.Length
                && swarm.orbits[orbitId].id == orbitId
                && swarm.orbits[orbitId].enabled;
        }

        /// <summary>该 ejector 所在电网的供电满足率（0..1）。</summary>
        private static float GetPower(PlanetFactory factory, ref EjectorComponent ej)
        {
            try
            {
                var ps = factory.powerSystem;
                if (ps == null || ps.networkServes == null || ps.consumerPool == null)
                {
                    return 0f;
                }
                int pcId = ej.pcId;
                if (pcId <= 0 || pcId >= ps.consumerPool.Length)
                {
                    return 0f;
                }
                int networkId = ps.consumerPool[pcId].networkId;
                if (networkId < 0 || networkId >= ps.networkServes.Length)
                {
                    return 0f;
                }
                return ps.networkServes[networkId];
            }
            catch
            {
                return 0f;
            }
        }

        // ------------------------------------------------------------------
        // E：安装坐标系校正（真发射排障）
        //   DevConsole 的 `build`（Core/DevConsole.cs L516）用 Quaternion.LookRotation(Vector3.forward, dir)
        //   摆放实体，只有玩家恰好位于「星球本地 z=0」的经线上时 local Y 才等于地表法线；
        //   而原版 EjectorComponent.InternalUpdate 的发射窗口判定是
        //     vector3 = QInvRotate(astroPoses[planetId].uRot * localRot, 目标方向);
        //     if (vector3.y < 0.08715574 || vector3.y > 0.8660254) targetState = AngleLimit;
        //   `localRot` 的本地 Y 一旦不是地表法线，vector3.y 就不再是「仰角」，5°–60° 窗口会永久打不开。
        //   游戏自己摆放建筑用的是 Maths.SphericalRotation(pos, yaw)（本地 Y = pos 法线），所以正常建造的
        //   2706 不会被改；只有 DevConsole/异常蓝图这类 rot 的本地 Y 明显偏离法线时才校正 ejector.localRot。
        //   只改 EjectorComponent.localRot（只参与瞄准判定），不改 entity.rot，不影响模型显示。
        // ------------------------------------------------------------------
        private static void EnsureLocalFrame(PlanetFactory factory, DriverState st, ref EjectorComponent ej)
        {
            if (st.LocalFrameChecked)
            {
                return;
            }
            st.LocalFrameChecked = true;
            try
            {
                EntityData ent = factory.entityPool[st.EntityId];
                UnityEngine.Vector3 normal = ent.pos.normalized;
                if (normal.sqrMagnitude < 0.5f)
                {
                    return;
                }
                UnityEngine.Vector3 localUp = ej.localRot * UnityEngine.Vector3.up;
                float angle = UnityEngine.Vector3.Angle(localUp, normal);
                if (angle <= MassDriverConsts.LocalFrameMaxAngleDeg)
                {
                    return;
                }
                ej.localRot = Maths.SphericalRotation(ent.pos, 0f);
                Plugin.Log.LogWarning(
                    "[MassDriver] entity=" + st.EntityId + " 安装坐标系本地 Y 与地表法线偏差 " + angle.ToString("F1") + "°，"
                    + "已校正 ejector.localRot（DevConsole/异常蓝图摆放常见；不旋转模型，只让原版 5°–60° 仰角判定有意义）");
            }
            catch (Exception ex)
            {
                LogErrorThrottled(0, "EnsureLocalFrame", ex);
            }
        }

        // ------------------------------------------------------------------
        // C：取回接口（分拣器从 2706 抽回 / devcmd `pick`）
        // ------------------------------------------------------------------

        /// <summary>
        /// 从 2706 的自定义缓冲取回 1 件（帆或货物）。返回 true 表示「这是本特性的实体、已处理」
        /// （补丁据此 return false 跳过原版）；itemId=0 表示当前没有可取的。
        ///
        /// 原版 PickFrom 的弹射器分支要求 `bulletCount > 5` 才肯给帆，而我们始终只写 1
        /// → 不补这个前缀，玩家投错料就只能等它发出去/Juin 拆除。取回前若处于「待发射」，
        /// 先取消本次装填并把 1 张真帆+其余推进帆退回缓冲（网模式同时退网），避免玩家取货后机器仍按旧快照发货。
        /// </summary>
        internal static bool TryPickFrom(PlanetFactory factory, int entityId, int filter, int[] needs, out int itemId, out byte stack, out byte inc)
        {
            itemId = 0;
            stack = 1;
            inc = 0;
            DriverState st;
            if (!TryGetState(factory, entityId, out st) || st == null)
            {
                return false;
            }
            if (st.PendingDeliveryAfterLoad)
            {
                // 先把「存档前已出膛」的那一笔补交付，再允许取剩余
                OnLoadedDelivery(factory, st, _logicTick);
            }
            if (st.LaunchPending && !CancelPendingLaunch(factory, st, "玩家取回"))
            {
                // CancelPendingLaunch 返回 false = 弹体已出膛（bulletCount 归零）：按真发射交付，再取剩余
                FactorySystem fs = factory != null ? factory.factorySystem : null;
                int livingBullets;
                if (fs != null && TryGetEjectorBulletCount(fs, st, out livingBullets))
                {
                    ref EjectorComponent ej = ref fs.ejectorPool[st.EjectorId];
                    OnFired(factory, st, ref ej, _logicTick, true);
                }
            }
            if (st.CargoItemId > 0 && st.CargoCount > 0
                && (filter == 0 || filter == st.CargoItemId)
                && NeedsAllows(needs, st.CargoItemId))
            {
                int unitInc = st.CargoCount > 0 ? st.CargoInc / st.CargoCount : 0;
                if (unitInc < 0)
                {
                    unitInc = 0;
                }
                if (st.CargoInc > 0)
                {
                    st.CargoInc -= unitInc;
                }
                if (st.CargoInc < 0)
                {
                    st.CargoInc = 0;
                }
                st.CargoCount--;
                itemId = st.CargoItemId;
                inc = (byte)Math.Min(255, unitInc);
                if (st.CargoCount <= 0)
                {
                    st.CargoItemId = 0;
                    st.CargoCount = 0;
                    st.CargoInc = 0;
                }
                st.Status = st.CargoCount > 0 || st.SailCount > 0 ? MassDriverStatus.WaitCargo : MassDriverStatus.Idle;
                Plugin.Log.LogInfo(
                    "[MassDriver] entity=" + st.EntityId + " 取回货物 " + MassDriverConsts.ItemName(itemId)
                    + " x1（剩余 " + st.CargoCount + "）");
                return true;
            }
            int netId = MassDriverConsts.BrakeNetItemId;
            if (netId > 0 && st.BrakeNetCount > 0
                && (filter == 0 || filter == netId)
                && NeedsAllows(needs, netId))
            {
                st.BrakeNetCount--;
                itemId = netId;
                Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 取回货物减速网 x1（剩余 " + st.BrakeNetCount + "）");
                return true;
            }
            if (st.SailCount > 0
                && (filter == 0 || filter == MassDriverConsts.SolarSailItemId)
                && NeedsAllows(needs, MassDriverConsts.SolarSailItemId))
            {
                st.SailCount--;
                itemId = MassDriverConsts.SolarSailItemId;
                Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 取回太阳帆 x1（剩余 " + st.SailCount + "）");
                return true;
            }
            // 是本特性实体但没有指定物品可取 → 返回 0，不要回落到原版（原版会按 bulletCount>5 才给，语义不同）
            return true;
        }

        private static bool NeedsAllows(int[] needs, int itemId)
        {
            if (needs == null)
            {
                return true;
            }
            for (int i = 0; i < needs.Length; i++)
            {
                if (needs[i] == itemId)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 取消待发射：清掉原版弹体（那 1 张真帆只有真正开火才会进 consumeRegister，所以整组帆都算未消耗）
        /// 并把本次装填的帆/网退回缓冲。返回 false 表示「弹体已出膛」——此时不能当未发射处理，应交给 OnFired。
        /// </summary>
        internal static bool CancelPendingLaunch(PlanetFactory factory, DriverState st, string reason)
        {
            if (st == null || !st.LaunchPending)
            {
                return false;
            }
            FactorySystem fs = factory != null ? factory.factorySystem : null;
            bool ejectorAlive = false;
            int bulletCount = 0;
            if (fs != null && st.EjectorId > 0 && fs.ejectorPool != null
                && st.EjectorId < fs.ejectorCursor && fs.ejectorPool[st.EjectorId].id == st.EjectorId)
            {
                ejectorAlive = true;
                bulletCount = fs.ejectorPool[st.EjectorId].bulletCount;
                if (bulletCount > 0)
                {
                    fs.ejectorPool[st.EjectorId].bulletCount = 0;
                    fs.ejectorPool[st.EjectorId].bulletInc = 0;
                    fs.ejectorPool[st.EjectorId].direction = 0;
                    fs.ejectorPool[st.EjectorId].time = 0;
                }
            }
            if (ejectorAlive && bulletCount <= 0)
            {
                // 原版只在真开火时自减；归零 = 已出膛，交给 OnFired，不能吞
                return false;
            }
            int refundSails = st.SailCost;
            bool netTaken = st.NetTaken;
            if (refundSails > 0)
            {
                st.SailCount = ClampInt(st.SailCount + refundSails, 0, MassDriverConsts.SailBufferMax);
            }
            if (netTaken)
            {
                RefundNet(st, reason);
            }
            st.LaunchPending = false;
            st.PrevFired = ejectorAlive ? fs.ejectorPool[st.EjectorId].fired : false;
            st.SailCost = 0;
            st.NetMode = false;
            st.PendingDeliveryAfterLoad = false;
            st.StallWarnedShort = false;
            st.StallWarnedLong = false;
            st.Status = st.CargoCount > 0 || st.SailCount > 0 ? MassDriverStatus.WaitWindow : MassDriverStatus.Idle;
            Plugin.Log.LogInfo(
                "[MassDriver] entity=" + st.EntityId + " " + reason + "：取消本次待发射，退回 " + refundSails
                + " 帆" + (netTaken ? "，减速网已退回目标塔" : string.Empty) + "（未发生真实发射，不扣料）");
            return true;
        }

        // ------------------------------------------------------------------
        // B：拆建筑返还缓冲
        // ------------------------------------------------------------------

        /// <summary>
        /// 拆除/销毁 2706 时把自定义缓冲退回玩家背包（背包满则按原版 TryAddItemToPackage 的 throwTrash 掉在机器位置）。
        /// 两条拆除路径的差异（_scratch/GameFull.cs）：
        ///   · DismantleFinally 正常拆除：先 TakeBackItemsInEntity（内含 TakeBackItems_Ejector，会把 ejector.bulletCount
        ///     的 1 张真帆退回玩家）→ 再 RemoveEntityWithComponents(objId, true)。此时传 vanillaReturnsEjectorBullets=true，
        ///     我方只退「本次装填帆 - 已在 ejector 里的那 1 张」+ 缓冲帆，避免玩家白拿一张；
        ///   · 拆沙盒瞬间拆除 / 被敌人摧毁：只走 RemoveEntityWithComponents(objId, false)，ThrowItemsInEntity 不含
        ///     ejector 子弹（L218644 起）→ 那 1 张真帆会随组件蒸发，所以传 false 时整组帆都要我方退。
        /// </summary>
        internal static void RefundOnRemove(PlanetFactory factory, int entityId, bool vanillaReturnsEjectorBullets)
        {
            DriverState st;
            if (!TryGetState(factory, entityId, out st) || st == null)
            {
                return;
            }
            FactorySystem fs = factory.factorySystem;
            int bulletCount = 0;
            bool ejectorAlive = TryGetEjectorBulletCount(fs, st, out bulletCount);
            int sailRefund = st.SailCount > 0 ? st.SailCount : 0;
            if (st.LaunchPending)
            {
                int pendingSails = st.SailCost > 0 ? st.SailCost : 0;
                if (vanillaReturnsEjectorBullets)
                {
                    sailRefund += Math.Max(0, pendingSails - Math.Max(0, bulletCount));
                }
                else
                {
                    sailRefund += pendingSails;
                }
                // 清掉弹体，防止 remove 之后还有残留组件状态
                if (ejectorAlive && bulletCount > 0)
                {
                    fs.ejectorPool[st.EjectorId].bulletCount = 0;
                    fs.ejectorPool[st.EjectorId].bulletInc = 0;
                    fs.ejectorPool[st.EjectorId].direction = 0;
                    fs.ejectorPool[st.EjectorId].time = 0;
                }
            }
            int cargoItemId = st.CargoItemId;
            int cargoCount = st.CargoCount > 0 ? st.CargoCount : 0;
            int cargoInc = st.CargoInc > 0 ? st.CargoInc : 0;
            int brakeNetRefund = st.BrakeNetCount > 0 ? st.BrakeNetCount : 0;
            bool netTaken = st.NetTaken;
            if (netTaken)
            {
                RefundNet(st, "拆除");
            }
            sailRefund = ClampInt(sailRefund, 0, MassDriverConsts.SailBufferMax + MassDriverConsts.SailPerShot);
            Player player = GameMain.mainPlayer;
            if (sailRefund > 0)
            {
                RefundItemToPlayer(player, MassDriverConsts.SolarSailItemId, sailRefund, 0, entityId);
            }
            if (cargoItemId > 0 && cargoCount > 0)
            {
                RefundItemToPlayer(player, cargoItemId, cargoCount, cargoInc, entityId);
            }
            int brakeNetItemId = MassDriverConsts.BrakeNetItemId;
            if (brakeNetRefund > 0 && brakeNetItemId > 0)
            {
                RefundItemToPlayer(player, brakeNetItemId, brakeNetRefund, 0, entityId);
            }
            st.BrakeNetCount = 0;
            st.LaunchPending = false;
            st.SailCost = 0;
            st.NetTaken = false;
            st.NetItemId = 0;
            st.NetInc = 0;
            if (sailRefund > 0 || cargoCount > 0)
            {
                Plugin.Log.LogWarning(
                    "[MassDriver] entity=" + entityId + " 拆除/销毁：已退回玩家 太阳帆 x" + sailRefund
                    + (cargoCount > 0 ? (" + " + MassDriverConsts.ItemName(cargoItemId) + " x" + cargoCount) : string.Empty)
                    + (netTaken ? "；减速网已尝试退回目标塔" : string.Empty)
                    + "（背包满则掉落在机器位置，不静默蒸发）");
            }
            Forget(st, vanillaReturnsEjectorBullets ? "实体被拆除（缓冲已退回玩家）" : "实体被移除（缓冲已退回玩家/掉落）");
        }

        private static void RefundItemToPlayer(Player player, int itemId, int count, int inc, int entityId)
        {
            if (player == null || itemId <= 0 || count <= 0)
            {
                if (itemId > 0 && count > 0)
                {
                    Plugin.Log.LogWarning(
                        "[MassDriver] entity=" + entityId + " 找不到玩家，无法退回 " + MassDriverConsts.ItemName(itemId) + " x" + count);
                }
                return;
            }
            try
            {
                // throwTrash:true → 背包放不下时按原版规则掉落在 entityId 位置（= 机器位置），不静默丢弃
                player.TryAddItemToPackage(itemId, count, inc, true, entityId);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(
                    "[MassDriver] entity=" + entityId + " 退回 " + MassDriverConsts.ItemName(itemId) + " x" + count
                    + " 失败（物品未丢失在内存里但可能未入包）: " + ex.Message);
            }
        }

        /// <summary>把预先扣下的减速网退回原目标塔（目标塔没了就丢弃并 warning）。</summary>
        private static void RefundNet(DriverState st, string reason)
        {
            if (!st.NetTaken || st.NetItemId <= 0)
            {
                return;
            }
            StationComponent station = ResolveSelectedStation(st);
            if (station == null && st.LastResolvedStationId > 0)
            {
                station = FindStationById(st.LastResolvedPlanetId, st.LastResolvedStationId);
            }
            int refunded = 0;
            if (station != null)
            {
                refunded = station.AddItem(st.NetItemId, MassDriverConsts.BrakeNetPerShot, st.NetInc);
            }
            st.NetTaken = false;
            if (refunded > 0)
            {
                Plugin.Log.LogInfo(
                    "[MassDriver] entity=" + st.EntityId + " " + reason + "：减速网 1 张已退回 station " + st.TargetStationId);
            }
            else
            {
                Plugin.Log.LogWarning(
                    "[MassDriver] entity=" + st.EntityId + " " + reason + "：减速网退回失败（目标塔被拆或无槽位），损失 1 张 "
                    + MassDriverConsts.ItemName(st.NetItemId));
            }
            st.NetItemId = 0;
            st.NetInc = 0;
        }

        private static void SetStatus(DriverState st, MassDriverStatus status, long time, string message)
        {
            st.Status = status;
            if ((time - st.LastStatusLogTick) >= MassDriverConsts.StatusLogIntervalTicks)
            {
                st.LastStatusLogTick = time;
                Plugin.Log.LogInfo(message);
            }
        }

        // ------------------------------------------------------------------
        // 货物交付
        // ------------------------------------------------------------------

        /// <summary>
        /// 〔0.6.0 · #1/#2〕统一目标塔解析（手选 / 自动选择共用，修复“指向不正确”）：
        ///   · **手选**（`TargetStationId &gt; 0`）：严格返回玩家选中的那座塔；塔被拆/不在本星系/
        ///     槽位不收该货 → 返回 null + 原因，**绝不替换成别的塔**；
        ///   · **自动选择**（`TargetStationId == 0`）：在同星系所有星际物流塔里，挑
        ///     「有该货物槽位且余量足够（接收/需求该货）」的**最近**一座；没有候选返回 null + 原因。
        /// 手选与自动共用本函数，发射/交付都只用它的结果。
        /// </summary>
        internal static StationComponent ResolveTarget(PlanetFactory factory, DriverState st, int itemId, int count,
            out bool manual, out string reason)
        {
            manual = st != null && st.TargetStationId > 0;
            reason = string.Empty;
            if (itemId <= 0 || count <= 0)
            {
                reason = "没有货物";
                return null;
            }
            if (GameMain.data == null || GameMain.data.galaxy == null
                || factory == null || factory.planet == null || factory.planet.star == null)
            {
                reason = "物流/星系数据未就绪";
                return null;
            }
            int starIndex = factory.planet.star.index;

            if (manual)
            {
                StationComponent chosen = ResolveSelectedStation(st);
                if (chosen == null)
                {
                    reason = "选中的物流塔不存在（可能已被拆除）";
                    return null;
                }
                if (chosen.isCollector || chosen.isVeinCollector)
                {
                    reason = "选中的是采集类设施，不能接收货物";
                    return null;
                }
                int chosenPlanetId = ResolveStationPlanetId(chosen, st.TargetPlanetId);
                PlanetData tp = chosenPlanetId > 0 ? GameMain.data.galaxy.PlanetById(chosenPlanetId) : null;
                if (tp == null || tp.star == null || tp.star.index != starIndex)
                {
                    reason = "选中的物流塔不在本星系";
                    return null;
                }
                if (!SlotCanAccept(chosen, itemId, count))
                {
                    reason = "选中的物流塔不接受该货物或余量不足（需要 " + count + "）";
                    return null;
                }
                if (st.TargetPlanetId <= 0)
                {
                    // 旧档自愈：早期把 2103 的 planetId 存成 0，这里补回拥有星球。
                    st.TargetPlanetId = chosenPlanetId;
                }
                reason = "手选塔 station " + chosen.id + "@planet " + chosenPlanetId;
                return chosen;
            }

            // 自动选择：只在该驱动器「行 2 所选星球」内找最近塔；未选择星球时回退到驱动器所在星球。
            int autoPlanetId = st != null && st.TargetPlanetId > 0
                ? st.TargetPlanetId
                : (factory.planet != null ? factory.planet.id : 0);
            return ResolveAutoTarget(factory, autoPlanetId, itemId, count, out reason);
        }

        /// <summary>
        /// 〔0.6.0 · #2〕自动选择解析（与 <see cref="ResolveTarget"/> 的自动分支同源，供 UI 判断
        /// 「自动选择（无可用目标）」）。= 同星系内「接收/需求该货物」的**最近**星际物流塔。
        /// </summary>
        internal static StationComponent ResolveAutoTarget(PlanetFactory factory, int itemId, int count, out string reason)
        {
            int planetId = factory != null && factory.planet != null ? factory.planet.id : 0;
            return ResolveAutoTarget(factory, planetId, itemId, count, out reason);
        }

        /// <summary>
        /// 〔0.8.5 修正〕自动选择 = **只在目标星球（UI 行 2 所选）内**，按距驱动器实体最近且
        /// 能接收一个堆叠的塔选择；目标星球没有合格塔时返回 null（调用方保留原版待命齿轮）。
        /// 不再跨星球/跨星系选全局最近塔。
        /// </summary>
        internal static StationComponent ResolveAutoTarget(PlanetFactory factory, int planetId, int itemId, int count, out string reason)
        {
            reason = string.Empty;
            if (itemId <= 0 || count <= 0)
            {
                reason = "没有货物";
                return null;
            }
            if (GameMain.data == null || GameMain.data.galaxy == null
                || factory == null || factory.planet == null || factory.planet.star == null)
            {
                reason = "物流/星系数据未就绪";
                return null;
            }
            if (planetId <= 0)
            {
                planetId = factory.planet.id;
            }
            int driverEntityId = 0;
            try
            {
                if (factory.entityPool != null)
                {
                    int n = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
                    for (int e = 1; e < n; e++)
                    {
                        if (factory.entityPool[e].id == e && factory.entityPool[e].protoId == MassDriverConsts.DriverItemId)
                        {
                            driverEntityId = e;
                            break;
                        }
                    }
                }
            }
            catch
            {
            }
            VectorLF3 origin = factory.planet.uPosition;
            if (driverEntityId > 0 && factory.entityPool != null && driverEntityId < factory.entityPool.Length)
            {
                Vector3 local = factory.entityPool[driverEntityId].pos;
                VectorLF3 rotated = Maths.QRotateLF(factory.planet.runtimeRotation, local);
                origin = factory.planet.uPosition + rotated;
            }
            List<StationRef> candidates = new List<StationRef>(16);
            CollectSameStarStationRefs(factory.planet.star, planetId, candidates);
            StationComponent best = null;
            int bestPlanetId = 0;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                StationComponent station = candidates[i].Station;
                PlanetData tp = candidates[i].Planet;
                if (station == null || tp == null || station.isCollector || station.isVeinCollector)
                {
                    continue;
                }
                if (!SlotCanAccept(station, itemId, count))
                {
                    continue;
                }
                if (tp.id != planetId || tp.star == null || tp.star.index != factory.planet.star.index)
                {
                    continue;
                }
                VectorLF3 stationU = tp.uPosition;
                if (tp.factory != null && station.entityId > 0
                    && station.entityId < tp.factory.entityCursor
                    && tp.factory.entityPool[station.entityId].id == station.entityId)
                {
                    stationU += Maths.QRotateLF(tp.runtimeRotation, tp.factory.entityPool[station.entityId].pos);
                }
                VectorLF3 delta = stationU - origin;
                double distance = Math.Sqrt(delta.x * delta.x + delta.y * delta.y + delta.z * delta.z);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = station;
                    bestPlanetId = tp.id;
                }
            }
            if (best == null)
            {
                reason = "目标星球没有接受 " + MassDriverConsts.ItemName(itemId) + " x" + count + " 的物流塔";
                return null;
            }
            reason = "自动选择目标星球最近塔 station " + best.id + "@planet " + bestPlanetId;
            return best;
        }

        /// <summary>兼容旧调用（读档补交付等）：解析目标后交付货舱里的全部货物。</summary>
        private static int DeliverCargo(PlanetFactory factory, DriverState st)
        {
            return DeliverCargo(factory, st, st.CargoCount);
        }

        /// <summary>兼容旧调用：解析目标后交付指定数量。</summary>
        private static int DeliverCargo(PlanetFactory factory, DriverState st, int qty)
        {
            bool manual;
            string why;
            StationComponent target = ResolveTarget(factory, st, st.CargoItemId, qty, out manual, out why);
            if (target == null)
            {
                return 0;
            }
            int targetPlanetId = ResolveStationPlanetId(target, manual ? st.TargetPlanetId : 0);
            return DeliverCargo(factory, st, target, qty, targetPlanetId);
        }

        /// <summary>
        /// 交付指定数量到**已解析的目标塔**（不再做“换一个塔交付”的兜底 —— 那正是“指向不正确”的来源）。
        /// 〔0.6.0 · #1〕开启货物抛射动画时，每批只生成 **1 个**飞行包裹（MassDriverFlight 内部按驱动器去重），
        /// 由包裹落地时入库；否则即时 AddItem。
        /// </summary>
        private static int DeliverCargo(PlanetFactory factory, DriverState st, StationComponent target, int qty, int targetPlanetId = 0)
        {
            if (st.CargoItemId <= 0 || st.CargoCount <= 0 || qty <= 0 || target == null)
            {
                return 0;
            }
            if (qty > st.CargoCount)
            {
                qty = st.CargoCount;
            }
            if (!SlotCanAccept(target, st.CargoItemId, qty))
            {
                return 0;
            }
            if (targetPlanetId <= 0)
            {
                targetPlanetId = ResolveStationPlanetId(target, st.TargetPlanetId > 0 ? st.TargetPlanetId : 0);
            }
            if (targetPlanetId <= 0)
            {
                targetPlanetId = st.LastResolvedPlanetId;
            }
            int added;
            if (MassDriverFlight.TryDeliver(factory, st, target, qty, targetPlanetId))
            {
                // 跨星球：货物已从货舱扣除，按 10 秒/AU 预约到货；同星球这里返回 false 走即时入库。
                added = qty;
            }
            else
            {
                added = target.AddItem(st.CargoItemId, qty, st.CargoInc);
            }
            if (added <= 0)
            {
                Plugin.Log.LogWarning(
                    "[MassDriver] entity=" + st.EntityId + " 交付失败，货物保留 " + MassDriverConsts.ItemName(st.CargoItemId)
                    + " x" + st.CargoCount + "（目标站可能已被拆/改配置/槽位满）");
                return 0;
            }
            st.LastResolvedStationId = target.id;
            st.LastResolvedPlanetId = targetPlanetId;
            st.CargoCount -= added;
            st.CargoInc = 0;
            if (st.CargoCount <= 0)
            {
                st.CargoItemId = 0;
            }
            try
            {
                // 让物流塔的物流逻辑立刻看到新库存
                if (GameMain.data != null && GameMain.data.galacticTransport != null)
                {
                    GameMain.data.galacticTransport.RefreshTraffic();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] RefreshTraffic 失败（不影响交付）: " + ex.Message);
            }
            return added;
        }

        /// <summary>
        /// 〔0.8.4〕飞行包裹落地时目标塔拒收：把已扣掉的货物退回驱动器货舱，绝不静默丢失。
        /// 返回 true = 已退回。
        /// </summary>
        internal static bool RestoreFlightCargo(int planetId, int entityId, int itemId, int count, int inc)
        {
            if (itemId <= 0 || count <= 0 || planetId <= 0 || entityId <= 0)
            {
                return false;
            }
            PlanetFactory factory = null;
            try
            {
                if (GameMain.data != null && GameMain.data.factories != null)
                {
                    for (int i = 0; i < GameMain.data.factoryCount && i < GameMain.data.factories.Length; i++)
                    {
                        PlanetFactory f = GameMain.data.factories[i];
                        if (f != null && f.planet != null && f.planet.id == planetId)
                        {
                            factory = f;
                            break;
                        }
                    }
                }
            }
            catch
            {
            }
            DriverState st;
            if (!TryGetState(factory, entityId, out st) || st == null)
            {
                return false;
            }
            int cap = MassDriverConsts.CargoCapacity(itemId);
            if (st.CargoItemId != 0 && st.CargoItemId != itemId)
            {
                return false; // 货舱已换货，无法安全混装
            }
            st.CargoItemId = itemId;
            st.CargoCount = Math.Min(cap, st.CargoCount + count);
            st.CargoInc = 0;
            st.Status = MassDriverStatus.WaitWindow;
            Plugin.Log.LogWarning("[MassDriver] entity=" + entityId + " 包裹落地失败，已退回货舱："
                + MassDriverConsts.ItemName(itemId) + " x" + count + "（当前 " + st.CargoCount + "/" + cap + "）");
            return true;
        }

        private static bool SlotCanAccept(StationComponent station, int itemId, int count)
        {
            if (station == null || station.storage == null)
            {
                return false;
            }
            for (int i = 0; i < station.storage.Length; i++)
            {
                StationStore slot = station.storage[i];
                if (slot.itemId == itemId && (slot.max - slot.count) >= count)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 〔#4〕收集指定恒星系（可选限定单个星球）中全部已加载工厂的行星物流站(2103)与星际物流站(2104)。
        /// 排除轨道采集器(2105)与大型采矿机(2316)。每项都保留 owning PlanetData（2103 的 station.planetId 恒为 0）。
        /// </summary>
        internal static void CollectSameStarStationRefs(StarData star, int planetIdFilter, List<StationRef> output)
        {
            if (output == null || star == null || GameMain.data == null || GameMain.data.factories == null)
            {
                return;
            }
            int factoryCount = GameMain.data.factoryCount;
            PlanetFactory[] factories = GameMain.data.factories;
            for (int f = 0; f < factoryCount && f < factories.Length; f++)
            {
                PlanetFactory pf = factories[f];
                if (pf == null || pf.planet == null || pf.planet.star == null || pf.transport == null || pf.transport.stationPool == null)
                {
                    continue;
                }
                if (pf.planet.star.id != star.id)
                {
                    continue;
                }
                if (planetIdFilter > 0 && pf.planet.id != planetIdFilter)
                {
                    continue;
                }
                StationComponent[] pool = pf.transport.stationPool;
                int cursor = Math.Min(pf.transport.stationCursor, pool.Length);
                for (int i = 1; i < cursor; i++)
                {
                    StationComponent s = pool[i];
                    if (s == null || s.id != i || s.isCollector || s.isVeinCollector)
                    {
                        continue;
                    }
                    if (s.entityId > 0 && pf.entityPool != null && s.entityId < pf.entityCursor
                        && pf.entityPool[s.entityId].protoId == 2716)
                    {
                        continue;
                    }
                    output.Add(new StationRef { Planet = pf.planet, Station = s });
                }
            }
        }

        /// <summary>兼容旧调用：只要 StationComponent，不保留拥有星球（内部已改为基于 StationRef）。</summary>
        internal static void CollectSameStarStations(StarData star, int planetIdFilter, List<StationComponent> output)
        {
            if (output == null)
            {
                return;
            }
            List<StationRef> refs = new List<StationRef>(16);
            CollectSameStarStationRefs(star, planetIdFilter, refs);
            for (int i = 0; i < refs.Count; i++)
            {
                output.Add(refs[i].Station);
            }
        }

        /// <summary>
        /// 2103 行星物流塔的 station.planetId 恒为 0（原版 PlanetTransport.NewStationComponent 只在
        /// isStellarStation 时调用 GalacticTransport.AddStationComponent 写 planetId）。因此拥有星球只能
        /// 通过 factory.transport.stationPool 反查：优先 hintPlanetId 所在工厂，再扫全部已加载工厂。
        /// </summary>
        internal static int ResolveStationPlanetId(StationComponent station, int hintPlanetId = 0)
        {
            if (station == null)
            {
                return 0;
            }
            if (station.planetId > 0)
            {
                return station.planetId;
            }
            if (GameMain.data == null)
            {
                return 0;
            }
            if (hintPlanetId > 0 && GameMain.data.galaxy != null)
            {
                PlanetData hintPlanet;
                try
                {
                    hintPlanet = GameMain.data.galaxy.PlanetById(hintPlanetId);
                }
                catch
                {
                    hintPlanet = null;
                }
                if (hintPlanet != null && hintPlanet.factory != null && hintPlanet.factory.transport != null
                    && hintPlanet.factory.transport.stationPool != null)
                {
                    PlanetTransport pt = hintPlanet.factory.transport;
                    int cursor = Math.Min(pt.stationCursor, pt.stationPool.Length);
                    for (int i = 1; i < cursor; i++)
                    {
                        if (ReferenceEquals(pt.stationPool[i], station))
                        {
                            return hintPlanet.id;
                        }
                    }
                }
            }
            if (GameMain.data.factories != null)
            {
                PlanetFactory[] factories = GameMain.data.factories;
                int count = Math.Min(GameMain.data.factoryCount, factories.Length);
                for (int f = 0; f < count; f++)
                {
                    PlanetFactory pf = factories[f];
                    if (pf == null || pf.planet == null || pf.transport == null || pf.transport.stationPool == null)
                    {
                        continue;
                    }
                    PlanetTransport pt = pf.transport;
                    int cursor = Math.Min(pt.stationCursor, pt.stationPool.Length);
                    for (int i = 1; i < cursor; i++)
                    {
                        if (ReferenceEquals(pt.stationPool[i], station))
                        {
                            return pf.planet.id;
                        }
                    }
                }
            }
            return 0;
        }

        /// <summary>解析当前手选目标；兼容旧档把 2103 的 TargetPlanetId 存成 0 的情况（同星系内按局部 id 回找）。</summary>
        internal static StationComponent ResolveSelectedStation(DriverState st)
        {
            if (st == null || st.TargetStationId <= 0)
            {
                return null;
            }
            if (st.TargetPlanetId > 0)
            {
                return FindStationById(st.TargetPlanetId, st.TargetStationId);
            }
            PlanetData driverPlanet = null;
            try
            {
                if (GameMain.data != null && GameMain.data.galaxy != null)
                {
                    driverPlanet = GameMain.data.galaxy.PlanetById(st.PlanetId);
                }
            }
            catch
            {
                driverPlanet = null;
            }
            if (driverPlanet == null || driverPlanet.star == null)
            {
                return null;
            }
            List<StationRef> refs = new List<StationRef>(16);
            CollectSameStarStationRefs(driverPlanet.star, 0, refs);
            StationComponent fallback = null;
            for (int i = 0; i < refs.Count; i++)
            {
                StationComponent s = refs[i].Station;
                if (s == null || s.id != st.TargetStationId)
                {
                    continue;
                }
                if (!s.isStellar)
                {
                    // 旧档 planetId==0 只可能来自 2103 行星塔。
                    return s;
                }
                if (fallback == null)
                {
                    fallback = s;
                }
            }
            return fallback;
        }

        internal static StationComponent FindStationById(int planetId, int stationId)
        {
            if (stationId <= 0 || GameMain.data == null)
            {
                return null;
            }
            // 〔#4〕优先从目标星球的 factory.transport.stationPool 按局部 id 查找，以同时支持行星塔(2103)与星际塔(2104)。
            if (planetId > 0 && GameMain.data.galaxy != null)
            {
                PlanetData p = GameMain.data.galaxy.PlanetById(planetId);
                PlanetTransport pt = p != null && p.factory != null ? p.factory.transport : null;
                if (pt != null && pt.stationPool != null)
                {
                    int cursor = Math.Min(pt.stationCursor, pt.stationPool.Length);
                    if (stationId < cursor)
                    {
                        StationComponent direct = pt.stationPool[stationId];
                        if (direct != null && direct.id == stationId && !direct.isCollector && !direct.isVeinCollector
                            && !(direct.entityId > 0 && p.factory.entityPool != null && direct.entityId < p.factory.entityCursor
                                && p.factory.entityPool[direct.entityId].protoId == 2716))
                        {
                            return direct;
                        }
                    }
                    for (int i = 1; i < cursor; i++)
                    {
                        StationComponent s = pt.stationPool[i];
                        if (s != null && s.id == stationId && !s.isCollector && !s.isVeinCollector
                            && !(s.entityId > 0 && p.factory.entityPool != null && s.entityId < p.factory.entityCursor
                                && p.factory.entityPool[s.entityId].protoId == 2716))
                        {
                            return s;
                        }
                    }
                }
                return null;
            }
            if (GameMain.data.factories != null)
            {
                for (int f = 0; f < GameMain.data.factoryCount && f < GameMain.data.factories.Length; f++)
                {
                    PlanetFactory pf = GameMain.data.factories[f];
                    if (pf == null || pf.transport == null || pf.transport.stationPool == null)
                    {
                        continue;
                    }
                    StationComponent[] pool = pf.transport.stationPool;
                    int cursor = Math.Min(pf.transport.stationCursor, pool.Length);
                    for (int i = 1; i < cursor; i++)
                    {
                        StationComponent s = pool[i];
                        if (s != null && s.id == stationId && !s.isCollector && !s.isVeinCollector
                            && !(s.entityId > 0 && pf.entityPool != null && s.entityId < pf.entityCursor
                                && pf.entityPool[s.entityId].protoId == 2716))
                        {
                            return s;
                        }
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// 〔0.8.4〕给原版 EjectorComponent.localDir 提供「朝向所选物流塔」的本地方向。
        /// 原版只在 autoOrbit 找太阳帆轨道时更新 localDir；质量驱动器不依赖太阳帆，
        /// 所以必须在 InternalUpdate 前缀里手动写入，否则模型永远朝默认前方（用户反馈「不会转向」）。
        /// 返回值是**建筑本地坐标系**方向（与 EjectorComponent.localDir 同口径）。
        /// </summary>
        internal static bool TryGetAimLocalDir(PlanetFactory factory, DriverState st, out Vector3 localDir)
        {
            localDir = Vector3.forward;
            if (factory == null || factory.planet == null || st == null || st.EntityId <= 0
                || factory.entityPool == null || st.EntityId >= factory.entityCursor)
            {
                return false;
            }
            StationComponent target = null;
            if (st.TargetStationId > 0)
            {
                target = ResolveSelectedStation(st);
            }
            else if (st.LastResolvedStationId > 0)
            {
                target = FindStationById(st.LastResolvedPlanetId, st.LastResolvedStationId);
            }
            if (target == null)
            {
                return false;
            }
            int targetPlanetId = ResolveStationPlanetId(target,
                st.TargetStationId > 0 ? st.TargetPlanetId : st.LastResolvedPlanetId);
            PlanetData targetPlanet = GameMain.data != null && GameMain.data.galaxy != null && targetPlanetId > 0
                ? GameMain.data.galaxy.PlanetById(targetPlanetId) : null;
            if (targetPlanet == null)
            {
                return false;
            }
            Vector3 driverPos = factory.entityPool[st.EntityId].pos;
            Vector3 targetLocal = Vector3.zero;
            bool haveTargetPos = false;
            if (targetPlanet.factory != null && target.entityId > 0
                && target.entityId < targetPlanet.factory.entityCursor
                && targetPlanet.factory.entityPool[target.entityId].id == target.entityId)
            {
                targetLocal = targetPlanet.factory.entityPool[target.entityId].pos;
                haveTargetPos = true;
            }
            Vector3 dirPlanet;
            if (haveTargetPos && targetPlanet.id == factory.planet.id)
            {
                dirPlanet = targetLocal - driverPos;
            }
            else
            {
                // 目标星球工厂未加载时用星球中心方向，至少让发射端转向目标星球。
                VectorLF3 targetU = targetPlanet.uPosition;
                if (haveTargetPos)
                {
                    targetU += Maths.QRotateLF(targetPlanet.runtimeRotation, targetLocal);
                }
                VectorLF3 rel = targetU - factory.planet.uPosition;
                VectorLF3 local = Maths.QInvRotateLF(factory.planet.runtimeRotation, rel);
                dirPlanet = new Vector3((float)local.x, (float)local.y, (float)local.z);
            }
            if (dirPlanet.sqrMagnitude < 1e-6f)
            {
                return false;
            }
            // 原版 localDir 是相对建筑旋转的本地坐标，不是星球坐标。
            localDir = Quaternion.Inverse(factory.entityPool[st.EntityId].rot) * dirPlanet.normalized;
            return localDir.sqrMagnitude > 1e-6f;
        }

        /// <summary>2716 流体采集站复用物流站组件，但不是可接收交付的物流塔。</summary>
        private static bool IsFluidExtractorStation(StationComponent station, int hintPlanetId = 0)
        {
            if (station == null || station.entityId <= 0
                || GameMain.data == null || GameMain.data.galaxy == null)
            {
                return false;
            }
            int ownerPlanetId = ResolveStationPlanetId(station, hintPlanetId);
            if (ownerPlanetId <= 0)
            {
                return false;
            }
            PlanetData p = GameMain.data.galaxy.PlanetById(ownerPlanetId);
            return p != null && p.factory != null && p.factory.entityPool != null
                && station.entityId < p.factory.entityCursor
                && p.factory.entityPool[station.entityId].protoId == 2716;
        }

        /// <summary>
        /// 找同星系（同 star.index）的物流站（行星物流站 2103 或星际物流站 2104），要求有 itemId 的槽位
        /// 且余量 >= count；取最近的一颗。requireNet=true 时还要求该塔有减速网槽位且 count >= 1（网模式）。
        /// 跳过轨道采集器、矿脉采集器与 2716 流体采集站（它们不接收玩家交付）。
        /// </summary>
        private static StationComponent FindTargetStation(PlanetFactory factory, DriverState st, int itemId, int count, bool requireNet)
        {
            if (itemId <= 0 || count <= 0 || factory.planet == null || factory.planet.star == null)
            {
                return null;
            }
            if (GameMain.data == null || GameMain.data.galaxy == null)
            {
                return null;
            }
            // 〔0.4.1〕玩家在 2706 窗口里指定的目标优先（允许跨星球；"同星系最近塔"只作为回退）。
            // 2103 行星塔的 planetId==0，因此必须走 ResolveSelectedStation（按拥有星球局部 id 查找）。
            if (st != null && st.TargetStationId > 0)
            {
                StationComponent chosen = ResolveSelectedStation(st);
                int chosenPlanetId = chosen != null ? ResolveStationPlanetId(chosen, st.TargetPlanetId) : 0;
                if (chosen != null && chosen.id == st.TargetStationId && !chosen.isCollector && !chosen.isVeinCollector
                    && !IsFluidExtractorStation(chosen, chosenPlanetId)
                    && SlotCanAccept(chosen, itemId, count)
                    && (!requireNet || SlotHasAtLeast(chosen, MassDriverConsts.BrakeNetItemId, MassDriverConsts.BrakeNetPerShot)))
                {
                    return chosen;
                }
            }
            int starIndex = factory.planet.star.index;
            VectorLF3 origin = factory.planet.uPosition;
            int netId = requireNet ? MassDriverConsts.BrakeNetItemId : 0;
            if (requireNet && netId <= 0)
            {
                return null;
            }
            List<StationRef> candidates = new List<StationRef>(16);
            CollectSameStarStationRefs(factory.planet.star, 0, candidates);
            StationComponent best = null;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                StationComponent station = candidates[i].Station;
                PlanetData targetPlanet = candidates[i].Planet;
                if (station == null || targetPlanet == null || station.isCollector || station.isVeinCollector
                    || IsFluidExtractorStation(station, targetPlanet.id))
                {
                    continue;
                }
                if (!SlotCanAccept(station, itemId, count))
                {
                    continue;
                }
                if (requireNet && !SlotHasAtLeast(station, netId, MassDriverConsts.BrakeNetPerShot))
                {
                    continue;
                }
                if (targetPlanet.star == null || targetPlanet.star.index != starIndex)
                {
                    continue;
                }
                VectorLF3 delta = targetPlanet.uPosition - origin;
                double distance = Math.Sqrt(delta.x * delta.x + delta.y * delta.y + delta.z * delta.z);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = station;
                }
            }
            return best;
        }

        /// <summary>目标塔是否存在 itemId 槽位且库存 >= count。</summary>
        private static bool SlotHasAtLeast(StationComponent station, int itemId, int count)
        {
            if (station == null || station.storage == null || itemId <= 0)
            {
                return false;
            }
            for (int i = 0; i < station.storage.Length; i++)
            {
                StationStore slot = station.storage[i];
                if (slot.itemId == itemId && slot.count >= count)
                {
                    return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------
        // 日志节流
        // ------------------------------------------------------------------

        internal static void LogErrorThrottled(long time, string where, Exception ex)
        {
            if (time - _lastErrorLogTick < MassDriverConsts.StatusLogIntervalTicks)
            {
                return;
            }
            _lastErrorLogTick = time;
            Plugin.Log.LogError("[MassDriver] " + where + " 异常: " + ex);
        }
    }
}


