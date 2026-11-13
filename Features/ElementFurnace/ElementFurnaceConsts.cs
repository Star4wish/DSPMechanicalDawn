namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 元素熔炉的常量与事实校准（全部来自反编译源码，行号见 NOTES.md）。
    ///
    /// 核心事实：
    /// - ERecipeType 枚举里 **没有** 20（None=0..Fractionate=8, Research=15）；20 是「自定义配方类型」的约定值，
    ///   由 CommonAPI 的自定义装配器（ExtendedAssemberDesc.ApplyProperties 写 (ERecipeType)20）沿用。
    /// - PrefabDesc.isAssembler 的字面定义是 `assemblerRecipeType != ERecipeType.None`（PrefabDesc.cs L1390），
    ///   所以把 2713 的 assemblerRecipeType 设成 20 就会自动成为「装配器类机器」，PlanetFactory 会创建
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

        /// <summary>建造配方 ID（Type=Assemble，GridIndex=2710）。文档 46185 → 运行期 80185-46000+8000。</summary>
        internal static readonly int BuildRecipeId = MechDawnConst.MapRecipeId(46185);

        /// <summary>解锁 2713 与 14 条专属配方的隐藏手搓科技。</summary>
        internal const int TechId = 1976;

        /// <summary>自定义配方类型值。ERecipeType 没有 20，这是 CommonAPI 约定的「自定义装配器类型」标记值。</summary>
        internal const byte CustomRecipeType = 20;

        /// <summary>普通冶炼配方的类型（ERecipeType.Smelt）。</summary>
        internal const byte SmeltRecipeType = 1;

        /// <summary>§10.5「slotPoses = 2（1 进 1 出）」。本 MOD 把 2713 的分拣器挂点显式收敛到该数量。</summary>
        internal const int SlotPoseCount = 2;

        /// <summary>assemblerSpeed 的 1× 基准值（ItemProto 用它除以 10000 显示倍率）。</summary>
        internal const int SpeedUnit = 10000;

        internal const int TicksPerSecond = 60;

        /// <summary>UIRecipePicker 的页号（GridIndex/1000）最大值；配方页只有 1/2 两页。</summary>
        internal const int MaxRecipePage = 2;

        /// <summary>专属层期望所在的页号（§10.6 页②；GridIndex 2101–2114）。</summary>
        internal const int ExclusiveRecipePage = 2;

        /// <summary>
        /// 规格 §10.4 要求的 **14 条专属配方**（v1.5 口径）：
        /// 8 条原版 ID 接管（1/2/3/4/17/34/59/65）+ 46163/46164 + 原矿直熔 46174–46177。
        /// 数据层（Data/GeneratedRecipes.cs）已把这 14 条全部写成 Type=20（CustomType=true）。
        ///
        /// 历史坑（审计报告 §5.1 10-b）：旧版本这里只有 10 条，且注释误称「46174–46177 实际是 Type=1」，
        /// 导致自检永远不校验 4 条直熔配方 → 数据回退时会「假绿」。v1.11-2713 已按数据层事实改为 14 条。
        /// </summary>
        internal static readonly int[] SpecExclusiveRecipeIds =
        {
            1, 2, 3, 4, 17, 34, 59, 65,      // 原版 ID 接管（完美炼铁/磁选/炼铜/切石/炼碳/碎英/炼硅/炼钛）
            MechDawnConst.MapRecipeId(46163), MechDawnConst.MapRecipeId(46164),                   // 完美炼硅（工业硅）/ 完美炼钙
            MechDawnConst.MapRecipeId(46174), MechDawnConst.MapRecipeId(46175),                   // 原矿直熔：铁铜 / 铁钛
            MechDawnConst.MapRecipeId(46176), MechDawnConst.MapRecipeId(46177)                    // 原矿直熔：铜钛 / 奥利哈刚
        };
    }
}
