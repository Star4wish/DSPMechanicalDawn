using System;
using BepInEx.Configuration;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕2715 引力弹弓的常量与配置。
    /// 设计权威：开发文档\引力弹弓-可行性评估报告-v1.3-20261209.md
    ///   · §2.6 模型复用（共享原版 2311 的模型 72，不消耗模型 ID）
    ///   · §2.8 能量方案 E1（机体核心 4×10^8 门槛 + 航行期 2.56×10^8/s 注资）
    ///   · §4.2 补丁清单 / §4.4 不可退出·不可减速压制清单
    /// </summary>
    internal static class SlingshotConsts
    {
        // ------------------------------------------------------------------ ID
        /// <summary>引力弹弓物品/建筑实体 ID。</summary>
        internal const int ItemId = 2715;

        /// <summary>克隆源：原版电磁轨道弹射器（模型 72、isEjector=true、1.8MW/60kW）。</summary>
        internal const int SourceItemId = 2311;

        /// <summary>共享的原版模型 ID（2311 的模型）。只引用、不注册，因此不消耗模型 ID。</summary>
        internal const int ReuseModelId = 72;

        /// <summary>解锁科技 ID（GeneratedTechs 1984「引力弹弓」）。</summary>
        internal const int TechId = 1984;

        /// <summary>建造配方 ID（GeneratedRecipes 8219）。</summary>
        internal const int RecipeId = 8219;

        // ------------------------------------------------------------------ 单位
        /// <summary>逻辑帧率（游戏逻辑固定 60 tick/s）。</summary>
        internal const int TicksPerSecond = 60;

        /// <summary>1 AU = 40,000 u（原版常量，full.cs:192376）。</summary>
        internal const double AU = 40000.0;

        /// <summary>1 ly = 60 AU = 2,400,000 u（full.cs:192378）。</summary>
        internal const double LightYear = 2400000.0;

        /// <summary>默认巡航速度 4 AU/s = 160,000 u/s。</summary>
        internal const double DefaultCruiseSpeedAU = 4.0;

        /// <summary>默认蓄能时间（秒）：0.12.0 起固定 3.0 s（不随距离延长；蓄能期按 E/3s 功率真实扣电）。</summary>
        internal const double DefaultChargeSeconds = 3.0;

        /// <summary>默认触发距离（米，水平距离）：玩家必须站在建筑附近（0.9.1 起 2 → 3）。</summary>
        internal const double DefaultTriggerMeters = 3.0;

        /// <summary>触发距离容差上限（墙面/坡地：按水平距离 + 高度差合并判定，见 SlingshotVoyage.IsPlayerNearBuilding）。</summary>
        internal const double MaxTriggerMeters = 10.0;

        // ------------------------------------------------------------------ 弹射/巡航参数（原版换算见报告 §2.4/§2.5）
        /// <summary>弹射离地高度（u）：高于原版 1,000 u 离站判定阈值。</summary>
        internal const double TakeoffAltitude = 1400.0;

        /// <summary>弹射初始径向速度（u/s），仅用于看一眼升空，随后被巡航覆写接管。</summary>
        internal const double TakeoffSpeed = 6000.0;

        /// <summary>进入巡航的最小地表距离（u）：超过后锁满 warpState / 恒定速度。</summary>
        internal const double CruiseMinAltitude = 4000.0;

        /// <summary>到达段交还 warpCommand 的阈值（距目标行星表面 u）：步长已钳制，贴近近轨退出避免漫长滑行。</summary>
        internal const double DefaultArriveThreshold = 1800.0;

        /// <summary>到达段退出曲速瞬间保留的前进初速（u/s）：平滑落入大气层，避免停在太空慢飞。</summary>
        internal const double ArrivalExitSpeedU = 450.0;

        /// <summary>巡航满速时的 warpState（1 = 原版满曲速隧道视觉）。</summary>
        internal const float CruiseWarpState = 1f;

        // ------------------------------------------------------------------ 能量方案 E1（报告 §2.8）
        /// <summary>机甲核心能量上限门槛：2.56×10^8（机甲核心 Ⅱ / 科技 2102 后为 4×10^8）。</summary>
        internal const double EnergyCapRequired = 2.56e8;

        /// <summary>航行期能量注资速率（/s）：等价原版曲速启动项峰值 1600×160,000。</summary>
        internal const double EnergyPerSecond = 2.56e8;

        /// <summary>单 tick 注资量（约 4.27×10^6）；放 UseWarpEnergy 结算之后，核心 ratio 恒≈1。</summary>
        internal static double EnergyPerTick
        {
            get { return EnergyPerSecond / TicksPerSecond; }
        }

        /// <summary>运行时能量上限校验容差（防止浮点/配置把门槛卡在 2.56e8 边缘）。</summary>
        internal const double EnergyCapTolerance = 1.0;

        // ------------------------------------------------------------------ 弹弓能耗（0.11.0 · issue#3 / v3.0 §1.4 定稿）
        /// <summary>
        /// 默认能耗功率系数（GW；0 = 关闭能耗校验/扣电）。
        /// 公式：E(J) = PowerGW × 1e9 × 预计航时(s)；蓄能固定 3 s，所需功率 P = E / 3 s；
        /// 发射门槛：电网发电能力 ≥ P **或** 储能 ≥ E（二者其一）。
        /// 有效速度 = 4 AU/s 时化简：P(GW) = 距离(AU) / 15，E(GJ) = 距离(AU) / 5。
        /// v3.0 定稿 0.8：2 ly(120 AU)=8 GW/24 GJ、3 ly=12 GW/36 GJ、5 ly=20 GW/60 GJ；
        /// 同星系按距离自然分层（0.6 AU≈40 MW/120 MJ；1000 u 下限≈1.7 MW/5 MJ）。
        /// </summary>
        internal const double DefaultPowerGW = 0.8;

        /// <summary>1 GW 的每秒焦耳数。</summary>
        internal const double JoulesPerGWSecond = 1e9;

        // ------------------------------------------------------------------ 诊断/日志
        /// <summary>同一条状态日志的最小间隔（tick）。</summary>
        internal const int StatusLogIntervalTicks = 300;

        /// <summary>巡航速度（u/s）= 配置值 × AU。</summary>
        internal static double CruiseSpeedU
        {
            get { return SlingshotConfig.SpeedAU * AU; }
        }

        /// <summary>单帧巡航位移（u）。</summary>
        internal static double CruiseStepPerTick
        {
            get { return CruiseSpeedU / TicksPerSecond; }
        }

        /// <summary>蓄能 tick 数（至少 1）。</summary>
        internal static long ChargeTicks
        {
            get
            {
                double ticks = SlingshotConfig.ChargeSeconds * TicksPerSecond;
                if (ticks < 1.0)
                {
                    ticks = 1.0;
                }
                return (long)Math.Round(ticks);
            }
        }

        /// <summary>把 AU 距离转成"预计航时"文案（秒），按配置基础速度计算。</summary>
        internal static string FormatEta(double distanceAU)
        {
            return FormatEta(distanceAU, CruiseSpeedU);
        }

        /// <summary>把 AU 距离转成"预计航时"文案（按给定 u/s 速度；0.10.0 起巡航速度含机甲曲速加成）。</summary>
        internal static string FormatEta(double distanceAU, double speedU)
        {
            double speed = speedU / AU;
            if (speed <= 0.0)
            {
                speed = DefaultCruiseSpeedAU;
            }
            double seconds = distanceAU / speed;
            if (seconds < 60.0)
            {
                return seconds.ToString("0") + " s";
            }
            return (seconds / 60.0).ToString("0.0") + " min";
        }
    }

    /// <summary>建筑侧状态（UI/日志用）。</summary>
    internal enum SlingshotStatus
    {
        Idle = 0,
        /// <summary>蓄能中（默认 3 s 固定，玩家须仍在触发距离内）。</summary>
        Charging = 1,
        /// <summary>已弹射，航行中。</summary>
        Cruising = 2,
        /// <summary>到达段（控制权已交还原版曲速降速）。</summary>
        Arriving = 3,
        /// <summary>没有选择目标星球。</summary>
        NoTarget = 4,
        /// <summary>目标已失效（星球不存在，或为弹弓所在星球）。</summary>
        TargetInvalid = 5,
        /// <summary>玩家不在触发距离内。</summary>
        NotNear = 6,
        /// <summary>机甲核心能量上限不足 2.56×10^8（未研究机甲核心 Ⅱ / 2102）。</summary>
        LowEnergy = 7,
        /// <summary>正在太空中（不在行星表面，不能发射）。</summary>
        NotOnPlanet = 8,
    }

    /// <summary>航行阶段（L0–L2 + 到达，见报告 §4.3）。</summary>
    internal enum VoyagePhase
    {
        None = 0,
        /// <summary>L0 蓄能：建筑播炮口动画，玩家须留在 2 m 内。</summary>
        Charging = 1,
        /// <summary>L1 弹射离地：已把玩家送到地表上方 1,400 u，等待引擎自动 LeavePlanet。</summary>
        Takeoff = 2,
        /// <summary>L2 巡航：4 AU/s 恒定速度 + homing，warpCommand=false。</summary>
        Cruise = 3,
        /// <summary>到达：已把 warpCommand 交还原版（4,000 u 触发退出 + 0.25 s 衰减）。</summary>
        Arriving = 4,
        /// <summary>结束（原版已接管，或中止）。</summary>
        Done = 5,
    }

    /// <summary>
    /// 〔引力弹弓〕运行期配置（懒初始化；Install 时调用 Init）。
    /// 全部 try/catch + null 兜底：配置缺失时按默认值工作。
    /// BepInEx 配置节统一用 "Features"（与质量驱动器等现有特性一致）。
    /// </summary>
    internal static class SlingshotConfig
    {
        private static ConfigEntry<bool> _enabled;
        private static ConfigEntry<float> _speedAU;
        private static ConfigEntry<float> _chargeSeconds;
        private static ConfigEntry<float> _triggerMeters;
        private static ConfigEntry<bool> _energyInjection;
        private static ConfigEntry<bool> _cruiseInvincible;
        private static ConfigEntry<int> _arriveThreshold;
        private static ConfigEntry<float> _powerGW;

        /// <summary>总开关：关闭后 2715 只保留建筑外观，弹射 UI/补丁全部停用。</summary>
        internal static bool Enabled
        {
            get { return _enabled == null || _enabled.Value; }
        }

        /// <summary>巡航速度（AU/s），默认 4.0；钳到 [1, 20] 防手滑。</summary>
        internal static double SpeedAU
        {
            get
            {
                float v = _speedAU != null ? _speedAU.Value : (float)SlingshotConsts.DefaultCruiseSpeedAU;
                if (v < 1f)
                {
                    v = 1f;
                }
                if (v > 20f)
                {
                    v = 20f;
                }
                return v;
            }
        }

        /// <summary>蓄能时间（秒），默认 3.0；钳到 [0.5, 5]。</summary>
        internal static double ChargeSeconds
        {
            get
            {
                float v = _chargeSeconds != null ? _chargeSeconds.Value : (float)SlingshotConsts.DefaultChargeSeconds;
                if (v < 0.5f)
                {
                    v = 0.5f;
                }
                if (v > 5f)
                {
                    v = 5f;
                }
                return v;
            }
        }

        /// <summary>触发距离（米），默认 3.0；钳到 [1, 10]。</summary>
        internal static double TriggerMeters
        {
            get
            {
                float v = _triggerMeters != null ? _triggerMeters.Value : (float)SlingshotConsts.DefaultTriggerMeters;
                if (v < 1f)
                {
                    v = 1f;
                }
                if (v > (float)SlingshotConsts.MaxTriggerMeters)
                {
                    v = (float)SlingshotConsts.MaxTriggerMeters;
                }
                return v;
            }
        }

        /// <summary>E1 能量注资（报告 §2.8）：关闭后靠原版 UseWarpEnergy 真实扣费，可能中途掉出曲速。</summary>
        internal static bool EnergyInjection
        {
            get { return _energyInjection == null || _energyInjection.Value; }
        }

        /// <summary>巡航期无敌（报告 §4.4 #6 / D6 建议）：默认 true，避免黑雾/撞击让"不可退出"变成死亡中断。</summary>
        internal static bool CruiseInvincible
        {
            get { return _cruiseInvincible == null || _cruiseInvincible.Value; }
        }

        /// <summary>到达段交还控制权的距离阈值（距目标表面 u），默认 1,800；钳到 [500, 30,000]。</summary>
        internal static double ArriveThreshold
        {
            get
            {
                int v = _arriveThreshold != null ? _arriveThreshold.Value : (int)SlingshotConsts.DefaultArriveThreshold;
                if (v < 500)
                {
                    v = 500;
                }
                if (v > 30000)
                {
                    v = 30000;
                }
                return v;
            }
        }

        /// <summary>
        /// 〔0.11.0 · issue#3 / v3.0 §1.4〕弹弓能耗功率系数（GW，默认 0.8；0 = 关闭能耗）。
        /// 航程总能耗 E = PowerGW × 1e9 × 预计航时(秒)；蓄能固定 3 s，所需功率 P = E / 3 s；
        /// 发射前要求电网发电能力 ≥ P **或** 储能 ≥ E（二者其一）。
        /// </summary>
        internal static double PowerGW
        {
            get
            {
                if (_powerGW == null)
                {
                    return SlingshotConsts.DefaultPowerGW;
                }
                float v = _powerGW.Value;
                if (v < 0f)
                {
                    v = 0f;
                }
                if (v > 100f)
                {
                    v = 100f;
                }
                return v;
            }
        }

        internal static void Init(ConfigFile config)
        {
            try
            {
                if (config == null)
                {
                    Plugin.Log.LogWarning("[Slingshot] 配置不可用，全部使用默认值");
                    return;
                }
                _enabled = config.Bind(
                    "Features",
                    "EnableSlingshot",
                    true,
                    "启用 2715 引力弹弓（目标选择 UI + 发射 + 4 AU/s 不可退出航行 + 到达降速）。关闭后 2715 仅保留建筑外观。");
                _speedAU = config.Bind(
                    "Features",
                    "SlingshotSpeedAU",
                    (float)SlingshotConsts.DefaultCruiseSpeedAU,
                    "引力弹弓基础巡航速度（AU/s，1-20，默认 4）。1 AU = 40,000 u；4 AU/s = 160,000 u/s；"
                    + "航行期有效速度 = 基础速度 + 机甲曲速贡献。");
                _chargeSeconds = config.Bind(
                    "Features",
                    "SlingshotChargeSeconds",
                    (float)SlingshotConsts.DefaultChargeSeconds,
                    "发射前蓄能时间（秒，0.5-5）：0.12.0 起**固定蓄能**（默认 3.0 s），不再随航程延长；"
                    + "蓄能期建筑耗电功率 = 总能耗 E / 该时长，因此发电能力或储能池足够才能按时蓄满。");
                // 0.12.0 迁移：旧默认 1.5 s 已被 BepInEx 写进用户配置；未自定义时跟随新默认 3.0 s。
                if (_chargeSeconds != null && System.Math.Abs(_chargeSeconds.Value - 1.5f) < 0.001f
                    && System.Math.Abs((float)SlingshotConsts.DefaultChargeSeconds - 1.5f) > 0.001f)
                {
                    _chargeSeconds.Value = (float)SlingshotConsts.DefaultChargeSeconds;
                    Plugin.Log.LogInfo("[Slingshot] 蓄能时间配置迁移：1.5s → "
                        + SlingshotConsts.DefaultChargeSeconds.ToString("0.##") + "s（0.12.0 固定蓄能默认值）");
                }
                _triggerMeters = config.Bind(
                    "Features",
                    "SlingshotTriggerMeters",
                    (float)SlingshotConsts.DefaultTriggerMeters,
                    "发射触发距离（米，1-10）：点「弹射」时玩家的水平距离必须在建筑该范围内。");
                // 0.9.1 迁移：旧默认 2 m 已被 BepInEx 写进用户的配置文件；未自定义时跟随新默认 3 m。
                if (_triggerMeters != null && System.Math.Abs(_triggerMeters.Value - 2f) < 0.001f
                    && System.Math.Abs((float)SlingshotConsts.DefaultTriggerMeters - 2f) > 0.001f)
                {
                    _triggerMeters.Value = (float)SlingshotConsts.DefaultTriggerMeters;
                    Plugin.Log.LogInfo("[Slingshot] 触发距离配置迁移：2m → "
                        + SlingshotConsts.DefaultTriggerMeters.ToString("0.##") + "m（旧版默认值）");
                }
                _energyInjection = config.Bind(
                    "Features",
                    "SlingshotEnergyInjection",
                    true,
                    "E1 能量方案（默认 true）：航行期每 tick 给机甲 coreEnergy 注资 2.56×10^8/s（等价曲速启动项峰值），"
                    + "保留原版真实扣费，避免中途掉出曲速；与弹弓电网发射门槛无关。");
                _cruiseInvincible = config.Bind(
                    "Features",
                    "SlingshotCruiseInvincible",
                    true,
                    "巡航期无敌：航行中每帧刷新 invincibleTicks，避免与黑雾/撞击交战导致死亡中断（报告 §4.4 #6 建议）。");
                _arriveThreshold = config.Bind(
                    "Features",
                    "SlingshotArriveThreshold",
                    (int)SlingshotConsts.DefaultArriveThreshold,
                    "到达段阈值（u）：距目标行星表面小于该值时把 warpCommand 交还原版曲速（500-30000，默认 1800）。");
                // issue#5 迁移：旧默认 8000 已被 BepInEx 写进用户配置；未自定义时跟随新默认 1800。
                if (_arriveThreshold.Value == 8000)
                {
                    _arriveThreshold.Value = (int)SlingshotConsts.DefaultArriveThreshold;
                    Plugin.Log.LogInfo("[Slingshot] 已自动迁移旧配置 SlingshotArriveThreshold: 8000 -> " + _arriveThreshold.Value);
                }
                _powerGW = config.Bind(
                    "Features",
                    "SlingshotPowerGW",
                    (float)SlingshotConsts.DefaultPowerGW,
                    "弹弓能耗功率系数（GW，0-100，默认 0.8）：航程总能耗 E = 系数×1e9×预计航时(秒)；"
                    + "蓄能固定 3 s，所需功率 P = E/3s；发射前要求电网发电能力 ≥ P 或储能 ≥ E（二者其一），否则拒绝发射。"
                    + "0.8 且有效速度=4 AU/s 时：P(GW)=距离(AU)/15、E(GJ)=距离(AU)/5；"
                    + "2 ly=8 GW/24 GJ、3 ly=12 GW/36 GJ、5 ly=20 GW/60 GJ；同星系按距离自然分层。"
                    + "0 = 关闭能耗校验与扣电。注意：旧配置文件可能保留旧默认值 1，需清理该键才会采用 0.8。");
                Plugin.Log.LogInfo(
                    "[Slingshot] 配置: Enabled=" + Enabled
                    + " Speed=" + SpeedAU.ToString("0.##") + "AU/s(" + SlingshotConsts.CruiseSpeedU.ToString("0") + "u/s)"
                    + " Charge=" + ChargeSeconds.ToString("0.##") + "s"
                    + " Trigger=" + TriggerMeters.ToString("0.##") + "m"
                    + " EnergyInjection=" + EnergyInjection
                    + " CruiseInvincible=" + CruiseInvincible
                    + " PowerGW=" + PowerGW.ToString("0.##")
                    + " ArriveThreshold=" + ArriveThreshold.ToString("0") + "u");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Slingshot] 配置初始化失败: " + ex);
            }
        }
    }
}
