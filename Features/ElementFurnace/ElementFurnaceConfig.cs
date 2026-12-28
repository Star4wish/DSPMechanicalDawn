using BepInEx.Configuration;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>2713 元素熔炉特性的 BepInEx 配置（与 DevAutoLoad 的 Bind 风格一致）。</summary>
    internal static class ElementFurnaceConfig
    {
        internal static bool Enabled = true;

        /// <summary>工作速度倍率（写进 prefabDesc.assemblerSpeed = 10000 * 倍率）。规格 §1.5 建议 4×。</summary>
        internal static int SpeedMultiplier = 4;

        /// <summary>是否输出详细诊断日志（配方清单、选择器入口等）。发布默认 false。</summary>
        internal static bool VerboseLog = false;

        /// <summary>是否在 2713 的配方选择器里显示「全部已解锁的 Smelt 配方」（规格 §1.4 两层白名单的冶炼层）。</summary>
        internal static bool ShowSmeltRecipes = true;

        /// <summary>
        /// 星球级观测日志：打开 2713 配方选择器时，每星球打印一次「本星球已建 2713 数量 + 星球级产能修正 1×」。
        /// 只读、不改任何玩法数值（设计文档 §10.3 未定义星球级倍率，详见 ElementFurnacePlanetWide 类注释）。
        /// </summary>
        internal static bool PlanetWideDiagnostics = false;

        /// <summary>
        /// 是否把 2713 的物理接口收敛到 2 个（§10.5「slotPoses = 2，1 进 1 出」）。
        /// 关闭时保持克隆源（2315 位面熔炉）的接口数量。
        /// </summary>
        internal static bool TwoSlotInterface = true;

        /// <summary>
        /// 是否放大 2713 的输入缓冲到 <see cref="InputBufferPerType"/>（§10.5「输入缓冲每类 100」）。
        /// 实现方式是 AssemblerComponent.UpdateNeeds 后置补丁改写 needs[]（只在 2713 上生效，其它机器不受影响）。
        /// </summary>
        internal static bool LargeInputBuffer = true;

        /// <summary>输入缓冲每类原料的件数（§10.5 表：每类 100）。</summary>
        internal static int InputBufferPerType = 100;

        /// <summary>
        /// 是否放大 2713 的输出缓冲（§10.5「输出缓冲 200」）。
        /// 实现方式：把 Type=20 专属配方的 `AssemblerComponent.recipeType` 改写成原版 Smelt 分支，
        /// 从而走原版产物上限 `produced + productCount > 100`（单产物 ≈100，双产物合计 ≈200；
        /// 原 Type=20 走 default 分支只有 19×产物量，两个产物合计 ≈38）。详见 IMPLEMENTATION-20261110.md D 项。
        /// </summary>
        internal static bool LargeOutputBuffer = true;

        internal static void Init(ConfigFile config)
        {
            if (config == null)
            {
                return;
            }
            Enabled = config.Bind("Features", "EnableElementFurnace", true,
                "启用 2713 元素熔炉特性（让 2713 接受 Type=26 专属配方并显示配方选择器）。").Value;
            SpeedMultiplier = config.Bind("Features", "ElementFurnaceSpeedMultiplier", 4,
                "2713 工作速度倍率（1 = 与克隆基准同速；4 = 规格 §1.5 的 4×，写 prefabDesc.assemblerSpeed = 10000×倍率）。").Value;
            VerboseLog = config.Bind("Features", "ElementFurnaceVerboseLog", false,
                "输出 2713 元素熔炉的详细诊断日志（配方清单 / 选择器入口 / 配方选择）。开发诊断用，发布默认 false。").Value;
            ShowSmeltRecipes = config.Bind("Features", "ElementFurnaceShowSmeltRecipes", true,
                "2713 的配方选择器第 1 页是否显示全部已解锁的 Smelt 冶炼配方（规格 §1.4 两层白名单的冶炼层）。").Value;
            PlanetWideDiagnostics = config.Bind("Features", "ElementFurnacePlanetWideDiagnostics", false,
                "打开 2713 配方选择器时打印一次星球级观测日志（本星球已建数量；星球级产能修正恒为 1×，设计文档未定义该数值）。开发诊断用，发布默认 false。").Value;

            TwoSlotInterface = config.Bind("Features", "ElementFurnaceTwoSlotInterface", true,
                "把 2713 的物理接口收敛到 2 个（设计 §10.5「1 进 1 出」；关闭则保持克隆源 2315 位面熔炉的接口数）。").Value;
            LargeInputBuffer = config.Bind("Features", "ElementFurnaceLargeInputBuffer", true,
                "把 2713 的输入缓冲放大到 ElementFurnaceInputBufferPerType（设计 §10.5「每类 100」）。").Value;
            InputBufferPerType = config.Bind("Features", "ElementFurnaceInputBufferPerType", 100,
                "2713 输入缓冲每类原料的件数（设计 §10.5 表：每类 100）。").Value;
            LargeOutputBuffer = config.Bind("Features", "ElementFurnaceLargeOutputBuffer", true,
                "放大 2713 输出缓冲（把 Type=26 配方改走原版 Smelt 上限分支：单产物 ≈100 / 双产物合计 ≈200）。").Value;

            if (SpeedMultiplier < 1)
            {
                SpeedMultiplier = 1;
            }
            if (SpeedMultiplier > 100)
            {
                SpeedMultiplier = 100;
            }
            if (InputBufferPerType < 2)
            {
                InputBufferPerType = 2;
            }
            if (InputBufferPerType > 1000)
            {
                InputBufferPerType = 1000;
            }
        }
    }
}
