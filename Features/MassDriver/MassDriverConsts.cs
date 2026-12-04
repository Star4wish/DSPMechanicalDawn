using BepInEx.Configuration;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 2706 质量驱动器（改造版电磁轨道弹射器）的常量。
    /// 规格来源：_analysis/spec-machines.md §4 / 开发文档 §12。
    /// </summary>
    internal static class MassDriverConsts
    {
        /// <summary>质量驱动器物品 ID（克隆 2311 电磁轨道弹射器，模型 705，BuildIndex 816）。</summary>
        internal const int DriverItemId = 2706;

        /// <summary>克隆源：原版电磁轨道弹射器。</summary>
        internal const int SourceEjectorItemId = 2311;

        /// <summary>太阳帆物品 ID（发射成本 / 原版弹射器弹药）。</summary>
        internal const int SolarSailItemId = 1501;

        /// <summary>每发消耗的帆总数（帆模式）：1 真帆（原版消耗，入轨）+ 19 帆（质量驱动器推进剂）。</summary>
        internal const int SailPerShot = 20;

        /// <summary>网模式每发消耗的帆数：只给原版弹射器喂 1 张真帆（用于弹射动画/入轨），推进剂由减速网代替。</summary>
        internal const int SailPerShotNetMode = 1;

        /// <summary>
        /// 减速网（货物制动网）在设计文档里的 DocId（规格 §12.7.5：45089 → 运行时 ID 6188，堆叠 20）。
        /// 运行时 ID 由 <see cref="BrakeNetItemId"/> 从 `Data/GeneratedItems.Materials` 按 DocId 动态解析，**不要硬编码 6188/6196**。
        /// </summary>
        internal const int BrakeNetDocId = 45089;

        /// <summary>网模式每发消耗的减速网数量。</summary>
        internal const int BrakeNetPerShot = 1;

        /// <summary>帆缓存上限。等于一发消耗量：塞满 = 可打一发。</summary>
        internal const int SailBufferMax = 20;

        /// <summary>单发货物堆叠上限（即使物品堆叠更大也限到 100，避免一发 200 破坏平衡）。</summary>
        internal const int CargoHardCap = 100;

        internal const int TicksPerSecond = 60;

        internal const int DefaultIntervalSeconds = 30;

        internal const int DefaultLaunchTimeoutSeconds = 120;

        /// <summary>
        /// 机械兜底 1（v0.4）：装填后超过这么多 tick 仍「完全没开始充能」（`direction==0 && time==0`）
        /// 就认为原版弹射器不会自己发射（没轨道窗口/角度不在 5°–60°/轨道无效），按「机械发射成功」交付，
        /// 避免质量驱动器永久卡死在 Launching。180 tick = 3 秒。
        /// </summary>
        internal const int LaunchFallbackTicks = 180;

        /// <summary>
        /// 机械兜底 2（v0.4）：无论充能进度如何，装填超过这么多 tick 仍观测不到 `fired` 就兜底交付。
        /// 1800 tick = 30 秒（给低功率慢慢充能留足余量）。
        /// </summary>
        internal const int LaunchLongFallbackTicks = 1800;

        /// <summary>每帧扫描实体的间隔（tick）。</summary>
        internal const int ScanIntervalTicks = 60;

        /// <summary>
        /// E（真发射排障）：ejector.localRot 的本地 Y 与地表法线夹角超过该值就认为安装坐标系被摆歪
        /// （DevConsole `build` 用 LookRotation 摆放时会出现），此时用 Maths.SphericalRotation 校正。
        /// 正常建造出来的建筑本地 Y = 地表法线（夹角≈0），不会被改。15° 以内视为正常容差。
        /// </summary>
        internal const float LocalFrameMaxAngleDeg = 15f;

        /// <summary>同一台驱动的状态日志最短间隔（tick）。</summary>
        internal const int StatusLogIntervalTicks = 600;

        /// <summary>
        /// 〔0.5.0 · #11〕每发发射数量 = **该货物一个堆叠**（`ItemProto.StackSize`）。
        /// 用户口径：质量驱动器物品堆叠 30、货物减速网堆叠 200，所以减速网一发就是 200 张。
        /// 拿不到 StackSize 时按 1 处理（不会把发射变成 0）。
        /// </summary>
        internal static int ShotStackSize(int itemId)
        {
            int stack = 0;
            try
            {
                ItemProto proto = LDB.items.Select(itemId);
                if (proto != null)
                {
                    stack = proto.StackSize;
                }
            }
            catch
            {
            }
            if (stack <= 0)
            {
                stack = 1;
            }
            return stack;
        }

        /// <summary>货舱内最多缓存几个堆叠（至少要能放下 1 个堆叠，否则永远发不出去）。</summary>
        internal const int CargoBufferStacks = 3;

        /// <summary>
        /// 货物缓冲上限（0.5.0）：= 堆叠数 × <see cref="CargoBufferStacks"/>，夹到 [10, 1200]。
        /// 不再固定 100 —— 减速网堆叠 200 时必须能整堆装进货舱，否则「每次 1 堆叠」永远凑不满。
        /// </summary>
        internal static int CargoCapacity(int itemId)
        {
            int stack = ShotStackSize(itemId);
            int cap = stack * CargoBufferStacks;
            if (cap < 10)
            {
                cap = 10;
            }
            if (cap > 1200)
            {
                cap = 1200;
            }
            return cap;
        }

        internal static string ItemName(int itemId)
        {
            try
            {
                ItemProto proto = LDB.items.Select(itemId);
                if (proto != null && !string.IsNullOrEmpty(proto.name))
                {
                    return proto.name + "(" + itemId + ")";
                }
            }
            catch
            {
            }
            return "item(" + itemId + ")";
        }

        private static int _brakeNetItemId = -1;

        /// <summary>
        /// 减速网运行时物品 ID：优先用配置覆盖值；否则从 `Data/GeneratedItems.Materials` 里找 `DocId == 45089` 的 `Id`
        /// （设计文档 DocId 45089 → 运行时 6188，但这里不硬编码，避免后续 ID 重排）。0 = 未注册/找不到（网模式自动不可用）。
        /// </summary>
        internal static int BrakeNetItemId
        {
            get
            {
                if (_brakeNetItemId >= 0)
                {
                    return _brakeNetItemId;
                }
                int id = 0;
                try
                {
                    int overrideId = MassDriverConfig.BrakeNetItemIdOverride;
                    if (overrideId > 0)
                    {
                        id = overrideId;
                    }
                    else
                    {
                        DSPMechDawn.Data.ItemDef[] materials = DSPMechDawn.Data.GeneratedItems.Materials;
                        if (materials != null)
                        {
                            for (int i = 0; i < materials.Length; i++)
                            {
                                if (materials[i].DocId == BrakeNetDocId && materials[i].Id > 0)
                                {
                                    id = materials[i].Id;
                                    break;
                                }
                            }
                        }
                    }
                }
                catch (System.Exception ex)
                {
                    Plugin.Log.LogWarning("[MassDriver] 解析减速网物品 ID 失败（网模式不可用）: " + ex.Message);
                    id = 0;
                }
                _brakeNetItemId = id;
                if (id > 0)
                {
                    Plugin.Log.LogInfo("[MassDriver] 减速网物品 ID = " + id + "（DocId " + BrakeNetDocId + "），网模式可用");
                }
                else
                {
                    Plugin.Log.LogWarning("[MassDriver] 未找到减速网物品（DocId " + BrakeNetDocId + "），网模式自动停用，只能用帆模式（每发 20 帆）");
                }
                return _brakeNetItemId;
            }
        }

        /// <summary>测试/重载用：清掉解析缓存。</summary>
        internal static void ResetBrakeNetItemId()
        {
            _brakeNetItemId = -1;
        }
    }

    /// <summary>质量驱动器状态码（对应规格 §12.3 的状态表，用于日志/后续 UI）。</summary>
    internal enum MassDriverStatus
    {
        Idle = 0,
        WaitCargo = 1,
        WaitSail = 2,
        WaitWindow = 3,
        Launching = 4,
        TargetMissing = 5,
        NoSlot = 6,
        LaunchTimeout = 7,
        /// <summary>网模式不可用：目标塔没有减速网（且帆不足以走帆模式）。</summary>
        NoNet = 8,
        /// <summary>
        /// 等待发射窗口 / 发射受阻：已装填并喂了 1 张真帆，但超过 180/1800 tick 仍未观测到原版真实发射。
        /// 此时**不扣帆、不伪造交付**，帆与货物保留在缓冲里（可取出），到 LaunchTimeout 才取消并全额退帆。
        /// </summary>
        LaunchBlocked = 9,
    }

    /// <summary>
    /// 运行期配置（懒初始化；Init 在 Feature Install 时调用）。
    /// 全部用 try/catch + null 兜底，保证配置缺失时功能仍按默认值工作。
    /// </summary>
    internal static class MassDriverConfig
    {
        private static ConfigEntry<bool> _enabled;
        private static ConfigEntry<int> _intervalSeconds;
        private static ConfigEntry<int> _launchTimeoutSeconds;
        private static ConfigEntry<int> _workPowerMW;
        private static ConfigEntry<bool> _enableBrakeNet;
        private static ConfigEntry<int> _brakeNetItemIdOverride;
        private static ConfigEntry<bool> _flightAnimation;

        internal static bool Enabled
        {
            get { return _enabled == null || _enabled.Value; }
        }

        internal static long IntervalTicks
        {
            get
            {
                int sec = _intervalSeconds != null ? _intervalSeconds.Value : MassDriverConsts.DefaultIntervalSeconds;
                if (sec < 3)
                {
                    sec = 3;
                }
                if (sec > 120)
                {
                    sec = 120;
                }
                return (long)sec * MassDriverConsts.TicksPerSecond;
            }
        }

        internal static long LaunchTimeoutTicks
        {
            get
            {
                int sec = _launchTimeoutSeconds != null ? _launchTimeoutSeconds.Value : MassDriverConsts.DefaultLaunchTimeoutSeconds;
                if (sec < 10)
                {
                    sec = 10;
                }
                return (long)sec * MassDriverConsts.TicksPerSecond;
            }
        }

        /// <summary>0/负数 = 保持克隆自 2311 的原版功率；默认 30（设计 §8.3：工作 30MW / 待机 1MW）。</summary>
        internal static int WorkPowerMW
        {
            get { return _workPowerMW != null ? _workPowerMW.Value : 30; }
        }

        /// <summary>是否启用减速网（网）模式。关闭后每发固定消耗 20 帆。</summary>
        internal static bool EnableBrakeNet
        {
            get { return _enableBrakeNet == null || _enableBrakeNet.Value; }
        }

        /// <summary>减速网物品 ID 覆盖值；0 = 自动从 GeneratedItems 解析（45089 → 6188）。</summary>
        internal static int BrakeNetItemIdOverride
        {
            get { return _brakeNetItemIdOverride != null ? _brakeNetItemIdOverride.Value : 0; }
        }

        /// <summary>
        /// 〔0.6.0 · #1〕货物抛射动画（默认**开启**）：每次发射（1 个堆叠）生成 **1 个**飞行货物包裹，
        /// 从驱动器抛向解析后的目标塔，落地入库。关闭则即时入库、无动画。
        /// 原版太阳帆发射动画（300 道蓝光）已在逻辑里彻底屏蔽，不再使用。
        /// </summary>
        internal static bool FlightAnimation
        {
            get { return _flightAnimation == null || _flightAnimation.Value; }
        }

        internal static void Init(ConfigFile config)
        {
            try
            {
                if (config == null)
                {
                    Plugin.Log.LogWarning("[MassDriver] 配置不可用，全部使用默认值");
                    return;
                }
                _enabled = config.Bind(
                    "Features",
                    "EnableMassDriver",
                    true,
                    "启用 2706 质量驱动器行为（发射 + 货物交付）。关闭后 2706 仅保留外观。");
                _intervalSeconds = config.Bind(
                    "Features",
                    "MassDriverIntervalSeconds",
                    MassDriverConsts.DefaultIntervalSeconds,
                    "质量驱动器两次发射的最小间隔（秒，3-120）。");
                _launchTimeoutSeconds = config.Bind(
                    "Features",
                    "MassDriverLaunchTimeoutSeconds",
                    MassDriverConsts.DefaultLaunchTimeoutSeconds,
                    "装填 1 帆后等待原版弹射器开火的超时（秒）。超时则取消防火并退回 19 帆（1 帆视为损失）。");
                _workPowerMW = config.Bind(
                    "Features",
                    "MassDriverWorkPowerMW",
                    30,
                    "质量驱动器工作功率（MW），待机为其 1/30（即 30MW / 1MW，设计 §8.3）。-1 = 保持克隆自 2311 的原版功率（约 1.8MW）。");
                // 配置迁移（0.3.4）：旧默认值是 0（=保持原版 1.8MW），新设计口径是 30MW/1MW。
                // BepInEx 会把旧 cfg 里的 0 持久化保留，导致老用户升级后仍是 1.8MW；这里把 0 迁移成 30，
                // 需要「保持原版功率」的用户请显式改成 -1。
                if (_workPowerMW.Value == 0)
                {
                    _workPowerMW.Value = 30;
                    try
                    {
                        config.Save();
                    }
                    catch
                    {
                    }
                    Plugin.Log.LogInfo("[MassDriver] 旧配置 MassDriverWorkPowerMW=0 已迁移为新默认 30MW（保持原版请设 -1）。");
                }
                _enableBrakeNet = config.Bind(
                    "Features",
                    "MassDriverEnableBrakeNet",
                    true,
                    "启用减速网模式（规格 §12.7.5 MVP）：目标星际物流塔有减速网槽位且 count>=1 时，"
                    + "每发只消耗 1 帆 + 1 网（网从目标塔扣除），否则消耗 20 帆。");
                _brakeNetItemIdOverride = config.Bind(
                    "Features",
                    "MassDriverBrakeNetItemId",
                    0,
                    "减速网物品 ID 覆盖值。0 = 自动从 Data/GeneratedItems 解析（设计中 DocId 45089 → 运行时 6188，不要硬编码）。");
                _flightAnimation = config.Bind(
                    "Features",
                    "MassDriverCargoProjectile",
                    true,
                    "货物抛射动画（0.6.0 起新键名，避免沿用到 0.5.x 的 false）：true（默认）= 每次发射（1 个堆叠）生成 1 个飞行货物包裹并飞向目标塔落地入库；false = 即时入库无动画。原版太阳帆动画已屏蔽。");
                Plugin.Log.LogInfo(
                    "[MassDriver] 配置: Enabled=" + Enabled
                    + " Interval=" + (_intervalSeconds != null ? _intervalSeconds.Value : MassDriverConsts.DefaultIntervalSeconds) + "s"
                    + " LaunchTimeout=" + (_launchTimeoutSeconds != null ? _launchTimeoutSeconds.Value : MassDriverConsts.DefaultLaunchTimeoutSeconds) + "s"
                    + " WorkPowerMW=" + WorkPowerMW
                    + " EnableBrakeNet=" + EnableBrakeNet
                    + " BrakeNetItemIdOverride=" + BrakeNetItemIdOverride);
            }
            catch (System.Exception ex)
            {
                Plugin.Log.LogError("[MassDriver] 配置初始化失败: " + ex);
            }
        }
    }
}
