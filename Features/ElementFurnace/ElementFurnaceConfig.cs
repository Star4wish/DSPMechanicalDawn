using BepInEx.Configuration;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>2713 元素熔炉特性的 BepInEx 配置（与 DevAutoLoad 的 Bind 风格一致）。</summary>
    internal static class ElementFurnaceConfig
    {
        internal static bool Enabled = true;

        /// <summary>工作速度倍率（写进 prefabDesc.assemblerSpeed = 10000 * 倍率）。规格 §1.5 建议 4×。</summary>
        internal static int SpeedMultiplier = 4;

        /// <summary>是否输出详细诊断日志（配方清单、选择器入口等）。</summary>
        internal static bool VerboseLog = true;

        /// <summary>是否在 2713 的配方选择器里补入「全部已解锁的 Smelt 配方」（规格 §1.4 两层白名单）。</summary>
        internal static bool ShowSmeltRecipes = true;

        /// <summary>
        /// 星球级观测日志：打开 2713 配方选择器时，每星球打印一次「本星球已建 2713 数量 + 星球级产能修正 1×」。
        /// 只读、不改任何玩法数值（设计文档 §10.3 未定义星球级倍率，详见 ElementFurnacePlanetWide 类注释）。
        /// </summary>
        internal static bool PlanetWideDiagnostics = true;

        internal static void Init(ConfigFile config)
        {
            if (config == null)
            {
                return;
            }
            Enabled = config.Bind("Features", "EnableElementFurnace", true,
                "启用 2713 元素熔炉特性（让 2713 接受 Type=20 专属配方并显示配方选择器）。").Value;
            SpeedMultiplier = config.Bind("Features", "ElementFurnaceSpeedMultiplier", 4,
                "2713 工作速度倍率（1 = 与克隆基准同速；4 = 规格 §1.5 的 4×，写 prefabDesc.assemblerSpeed = 10000×倍率）。").Value;
            VerboseLog = config.Bind("Features", "ElementFurnaceVerboseLog", true,
                "输出 2713 元素熔炉的详细诊断日志（配方清单 / 选择器入口 / 配方选择）。").Value;
            ShowSmeltRecipes = config.Bind("Features", "ElementFurnaceShowSmeltRecipes", true,
                "2713 的配方选择器除了 Type=20 专属配方外，是否补入全部已解锁的 Smelt 冶炼配方（规格 §1.4 两层白名单）。").Value;
            PlanetWideDiagnostics = config.Bind("Features", "ElementFurnacePlanetWideDiagnostics", true,
                "打开 2713 配方选择器时打印一次星球级观测日志（本星球已建数量；星球级产能修正恒为 1×，设计文档未定义该数值）。").Value;
            if (SpeedMultiplier < 1)
            {
                SpeedMultiplier = 1;
            }
            if (SpeedMultiplier > 100)
            {
                SpeedMultiplier = 100;
            }
        }
    }
}
