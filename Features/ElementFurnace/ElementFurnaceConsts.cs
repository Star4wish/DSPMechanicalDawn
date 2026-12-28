namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 元素熔炉的常量与事实校准（全部来自反编译源码，行号见 NOTES.md）。
    ///
    /// 核心事实：
    /// - ERecipeType 枚举里 **没有** 20（None=0..Fractionate=8, Research=15）；DSPCore 0.3.0 起 20 是框架保留的
    ///   自定义配方类型投影标记，不能再作为机器类型注册 matcher。本 MOD 的数据表仍用 20 表示「元素熔炉专属」语义，
    ///   运行时映射到独立旧式枚举槽 26（数据文件不改；Injector 负责映射）。
    /// - PrefabDesc.isAssembler 的字面定义是 `assemblerRecipeType != ERecipeType.None`（PrefabDesc.cs L1390），
    ///   所以把 2713 的 assemblerRecipeType 设成非 None 就会自动成为「装配器类机器」，PlanetFactory 会创建
    ///   AssemblerComponent（PlanetFactory.cs L1223-1227）。
    /// - assemblerSpeed 的单位是 1/10000：10000 = 1×，40000 = 4×（ItemProto.cs L1766 用 assemblerSpeed/10000 显示倍率）。
    /// - RecipeProto.TimeSpend 的单位是 1/60 秒（tick），不是秒（RecipeProto.InitRecipeItems: timeSpend = TimeSpend*10000，
    ///   而 AssemblerComponent 每 tick 以 power*speedOverride 累加，1× 时每 tick +10000）。
    /// - PrefabDesc.slotPoses 是「分拣器挂点」数组，由 PrefabDesc.Init 从预制体的 SlotConfig.insertPoses 生成
    ///   （GameFull.cs L224653-224671）；PlanetFactory.InsertInto 对装配器**按物品 ID 匹配 requires**、
    ///   忽略 slot 偏移（GameFull.cs L216994-217063），所以 slotPoses 只决定「能挂几只分拣器 / 挂在哪」，
    ///   不参与投料匹配。设计 §10.5 要求 2 个（1 进 1 出），由 ElementFurnaceFeature 显式赋值。
    /// - UIRecipePicker 的分页依据：页号 = `GridIndex / 1000`（只有 1/2 两页），行 = `(GridIndex%1000)/100-1`，
    ///   列 = `GridIndex%100-1`（GameFull.cs L435176-435202）。所以「页①Smelt / 页②专属」= 专属配方 GridIndex 2xxx。
    /// </summary>
    internal static class ElementFurnaceConsts
    {
        /// <summary>建筑物品 ID（EntityData.protoId 是 short，必须 ≤ 32767）。</summary>
        internal const int ItemId = 2713;

        /// <summary>模型 ID（Injector 用 RegisterModel 注册，PrefabPath 克隆自 2315 位面熔炉的模型 194）。</summary>
        internal const int ModelId = 708;

        /// <summary>克隆源物品（2315 位面熔炉）。仅用于「PrefabDesc 是否被共享」的安全护栏，本 MOD 不修改它。</summary>
        internal const int SourceItemId = 2315;

        /// <summary>克隆源模型（194 = 2315 位面熔炉的模型）。</summary>
        internal const int SourceModelId = 194;

        /// <summary>建造配方 ID（Type=Assemble，GridIndex=2710）。文档 8185 → 运行期 80185-8000+8000。</summary>
        internal static readonly int BuildRecipeId = 8185;

        /// <summary>解锁 2713 与 14 条专属配方的隐藏手搓科技。</summary>
        internal const int TechId = 1976;

        /// <summary>数据表 GeneratedRecipes 中「元素熔炉专属」的语义标记值（与旧版一致，数据文件不改）。</summary>
        internal const byte DataMarkerRecipeType = 20;

        /// <summary>
        /// 运行时旧式独立枚举槽。DSPCore 0.3.0 把 20 保留为自定义类型的投影标记且禁止以 20 注册 matcher，
        /// 而公开 API 无法把已存在的原版配方追加进自定义类型的 RecipeIds；因此改用独立槽 26 走
        /// DSPCore 公开的 RegisterRecipeTypeMatcher 兼容路径（21 已由 2705 物质重组炉占用）。
        /// </summary>
        internal const byte CustomRecipeType = 26;

        /// <summary>普通冶炼配方的类型（ERecipeType.Smelt）。</summary>
        internal const byte SmeltRecipeType = 1;

        /// <summary>§10.5「slotPoses = 2（1 进 1 出）」。本 MOD 把 2713 的分拣器挂点显式收敛到该数量。</summary>
        internal const int SlotPoseCount = 2;

        /// <summary>assemblerSpeed 的 1× 基准值（ItemProto 用它除以 10000 显示倍率）。</summary>
        internal const int SpeedUnit = 10000;

        internal const int TicksPerSecond = 60;

        // ────────────────────────────〔v3.0 §2.6〕功耗 ────────────────────────────

        /// <summary>
        /// 2713 工作功耗（J/tick）。换算：90000 × 60 / 1e6 = 5.4 MW。
        /// 方案 §2.6 给定区间为工作 4.8–6.0 MW（workEnergyPerTick = 80000–100000），本轮在区间内
        /// **明确取 5.4 MW（90000/tick）**（区间中值附近）；待机 240 kW = 4000/tick。
        /// 只写入 2713 自己的深克隆 PrefabDesc（DSPCore CloneBuilding），不改克隆源 2315 位面熔炉。
        /// </summary>
        internal const long WorkEnergyPerTick = 90000L;

        /// <summary>2713 待机功耗（J/tick）：4000 × 60 / 1e6 = 240 kW（方案 §2.6）。</summary>
        internal const long IdleEnergyPerTick = 4000L;

        /// <summary>2713 工作功率（MW）= workEnergyPerTick × 60 / 1e6 = 5.4（日志/诊断用）。</summary>
        internal const double WorkPowerMw = WorkEnergyPerTick * 60.0 / 1000000.0;

        /// <summary>2713 待机功率（kW）= idleEnergyPerTick × 60 / 1e3 = 240（日志/诊断用）。</summary>
        internal const double IdlePowerKw = IdleEnergyPerTick * 60.0 / 1000.0;

        /// <summary>UIRecipePicker 的页号（GridIndex/1000）最大值；配方页只有 1/2 两页。</summary>
        internal const int MaxRecipePage = 2;

        /// <summary>专属层期望所在的页号（§10.6 页②；GridIndex 2101–2114）。</summary>
        internal const int ExclusiveRecipePage = 2;

        /// <summary>
        /// 规格要求的 **14 条专属配方**（v1.5 口径；〔0.8.0〕8214/8215 已改为 Type=1 全熔炉+手搓，不再属于专属层）：
        /// 8 条原版 ID 接管（1/2/3/4/17/34/59/65）+ 8163/8164 + 原矿直熔 8174–8177。
        /// 数据层（Data/GeneratedRecipes.cs）已把这 14 条全部写成 Type=20（CustomType=true），运行时映射到 26。
        ///
        /// 历史坑（审计报告 §5.1 10-b）：旧版本这里只有 10 条，且注释误称「8174–8177 实际是 Type=1」，
        /// 导致自检永远不校验 4 条直熔配方 → 数据回退时会「假绿」。v1.11-2713 已按数据层事实改为 14 条；
        /// 〔0.6.0〕#9 曾新增 8214/8215；〔0.8.0〕它们改为 Type=1（全熔炉+手搓），从专属清单移出。
        /// </summary>
        internal static readonly int[] SpecExclusiveRecipeIds =
        {
            1, 2, 3, 4, 17, 34, 59, 65,      // 原版 ID 接管（完美炼铁/磁选/炼铜/切石/炼碳/碎英/炼硅/炼钛）
            8163, 8164,                   // 完美炼硅（工业硅）/ 完美炼钙
            8174, 8175,                   // 原矿直熔：铁铜 / 铁钛
            8176, 8177                    // 原矿直熔：铜钛 / 奥利哈刚
        };
    }
}
