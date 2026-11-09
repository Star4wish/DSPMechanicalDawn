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
    /// </summary>
    internal static class ElementFurnaceConsts
    {
        /// <summary>建筑物品 ID（EntityData.protoId 是 short，必须 ≤ 32767）。</summary>
        internal const int ItemId = 2713;

        /// <summary>模型 ID（Injector 用 RegisterModel 注册，PrefabPath 克隆自 2315 位面熔炉的模型 194）。</summary>
        internal const int ModelId = 708;

        /// <summary>建造配方 ID（Type=Assemble，GridIndex=2710）。</summary>
        internal const int BuildRecipeId = 46185;

        /// <summary>解锁 2713 与 14 条专属配方的隐藏手搓科技。</summary>
        internal const int TechId = 1976;

        /// <summary>自定义配方类型值。ERecipeType 没有 20，这是 CommonAPI 约定的「自定义装配器类型」标记值。</summary>
        internal const byte CustomRecipeType = 20;

        /// <summary>普通冶炼配方的类型（ERecipeType.Smelt）。</summary>
        internal const byte SmeltRecipeType = 1;

        /// <summary>assemblerSpeed 的 1× 基准值（ItemProto 用它除以 10000 显示倍率）。</summary>
        internal const int SpeedUnit = 10000;

        internal const int TicksPerSecond = 60;

        /// <summary>
        /// 规格 §1.4 要求的 10 条专属配方（8 条原版 ID 接管 + 46163/46164）。
        /// 注意：GeneratedRecipes.cs 里 46174–46177 实际是 Type=1（普通熔炼），不属于 Type20 集合；
        /// 若数据层后来把它们改成 20，本清单会自动以「LDB 里 Type==20 的实际条目」为准（见 VerifyOnce）。
        /// </summary>
        internal static readonly int[] SpecExclusiveRecipeIds =
        {
            1, 2, 3, 4, 17, 34, 59, 65, 46163, 46164
        };
    }
}
