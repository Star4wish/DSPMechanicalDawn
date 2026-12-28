using System;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔0.12.0 · issue#3 最终口径 / v3.0 §1.4 定稿〕引力弹弓能耗：按 PowerGW 系数折算（默认 0.8 GW），**蓄能固定 3 s**。
    ///
    /// 公式（v3.0 §1.4 定稿）：
    ///   计费时长 T(s) = 距离(u) / 计费速度(u/s)          // 计费速度固定 4 AU/s = SlingshotConsts.CruiseSpeedU，不叠加机甲曲速
    ///   航程总能耗 E(J) = SlingshotPowerGW × 1e9 × T(s)  // SlingshotPowerGW 默认 0.8，0 = 关闭
    ///   蓄能时长 = SlingshotChargeSeconds（默认 **3.0 s 固定**，不随距离延长）
    ///   蓄能所需功率 P = E / 蓄能时长                     // 3 s 内按此功率真实扣电 = 恰好支付 E
    ///   1 ly = 2,400,000 u = 60 AU；1 AU = 40,000 u；显示统一用 GJ（1e9 J）。
    ///   PowerGW=0.8 且计费速度=4 AU/s 时化简：P(GW)=距离(AU)/15、E(GJ)=距离(AU)/5；
    ///   跨星系 2 ly(120 AU)=8 GW/24 GJ、3 ly=12 GW/36 GJ、5 ly=20 GW/60 GJ。
    ///   同星系近距离同样走本公式（距离不足 1000 u 时钳到 1000 u，避免 0 距离/除零）。
    ///
    /// 计费速度 vs 实际航行速度（2026-12-28 修正）：
    ///   · 本文件所有用于 E/P/门槛/预检日志的时长一律按固定 4 AU/s 计费，与机甲曲速解锁无关；
    ///   · 实际巡航位移与 HUD 航时仍由 SlingshotVoyage 按有效速度（4 AU/s + 机甲曲速贡献，0.10.0 口径）计算，
    ///     两者解耦：曲速只缩短真实航时，不降低能耗/门槛。
    ///
    /// 单位换算（反编译核对）：
    ///   · PowerConsumerComponent.requiredEnergy / workEnergyPerTick / idleEnergyPerTick 都是 **J/tick**；
    ///   · PowerNetwork.energyCapacity / energyRequired / energyServed 也是 **J/tick**；
    ///     energyStored 是 **J（蓄电池当前储能）**（PowerSystem.cs:1819-1946 的每 tick 统计）。
    ///
    /// 发射门槛（0.12.0 最终版，满足其一即可）：
    ///   ① **发电达标**：电网发电能力 energyCapacity ≥ 所需功率 P（= E/蓄能时长，J/tick）；
    ///   ② **储能达标**：电网蓄电池储能 energyStored ≥ 航程总能耗 E(J)。
    ///   两者都不满足 → 拒绝发射，提示所需功率/当前发电/所需储能/当前储能。
    ///   （0.11.1/task-14 的"只看发电、按能耗延长蓄能"已被用户否掉：蓄能必须在 3 s 内完成，
    ///     以迫使玩家堆发电能力或蓄能池；task-14 的"储能硬门槛"现改为可与发电二选一。）
    ///
    /// 真实扣电（物理限制）：
    ///   玩家离站后 `GameData.LeavePlanet()` 会卸载源星球工厂，原版电力仿真停止，
    ///   因此航程能耗只能在**蓄能期**（工厂仍加载）真实结算：
    ///   · 蓄能期把该建筑 consumer 的 work/idleEnergyPerTick 改为 P（E/蓄能时长）对应的 J/tick；
    ///   · 由原版 PowerSystem 在固定蓄能期内逐 tick 真实扣电（= 支付整段航程能耗 E）；
    ///   · 起飞瞬间恢复 consumer 原字段（防源工厂卸载时把大功率需求写进存档）；
    ///   · 蓄能期掉电（energyServed/energyRequired &lt; 50% 连续 30 tick）→ 中止航行；
    ///     0.12.0 起**不回滚玩家位置**（读档安全复位已随 issue#2 回滚整块移除）。
    /// </summary>
    internal sealed class SlingshotEnergyQuote
    {
        internal bool Valid;
        internal int PlanetId;
        internal int EntityId;
        internal int ConsumerId;
        internal int NetworkId;
        internal double DistanceU;
        internal double DistanceAU;
        /// <summary>计费速度（u/s）：固定 SlingshotConsts.CruiseSpeedU（默认 4 AU/s），不叠加机甲曲速。</summary>
        internal double SpeedU;
        /// <summary>计费时长（秒）= 距离 / 计费速度；用于总能耗 E 与功率 P（不是实际航行 ETA）。</summary>
        internal double EtaSeconds;
        /// <summary>蓄能时长（秒）：固定取配置 SlingshotChargeSeconds（默认 3.0，不随距离延长）。</summary>
        internal double ChargeSeconds;
        /// <summary>蓄能期所需功率（J/tick）= 总能耗 / 蓄能时长 / 60。</summary>
        internal long RequiredPowerPerTick;
        /// <summary>门槛分支①：电网发电能力 ≥ 所需功率。</summary>
        internal bool GateByGeneration;
        /// <summary>门槛分支②：电网蓄电池储能 ≥ 总能耗 E。</summary>
        internal bool GateByStorage;
        internal double TotalJ;
        internal long PerTickJ;
        internal long NetworkCapacityPerTick;
        /// <summary>电网储能（J）：既是门槛分支②的依据，也用于诊断展示。</summary>
        internal long NetworkStoredJ;
    }

    internal static class SlingshotEnergy
    {
        /// <summary>当前 PowerGW 系数对应的 J/tick（PowerGW × 1e9 J/s ÷ 60 tick/s）。</summary>
        internal static long PerTickJ
        {
            get
            {
                double perTick = SlingshotConfig.PowerGW * 1e9 / SlingshotConsts.TicksPerSecond;
                return (long)Math.Round(perTick);
            }
        }

        internal static bool Enabled
        {
            get { return SlingshotConfig.PowerGW > 0.0; }
        }

        /// <summary>当前是否有生效中的航行能耗计划。</summary>
        internal static bool Active { get; private set; }

        private static SlingshotEnergyQuote _plan;
        private static long _originalWork;
        private static long _originalIdle;
        private static long _lastNetworkStored;
        private static long _lastNetworkCapacity;
        private static long _lastServed;
        private static long _lastRequired;
        private static double _lastRatio = 1.0;
        private static int _brownoutTicks;
        private static long _lastLogTick = -100000L;

        /// <summary>
        /// 〔0.11.0〕起飞后 consumer 字段是否已恢复。必须在源工厂卸载前恢复原值，
        /// 否则被改过的 workEnergyPerTick 可能随工厂数据写进存档，造成该建筑永久高功率待机需求。
        /// </summary>
        private static bool _fieldsRestored;

        /// <summary>掉电判定阈值：连续 30 tick（0.5 s）供电率 &lt; 50% 才中止，避免瞬态误判。</summary>
        private const int BrownoutTicksToAbort = 30;

        internal static SlingshotEnergyQuote CurrentPlan
        {
            get { return _plan; }
        }

        internal static double LastRatio
        {
            get { return _lastRatio; }
        }

        internal static long LastNetworkStored
        {
            get { return _lastNetworkStored; }
        }

        internal static long LastNetworkCapacity
        {
            get { return _lastNetworkCapacity; }
        }

        internal static long LastServed
        {
            get { return _lastServed; }
        }

        internal static long LastRequired
        {
            get { return _lastRequired; }
        }

        // ------------------------------------------------------------------ 发射前报价/校验

        /// <summary>
        /// 计算本次航程能耗并校验电网（不修改任何状态）。
        /// 返回 false 时 <paramref name="message"/> 是给玩家看的原因。
        /// </summary>
        internal static bool TryQuote(PlanetFactory factory, SlingshotBuildingState st,
            out SlingshotEnergyQuote quote, out string message)
        {
            quote = new SlingshotEnergyQuote();
            message = string.Empty;
            try
            {
                if (!Enabled)
                {
                    quote.Valid = false; // 能耗关闭：不校验
                    return true;
                }
                if (factory == null || factory.planet == null || st == null)
                {
                    message = "电网校验失败：建筑不可用";
                    return false;
                }
                PlanetData target = SlingshotBuildingCore.PlanetById(st.TargetPlanetId);
                if (target == null)
                {
                    message = "目标星球无效，无法计算能耗";
                    return false;
                }
                VectorLF3 buildingUPos;
                if (!SlingshotBuildingCore.TryGetEntityUPosition(factory, st.EntityId, out buildingUPos))
                {
                    message = "电网校验失败：无法读取建筑位置";
                    return false;
                }
                // 电网：实体 → consumer → network
                PowerSystem ps = factory.powerSystem;
                if (ps == null || ps.consumerPool == null || ps.netPool == null || factory.entityPool == null)
                {
                    message = "电网校验失败：该星球电力系统未加载";
                    return false;
                }
                int entityId = st.EntityId;
                if (entityId <= 0 || entityId >= factory.entityCursor || entityId >= factory.entityPool.Length)
                {
                    message = "电网校验失败：实体索引越界";
                    return false;
                }
                EntityData ent = factory.entityPool[entityId];
                int consumerId = ent.powerConId;
                if (consumerId <= 0 || consumerId >= ps.consumerCursor || consumerId >= ps.consumerPool.Length)
                {
                    message = "电网能量不足：引力弹弓未接入电网（无耗电组件）";
                    return false;
                }
                PowerConsumerComponent consumer = ps.consumerPool[consumerId];
                if (consumer.id != consumerId)
                {
                    message = "电网能量不足：引力弹弓耗电组件已失效";
                    return false;
                }
                int networkId = consumer.networkId;
                if (networkId <= 0 || networkId >= ps.netCursor || networkId >= ps.netPool.Length
                    || ps.netPool[networkId] == null)
                {
                    message = "电网能量不足：引力弹弓未接入任何电网节点（孤立建筑）";
                    return false;
                }
                PowerNetwork network = ps.netPool[networkId];

                // 距离/计费速度/计费时长/总能耗（v3.0 §1.4：固定按基础 4 AU/s 计价，不叠加机甲曲速）
                double distanceU = (target.uPosition - buildingUPos).magnitude - target.realRadius;
                if (distanceU < 1000.0)
                {
                    distanceU = 1000.0;
                }
                double speedU = SlingshotConsts.CruiseSpeedU;
                if (speedU < 1.0)
                {
                    speedU = 1.0;
                }
                double etaSeconds = distanceU / speedU;
                long perTick = PerTickJ;
                double totalJ = SlingshotConfig.PowerGW * 1e9 * etaSeconds;
                // 〔0.12.0〕蓄能固定（默认 3.0 s，不随距离延长）；蓄能所需功率 = E / 蓄能时长
                double chargeSeconds = SlingshotConfig.ChargeSeconds;
                if (chargeSeconds < 0.5)
                {
                    chargeSeconds = 0.5;
                }
                long requiredPowerPerTick = (long)Math.Round(totalJ / chargeSeconds / SlingshotConsts.TicksPerSecond);
                if (requiredPowerPerTick < 1L)
                {
                    requiredPowerPerTick = 1L;
                }

                quote.Valid = true;
                quote.PlanetId = factory.planet.id;
                quote.EntityId = entityId;
                quote.ConsumerId = consumerId;
                quote.NetworkId = networkId;
                quote.DistanceU = distanceU;
                quote.DistanceAU = distanceU / SlingshotConsts.AU;
                quote.SpeedU = speedU;
                quote.EtaSeconds = etaSeconds;
                quote.ChargeSeconds = chargeSeconds;
                quote.RequiredPowerPerTick = requiredPowerPerTick;
                quote.TotalJ = totalJ;
                quote.PerTickJ = perTick;
                quote.NetworkCapacityPerTick = network.energyCapacity;
                quote.NetworkStoredJ = network.energyStored;
                // 门槛分支：① 发电能力 ≥ 所需功率；② 储能 ≥ 总能耗 E。满足其一即可。
                quote.GateByGeneration = network.energyCapacity >= requiredPowerPerTick;
                quote.GateByStorage = network.energyStored >= (long)totalJ;
                if (!quote.GateByGeneration && !quote.GateByStorage)
                {
                    message = "电网能量不足：本航程需要 " + FormatEnergy(totalJ)
                        + "（" + FormatPowerGW(SlingshotConfig.PowerGW) + " × 计费时长 "
                        + etaSeconds.ToString("0.##") + " s，按 "
                        + (speedU / SlingshotConsts.AU).ToString("0.##") + " AU/s 计价，距离 "
                        + quote.DistanceAU.ToString("0.00") + " AU / "
                        + (distanceU / SlingshotConsts.LightYear).ToString("0.000") + " ly）"
                        + "，需在 " + chargeSeconds.ToString("0.#") + " s 内蓄满 → 所需功率 "
                        + FormatPowerFromPerTick(requiredPowerPerTick)
                        + "；当前发电能力 " + FormatPowerFromPerTick(network.energyCapacity)
                        + "（不足），储能 " + FormatEnergy(network.energyStored)
                        + "（需要 " + FormatEnergy(totalJ) + "，不足）"
                        + "。请提高电网发电能力或增加蓄电器储能。";
                    return false;
                }
                Plugin.Log.LogInfo("[Slingshot] 能耗预检通过：距离=" + quote.DistanceAU.ToString("0.00") + " AU（"
                    + distanceU.ToString("N0") + " u）计费速度=" + speedU.ToString("N0") + " u/s（"
                    + (speedU / SlingshotConsts.AU).ToString("0.##") + " AU/s）计费时长="
                    + etaSeconds.ToString("0.##") + " s 能耗=" + FormatEnergy(totalJ)
                    + " 固定蓄能=" + chargeSeconds.ToString("0.#") + " s 所需功率="
                    + FormatPowerFromPerTick(requiredPowerPerTick)
                    + "；门槛=" + (quote.GateByGeneration ? "发电达标" : "储能达标")
                    + (quote.GateByGeneration && quote.GateByStorage ? "（两者均达标）" : string.Empty)
                    + "；电网# " + networkId + " 发电=" + FormatPowerFromPerTick(network.energyCapacity)
                    + " 储能=" + FormatEnergy(network.energyStored));
                return true;
            }
            catch (Exception ex)
            {
                message = "电网校验异常（已隔离）";
                Plugin.Log.LogWarning("[Slingshot] 能耗预检异常（已隔离）：" + ex);
                return false;
            }
        }

        // ------------------------------------------------------------------ 开始/结束

        /// <summary>
        /// 开始真实扣电（0.12.0 固定 3 s 蓄能口径）：
        ///   建筑 consumer 的 work/idleEnergyPerTick 临时改为 **所需功率 P = E / 蓄能时长**（J/tick），
        ///   由原版 PowerSystem 在固定蓄能期内逐 tick 真实结算（= 支付整段航程能耗 E）。
        /// 返回 false 时已自行回滚，<paramref name="message"/> 是原因。
        /// </summary>
        internal static bool TryBegin(PlanetFactory factory, SlingshotBuildingState st,
            SlingshotEnergyQuote quote, out string message)
        {
            message = string.Empty;
            try
            {
                if (!Enabled)
                {
                    return true;
                }
                if (factory == null || factory.planet == null || st == null || quote == null)
                {
                    message = "能耗启动失败：参数无效";
                    return false;
                }
                PowerSystem ps = factory.powerSystem;
                if (ps == null || ps.consumerPool == null)
                {
                    message = "能耗启动失败：电力系统未加载";
                    return false;
                }
                int consumerId = quote.ConsumerId;
                if (consumerId <= 0 || consumerId >= ps.consumerPool.Length
                    || ps.consumerPool[consumerId].id != consumerId)
                {
                    message = "能耗启动失败：耗电组件失效";
                    return false;
                }
                int networkId = ps.consumerPool[consumerId].networkId;
                if (networkId <= 0 || networkId >= ps.netPool.Length || ps.netPool[networkId] == null)
                {
                    message = "能耗启动失败：建筑已脱离电网";
                    return false;
                }
                PowerNetwork network = ps.netPool[networkId];

                // 记录原值并临时改成"所需功率"口径（0.12.0：E/蓄能时长）：
                // 固定蓄能期内由原版 PowerSystem 逐 tick 真实扣电，蓄满即支付了整段航程能耗 E。
                _originalWork = ps.consumerPool[consumerId].workEnergyPerTick;
                _originalIdle = ps.consumerPool[consumerId].idleEnergyPerTick;
                long perTick = quote.RequiredPowerPerTick;
                PowerConsumerComponent consumer = ps.consumerPool[consumerId];
                consumer.workEnergyPerTick = perTick;
                consumer.idleEnergyPerTick = perTick;
                consumer.requiredEnergy = perTick;
                ps.consumerPool[consumerId] = consumer;

                _plan = quote;
                _brownoutTicks = 0;
                _fieldsRestored = false;
                _lastRatio = 1.0;
                _lastNetworkStored = network.energyStored;
                _lastNetworkCapacity = network.energyCapacity;
                _lastServed = network.energyServed;
                _lastRequired = network.energyRequired;
                Active = true;
                Plugin.Log.LogInfo("[Slingshot] 能耗已启动（固定 " + quote.ChargeSeconds.ToString("0.#") + "s 蓄能）："
                    + " consumer=" + consumerId + " network=" + networkId
                    + " workEnergyPerTick=" + perTick + "（" + FormatPowerFromPerTick(perTick) + "）"
                    + " 计费时长=" + quote.EtaSeconds.ToString("0.##") + " s"
                    + " 总能耗=" + FormatEnergy(quote.TotalJ)
                    + " 门槛=" + (quote.GateByGeneration ? "发电达标" : "储能达标")
                    + " 距离=" + quote.DistanceAU.ToString("0.00") + " AU");
                return true;
            }
            catch (Exception ex)
            {
                message = "能耗启动异常（已隔离）";
                Plugin.Log.LogWarning("[Slingshot] 能耗启动异常（已隔离）：" + ex);
                TryRestoreConsumerFields();
                Active = false;
                _plan = null;
                return false;
            }
        }

        /// <summary>
        /// 起飞瞬间调用：把 consumer 的 work/idleEnergyPerTick 恢复原值。
        /// 源星球工厂在离站后会被卸载，若不恢复，被改过的字段可能随工厂数据写进存档（永久高功率待机需求）。
        /// 0.12.0 起航程能耗已由**固定蓄能期**按 E/蓄能时长 的功率真实结算完毕，不再有预扣。
        /// </summary>
        internal static void OnTakeoff()
        {
            if (!Active || _fieldsRestored)
            {
                return;
            }
            try
            {
                TryRestoreConsumerFields();
                _fieldsRestored = true;
                Plugin.Log.LogInfo("[Slingshot] 起飞：已恢复建筑 consumer 原功率字段（航程能耗 "
                    + FormatEnergy(_plan != null ? _plan.TotalJ : 0.0)
                    + " 已在蓄能期按 " + (_plan != null ? FormatPowerFromPerTick(_plan.RequiredPowerPerTick) : "-")
                    + " 真实结算；避免卸载工厂把高功率需求写进存档）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 起飞恢复 consumer 字段失败（已隔离）：" + ex.Message);
            }
        }

        /// <summary>
        /// 每 tick 心跳（由 SlingshotVoyage.OnControllerPostfix 调用）：
        ///   · 维持建筑 consumer 的所需功率字段（读档/重算可能把 field 打回原值）；
        ///   · 刷新电网统计并做掉电判定；
        /// 返回非空字符串 = 需要中止航行的原因（0.12.0 起调用方只 Abort，不回滚玩家位置）。
        /// </summary>
        internal static string Heartbeat()
        {
            if (!Active || !Enabled)
            {
                return null;
            }
            try
            {
                PlanetFactory factory = SlingshotVoyage.FindFactory(_plan.PlanetId);
                if (factory == null || factory.powerSystem == null)
                {
                    // 源星球工厂已卸载（玩家离站）：原版电力仿真停止；
                    // 航程能耗已在固定蓄能期按所需功率真实结算完毕，无需继续检查。
                    return null;
                }
                PowerSystem ps = factory.powerSystem;
                if (ps.consumerPool == null || ps.netPool == null)
                {
                    return null;
                }
                int consumerId = _plan.ConsumerId;
                if (consumerId <= 0 || consumerId >= ps.consumerPool.Length
                    || ps.consumerPool[consumerId].id != consumerId)
                {
                    return null; // 建筑被拆：交给航行状态机的时效性检查处理
                }
                // 1) 维持耗电字段（每 tick 所需功率）——仅限蓄能期；起飞后字段已被恢复，不再回填，
                //    避免源工厂卸载时把高功率需求写进存档。
                long perTick = _plan.RequiredPowerPerTick;
                if (!_fieldsRestored)
                {
                    PowerConsumerComponent consumer0 = ps.consumerPool[consumerId];
                    if (consumer0.workEnergyPerTick != perTick || consumer0.idleEnergyPerTick != perTick)
                    {
                        consumer0.workEnergyPerTick = perTick;
                        consumer0.idleEnergyPerTick = perTick;
                        ps.consumerPool[consumerId] = consumer0;
                    }
                }
                PowerConsumerComponent consumer = ps.consumerPool[consumerId];
                int networkId = consumer.networkId;
                if (networkId <= 0 || networkId >= ps.netPool.Length || ps.netPool[networkId] == null)
                {
                    return null;
                }
                PowerNetwork network = ps.netPool[networkId];
                _lastNetworkStored = network.energyStored;
                _lastNetworkCapacity = network.energyCapacity;
                _lastServed = network.energyServed;
                _lastRequired = network.energyRequired;
                _lastRatio = network.energyRequired > 0
                    ? (double)network.energyServed / (double)network.energyRequired
                    : 1.0;
                // 2) 掉电判定：供电率 < 50% 连续 30 tick → 中止
                if (network.energyRequired > 0 && _lastRatio < 0.5)
                {
                    _brownoutTicks++;
                    if (_brownoutTicks >= BrownoutTicksToAbort)
                    {
                        string reason = "电网供电不足（电网 " + networkId + " 供电率 "
                            + (_lastRatio * 100.0).ToString("0") + "%，供电能力 "
                            + FormatPowerFromPerTick(network.energyCapacity) + " / 需求 "
                            + FormatPowerFromPerTick(perTick) + "）";
                        Plugin.Log.LogWarning("[Slingshot] 航行中止：掉电判定触发 —— " + reason);
                        return reason;
                    }
                }
                else
                {
                    _brownoutTicks = 0;
                }
                long tick = SlingshotBuildingCore.CurrentTick;
                if (tick - _lastLogTick > 600)
                {
                    _lastLogTick = tick;
                    Plugin.Log.LogInfo("[Slingshot] 航行能耗（蓄能期）：电网#" + networkId
                        + " 供电率=" + (_lastRatio * 100.0).ToString("0") + "%"
                        + " 供电能力=" + FormatPowerFromPerTick(network.energyCapacity)
                        + " 储能=" + FormatEnergy(network.energyStored)
                        + " 固定蓄能=" + (_plan != null ? _plan.ChargeSeconds.ToString("0.#") + " s" : "-"));
                }
                return null;
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "Energy.Heartbeat", ex);
                return null;
            }
        }

        /// <summary>
        /// 结束能耗：恢复 consumer 原字段（若源工厂仍加载）。
        /// task-14 起不再有"预扣退款"——航程能耗已在蓄能期按所需功率逐 tick 真实结算，结束/中止只做字段还原。
        /// </summary>
        internal static void End(string reason)
        {
            if (!Active)
            {
                return;
            }
            try
            {
                PlanetFactory factory = _plan != null ? SlingshotVoyage.FindFactory(_plan.PlanetId) : null;
                PowerSystem ps = factory != null ? factory.powerSystem : null;
                if (ps != null && ps.consumerPool != null)
                {
                    int consumerId = _plan.ConsumerId;
                    if (consumerId > 0 && consumerId < ps.consumerPool.Length
                        && ps.consumerPool[consumerId].id == consumerId)
                    {
                        PowerConsumerComponent consumer = ps.consumerPool[consumerId];
                        consumer.workEnergyPerTick = _originalWork;
                        consumer.idleEnergyPerTick = _originalIdle;
                        ps.consumerPool[consumerId] = consumer;
                    }
                }
                Plugin.Log.LogInfo("[Slingshot] 能耗结束（" + reason + "）：总能耗="
                    + FormatEnergy(_plan != null ? _plan.TotalJ : 0.0)
                    + " 固定蓄能=" + (_plan != null ? _plan.ChargeSeconds.ToString("0.#") + " s" : "-")
                    + " 所需功率=" + (_plan != null ? FormatPowerFromPerTick(_plan.RequiredPowerPerTick) : "-")
                    + " 计费时长=" + (_plan != null ? _plan.EtaSeconds.ToString("0.##") + " s" : "-")
                    + "（蓄能期真实扣电，无预扣/退款）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 能耗结束处理异常（已隔离）：" + ex.Message);
            }
            Active = false;
            _plan = null;
            _brownoutTicks = 0;
            _fieldsRestored = false;
        }

        /// <summary>读档替换 GameMain.data 前调用：只清状态，不碰旧数据对象。</summary>
        internal static void ForgetForLoad()
        {
            Active = false;
            _plan = null;
            _brownoutTicks = 0;
            _fieldsRestored = false;
            _lastRatio = 1.0;
        }

        /// <summary>结束/异常兜底：恢复 consumer 字段（不退款）。</summary>
        private static void TryRestoreConsumerFields()
        {
            try
            {
                PlanetFactory factory = _plan != null ? SlingshotVoyage.FindFactory(_plan.PlanetId) : null;
                PowerSystem ps = factory != null ? factory.powerSystem : null;
                if (ps == null || ps.consumerPool == null || _plan == null)
                {
                    return;
                }
                int consumerId = _plan.ConsumerId;
                if (consumerId > 0 && consumerId < ps.consumerPool.Length
                    && ps.consumerPool[consumerId].id == consumerId)
                {
                    PowerConsumerComponent consumer = ps.consumerPool[consumerId];
                    consumer.workEnergyPerTick = _originalWork;
                    consumer.idleEnergyPerTick = _originalIdle;
                    ps.consumerPool[consumerId] = consumer;
                }
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------------ 文案/诊断

        /// <summary>把能耗显示成 J/GJ/TJ。</summary>
        internal static string FormatEnergy(double joules)
        {
            if (joules >= 1e12)
            {
                return (joules / 1e12).ToString("0.00") + " TJ";
            }
            if (joules >= 1e9)
            {
                return (joules / 1e9).ToString("0.00") + " GJ";
            }
            if (joules >= 1e6)
            {
                return (joules / 1e6).ToString("0.00") + " MJ";
            }
            return joules.ToString("0") + " J";
        }

        internal static string FormatEnergy(long joules)
        {
            return FormatEnergy((double)joules);
        }

        /// <summary>配置功率文案（GW）。</summary>
        internal static string FormatPowerGW(double gw)
        {
            return gw.ToString("0.##") + " GW";
        }

        /// <summary>J/tick → 功率显示（MW/GW）。</summary>
        internal static string FormatPowerFromPerTick(long perTick)
        {
            double watts = perTick * (double)SlingshotConsts.TicksPerSecond;
            if (watts >= 1e9)
            {
                return (watts / 1e9).ToString("0.00") + " GW";
            }
            return (watts / 1e6).ToString("0.0") + " MW";
        }

        /// <summary>给定距离的能耗估算文案（UI/诊断用）：固定蓄能时长 + 所需功率。</summary>
        internal static string EstimateText(double distanceU)
        {
            try
            {
                // 能耗估算同样固定按基础 4 AU/s 计价，不叠加机甲曲速
                double speed = SlingshotConsts.CruiseSpeedU;
                if (speed < 1.0)
                {
                    speed = 1.0;
                }
                double eta = distanceU / speed;
                double total = SlingshotConfig.PowerGW * 1e9 * eta;
                double charge = SlingshotConfig.ChargeSeconds;
                if (charge < 0.5)
                {
                    charge = 0.5;
                }
                long reqPerTick = (long)Math.Round(total / charge / SlingshotConsts.TicksPerSecond);
                if (reqPerTick < 1L)
                {
                    reqPerTick = 1L;
                }
                return FormatEnergy(total) + "（固定蓄能 " + charge.ToString("0.#") + " s，所需功率 "
                    + FormatPowerFromPerTick(reqPerTick) + "；" + FormatPowerGW(SlingshotConfig.PowerGW)
                    + " × 计费时长 " + eta.ToString("0.##") + " s，按 "
                    + (speed / SlingshotConsts.AU).ToString("0.##") + " AU/s 计价）";
            }
            catch
            {
                return "-";
            }
        }

        /// <summary>蓄能时长（0.12.0 起固定，直接返回配置值；保留方法供窗口/诊断调用）。</summary>
        internal static double EstimateChargeSeconds(double distanceU)
        {
            return SlingshotConfig.ChargeSeconds;
        }

        /// <summary>诊断：能耗配置 + 当前计划 + 上次电网统计 + 下次发射门槛分支。</summary>
        internal static string DumpEnergy()
        {
            StringBuilder sb = new StringBuilder(1100);
            try
            {
                double chargeSec = SlingshotConfig.ChargeSeconds;
                if (chargeSec < 0.5)
                {
                    chargeSec = 0.5;
                }
                sb.AppendLine("[Slingshot] 能耗 / 电网状态（v3.0：PowerGW 默认 "
                    + SlingshotConsts.DefaultPowerGW.ToString("0.##") + "，固定蓄能 "
                    + chargeSec.ToString("0.#") + " s，计费速度固定 "
                    + (SlingshotConsts.CruiseSpeedU / SlingshotConsts.AU).ToString("0.##")
                    + " AU/s 不叠加机甲曲速）");
                sb.AppendLine("  配置: SlingshotPowerGW=" + SlingshotConfig.PowerGW.ToString("0.##")
                    + "（默认 " + SlingshotConsts.DefaultPowerGW.ToString("0.##") + "）"
                    + " 启用=" + Enabled
                    + " 蓄能时长=" + chargeSec.ToString("0.#") + " s（固定，不随距离延长）"
                    + " 1 GW=" + ((long)Math.Round(SlingshotConsts.JoulesPerGWSecond
                        / SlingshotConsts.TicksPerSecond)).ToString("N0") + " J/tick"
                    + "（当前系数基准 " + PerTickJ.ToString("N0") + " J/tick）");
                if (!Enabled)
                {
                    sb.AppendLine("  能耗已关闭（0 = 不做电网校验、不扣电）");
                }
                if (Active && _plan != null)
                {
                    sb.AppendLine("  当前航行能耗计划:");
                    sb.AppendLine("    电网# " + _plan.NetworkId + " consumer=" + _plan.ConsumerId
                        + " workEnergyPerTick=" + _plan.RequiredPowerPerTick.ToString("N0")
                        + "（" + FormatPowerFromPerTick(_plan.RequiredPowerPerTick) + "）");
                    sb.AppendLine("    距离=" + _plan.DistanceAU.ToString("0.00") + " AU（"
                        + (_plan.DistanceU / SlingshotConsts.LightYear).ToString("0.000") + " ly / "
                        + _plan.DistanceU.ToString("N0") + " u）"
                        + " 计费速度=" + _plan.SpeedU.ToString("N0") + " u/s"
                        + " 计费时长=" + _plan.EtaSeconds.ToString("0.##") + " s");
                    sb.AppendLine("    总能耗=" + FormatEnergy(_plan.TotalJ)
                        + " 固定蓄能=" + _plan.ChargeSeconds.ToString("0.#") + " s"
                        + " 蓄能所需功率=" + FormatPowerFromPerTick(_plan.RequiredPowerPerTick));
                    sb.AppendLine("    电网实时: 发电能力=" + FormatPowerFromPerTick(_lastNetworkCapacity)
                        + "（所需 " + FormatPowerFromPerTick(_plan.RequiredPowerPerTick) + "）"
                        + " 储能=" + FormatEnergy(_lastNetworkStored)
                        + " served=" + _lastServed.ToString("N0") + " required=" + _lastRequired.ToString("N0")
                        + " 供电率=" + (_lastRatio * 100.0).ToString("0") + "%"
                        + " 掉电计数=" + _brownoutTicks + "/" + BrownoutTicksToAbort);
                }
                else
                {
                    sb.AppendLine("  当前无航行能耗计划");
                }
                // 若玩家在地面且窗口选好目标：给出下一次发射的估算与门槛分支
                SlingshotBuildingState st;
                if (TryFirstLocalState(out st) && st != null && st.TargetPlanetId > 0)
                {
                    PlanetData target = SlingshotBuildingCore.PlanetById(st.TargetPlanetId);
                    PlanetFactory factory = SlingshotVoyage.FindFactory(st.PlanetId);
                    if (target != null && factory != null)
                    {
                        VectorLF3 buildingUPos;
                        if (SlingshotBuildingCore.TryGetEntityUPosition(factory, st.EntityId, out buildingUPos))
                        {
                            double distanceU = (target.uPosition - buildingUPos).magnitude - target.realRadius;
                            if (distanceU < 1000.0)
                            {
                                distanceU = 1000.0;
                            }
                            sb.AppendLine("  下次发射估算: 距离=" + (distanceU / SlingshotConsts.AU).ToString("0.00")
                                + " AU（" + (distanceU / SlingshotConsts.LightYear).ToString("0.000") + " ly）"
                                + " 能耗=" + EstimateText(distanceU));
                            SlingshotEnergyQuote q;
                            string msg;
                            bool ok = TryQuote(factory, st, out q, out msg);
                            sb.AppendLine("  电网校验（门槛：发电≥所需功率 或 储能≥总能耗，二者其一）: "
                                + (ok ? "通过" : "不通过 → " + msg));
                            if (ok && q.Valid)
                            {
                                sb.AppendLine("    计费时长=" + q.EtaSeconds.ToString("0.##") + " s"
                                    + " 总能耗 E=" + FormatEnergy(q.TotalJ)
                                    + " 固定蓄能=" + q.ChargeSeconds.ToString("0.#") + " s"
                                    + " 所需功率 P=" + FormatPowerFromPerTick(q.RequiredPowerPerTick));
                                sb.AppendLine("    分支① 发电: 当前 " + FormatPowerFromPerTick(q.NetworkCapacityPerTick)
                                    + " vs 所需 " + FormatPowerFromPerTick(q.RequiredPowerPerTick)
                                    + " → " + (q.GateByGeneration ? "达标" : "不达标"));
                                sb.AppendLine("    分支② 储能: 当前 " + FormatEnergy(q.NetworkStoredJ)
                                    + " vs 需要 " + FormatEnergy(q.TotalJ)
                                    + " → " + (q.GateByStorage ? "达标" : "不达标"));
                                sb.AppendLine("    结论=" + (q.GateByGeneration
                                    ? (q.GateByStorage ? "发电达标（储能也达标）" : "发电达标")
                                    : "储能达标"));
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("  [异常] " + ex.GetType().Name + ": " + ex.Message);
            }
            return sb.ToString();
        }

        private static bool TryFirstLocalState(out SlingshotBuildingState st)
        {
            st = null;
            try
            {
                PlanetData planet = GameMain.localPlanet;
                PlanetFactory factory = planet != null ? planet.factory : null;
                if (factory == null || factory.entityPool == null)
                {
                    return false;
                }
                for (int i = 1; i < factory.entityCursor && i < factory.entityPool.Length; i++)
                {
                    if (factory.entityPool[i].id != i || factory.entityPool[i].protoId != (short)SlingshotConsts.ItemId)
                    {
                        continue;
                    }
                    st = SlingshotBuildingCore.TryRegister(factory, i);
                    return st != null;
                }
            }
            catch
            {
            }
            return false;
        }
    }
}
