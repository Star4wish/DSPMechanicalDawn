namespace DSPMechDawn.Features.SuperCollider
{
    /// <summary>
    /// 超导粒子对撞机 Mk.II（2717）的常量与事实校准。
    ///
    /// 核心事实（全部来自反编译源码，0.10.35.29151）：
    /// - 原版 2310 是「粒子对撞机」，其模型 ID = 69；本 MOD 把 2310 升级为 Mk.I，并克隆出
    ///   Mk.II 2717（模型 711，克隆自模型 69）。
    /// - ERecipeType.Particle = 5（ERecipeType.cs L8）。对撞机原生跑 Particle 配方，
    ///   输出上限分支 = productCounts * 19（AssemblerComponent.InternalUpdate 的 Particle 分支）。
    /// - 本 MOD 给 2717 的专属配方使用自定义类型 27（对应 MechDawnConst.SuperColliderRecipeType；
    ///   但 Worker C 的 Core/Data 尚未合入本 worktree，故本特性内部一律用 <see cref="CustomRecipeType"/>，
    ///   不引用 MechDawnConst.SuperColliderRecipeType）。27 不能与 20（框架投影标记）、21（物质重组炉）、
    ///   26（元素熔炉）冲突。
    /// - AssemblerComponent.SetRecipe 会把 recipeType 置为配方本身的 Type（=27），故 SuperColliderPatches
    ///   在 SetRecipe 后置把 27 改写成 Particle(5)，从而命中原版 Particle 输出上限分支。
    /// - assemblerSpeed 单位 = 1/10000：10000 = 1×，30000 = 3×（PrefabDesc.cs L1388 用 speedf*10000）。
    /// - workEnergyPerTick / idleEnergyPerTick 单位 = J/tick，×60/1e6 = MW。
    /// </summary>
    internal static class SuperColliderConsts
    {
        /// <summary>超导粒子对撞机 Mk.II 物品 ID（EntityData.protoId 是 short，必须 ≤ 32767）。</summary>
        internal const int ItemId = 2717;

        /// <summary>Mk.II 模型 ID（克隆自 2310 的模型 69）。</summary>
        internal const int ModelId = 711;

        /// <summary>克隆源物品（原版 2310 粒子对撞机，本 MOD 视其为 Mk.I）。</summary>
        internal const int VanillaColliderItemId = 2310;

        /// <summary>克隆源模型（69 = 原版 2310 粒子对撞机的模型）。</summary>
        internal const int VanillaColliderModelId = 69;

        /// <summary>2717 专属配方类型（对应 MechDawnConst.SuperColliderRecipeType；勿用 20/21/26）。</summary>
        internal const byte CustomRecipeType = 27;

        /// <summary>原版粒子配方类型（ERecipeType.Particle）。</summary>
        internal const byte ParticleRecipeType = 5;

        /// <summary>Mk.I（2310）工作功耗 J/tick：600000 × 60 / 1e6 = 36 MW。</summary>
        internal const long Mk1WorkEnergyPerTick = 600_000L;

        /// <summary>Mk.I（2310）待机功耗 J/tick：25000 × 60 / 1e3 = 1500 kW = 1.5 MW。</summary>
        internal const long Mk1IdleEnergyPerTick = 25_000L;

        /// <summary>Mk.II（2717）工作功耗 J/tick：1800000 × 60 / 1e6 = 108 MW。</summary>
        internal const long Mk2WorkEnergyPerTick = 1_800_000L;

        /// <summary>Mk.II（2717）待机功耗 J/tick：50000 × 60 / 1e3 = 3000 kW = 3.0 MW。</summary>
        internal const long Mk2IdleEnergyPerTick = 50_000L;

        /// <summary>Mk.II 工作速度（assemblerSpeed，单位 10000 = 1×）：30000 = 3.0×。</summary>
        internal const int Mk2Speed = 30000;

        /// <summary>对撞机 3D 模型统一缩放倍率（0.65× 缩小占地视觉）。</summary>
        internal const float ShrinkScale = 0.65f;
    }
}
