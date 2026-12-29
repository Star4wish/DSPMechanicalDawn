using System;
using UnityEngine;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕航行状态机（报告 §4.3 的 L0–L2 + 到达段）。
    ///
    /// 阶段：
    ///   L0 Charging：玩家在建筑触发距离内点「弹射」→ 建筑播炮口充能动画（借用 EjectorComponent.fired/direction）→
    ///                蓄能结束（默认 3.0 s 固定）后再次校验玩家仍在范围内，否则中止（撤掉蓄能，目标保留）。
    ///   L1 Takeoff ：把玩家送到建筑所在地表法线方向上方 1,400 u（> 原版 1,000 u 离站阈值），
    ///                给一个径向初速、movementState=Sail、warpState>0；
    ///                下一帧 UniverseGameTick.DetermineLocalPlanet 看到 warping=true → nearestPlanet=null → LeavePlanet()，
    ///                引擎自己把玩家从行星摘下来（报告 §2.4 核心捷径，不需要我们调 LeavePlanet）。
    ///   L2 Cruise  ：每帧在 PlayerController.GameTick 的 Postfix（原版积分/UpdatePhysicsDirect 都跑完之后）
    ///                覆写 uPosition = 帧起点 + 目标方向 × 160,000/60，uVelocity = 方向 × 160,000；
    ///                warpCommand 恒 false（原版"接近行星自动结束"分支因此不可达）、warpSpeedControl 恒 1、
    ///                warpState 由 UpdateEnvironment Postfix 锁 1（视觉为原版曲速隧道）。
    ///                同帧执行 E1 能量注资（报告 §2.8：UseWarpEnergy 结算之后）。
    ///   Arriving   ：距目标表面 &lt; 8,000 u 时交还原版降速：uVelocity 置 50、播 warp-end、warpState 由原版
    ///                UpdateEnvironment 以 4.0/s 自然衰减（≈0.25 s）；衰减到 0 后结束、原版接管。
    ///
    /// ⚠ 实现要点（实机前必读）：原版"接近目标行星自动结束曲速"的分支（full.cs:136346-136370）
    /// 位于 `if (player.mecha.thrusterLevel &gt;= 3)` 块内；本特性的主要使用者恰恰是**未解锁曲速（thrusterLevel &lt; 3）**
    /// 的玩家，原版还会在该分支外每帧把 warpCommand 强制置 false。因此到达段不能指望原版分支自己触发，
    /// 而是由 MOD 在同样的 8,000 u 阈值处**复刻原版退出动作**（warpCommand=false + uVelocity=前进×50 +
    /// warp-end 音效 + 让 warpState 按原版速率衰减）。解锁曲速后的玩家也走同一条 MOD 路径，行为一致。
    /// </summary>
    internal static class SlingshotVoyage
    {
        // ------------------------------------------------------------------ 航行状态
        internal static VoyagePhase Phase = VoyagePhase.None;

        /// <summary>目标行星 ID。</summary>
        internal static int TargetPlanetId;

        /// <summary>发射建筑所在星球/实体（蓄能与弹射阶段需要）。</summary>
        internal static int SourcePlanetId;
        internal static int SourceEntityId;

        /// <summary>本阶段开始 tick（GameMain.gameTick）。</summary>
        internal static long PhaseStartTick;

        /// <summary>蓄能 tick 数（开始蓄能时固定，避免中途改配置导致时序漂移）。</summary>
        private static long _chargeTicks;

        /// <summary>本帧开始时的 uPosition（巡航位置覆写的基准）。</summary>
        private static VectorLF3 _frameStartUPos;

        /// <summary>上一帧处理过的 gameTick（防止同一 tick 被重复应用）。</summary>
        private static long _lastProcessedTick = -1L;

        /// <summary>日志节流。</summary>
        private static long _lastLogTick;

        internal static bool IsCharging
        {
            get { return Phase == VoyagePhase.Charging; }
        }

        /// <summary>本次蓄能总 tick 数（蓄能开始时固定；UI/守卫进度显示用）。</summary>
        internal static long ChargeTicksTotal
        {
            get { return IsCharging && _chargeTicks > 0 ? _chargeTicks : SlingshotConsts.ChargeTicks; }
        }

        /// <summary>是否处于"已离开星球、正在弧线飞行"的阶段（Takeoff/Cruise/Arriving）。</summary>
        internal static bool IsActive
        {
            get { return Phase == VoyagePhase.Takeoff || Phase == VoyagePhase.Cruise || Phase == VoyagePhase.Arriving; }
        }

        /// <summary>是否已经占用了唯一的一次航行（蓄能中也算）。</summary>
        internal static bool Occupied
        {
            get { return Phase != VoyagePhase.None && Phase != VoyagePhase.Done; }
        }

        internal static bool WarpKeyBlocked
        {
            get { return IsActive; }
        }

        internal static PlanetData TargetPlanet
        {
            get { return SlingshotBuildingCore.PlanetById(TargetPlanetId); }
        }

        /// <summary>当前航行对应的建筑状态（若实体仍在）。</summary>
        internal static SlingshotBuildingState SourceState()
        {
            if (SourcePlanetId <= 0 || SourceEntityId <= 0)
            {
                return null;
            }
            PlanetFactory factory = FindFactory(SourcePlanetId);
            SlingshotBuildingState st;
            if (factory != null && SlingshotBuildingCore.TryGetState(factory, SourceEntityId, out st))
            {
                return st;
            }
            return null;
        }

        // ------------------------------------------------------------------ 发射入口（UI / DevConsole 共用）

        /// <summary>
        /// 尝试开始蓄能发射。返回 false 时 <paramref name="message"/> 是给玩家看的原因。
        /// 所有校验都在这里做：总开关、建筑存在、目标合法（存在且不是弹弓所在星球；同星系/跨星系均可）、玩家在行星表面、
        /// 玩家在触发距离内、机甲核心能量上限 ≥ 2.56×10^8（E1 门槛）。
        /// </summary>
        internal static bool TryStartCharge(PlanetFactory factory, SlingshotBuildingState st, out string message)
        {
            message = string.Empty;
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    message = "引力弹弓功能已在配置中关闭";
                    return false;
                }
                if (factory == null || factory.planet == null || st == null)
                {
                    message = "建筑不可用";
                    return false;
                }
                if (Occupied)
                {
                    message = IsCharging ? "引力弹弓正在蓄能" : "正在引力弹弓航行中";
                    return false;
                }
                if (!SlingshotBuildingCore.EntityAlive(factory, st.EntityId))
                {
                    message = "建筑已失效";
                    return false;
                }
                Player player = GameMain.mainPlayer;
                if (player == null || !player.isAlive)
                {
                    message = "机甲状态异常";
                    return false;
                }
                if (GameMain.localPlanet == null || GameMain.localPlanet.id != factory.planet.id)
                {
                    message = "必须站在引力弹弓所在星球的地表才能发射";
                    return false;
                }
                if (player.sailing || player.warping)
                {
                    message = "请先降落回地表再发射";
                    return false;
                }
                string reason;
                if (!SlingshotBuildingCore.IsTargetValid(st.TargetPlanetId, factory.planet.id, out reason))
                {
                    SlingshotBuildingCore.SetStatus(st, SlingshotStatus.TargetInvalid);
                    message = reason;
                    return false;
                }
                double distance;
                if (!SlingshotBuildingCore.IsPlayerNearBuilding(factory, st.EntityId, player, out distance))
                {
                    SlingshotBuildingCore.SetStatus(st, SlingshotStatus.NotNear);
                    message = "请站在引力弹弓 " + SlingshotConfig.TriggerMeters.ToString("0.#") + " m 范围内再发射";
                    return false;
                }
                double cap = player.mecha != null ? player.mecha.coreEnergyCap : 0.0;
                if (cap + SlingshotConsts.EnergyCapTolerance < SlingshotConsts.EnergyCapRequired)
                {
                    SlingshotBuildingCore.SetStatus(st, SlingshotStatus.LowEnergy);
                    message = "机甲核心能量上限不足（需研究「机甲核心 Ⅱ」后达到 "
                        + (SlingshotConsts.EnergyCapRequired / 1e8).ToString("0.##") + "×10⁸）";
                    return false;
                }

                // 〔0.12.0 · issue#3〕能耗预检：电网**发电能力 ≥ E/蓄能时长(3s)** 或 **储能池 ≥ E**
                // （满足其一即可）；都不足则拒绝发射（不进入蓄能），并给出所需功率/当前发电/所需储能/当前储能。
                SlingshotEnergyQuote energyQuote;
                string energyMessage;
                if (!SlingshotEnergy.TryQuote(factory, st, out energyQuote, out energyMessage))
                {
                    Plugin.Log.LogInfo("[Slingshot] 发射被能耗校验拒绝：" + energyMessage);
                    message = energyMessage;
                    return false;
                }

                // ---- 通过校验：进入 L0 蓄能
                // 〔0.12.0〕蓄能时长固定（SlingshotChargeSeconds 默认 3.0s），不再随距离延长；
                // 蓄能期所需功率 = 总能耗 E / 蓄能时长（由 SlingshotEnergy.TryBegin 写进 consumer）。
                long plannedChargeTicks = SlingshotConsts.ChargeTicks;
                if (plannedChargeTicks < 1L)
                {
                    plannedChargeTicks = 1L;
                }
                // 捕获当前会话（GameData/Player），供跨档守卫识别"会话内读入其它存档"（issue#2）
                SlingshotSessionGuard.Capture();
                Phase = VoyagePhase.Charging;
                PhaseStartTick = SlingshotBuildingCore.CurrentTick;
                _chargeTicks = plannedChargeTicks;
                TargetPlanetId = st.TargetPlanetId;
                SourcePlanetId = factory.planet.id;
                SourceEntityId = st.EntityId;
                SlingshotBuildingCore.SetStatus(st, SlingshotStatus.Charging);
                BeginChargeAnimation(factory, st);
                // 〔0.12.0〕开始真实扣电：consumer work/idle 改为 E/蓄能时长 对应的每 tick 功率，
                // 由原版 PowerSystem 在 3 s 蓄能期内逐 tick 真实结算（= 支付整段航程能耗 E）。
                if (!SlingshotEnergy.TryBegin(factory, st, energyQuote, out energyMessage))
                {
                    Abort("能耗启动失败：" + energyMessage, false);
                    Plugin.Log.LogInfo("[Slingshot] 发射被能耗启动拒绝：" + energyMessage);
                    message = energyMessage;
                    return false;
                }
                Plugin.Log.LogInfo("[Slingshot] 开始蓄能：planet=" + SourcePlanetId + " entity=" + SourceEntityId
                    + " target=" + TargetPlanetId + "（" + SlingshotBuildingCore.PlanetName(TargetPlanetId)
                    + "）chargeTicks=" + _chargeTicks
                    + "（" + (_chargeTicks / (double)SlingshotConsts.TicksPerSecond).ToString("0.#") + "s）"
                    + " speed=" + SlingshotConsts.CruiseSpeedU.ToString("0") + "u/s"
                    + " distanceToPlayer=" + distance.ToString("0.00") + "m"
                    + (energyQuote.Valid
                        ? (" 能耗=" + SlingshotEnergy.FormatEnergy(energyQuote.TotalJ)
                            + "（" + SlingshotEnergy.FormatPowerGW(SlingshotConfig.PowerGW)
                            + " × " + energyQuote.EtaSeconds.ToString("0") + "s）")
                        : " 能耗=关闭"));
                UIRealtimeTip.PopupAhead("引力弹弓充能中（约 "
                    + (_chargeTicks / (double)SlingshotConsts.TicksPerSecond).ToString("0") + " s）……");
                message = "引力弹弓充能中";
                return true;
            }
            catch (Exception ex)
            {
                message = "发射失败（内部异常）";
                Plugin.Log.LogError("[Slingshot] TryStartCharge 异常（已隔离）: " + ex);
                Abort("发射入口异常", false);
                return false;
            }
        }

        /// <summary>蓄能开始时让炮口进入充能姿态（借用原版 EjectorComponent 的 direction/time 动画通道）。</summary>
        private static void BeginChargeAnimation(PlanetFactory factory, SlingshotBuildingState st)
        {
            try
            {
                FactorySystem fs = factory.factorySystem;
                if (fs == null || fs.ejectorPool == null || st.EjectorId <= 0 || st.EjectorId >= fs.ejectorPool.Length)
                {
                    return;
                }
                ref EjectorComponent ej = ref fs.ejectorPool[st.EjectorId];
                if (ej.id != st.EjectorId)
                {
                    return;
                }
                if (ej.chargeSpend > 0)
                {
                    ej.direction = 1;
                    ej.time = 0;
                }
                ej.fired = false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 蓄能动画初始化失败（已隔离）：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 帧回调（由 SlingshotPatches 调用）

        /// <summary>PlayerMove_Sail.GameTick 的 Prefix：阶段推进 + 记录本帧起点。</summary>
        internal static void OnSailPrefix(PlayerMove_Sail action)
        {
            if (action == null || action.player == null)
            {
                return;
            }
            Player player = action.player;
            long tick = SlingshotBuildingCore.CurrentTick;
            try
            {
                // 〔0.12.0 · issue#2 回滚〕跨档守卫：会话已切换（会话内读入其它存档/新游戏）
                // → 静默清空本 MOD 航行状态，绝不触碰新玩家的位置/速度/曲速。
                if (SlingshotSessionGuard.TryClearIfStale())
                {
                    return;
                }
                switch (Phase)
                {
                    case VoyagePhase.Charging:
                        TickCharging(action, player);
                        break;
                    case VoyagePhase.Takeoff:
                    case VoyagePhase.Cruise:
                        // L2 巡航：只记录起点并锁控制；位置覆写在 PlayerController.GameTick Postfix。
                        _frameStartUPos = player.uPosition;
                        player.warpCommand = false;
                        action.warpSpeedControl = 1.0;
                        player.movementState = EMovementState.Sail;
                        break;
                    case VoyagePhase.Arriving:
                        // 到达段完全交还原版：不覆写位置/速度/旋速，只做状态监控。
                        break;
                }
                // 转向锁：弹射/巡航/到达段每 tick 清零转向输入并把镜头/机甲朝向钉在目标方向（0.9.1）。
                if (Phase == VoyagePhase.Takeoff || Phase == VoyagePhase.Cruise || Phase == VoyagePhase.Arriving)
                {
                    PlanetData steerTarget = TargetPlanet;
                    if (steerTarget != null)
                    {
                        SlingshotSteeringLock.Apply(player, steerTarget.uPosition - player.uPosition);
                    }
                    else
                    {
                        SlingshotSteeringLock.Apply(player, VectorLF3.zero);
                    }
                }
            }
            catch (Exception ex)
            {
                LogErrorThrottled(tick, "OnSailPrefix", ex);
            }
        }

        /// <summary>PlayerController.GameTick 的 Postfix：位置/速度覆写、E1 能量注资、到达判定。</summary>
        internal static void OnControllerPostfix(PlayerController controller)
        {
            if (controller == null || controller.player == null)
            {
                return;
            }
            Player player = controller.player;
            long tick = SlingshotBuildingCore.CurrentTick;
            if (tick == _lastProcessedTick)
            {
                return;
            }
            _lastProcessedTick = tick;
            try
            {
                // 〔0.12.0 · issue#2 回滚〕跨档守卫：会话已切换 → 静默清空，不碰新玩家
                if (SlingshotSessionGuard.TryClearIfStale())
                {
                    return;
                }
                // 〔0.12.0 · issue#3〕航行能耗心跳：蓄能期维持按所需功率的真实扣电 + 掉电判定。
                // 掉电（供电率 <50% 持续 30 tick）→ 中止航行；0.12.0 起**不回滚玩家位置**
                // （读档安全复位已随 issue#2 回滚整块移除），只清状态/恢复 consumer/提示。
                string brownoutReason = SlingshotEnergy.Heartbeat();
                if (brownoutReason != null)
                {
                    Abort(brownoutReason, true);
                    return;
                }
                switch (Phase)
                {
                    case VoyagePhase.Takeoff:
                        TickTakeoff(player, controller.actionSail, tick);
                        break;
                    case VoyagePhase.Cruise:
                        TickCruise(player, controller.actionSail, tick);
                        break;
                    case VoyagePhase.Arriving:
                        TickArriving(player, tick);
                        break;
                }
                // 安全网：TickTakeoff 的"仍在源行星"分支会提前 return，这里补一次转向锁。
                if (Phase == VoyagePhase.Takeoff || Phase == VoyagePhase.Cruise || Phase == VoyagePhase.Arriving)
                {
                    PlanetData steerTarget = TargetPlanet;
                    if (steerTarget != null)
                    {
                        SlingshotSteeringLock.Apply(player, steerTarget.uPosition - player.uPosition);
                    }
                }
            }
            catch (Exception ex)
            {
                LogErrorThrottled(tick, "OnControllerPostfix", ex);
            }
        }

        /// <summary>PlayerController.UpdateEnvironment 的 Postfix：锁 warpState（否则 warpCommand=false 时每帧 -0.0667 归零）。</summary>
        internal static void OnEnvironmentPostfix(PlayerController controller)
        {
            if (controller == null || controller.player == null)
            {
                return;
            }
            try
            {
                // 〔0.12.0 · issue#2〕跨档守卫：会话已切换 → 静默清空，不触碰新玩家
                if (SlingshotSessionGuard.TryClearIfStale())
                {
                    return;
                }
                if (Phase == VoyagePhase.Takeoff || Phase == VoyagePhase.Cruise)
                {
                    controller.player.warpState = SlingshotConsts.CruiseWarpState;
                    if (controller.player.movementState != EMovementState.Sail)
                    {
                        controller.player.movementState = EMovementState.Sail;
                    }
                    if (controller.movementStateInFrame != EMovementState.Sail)
                    {
                        controller.movementStateInFrame = EMovementState.Sail;
                    }
                }
            }
            catch (Exception ex)
            {
                LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "OnEnvironmentPostfix", ex);
            }
        }

        // ------------------------------------------------------------------ L0 蓄能

        private static void TickCharging(PlayerMove_Sail action, Player player)
        {
            SlingshotBuildingState st = SourceState();
            PlanetFactory factory = FindFactory(SourcePlanetId);
            if (st == null || factory == null || !SlingshotBuildingCore.EntityAlive(factory, SourceEntityId))
            {
                // 〔0.12.0〕源建筑/源工厂已失效（拆除/星球卸载）→ 静默清理，不弹窗、不碰玩家
                ClearStateSilently("蓄能期源建筑/源工厂失效");
                return;
            }
            double distance;
            if (!SlingshotBuildingCore.IsPlayerNearBuilding(factory, SourceEntityId, player, out distance))
            {
                Abort("蓄能期间离开了触发范围", true);
                return;
            }
            long elapsed = SlingshotBuildingCore.CurrentTick - PhaseStartTick;
            if (elapsed >= _chargeTicks)
            {
                DoTakeoff(factory, st, player);
            }
        }

        // ------------------------------------------------------------------ L1 弹射

        private static void DoTakeoff(PlanetFactory factory, SlingshotBuildingState st, Player player)
        {
            try
            {
                PlanetData planet = factory.planet;
                Vector3 localPos = factory.entityPool[st.EntityId].pos;
                VectorLF3 radial = Maths.QRotateLF(planet.runtimeRotation, (VectorLF3)localPos);
                if (radial.magnitude < 1e-6)
                {
                    Abort("无法计算弹射方向", true);
                    return;
                }
                radial = radial.normalized;
                double altitude = planet.realRadius + SlingshotConsts.TakeoffAltitude;
                player.uPosition = planet.uPosition + radial * altitude;
                player.uVelocity = radial * SlingshotConsts.TakeoffSpeed;
                // 朝径向（背离地心）——下一帧原版曲速积分沿 uRotation 前进，方向必须是"向上"，不能是玩家原来的朝向。
                player.uRotation = UnityEngine.Quaternion.LookRotation(new Vector3((float)radial.x, (float)radial.y, (float)radial.z));
                // 转向锁：从离地第一帧起就禁用转向，视线钉在目的地（0.9.1）。
                PlanetData takeoffTarget = TargetPlanet;
                if (takeoffTarget != null)
                {
                    SlingshotSteeringLock.Apply(player, takeoffTarget.uPosition - player.uPosition);
                }
                player.movementState = EMovementState.Sail;
                player.controller.movementStateInFrame = EMovementState.Sail;
                player.warpState = 0.15f;
                player.warpCommand = false;
                // 建筑开火动画（原版 fired 通道：约 11 s 后自清零）
                FactorySystem fs = factory.factorySystem;
                if (fs != null && fs.ejectorPool != null && st.EjectorId > 0 && st.EjectorId < fs.ejectorPool.Length)
                {
                    ref EjectorComponent ej = ref fs.ejectorPool[st.EjectorId];
                    if (ej.id == st.EjectorId)
                    {
                        ej.direction = 0;
                        ej.time = 0;
                        ej.fired = true;
                    }
                }
                if (GameCamera.instance != null)
                {
                    GameCamera.instance.SyncForSailMode();
                }
                // 〔0.11.0 · issue#3 / v3.0〕起飞瞬间恢复建筑 consumer 原功率字段（航程能耗已在固定蓄能期
                // 按所需功率真实结算；源工厂即将卸载，不恢复可能把高功率需求随工厂数据写进存档）。
                SlingshotEnergy.OnTakeoff();
                Phase = VoyagePhase.Takeoff;
                PhaseStartTick = SlingshotBuildingCore.CurrentTick;
                SlingshotBuildingCore.SetStatus(st, SlingshotStatus.Cruising);
                Plugin.Log.LogInfo("[Slingshot] 弹射：planet=" + planet.id + " entity=" + st.EntityId
                    + " uPos=" + player.uPosition.ToString()
                    + " radial=" + radial.ToString()
                    + " altitude=" + SlingshotConsts.TakeoffAltitude.ToString("0") + "u"
                    + " target=" + SlingshotBuildingCore.PlanetName(TargetPlanetId));
                UIRealtimeTip.PopupAhead("弹射！");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Slingshot] DoTakeoff 异常（已隔离）: " + ex);
                Abort("弹射异常", true);
            }
        }

        /// <summary>
        /// L1→L2 过渡：等引擎把玩家从行星摘下来（warping=true 时 next UniverseGameTick 会自动 LeavePlanet）。
        /// 摘下来之前，每帧把玩家"按"在弹射点（因为同一帧的 UpdatePhysicsDirect 会按行星局部坐标回写 uPosition），
        /// 摘下来之后立刻切巡航并做一次位置覆写，避免原版曲速积分自由飞一帧。
        /// </summary>
        private static void TickTakeoff(Player player, PlayerMove_Sail actionSail, long tick)
        {
            PlanetData target = TargetPlanet;
            if (target == null)
            {
                Abort("目标星球失效", true);
                return;
            }
            PlanetFactory factory = FindFactory(SourcePlanetId);
            PlanetData source = factory != null ? factory.planet : null;
            if (GameMain.localPlanet != null && source != null && factory != null)
            {
                // 仍在源行星上（本帧 UpdatePhysicsDirect 刚把 uPosition 按 localPosition 回写过）→ 重新摆到弹射点。
                if (SlingshotBuildingCore.EntityAlive(factory, SourceEntityId))
                {
                    Vector3 localPos = factory.entityPool[SourceEntityId].pos;
                    VectorLF3 radial = Maths.QRotateLF(source.runtimeRotation, (VectorLF3)localPos);
                    if (radial.magnitude > 1e-6)
                    {
                        radial = radial.normalized;
                        player.uPosition = source.uPosition
                            + radial * (source.realRadius + SlingshotConsts.TakeoffAltitude);
                        player.uVelocity = radial * SlingshotConsts.TakeoffSpeed;
                        player.uRotation = UnityEngine.Quaternion.LookRotation(
                            new Vector3((float)radial.x, (float)radial.y, (float)radial.z));
                        player.movementState = EMovementState.Sail;
                        player.warpState = 0.15f;
                        player.warpCommand = false;
                        return;
                    }
                }
                // 〔0.12.0〕源建筑/源工厂在脱离前失效 → 静默清理（不弹窗、不碰玩家）
                ClearStateSilently("弹射点在脱离前失效");
                return;
            }
            // 已脱离行星 → 进入 L2 巡航（以当前点为基准做第一帧覆写）。
            Phase = VoyagePhase.Cruise;
            PhaseStartTick = tick;
            _frameStartUPos = player.uPosition;
            Plugin.Log.LogInfo("[Slingshot] 已脱离行星，进入巡航：uPos=" + player.uPosition.ToString()
                + " target=" + SlingshotBuildingCore.PlanetName(TargetPlanetId)
                + " speed=" + SlingshotConsts.CruiseSpeedU.ToString("0") + "u/s");
            UIRealtimeTip.PopupAhead("进入引力弹弓巡航");
            TickCruise(player, actionSail, tick);
        }

        // ------------------------------------------------------------------ L2 巡航

        private static void TickCruise(Player player, PlayerMove_Sail actionSail, long tick)
        {
            PlanetData target = TargetPlanet;
            if (target == null)
            {
                Abort("目标星球失效", true);
                return;
            }
            if (!player.isAlive)
            {
                Abort("机甲被摧毁", true);
                return;
            }
            VectorLF3 targetUPos = target.uPosition;
            VectorLF3 toTarget = targetUPos - _frameStartUPos;
            double magnitude = toTarget.magnitude;
            if (magnitude < 1e-6)
            {
                Abort("与目标重合（异常）", true);
                return;
            }
            VectorLF3 dir = toTarget / magnitude;

            // 1) 位置：帧起点 + 方向 × 恒定速度 × dt（确定性覆写，丢弃原版积分结果 → "不可减速"）
            //    〔0.10.0〕有效速度 = 配置基础速度 + 机甲曲速贡献：原版 UISailPanel 在 warping 时
            //    把 HUD 速度显示为 |visual_uvel + currentWarpVelocity|；若只按基础速度推进，
            //    玩家会看到 HUD 显示 0.32 ly/s 而实际只有 0.07 ly/s（用户反馈 #2）。
            //    这里让实际位移 = HUD 合成值，二者严格一致。
            player.warpCommand = false;
            player.warpState = SlingshotConsts.CruiseWarpState;
            if (actionSail != null)
            {
                actionSail.warpSpeedControl = 1.0;
            }
            double warpBonus = actionSail != null ? actionSail.currentWarpSpeed : 0.0;
            if (warpBonus < 0.0)
            {
                warpBonus = 0.0;
            }
            double effectiveSpeedU = SlingshotConsts.CruiseSpeedU + warpBonus;
            // 到达/交还距离：普通航程距目标表面 ArriveThreshold 时交还原版；
            // 同星系超短航程（如月球线）若弹射点已在默认到达球内，则压缩交还距离
            // （至少朝目标飞过剩余距离的一半，且不小于 200 u），避免原地"到达"仍停在出发星球上空。
            double surfaceDistanceStart = magnitude - target.realRadius;
            if (surfaceDistanceStart < 0.0)
            {
                surfaceDistanceStart = 0.0;
            }
            double handoff = SlingshotConfig.ArriveThreshold;
            if (surfaceDistanceStart < handoff)
            {
                handoff = surfaceDistanceStart * 0.5;
                if (handoff < 200.0)
                {
                    handoff = 200.0;
                }
                if (handoff > surfaceDistanceStart)
                {
                    handoff = surfaceDistanceStart * 0.5;
                }
            }
            // 步长钳制：不让单帧步长（尤其带机甲曲速加成时）跨过目标到达区而漏判；
            // 长航程最后一帧也恰好停在到达阈值上。
            double step = effectiveSpeedU / SlingshotConsts.TicksPerSecond;
            double maxStep = surfaceDistanceStart - handoff;
            if (maxStep < 0.0)
            {
                maxStep = 0.0;
            }
            if (step > maxStep)
            {
                step = maxStep;
            }
            VectorLF3 newPos = _frameStartUPos + dir * step;
            // 2) 姿态/速度：朝目标、速度与巡航一致（供相机/ABN/其它系统读取一致数值）
            player.uRotation = UnityEngine.Quaternion.LookRotation(new Vector3((float)dir.x, (float)dir.y, (float)dir.z));
            // 2b) 转向锁：清零 WASD/鼠标输入 + 把 SailPoser 目标姿态钉在 dir（0.9.1，防止玩家转向导致偏离）
            SlingshotSteeringLock.Apply(player, dir * magnitude);
            player.uPosition = newPos;
            player.uVelocity = dir * effectiveSpeedU;
            if (actionSail != null)
            {
                // visual_uvel 只放基础速度：HUD 会自动叠加 currentWarpVelocity（=曲速贡献），
                // 因此 HUD 显示值 = 基础 + 曲速 = effectiveSpeedU，与实际位移完全一致。
                actionSail.visual_uvel = dir * SlingshotConsts.CruiseSpeedU;
            }
            // 3b) 同步相对坐标系（原版 DetermineRelative 每帧都跑，我们覆写了位置需要立刻补一次，
            //     否则渲染/相机/后续逻辑会有一帧用旧相对位置）
            try
            {
                GameData data = GameMain.data;
                if (data != null)
                {
                    data.DetermineRelative();
                }
            }
            catch
            {
            }
            // 4) E1 能量注资（报告 §2.8：放在 UseWarpEnergy 之后）
            InjectWarpEnergy(player);
            // 5) 巡航期无敌（报告 §4.4 #6）
            if (SlingshotConfig.CruiseInvincible)
            {
                player.invincibleTicks = 2;
            }
            // 6) 到达判定：距目标行星表面 < 阈值 → 交还原版降速
            double surfaceDistance = (newPos - targetUPos).magnitude - target.realRadius;
            if (surfaceDistance < 0.0)
            {
                surfaceDistance = 0.0;
            }
            if (surfaceDistance <= SlingshotConfig.ArriveThreshold)
            {
                BeginArrival(player, target, dir, surfaceDistance);
            }
        }

        /// <summary>
        /// 到达：复刻原版退出动作（warpCommand=false、uVelocity=前进×50、播 warp-end），
        /// 之后由原版 UpdateEnvironment 让 warpState 以 4.0/s 自然衰减（≈0.25 s）。
        /// </summary>
        private static void BeginArrival(Player player, PlanetData target, VectorLF3 dir, double surfaceDistance)
        {
            player.warpCommand = false;
            player.uVelocity = dir * SlingshotConsts.ArrivalExitSpeedU;
            player.warpState = SlingshotConsts.CruiseWarpState;
            try
            {
                VFAudio.Create("warp-end", player.transform, UnityEngine.Vector3.zero, true, 0, -1, -1L);
            }
            catch
            {
            }
            Phase = VoyagePhase.Arriving;
            PhaseStartTick = SlingshotBuildingCore.CurrentTick;
            SlingshotBuildingState st = SourceState();
            if (st != null)
            {
                SlingshotBuildingCore.SetStatus(st, SlingshotStatus.Arriving);
            }
            Plugin.Log.LogInfo("[Slingshot] 到达段：距目标表面 " + surfaceDistance.ToString("0")
                + "u → 交还原版降速（warpState 4.0/s 衰减，0.25s）target="
                + SlingshotBuildingCore.PlanetName(TargetPlanetId));
            UIRealtimeTip.PopupAhead("抵达目标行星，正在减速");
        }

        private static void TickArriving(Player player, long tick)
        {
            // 到达段仍保持 E1 注资（报告 §2.8：蓄能/弹射/巡航/到达段都保持），避免衰减期 UseWarpEnergy 抽干核心。
            InjectWarpEnergy(player);
            if (!player.warping && player.warpState <= 0.0001f)
            {
                FinishVoyage("到达完成，原版接管", player);
            }
        }

        private static void FinishVoyage(string reason, Player player)
        {
            SlingshotBuildingState st = SourceState();
            if (st != null)
            {
                SlingshotBuildingCore.SetStatus(st, SlingshotStatus.Idle);
            }
            Plugin.Log.LogInfo("[Slingshot] 航行结束（" + reason + "）：uPos=" + (player != null ? player.uPosition.ToString() : "-")
                + " warpState=" + (player != null ? player.warpState.ToString("0.###") : "-"));
            SlingshotSteeringLock.Release(player);
            SlingshotEnergy.End(reason);
            SlingshotSessionGuard.ClearCapture();
            Phase = VoyagePhase.Done;
            PhaseStartTick = SlingshotBuildingCore.CurrentTick;
            TargetPlanetId = 0;
            SourcePlanetId = 0;
            SourceEntityId = 0;
            _frameStartUPos = VectorLF3.zero;
            // 立刻回到 None（Done 只作为一次性标记，避免影响下一帧状态机）
            Phase = VoyagePhase.None;
        }

        // ------------------------------------------------------------------ 能量 / 工具

        /// <summary>E1 能量注资：mecha.coreEnergy = min(cap, coreEnergy + 2.56×10^8/60)。</summary>
        internal static void InjectWarpEnergy(Player player)
        {
            if (!SlingshotConfig.EnergyInjection || player == null || player.mecha == null)
            {
                return;
            }
            try
            {
                Mecha mecha = player.mecha;
                double cap = mecha.coreEnergyCap;
                double next = mecha.coreEnergy + SlingshotConsts.EnergyPerTick;
                if (next > cap)
                {
                    next = cap;
                }
                mecha.coreEnergy = next;
            }
            catch (Exception ex)
            {
                LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "InjectWarpEnergy", ex);
            }
        }

        // ------------------------------------------------------------------ 〔0.12.0 · issue#2 回滚〕状态清理
        // 0.11.0 的"玩家级航行快照侧车（.dsv.sling）+ 读档安全复位"已整套移除：
        //   · 不读写任何侧车文件；不注册 SaveCurrentGame/AutoSave 补丁；
        //   · 读档/新游戏只清本 MOD 静态状态，**不修改原版 Player 数据**（自然继承语义）；
        //   · 会话内跨档由 SlingshotSessionGuard 检测后走 ClearStateSilently。

        /// <summary>读档前/新游戏：彻底清理本 MOD 静态状态（旧 Player/GameData 即将被替换）。</summary>
        internal static void PrepareForLoad()
        {
            try
            {
                SlingshotSteeringLock.Release(GameMain.mainPlayer);
            }
            catch
            {
            }
            SlingshotEnergy.ForgetForLoad();
            ClearVoyageFields();
            SlingshotSessionGuard.ClearCapture();
            Plugin.Log.LogInfo("[Slingshot] 已清理航行静态状态（读档/新游戏；不修改原版玩家数据，自然继承）");
        }

        /// <summary>
        /// 〔0.12.0 · issue#2〕静默清空本 MOD 航行状态：不触碰玩家位置/速度/曲速、不弹窗。
        /// 用于跨档守卫（会话已切换）与源建筑/源工厂失效时的自愈。
        /// </summary>
        internal static void ClearStateSilently(string reason)
        {
            VoyagePhase old = Phase;
            try
            {
                SlingshotBuildingState st = SourceState();
                if (st != null)
                {
                    SlingshotBuildingCore.SetStatus(st, SlingshotStatus.Idle);
                }
            }
            catch
            {
            }
            SlingshotEnergy.End("静默清理：" + reason);
            ClearVoyageFields();
            Plugin.Log.LogInfo("[Slingshot] 已静默清理航行状态（" + reason + "）：oldPhase=" + old
                + "（未修改玩家位置/速度/曲速）");
        }

        /// <summary>
        /// 〔0.12.0 · issue#2〕**跨档/读档专用**静默清理：只清本 MOD 静态状态，**绝不触碰任何游戏对象**
        /// （不调用 SlingshotEnergy.End —— 旧 plan 的 PlanetId 可能与新存档同 ID，会误改新工厂的 consumer）。
        /// </summary>
        internal static void ClearStateSilentlyForSessionChange(string reason)
        {
            VoyagePhase old = Phase;
            SlingshotEnergy.ForgetForLoad();
            ClearVoyageFields();
            Plugin.Log.LogInfo("[Slingshot] 已跨档静默清理航行状态（" + reason + "）：oldPhase=" + old
                + "（未触碰新玩家/新工厂，自然继承原版玩家状态）");
        }

        /// <summary>清空航行静态字段（Phase/目标/源/蓄能进度等）。</summary>
        private static void ClearVoyageFields()
        {
            Phase = VoyagePhase.None;
            PhaseStartTick = 0L;
            TargetPlanetId = 0;
            SourcePlanetId = 0;
            SourceEntityId = 0;
            _chargeTicks = 0L;
            _frameStartUPos = VectorLF3.zero;
            _lastProcessedTick = -1L;
        }
        /// <summary>中止航行/蓄能。<paramref name="notify"/> = 是否提示玩家。</summary>
        internal static void Abort(string reason, bool notify)
        {
            long tick = SlingshotBuildingCore.CurrentTick;
            VoyagePhase old = Phase;
            SlingshotBuildingState st = SourceState();
            if (st != null)
            {
                SlingshotBuildingCore.SetStatus(st, SlingshotStatus.Idle);
            }
            Player player = GameMain.mainPlayer;
            if (player != null && IsActive)
            {
                try
                {
                    player.warpCommand = false;
                    if (player.warpState > 0f)
                    {
                        // 交给原版 UpdateEnvironment 自然衰减（4.0/s ≈ 0.25 s）；不再覆写位置。
                    }
                    if (player.uVelocity.magnitude > SlingshotConsts.CruiseSpeedU * 0.5)
                    {
                        player.uVelocity = player.uVelocity.normalized * 50.0;
                    }
                }
                catch
                {
                }
            }
            Plugin.Log.LogWarning("[Slingshot] 航行中止（" + reason + "）：oldPhase=" + old
                + " sourcePlanet=" + SourcePlanetId + " sourceEntity=" + SourceEntityId
                + " target=" + SlingshotBuildingCore.PlanetName(TargetPlanetId));
            SlingshotSteeringLock.Release(player);
            // 蓄能期扣电已在 SlingshotEnergy.End 里恢复 consumer 字段；0.12.0 起不再有"预扣/退款"
            SlingshotEnergy.End(reason);
            SlingshotSessionGuard.ClearCapture();
            if (notify)
            {
                try
                {
                    UIRealtimeTip.PopupAhead("引力弹弓中止：" + reason);
                }
                catch
                {
                }
            }
            Phase = VoyagePhase.None;
            PhaseStartTick = tick;
            TargetPlanetId = 0;
            SourcePlanetId = 0;
            SourceEntityId = 0;
            _frameStartUPos = VectorLF3.zero;
        }

        internal static PlanetFactory FindFactory(int planetId)
        {
            return SlingshotBuildingCore.FindFactory(planetId);
        }

        /// <summary>
        /// 〔0.10.0〕预计巡航有效速度（u/s）= 配置基础速度 + 机甲曲速贡献。
        /// 与 HUD（UISailPanel 的 |visual_uvel + currentWarpVelocity|）及实际位移保持一致，
        /// 用于 ETA 文案与状态栏显示。
        /// </summary>
        internal static double PredictedCruiseSpeedU()
        {
            double bonus = 0.0;
            try
            {
                Player player = GameMain.mainPlayer;
                if (player != null && player.controller != null && player.controller.actionSail != null)
                {
                    PlayerMove_Sail sail = player.controller.actionSail;
                    // 飞行中或曲速状态已建立时用实时值；地面选目标时用曲速上限近似（warpState/控制系数都将是 1）。
                    if (player.sailing || player.warping)
                    {
                        bonus = sail.currentWarpSpeed;
                    }
                    else
                    {
                        bonus = sail.maxWarpSpeed;
                    }
                }
            }
            catch
            {
            }
            if (bonus < 0.0)
            {
                bonus = 0.0;
            }
            return SlingshotConsts.CruiseSpeedU + bonus;
        }

        /// <summary>有效巡航速度的 AU/s 显示值（0.10.0 起含机甲曲速加成）。</summary>
        internal static double EffectiveSpeedAU()
        {
            double au = PredictedCruiseSpeedU() / SlingshotConsts.AU;
            return au > 0.0 ? au : SlingshotConfig.SpeedAU;
        }

        /// <summary>有效巡航速度的 ly/s 显示值（1 ly = 60 AU = 2,400,000 u）。</summary>
        internal static double EffectiveSpeedLY()
        {
            return PredictedCruiseSpeedU() / SlingshotConsts.LightYear;
        }

        /// <summary>UI 状态栏速度文案，例如 "19.2 AU/s（0.32 ly/s）"。</summary>
        internal static string SpeedText()
        {
            return EffectiveSpeedAU().ToString("0.##") + " AU/s（"
                + EffectiveSpeedLY().ToString("0.00") + " ly/s）";
        }

        /// <summary>UI 状态文案（顶部状态行）。</summary>
        internal static string StatusText(SlingshotBuildingState st)
        {
            if (Occupied && st != null && st.PlanetId == SourcePlanetId && st.EntityId == SourceEntityId)
            {
                switch (Phase)
                {
                    case VoyagePhase.Charging:
                    {
                        long elapsed = SlingshotBuildingCore.CurrentTick - PhaseStartTick;
                        double p = _chargeTicks > 0 ? (double)elapsed / _chargeTicks : 1.0;
                        if (p > 1.0)
                        {
                            p = 1.0;
                        }
                        return "蓄能中 " + (p * 100.0).ToString("0") + "%（请留在建筑 "
                            + SlingshotConfig.TriggerMeters.ToString("0.#") + " m 内）";
                    }
                    case VoyagePhase.Takeoff:
                        return "弹射离地……";
                    case VoyagePhase.Cruise:
                        return "巡航中 · " + SpeedText() + " · 目标 "
                            + SlingshotBuildingCore.PlanetName(TargetPlanetId)
                            + (SlingshotEnergy.Active && SlingshotEnergy.CurrentPlan != null
                                ? (" · 能耗 " + SlingshotEnergy.FormatEnergy(SlingshotEnergy.CurrentPlan.TotalJ))
                                : string.Empty);
                    case VoyagePhase.Arriving:
                        return "到达段 · 原版降速中 · 目标 " + SlingshotBuildingCore.PlanetName(TargetPlanetId);
                }
            }
            if (st == null)
            {
                return "引力弹弓（状态未知）";
            }
            switch (st.Status)
            {
                case SlingshotStatus.Charging:
                    return "蓄能中";
                case SlingshotStatus.Cruising:
                    return "航行中";
                case SlingshotStatus.Arriving:
                    return "到达段";
                case SlingshotStatus.NoTarget:
                    return "未选择目标星球";
                case SlingshotStatus.TargetInvalid:
                    return "目标无效（请重新选择目标）";
                case SlingshotStatus.NotNear:
                    return "玩家不在触发范围内";
                case SlingshotStatus.LowEnergy:
                    return "机甲核心能量上限不足";
                case SlingshotStatus.NotOnPlanet:
                    return "不在行星表面";
                default:
                    return "空闲（目标：" + st.TargetLabel() + "）";
            }
        }

        /// <summary>预计航时文案（AU → 有效巡航速度，0.10.0 起含机甲曲速加成）。</summary>
        internal static string EtaText(double distanceAU)
        {
            return SlingshotConsts.FormatEta(distanceAU, PredictedCruiseSpeedU());
        }

        internal static void LogErrorThrottled(long tick, string where, Exception ex)
        {
            if (tick - _lastLogTick < SlingshotConsts.StatusLogIntervalTicks)
            {
                return;
            }
            _lastLogTick = tick;
            Plugin.Log.LogError("[Slingshot] " + where + " 异常（已隔离，节流输出）: " + ex);
        }
    }
}
