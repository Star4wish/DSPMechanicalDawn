using System;
using System.Collections.Generic;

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
        internal long LaunchTick;
        internal long ReadyTick;
        internal bool PrevFired;
        internal long LastLogTick;
        internal long LastStatusLogTick;
        internal int TargetStationId;
        internal int TargetPlanetId;
        /// <summary>本次发射给原版弹射器指定的太阳帆轨道 ID（0 = 未指定/没有可用轨道）。</summary>
        internal int OrbitId;
        /// <summary>轨道选择结果是否已打过日志（避免刷屏）。</summary>
        internal bool OrbitLogged;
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
            st.SailCount = ClampInt(e.SailCount, 0, MassDriverConsts.SailBufferMax);
            st.TargetPlanetId = e.TargetPlanetId > 0 ? e.TargetPlanetId : 0;
            st.TargetStationId = e.TargetStationId > 0 ? e.TargetStationId : 0;
            st.NetMode = e.BrakeMode != 0;
            long readyRemain = ClampInt(e.ReadyTicksRemaining, 0, MassDriverSaveConsts.MaxTicksField);
            st.ReadyTick = now + readyRemain;
            st.StallWarnedShort = false;
            st.StallWarnedLong = false;

            int bulletCount = 0;
            bool ejectorAlive = TryGetEjectorBulletCount(fs, st, out bulletCount);
            if (e.LaunchPending != 0 && e.SailCost > 0)
            {
                long elapsed = ClampInt(e.LaunchElapsedTicks, 0, MassDriverSaveConsts.MaxTicksField);
                if (ejectorAlive && bulletCount > 0)
                {
                    // 正常情况：原版 ejector 的 bulletCount=1 也由它自己的 Import 恢复了 → 继续等真发射
                    st.LaunchPending = true;
                    st.LaunchTick = now - elapsed;
                    st.SailCost = ClampInt(e.SailCost, 1, MassDriverConsts.SailPerShot);
                    st.NetTaken = e.NetTaken != 0;
                    st.NetItemId = e.NetItemId > 0 ? e.NetItemId : 0;
                    st.NetInc = e.NetInc > 0 ? e.NetInc : 0;
                }
                else if (ejectorAlive && bulletCount <= 0)
                {
                    // bulletCount 归零 = 原版真的开过火（它只在开火时自减）→ 读档后补交付，不能当"未发射"吞掉
                    st.LaunchPending = false;
                    st.SailCost = 0;
                    st.PendingDeliveryAfterLoad = st.CargoCount > 0;
                    st.NetTaken = e.NetTaken != 0;
                    st.NetItemId = e.NetItemId > 0 ? e.NetItemId : 0;
                    st.NetInc = e.NetInc > 0 ? e.NetInc : 0;
                }
                else
                {
                    // ejector 组件没了：这 1 张真帆随组件消失，把本次装填的帆按"未消耗"退回缓冲
                    st.LaunchPending = false;
                    st.SailCount = ClampInt(st.SailCount + e.SailCost, 0, MassDriverConsts.SailBufferMax);
                    st.SailCost = 0;
                }
            }
            else
            {
                st.LaunchPending = false;
                st.SailCost = 0;
            }
            st.PrevFired = ejectorAlive && fs.ejectorPool[st.EjectorId].fired;
            st.Status = ClampStatus(e.Status);
            Plugin.Log.LogInfo(
                "[MassDriver] entity=" + st.EntityId + " 读档恢复：帆=" + st.SailCount + "/" + MassDriverConsts.SailBufferMax
                + " 货物=" + MassDriverConsts.ItemName(st.CargoItemId) + " x" + st.CargoCount
                + " 目标=station " + st.TargetStationId + "@planet " + st.TargetPlanetId
                + " 模式=" + (st.NetMode ? "减速网(1帆+1网)" : "全帆(20帆)")
                + " 冷却剩余=" + readyRemain + "tick"
                + (st.LaunchPending ? (" 待发射(已等 " + ClampInt(e.LaunchElapsedTicks, 0, MassDriverSaveConsts.MaxTicksField) + "tick)") : string.Empty)
                + (st.PendingDeliveryAfterLoad ? " 待补交付（存档前已真实出膛）" : string.Empty));
        }

        private static bool TryGetEjectorBulletCount(FactorySystem fs, DriverState st, out int bulletCount)
        {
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
            if (itemId == MassDriverConsts.SolarSailItemId)
            {
                InsertSail(st, itemCount, itemInc, out remainInc, out accepted);
                return true;
            }
            InsertCargo(st, itemId, itemCount, itemInc, out remainInc, out accepted);
            return true;
        }

        private static void InsertSail(DriverState st, byte itemCount, byte itemInc, out byte remainInc, out int accepted)
        {
            remainInc = itemInc;
            accepted = 0;
            int space = MassDriverConsts.SailBufferMax - st.SailCount;
            if (space <= 0)
            {
                return;
            }
            int take = itemCount < space ? itemCount : space;
            st.SailCount += take;
            accepted = take;
            remainInc = take >= itemCount ? (byte)0 : itemInc;
            Plugin.Log.LogInfo("[MassDriver] entity=" + st.EntityId + " 帆入库 +" + take + "（" + st.SailCount + "/" + MassDriverConsts.SailBufferMax + "）");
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

        /// <summary>GameLogic.LogicFrame 后缀：每逻辑帧处理一次全部工厂。</summary>
        internal static void OnLogicFrame()
        {
            try
            {
                if (!MassDriverConfig.Enabled || GameMain.data == null)
                {
                    return;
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

            // E（真发射排障）：DevConsole/蓝图摆放的 entity.rot，其本地 Y 未必等于地表法线，
            // 而原版 InternalUpdate 用「本地坐标系里目标方向 y ∈ [5°, 60°]」判定发射窗口，
            // 坐标系歪了会导致永久 AngleLimit（direction=0/time=0，但 targetState=AngleLimit）。
            EnsureLocalFrame(factory, st, ref ej);

            // v0.4：首次 Tick 就把原版弹射器落到一条合法太阳帆轨道上。
            // 实测根因：autoOrbit=true 且 runtimeOrbitId=0 时，InternalUpdate 走
            //   if (autoOrbit && (!flag || runtimeOrbitId == 0)) { needFindNextOrbit = true; runtimeOrbitId = 0; return; }
            // 每帧 return，永不充能、永不 fired。改成固定轨道 + autoOrbit=false 后原版走正常充能/发射分支。
            if (ej.orbitId <= 0)
            {
                int autoOrbitId = ResolveOrbit(factory, 0);
                if (autoOrbitId > 0)
                {
                    ej.autoOrbit = false;
                    ej.orbitId = autoOrbitId;
                    ej.findingOrbitId = autoOrbitId;
                    ej.runtimeOrbitId = autoOrbitId;
                    if (!st.OrbitLogged)
                    {
                        st.OrbitLogged = true;
                        Plugin.Log.LogInfo(
                            "[MassDriver] entity=" + st.EntityId + " 首次 Tick 指定发射轨道 orbit=" + autoOrbitId
                            + "（autoOrbit=false，绕开原版 runtimeOrbitId=0 每帧 return 的死循环）");
                    }
                }
                else if (!ej.autoOrbit)
                {
                    ej.autoOrbit = true;
                    Plugin.Log.LogWarning("[MassDriver] entity=" + st.EntityId + " 找不到可用的太阳帆轨道，回退 autoOrbit=true（会一直等待发射窗口）");
                }
            }

            // 读档补交付：存档时那一发已经真实出膛（ejector.bulletCount 归零）但还没来得及交付
            if (st.PendingDeliveryAfterLoad)
            {
                OnLoadedDelivery(factory, st, time);
            }

            bool nowFired = ej.fired;
            // 真发射的两种证据：
            //   ① fired 上升沿（原版开火后 fired 保持约 60 tick，必须做上升沿检测）；
            //   ② 我们只写 bulletCount=1，而原版 InternalUpdate 只在**真正开火**时 bulletCount--，
            //      所以「待发射中 bulletCount 归零」= 真出膛的硬证据（防止漏检 fired 把真发射误判成超时取消）。
            bool firedByEdge = st.LaunchPending && nowFired && !st.PrevFired;
            bool firedByBullet = st.LaunchPending && ej.bulletCount <= 0;
            if (firedByEdge || firedByBullet)
            {
                OnFired(factory, st, ref ej, time, firedByBullet && !firedByEdge);
            }
            st.PrevFired = nowFired;

            // 诚实化（设计 §12.6「观察真发射」）：等得太久只打明确 warning + 状态标「等待发射窗口/发射受阻」，
            // 不清弹体、不扣帆、不伪造交付；帆与货物继续留在缓冲里等窗口，或由玩家用取回接口拿回。
            if (st.LaunchPending)
            {
                CheckLaunchStall(factory, st, ref ej, time);
            }

            if (st.LaunchPending && (time - st.LaunchTick) > MassDriverConfig.LaunchTimeoutTicks)
            {
                OnLaunchTimeout(factory, st, ref ej, time);
            }

            if (!st.LaunchPending && time >= st.ReadyTick && st.CargoCount > 0 && st.SailCount > 0)
            {
                // 具体能不能发（帆 20 / 帆 1 + 网）由 TryStartLaunch 判定并给出精确状态
                TryStartLaunch(factory, st, ref ej, time);
            }

            if ((time - st.LastLogTick) >= MassDriverConsts.StatusLogIntervalTicks
                && (st.SailCount > 0 || st.CargoCount > 0 || st.LaunchPending))
            {
                st.LastLogTick = time;
                Plugin.Log.LogInfo(
                    "[MassDriver] entity=" + st.EntityId + " 状态=" + st.Status
                    + " 帆=" + st.SailCount + "/" + MassDriverConsts.SailBufferMax
                    + " 货物=" + MassDriverConsts.ItemName(st.CargoItemId) + " x" + st.CargoCount
                    + " 上次模式=" + (st.NetMode ? "减速网(1帆+1网)" : "全帆(20帆)")
                    + " 轨道=" + st.OrbitId
                    + (st.LaunchPending ? (" 本次成本=帆" + st.SailCost + (st.NetTaken ? "+网1" : string.Empty)) : string.Empty)
                    + " 下次可发tick=" + st.ReadyTick
                    + (st.LaunchPending ? (" 发射中(" + (time - st.LaunchTick) + "tick)") : string.Empty));
            }
        }

        /// <summary>
        /// 发射判定（规格 §12.3 判定顺序的简化版）：
        ///   1) 找能收货物的同星系 ILS；若网模式可用（帆≥1 且有减速网）优先网模式（1 帆 + 1 网）；
        ///   2) 否则要求帆≥20 走帆模式；
        ///   3) 都不满足时只更新状态码（不扣料、不清货）。
        /// </summary>
        private static void TryStartLaunch(PlanetFactory factory, DriverState st, ref EjectorComponent ej, long time)
        {
            int netId = MassDriverConsts.BrakeNetItemId;
            bool netModePossible = MassDriverConfig.EnableBrakeNet && netId > 0 && st.SailCount >= MassDriverConsts.SailPerShotNetMode;

            StationComponent target = null;
            bool useNet = false;
            if (netModePossible)
            {
                target = FindTargetStation(factory, st, st.CargoItemId, st.CargoCount, true);
                useNet = target != null;
            }
            if (target == null && st.SailCount >= MassDriverConsts.SailPerShot)
            {
                target = FindTargetStation(factory, st, st.CargoItemId, st.CargoCount, false);
                useNet = false;
            }
            if (target == null)
            {
                // 区分失败原因，便于玩家排查（都不扣料）
                StationComponent anyCargoTarget = FindTargetStation(factory, st, st.CargoItemId, st.CargoCount, false);
                if (anyCargoTarget == null)
                {
                    SetStatus(st, MassDriverStatus.TargetMissing, time,
                        "[MassDriver] entity=" + st.EntityId + " 无可用目标：需要同星系 ILS 且为 " + MassDriverConsts.ItemName(st.CargoItemId)
                        + " 预留空槽（余量>=" + st.CargoCount + "）");
                }
                else if (netModePossible && st.SailCount < MassDriverConsts.SailPerShot)
                {
                    SetStatus(st, MassDriverStatus.NoNet, time,
                        "[MassDriver] entity=" + st.EntityId + " 目标塔 station " + anyCargoTarget.id + " 没有可用减速网"
                        + "（" + MassDriverConsts.ItemName(netId) + " count>=1），帆也不足 " + MassDriverConsts.SailPerShot
                        + "（当前 " + st.SailCount + "）→ 无法发射。请给目标塔补减速网，或喂满 20 帆");
                }
                else
                {
                    SetStatus(st, MassDriverStatus.WaitSail, time,
                        "[MassDriver] entity=" + st.EntityId + " 帆不足：需要 " + MassDriverConsts.SailPerShot + " 张太阳帆"
                        + (MassDriverConfig.EnableBrakeNet && netId > 0 ? "（或用 1 帆 + 目标塔 1 张减速网）" : string.Empty)
                        + "，当前 " + st.SailCount);
                }
                return;
            }

            // 网模式：先取网再开火（规格建议；这样网在发射期间被玩家搬走也不会导致"打了没减速网"）
            int takenNetInc = 0;
            if (useNet)
            {
                int takeId = netId;
                int takeCount = MassDriverConsts.BrakeNetPerShot;
                target.TakeItem(ref takeId, ref takeCount, out takenNetInc);
                if (takeId != netId || takeCount != MassDriverConsts.BrakeNetPerShot)
                {
                    // 竞态：网在判定后被拿走 → 本次不发，帆不动
                    SetStatus(st, MassDriverStatus.NoNet, time,
                        "[MassDriver] entity=" + st.EntityId + " 目标塔 station " + target.id + " 的减速网在发射前被取走，本次取消");
                    return;
                }
            }

            int sailCost = useNet ? MassDriverConsts.SailPerShotNetMode : MassDriverConsts.SailPerShot;
            st.SailCost = sailCost;
            st.NetMode = useNet;
            st.NetTaken = useNet;
            st.NetItemId = useNet ? netId : 0;
            st.NetInc = useNet ? takenNetInc : 0;
            st.TargetStationId = target.id;
            st.TargetPlanetId = target.planetId;
            st.SailCount -= sailCost;
            st.LaunchPending = true;
            st.LaunchTick = time;
            st.StallWarnedShort = false;
            st.StallWarnedLong = false;
            st.PendingDeliveryAfterLoad = false;
            st.Status = MassDriverStatus.Launching;
            // 只喂 1 张真帆给原版弹射器；其余 19 张是我们的推进剂（已在上面扣除）
            ej.bulletCount = 1;
            ej.bulletInc = 0;
            ej.time = 0;
            ej.direction = 0;

            // v0.4：给原版弹射器指定一个合法太阳帆轨道。
            // 实测 autoOrbit 的自动找轨道窗口太窄（每 30 tick 才试一次，且角度一旦出窗就 runtimeOrbitId=0），
            // 2706 会永久卡在 runtimeOrbitId=0 / 不充能。固定轨道后原版等窗口出现就会正常充能 firing。
            int orbit = ResolveOrbit(factory, ej.orbitId);
            st.OrbitId = orbit;
            if (orbit > 0)
            {
                ej.autoOrbit = false;
                ej.orbitId = orbit;
                ej.findingOrbitId = orbit;
                ej.runtimeOrbitId = orbit;
                if (!st.OrbitLogged)
                {
                    st.OrbitLogged = true;
                    Plugin.Log.LogInfo(
                        "[MassDriver] entity=" + st.EntityId + " 指定发射轨道 orbit=" + orbit
                        + "（autoOrbit=false，避免原版每 30 tick 重置 runtimeOrbitId 导致永不充能）");
                }
            }
            else if (!st.OrbitLogged)
            {
                st.OrbitLogged = true;
                Plugin.Log.LogWarning(
                    "[MassDriver] entity=" + st.EntityId + " 没有可用的太阳帆轨道（swarm 里没有 enabled 轨道且新建失败），本次发射会一直等窗口/超时取消");
            }

            Plugin.Log.LogInfo(
                "[MassDriver] entity=" + st.EntityId + " 装填 1 帆待发：模式=" + (useNet ? "减速网(1帆+1网)" : "全帆(20帆)")
                + " 货物=" + MassDriverConsts.ItemName(st.CargoItemId) + " x" + st.CargoCount
                + " 目标=station " + target.id + "@planet " + target.planetId
                + (useNet ? " 已从目标塔取网 1 张" : string.Empty)
                + " 剩余帆=" + st.SailCount);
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

        /// <summary>
        /// 诚实化（替代 v0.4 的「机械兜底假发射」）：等过 180 / 1800 tick 仍没观测到真发射时，
        /// 只打明确 warning + 把状态标为「等待发射窗口/发射受阻」；不扣帆、不交付、不清弹体。
        /// 帆与货物继续留在缓冲里等窗口，或由玩家通过取回接口（PickFrom / devcmd `pick`）拿回。
        /// </summary>
        private static void CheckLaunchStall(PlanetFactory factory, DriverState st, ref EjectorComponent ej, long time)
        {
            long elapsed = time - st.LaunchTick;
            bool shortStall = !st.StallWarnedShort
                && elapsed >= MassDriverConsts.LaunchFallbackTicks
                && ej.direction == 0
                && ej.time <= 0;
            bool longStall = !st.StallWarnedLong && elapsed >= MassDriverConsts.LaunchLongFallbackTicks;
            if (!shortStall && !longStall)
            {
                return;
            }
            st.StallWarnedShort |= shortStall;
            st.StallWarnedLong |= longStall;
            float power = GetPower(factory, ref ej);
            st.Status = MassDriverStatus.LaunchBlocked;
            string reason = shortStall
                ? (power < 0.1f ? "未开始充能（当前供电不足）" : "未开始充能（发射窗口/仰角/轨道条件不满足）")
                : "长时间未出膛";
            Plugin.Log.LogWarning(
                "[MassDriver] entity=" + st.EntityId + " 装填后 " + elapsed + " tick 仍未观测到真实发射（" + reason + "）："
                + "保持等待，不扣帆、不伪造交付。power=" + power.ToString("F2")
                + " 轨道=" + st.OrbitId + " direction=" + ej.direction + " time=" + ej.time + "/" + ej.chargeSpend
                + " targetState=" + ej.targetState
                + "；帆=" + st.SailCount + " 货物=" + MassDriverConsts.ItemName(st.CargoItemId) + " x" + st.CargoCount
                + " 仍保留在缓冲（可用分拣器回抽或 devcmd `pick <entityId>` 取回；超时 "
                + MassDriverConfig.LaunchTimeoutTicks + " tick 会取消并全额退帆）");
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
            StationComponent station = FindStationById(st.TargetPlanetId, st.TargetStationId);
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

        private static int DeliverCargo(PlanetFactory factory, DriverState st)
        {
            if (st.CargoItemId <= 0 || st.CargoCount <= 0)
            {
                return 0;
            }
            StationComponent target = FindStationById(st.TargetPlanetId, st.TargetStationId);
            int added = 0;
            if (target != null && SlotCanAccept(target, st.CargoItemId, st.CargoCount))
            {
                // 〔0.4.1〕同星球：生成飞行包裹（抛物飞向塔、落点入库）；跨星球/关闭动画时走即时交付。
                if (MassDriverFlight.TryDeliver(factory, st, target))
                {
                    added = st.CargoCount;
                }
                else
                {
                    added = target.AddItem(st.CargoItemId, st.CargoCount, st.CargoInc);
                }
            }
            if (added <= 0 && !st.NetMode)
            {
                // 帆模式才允许"换一个塔交付"；网模式下网是在原目标塔扣的，换塔会让减速网与货物错位
                StationComponent fallback = FindTargetStation(factory, st, st.CargoItemId, st.CargoCount, false);
                if (fallback != null && (target == null || fallback.id != target.id))
                {
                    target = fallback;
                    if (SlotCanAccept(target, st.CargoItemId, st.CargoCount))
                    {
                        added = target.AddItem(st.CargoItemId, st.CargoCount, st.CargoInc);
                    }
                }
            }
            if (added <= 0)
            {
                Plugin.Log.LogWarning(
                    "[MassDriver] entity=" + st.EntityId + " 发射后交付失败，货物保留 " + MassDriverConsts.ItemName(st.CargoItemId) + " x" + st.CargoCount
                    + "（目标站可能已被拆/改配置）");
                return 0;
            }
            st.TargetStationId = target.id;
            st.TargetPlanetId = target.planetId;
            st.CargoCount -= added;
            st.CargoInc = 0;
            if (st.CargoCount <= 0)
            {
                st.CargoItemId = 0;
            }
            try
            {
                // 让物流塔的物流逻辑立刻看到新库存（规格 §12.5 交付后刷新，待实机验证是否必要）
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

        private static StationComponent FindStationById(int planetId, int stationId)
        {
            if (stationId <= 0 || GameMain.data == null || GameMain.data.galacticTransport == null)
            {
                return null;
            }
            GalacticTransport gt = GameMain.data.galacticTransport;
            if (gt.stationPool == null || stationId >= gt.stationCursor)
            {
                return null;
            }
            StationComponent station = gt.stationPool[stationId];
            if (station == null || station.id != stationId || !station.isStellar)
            {
                return null;
            }
            if (planetId > 0 && station.planetId != planetId)
            {
                return null;
            }
            return station;
        }

        /// <summary>
        /// 找同星系（同 star.index）的星际物流塔，要求有 itemId 的槽位且余量 >= count；取最近的一颗。
        /// requireNet=true 时还要求该塔有减速网槽位且 count >= 1（网模式）。
        /// 跳过轨道采集器（isCollector，它们不接收玩家交付）。
        /// </summary>
        private static StationComponent FindTargetStation(PlanetFactory factory, DriverState st, int itemId, int count, bool requireNet)
        {
            if (itemId <= 0 || count <= 0 || factory.planet == null || factory.planet.star == null)
            {
                return null;
            }
            if (GameMain.data == null || GameMain.data.galacticTransport == null || GameMain.data.galaxy == null)
            {
                return null;
            }
            GalacticTransport gt = GameMain.data.galacticTransport;
            if (gt.stationPool == null)
            {
                return null;
            }
            // 〔0.4.1〕玩家在 2706 窗口里指定的目标优先（允许跨星球；"同星系最近塔"只作为回退）。
            if (st != null && st.TargetStationId > 0 && st.TargetStationId < gt.stationCursor)
            {
                StationComponent chosen = gt.stationPool[st.TargetStationId];
                if (chosen != null && chosen.id == st.TargetStationId && chosen.isStellar && !chosen.isCollector
                    && SlotCanAccept(chosen, itemId, count)
                    && (!requireNet || SlotHasAtLeast(chosen, MassDriverConsts.BrakeNetItemId, MassDriverConsts.BrakeNetPerShot)))
                {
                    return chosen;
                }
            }
            GalaxyData galaxy = GameMain.data.galaxy;
            int starIndex = factory.planet.star.index;
            VectorLF3 origin = factory.planet.uPosition;
            int netId = requireNet ? MassDriverConsts.BrakeNetItemId : 0;
            if (requireNet && netId <= 0)
            {
                return null;
            }
            StationComponent best = null;
            double bestDistance = double.MaxValue;
            for (int i = 1; i < gt.stationCursor; i++)
            {
                StationComponent station = gt.stationPool[i];
                if (station == null || station.id != i || !station.isStellar || station.isCollector)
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
                PlanetData targetPlanet = galaxy.PlanetById(station.planetId);
                if (targetPlanet == null || targetPlanet.star == null || targetPlanet.star.index != starIndex)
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
