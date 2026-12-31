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

        /// <summary>质量驱动器本体货物减速网独立缓冲上限（用户定稿 20）。</summary>
        internal const int BrakeNetBufferMax = 20;

        /// <summary>〔#4〕质量驱动器逐级提速科技 ID（S3 黄糖 / S4 橙糖 / S5 紫糖；避开 1993 分子装配枢纽）。</summary>
        internal const int SpeedTech1Id = 1990;
        internal const int SpeedTech2Id = 1991;
        internal const int SpeedTech3Id = 1992;

        /// <summary>读取质量驱动器已解锁的最高提速科技等级（0..3）。</summary>
        internal static int GetSpeedTechLevel()
        {
            try
            {
                GameHistoryData h = GameMain.history;
                if (h == null) return 0;
                if (h.TechUnlocked(SpeedTech3Id)) return 3;
                if (h.TechUnlocked(SpeedTech2Id)) return 2;
                if (h.TechUnlocked(SpeedTech1Id)) return 1;
            }
            catch
            {
            }
            return 0;
        }

        /// <summary>实际发射间隔（秒）：默认 16→12→8→4，若配置改过基础值则按 1.0/0.75/0.50/0.25 缩放且≥1s。</summary>
        internal static int GetEffectiveIntervalSeconds()
        {
            int baseSec = MassDriverConfig.BaseIntervalSeconds;
            int level = GetSpeedTechLevel();
            double factor = level == 3 ? 0.25 : (level == 2 ? 0.50 : (level == 1 ? 0.75 : 1.0));
            int sec = (int)System.Math.Round(baseSec * factor);
            if (sec < 1) sec = 1;
            return sec;
        }

        internal static long GetEffectiveIntervalTicks()
        {
            return (long)GetEffectiveIntervalSeconds() * TicksPerSecond;
        }

        /// <summary>帆缓存上限。等于一发消耗量：塞满 = 可打一发。</summary>
        internal const int SailBufferMax = 20;

        /// <summary>单发货物堆叠上限（即使物品堆叠更大也限到 100，避免一发 200 破坏平衡）。</summary>
        internal const int CargoHardCap = 100;

        internal const int TicksPerSecond = 60;

        internal const int DefaultIntervalSeconds = 16;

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

        /// <summary>UI 用物品显示名（按当前语言，不带内部 ID）；空/未找到时回退 #id。日志仍用 <see cref="ItemName"/>。</summary>
        internal static string ItemDisplayName(int itemId)
        {
            try
            {
                ItemProto proto = LDB.items.Select(itemId);
                if (proto != null && !string.IsNullOrEmpty(proto.name))
                {
                    return proto.name;
                }
            }
            catch
            {
            }
            return "#" + itemId;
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

        internal static bool Enabled
        {
            get { return _enabled == null || _enabled.Value; }
        }

        internal static int BaseIntervalSeconds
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
                return sec;
            }
        }

        internal static long IntervalTicks
        {
            get
            {
                return MassDriverConsts.GetEffectiveIntervalTicks();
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

        /// <summary>是否启用货物减速网消耗（每发消耗 1 个，本体槽位上限 20）。</summary>
        internal static bool EnableBrakeNet
        {
            get { return _enableBrakeNet == null || _enableBrakeNet.Value; }
        }

        /// <summary>（旧版兼容）减速网物品 ID 覆盖值；0 = 自动从 GeneratedItems 解析（45089 → 6188）。</summary>
        internal static int BrakeNetItemIdOverride
        {
            get { return _brakeNetItemIdOverride != null ? _brakeNetItemIdOverride.Value : 0; }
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
                    "启用 2706 质量驱动器：货舱攒够一个物品堆叠（ItemProto.StackSize）即直接投送到同星系的行星物流站或星际物流站；启用货物减速网消耗时，每次发射会消耗本体槽位中的 1 张货物减速网。关闭后 2706 仅保留外观。\n"
                    + "Enable the 2706 Mass Driver: once the cargo hold holds one full item stack (ItemProto.StackSize), it is delivered directly to a planetary or interstellar logistics station in the same star system; when brake-net consumption is enabled, each launch consumes one Cargo Braking Net from the driver's own buffer. When disabled, the 2706 is cosmetic only.");
                _intervalSeconds = config.Bind(
                    "Features",
                    "MassDriverIntervalSeconds",
                    MassDriverConsts.DefaultIntervalSeconds,
                    "质量驱动器两次投送之间的最小间隔（秒，3-120，默认 16）。每发投送后进入该冷却。\n"
                    + "Minimum interval between two deliveries in seconds (3-120, default 16). Each delivery enters this cooldown.");
                // 0.8.5：用户要求发射频率提高到每 16 秒一次；旧默认值 30 迁移为 16，
                // 避免 BepInEx 把已写入 cfg 的旧默认 30 永久保留。
                if (_intervalSeconds.Value == 30)
                {
                    _intervalSeconds.Value = 16;
                    try
                    {
                        config.Save();
                    }
                    catch
                    {
                    }
                    Plugin.Log.LogInfo("[MassDriver] 旧配置 MassDriverIntervalSeconds=30 已迁移为 16 秒。");
                }
                _launchTimeoutSeconds = config.Bind(
                    "Features",
                    "MassDriverLaunchTimeoutSeconds",
                    MassDriverConsts.DefaultLaunchTimeoutSeconds,
                    "（旧版兼容）发射等待超时（秒，默认 120）。v0.5.0 起改为即时直接投送，不再等待太阳帆或原版弹射器开火，本项不再参与发射判定，仅保留以兼容旧配置文件。\n"
                    + "(Legacy compatibility) Launch wait timeout in seconds (default 120). Since v0.5.0 delivery is immediate and direct: it no longer waits for solar sails or the vanilla ejector to fire, so this value no longer affects launches and is kept only for old config files.");
                _workPowerMW = config.Bind(
                    "Features",
                    "MassDriverWorkPowerMW",
                    30,
                    "质量驱动器工作功率（MW），待机功率为其 1/30（默认 30 MW 工作 / 1 MW 待机）。-1 = 保持克隆自 2311 的原版功率（约 1.8 MW）。\n"
                    + "Mass Driver work power in MW; idle power is 1/30 of it (default 30 MW work / 1 MW idle). -1 = keep the vanilla power cloned from the 2311 ejector (about 1.8 MW).");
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
                    "是否启用货物减速网消耗：每次发射消耗质量驱动器本体槽位中的 1 张货物减速网（6188，上限 20）。\n"
                    + "Enable Cargo Braking Net consumption: each launch consumes 1 net (6188) from the driver's own net buffer (capacity 20).");
                _brakeNetItemIdOverride = config.Bind(
                    "Features",
                    "MassDriverBrakeNetItemId",
                    0,
                    "（旧版兼容）货物减速网物品 ID 覆盖值。0 = 自动从 Data/GeneratedItems 解析（DocId 45089 → 运行时 6188）。启用货物减速网消耗时，每发投送扣除 1 张。\n"
                    + "(Legacy compatibility) Override for the brake-net item ID. 0 = resolve automatically from Data/GeneratedItems (DocId 45089). When brake-net consumption is enabled, each delivery consumes one net.");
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
