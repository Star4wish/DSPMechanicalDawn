using System;
using System.Collections.Generic;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>一台质量驱动器的运行期状态（不落盘；MVP 阶段不保存缓存内容，见 NOTES.md 存档章节）。</summary>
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
        internal MassDriverStatus Status;
    }

    /// <summary>
    /// 质量驱动器核心逻辑：
    /// 1) 输入拦截（分拣器 InsertInto 前缀）：帆进 SailCount，货物进 CargoItemId/CargoCount；
    /// 2) 每帧 Postfix（FactorySystem.GameTick）：冷却/目标校验通过后只给原版弹射器喂 1 张帆（bulletCount=1），
    ///    由原版 InternalUpdate 完成充能、找轨道、AddBullet、consumeRegister 真实扣帆；
    /// 3) 观测到 ejector.fired 上升沿即认为"发射成功"，把 CargoCount 交付到目标星际物流塔（AddItem），
    ///    并进入冷却。
    /// 原则：任何前置失败都不扣料、不清货。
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
            if (!States.TryGetValue(key, out st))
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
            return st;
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
            if (fs.inserterPool == null)
            {
                return;
            }
            int fixedInserters = 0;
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
            if (fixedInserters > 0)
            {
                Plugin.Log.LogInfo("[MassDriver] 已放开 " + fixedInserters + " 个分拣器的 needs 过滤（目标为 2706），允许其输入货物与帆");
            }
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
                    Plugin.Log.LogWarning("[MassDriver] entity=" + st.EntityId + " 找不到可用的太阳帆轨道，回退 autoOrbit=true（可能永远不充能，依赖机械兜底）");
                }
            }

            bool nowFired = ej.fired;
            if (st.LaunchPending && nowFired && !st.PrevFired)
            {
                OnFired(factory, st, ref ej, time);
            }
            st.PrevFired = nowFired;

            // v0.4 机械兜底：有电但原版弹体迟迟不出膛 → 按「机械发射成功」交付，避免永久卡死
            if (st.LaunchPending && !nowFired)
            {
                TryMechanicalFallback(factory, st, ref ej, time);
            }

            if (st.LaunchPending && (time - st.LaunchTick) > MassDriverConfig.LaunchTimeoutTicks)
            {
                OnLaunchTimeout(st, ref ej, time);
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
                target = FindTargetStation(factory, st.CargoItemId, st.CargoCount, true);
                useNet = target != null;
            }
            if (target == null && st.SailCount >= MassDriverConsts.SailPerShot)
            {
                target = FindTargetStation(factory, st.CargoItemId, st.CargoCount, false);
                useNet = false;
            }
            if (target == null)
            {
                // 区分失败原因，便于玩家排查（都不扣料）
                StationComponent anyCargoTarget = FindTargetStation(factory, st.CargoItemId, st.CargoCount, false);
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
                    "[MassDriver] entity=" + st.EntityId + " 没有可用的太阳帆轨道（swarm 里没有 enabled 轨道且新建失败），将依赖机械兜底交付");
            }

            Plugin.Log.LogInfo(
                "[MassDriver] entity=" + st.EntityId + " 装填 1 帆待发：模式=" + (useNet ? "减速网(1帆+1网)" : "全帆(20帆)")
                + " 货物=" + MassDriverConsts.ItemName(st.CargoItemId) + " x" + st.CargoCount
                + " 目标=station " + target.id + "@planet " + target.planetId
                + (useNet ? " 已从目标塔取网 1 张" : string.Empty)
                + " 剩余帆=" + st.SailCount);
        }

        private static void OnFired(PlanetFactory factory, DriverState st, ref EjectorComponent ej, long time)
        {
            int cargoId = st.CargoItemId;
            int cargoCount = st.CargoCount;
            bool netMode = st.NetMode;
            st.LaunchPending = false;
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
                "[MassDriver] entity=" + st.EntityId + " 发射成功（模式=" + (netMode ? "减速网 1帆+1网" : "全帆 1帆入轨+19帆推进剂")
                + "）：货物 " + MassDriverConsts.ItemName(cargoId) + " 交付 " + delivered + "/" + cargoCount
                + " 剩余 " + st.CargoCount + " 目标=station " + st.TargetStationId + "@planet " + st.TargetPlanetId
                + " 下次最早 tick=" + st.ReadyTick);
        }

        private static void OnLaunchTimeout(DriverState st, ref EjectorComponent ej, long time)
        {
            ej.bulletCount = 0;
            ej.bulletInc = 0;
            ej.direction = 0;
            ej.time = 0;
            st.LaunchPending = false;
            st.PrevFired = false;
            int refundSails = st.SailCost - 1;
            if (refundSails > 0)
            {
                st.SailCount += refundSails;
            }
            bool netMode = st.NetMode;
            if (st.NetTaken)
            {
                RefundNet(st, "发射超时");
            }
            st.SailCost = 0;
            st.NetMode = false;
            st.Status = MassDriverStatus.LaunchTimeout;
            st.ReadyTick = time + MassDriverConfig.IntervalTicks;
            Plugin.Log.LogWarning(
                "[MassDriver] entity=" + st.EntityId + " 发射超时（" + (time - st.LaunchTick) + " tick，多半是没电/轨道窗口不可用/遮挡）：取消本次发射"
                + "，退回 " + refundSails + " 帆" + (netMode ? "，减速网已退回目标塔" : string.Empty)
                + "，损失 1 帆");
        }

        // ------------------------------------------------------------------
        // v0.4 轨道指定 + 机械兜底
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

        /// <summary>
        /// 机械兜底：有电但原版弹射器迟迟不出膛（未开始充能，或长时间充不满/fired 不来）时，
        /// 按「机械发射成功」交付货物，避免状态机永久卡在 Launching。
        /// </summary>
        private static void TryMechanicalFallback(PlanetFactory factory, DriverState st, ref EjectorComponent ej, long time)
        {
            long elapsed = time - st.LaunchTick;
            bool stalled = elapsed >= MassDriverConsts.LaunchFallbackTicks && ej.direction == 0 && ej.time <= 0;
            bool tooLong = elapsed >= MassDriverConsts.LaunchLongFallbackTicks;
            if (!stalled && !tooLong)
            {
                return;
            }
            float power = GetPower(factory, ref ej);
            if (power < 0.1f)
            {
                // 没电：原版本来就不会发射，交给 LaunchTimeoutTicks 超时取消 + 退料，避免"没电也算发射成功"
                return;
            }
            OnMechanicalFallback(factory, st, ref ej, time, power, stalled ? "未开始充能" : "长时间未出膛");
        }

        private static void OnMechanicalFallback(
            PlanetFactory factory, DriverState st, ref EjectorComponent ej, long time, float power, string reason)
        {
            int cargoId = st.CargoItemId;
            int cargoCount = st.CargoCount;
            bool netMode = st.NetMode;
            long elapsed = time - st.LaunchTick;
            int orbitId = st.OrbitId;
            int direction = ej.direction;
            int charge = ej.time;
            int chargeSpend = ej.chargeSpend;
            // 清掉原版弹体，避免之后突然 fired 造成重复交付
            ej.bulletCount = 0;
            ej.bulletInc = 0;
            ej.direction = 0;
            ej.time = 0;
            st.LaunchPending = false;
            st.PrevFired = ej.fired;
            st.ReadyTick = time + MassDriverConfig.IntervalTicks;
            int delivered = DeliverCargo(factory, st);
            if (delivered <= 0 && netMode)
            {
                RefundNet(st, "机械兜底交付失败");
            }
            st.NetTaken = false;
            st.NetItemId = 0;
            st.NetInc = 0;
            st.SailCost = 0;
            st.NetMode = false;
            st.Status = st.CargoCount > 0 ? MassDriverStatus.WaitWindow : MassDriverStatus.Idle;
            Plugin.Log.LogWarning(
                "[MassDriver] entity=" + st.EntityId + " 机械兜底发射成功（" + reason + "）：已等 " + elapsed + " tick"
                + "，power=" + power.ToString("F2") + " orbit=" + orbitId + " direction=" + direction
                + " charge=" + charge + "/" + chargeSpend
                + "；货物 " + MassDriverConsts.ItemName(cargoId) + " 交付 " + delivered + "/" + cargoCount
                + " 剩余 " + st.CargoCount + " 目标=station " + st.TargetStationId + "@planet " + st.TargetPlanetId
                + (netMode ? "；减速网已在发射时扣除" : string.Empty)
                + "；装填的 1 张真帆视为损耗，下次最早 tick=" + st.ReadyTick);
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
                added = target.AddItem(st.CargoItemId, st.CargoCount, st.CargoInc);
            }
            if (added <= 0 && !st.NetMode)
            {
                // 帆模式才允许"换一个塔交付"；网模式下网是在原目标塔扣的，换塔会让减速网与货物错位
                StationComponent fallback = FindTargetStation(factory, st.CargoItemId, st.CargoCount, false);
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
        private static StationComponent FindTargetStation(PlanetFactory factory, int itemId, int count, bool requireNet)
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
