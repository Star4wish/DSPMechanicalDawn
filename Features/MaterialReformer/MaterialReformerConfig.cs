using BepInEx.Configuration;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>2705 物质重组炉特性的 BepInEx 配置（与 ElementFurnace / DevAutoLoad 的 Bind 风格一致）。</summary>
    internal static class MaterialReformerConfig
    {
        internal static bool Enabled = true;

        /// <summary>是否输出详细诊断日志（映射表抽样、状态切换等）。发布默认 false。</summary>
        internal static bool VerboseLog = false;

        /// <summary>输入缓冲容量覆盖（0 = 用 Consts.InputCapacity）。仅调试用。</summary>
        internal static int InputCapacityOverride;

        /// <summary>输出缓冲容量覆盖（0 = 用 Consts.OutputCapacity）。仅调试用。</summary>
        internal static int OutputCapacityOverride;

        /// <summary>核心缓冲容量覆盖（0 = 用 Consts.CoreCapacity）。仅调试用。</summary>
        internal static int CoreCapacityOverride;

        /// <summary>每批消耗核心数覆盖（0 = 用 Consts.CorePerBatch）。仅调试用。</summary>
        internal static int CorePerBatchOverride;

        /// <summary>单件耗时（tick）覆盖（0 = 用 Consts.TicksPerItem）。仅调试用。</summary>
        internal static int TicksPerItemOverride;

        /// <summary>是否启用「无配方自愈」：每帧把 2705 的 assemblerRecipeType 校准回 21、recipeId 清 0。</summary>
        internal static bool SelfHeal = true;

        internal static int InputCapacity =>
            InputCapacityOverride > 0 ? InputCapacityOverride : MaterialReformerConsts.InputCapacity;

        internal static int OutputCapacity =>
            OutputCapacityOverride > 0 ? OutputCapacityOverride : MaterialReformerConsts.OutputCapacity;

        internal static int CoreCapacity =>
            CoreCapacityOverride > 0 ? CoreCapacityOverride : MaterialReformerConsts.CoreCapacity;

        internal static int CorePerBatch =>
            CorePerBatchOverride > 0 ? CorePerBatchOverride : MaterialReformerConsts.CorePerBatch;

        internal static int TicksPerItem =>
            TicksPerItemOverride > 0 ? TicksPerItemOverride : MaterialReformerConsts.TicksPerItem;

        internal static void Init(ConfigFile config)
        {
            if (config == null)
            {
                return;
            }
            Enabled = config.Bind("Features", "EnableMaterialReformer", true,
                "启用 2705 物质重组炉特性（不设配方，按物品 ID 后继映射表把物品 1:1 转化成下一个物品，每 8 件消耗 1 个黎明核心）。").Value;
            VerboseLog = config.Bind("Features", "MaterialReformerVerboseLog", false,
                "输出 2705 物质重组炉的详细诊断日志（映射表抽样 / 状态切换 / 存档侧表读写）。开发诊断用，发布默认 false。").Value;
            SelfHeal = config.Bind("Features", "MaterialReformerSelfHeal", true,
                "每帧把 2705 的 assemblerRecipeType 校准回 21（自定义装配器类型）、并清掉可能被误设的配方。").Value;
            InputCapacityOverride = config.Bind("Features", "MaterialReformerInputCapacity", 0,
                "调试用：输入缓冲容量覆盖（0 = 100）。").Value;
            OutputCapacityOverride = config.Bind("Features", "MaterialReformerOutputCapacity", 0,
                "调试用：输出缓冲容量覆盖（0 = 100）。").Value;
            CoreCapacityOverride = config.Bind("Features", "MaterialReformerCoreCapacity", 0,
                "调试用：黎明核心缓冲容量覆盖（0 = 10）。").Value;
            CorePerBatchOverride = config.Bind("Features", "MaterialReformerCorePerBatch", 0,
                "调试用：每批消耗核心时转化的件数覆盖（0 = 8）。").Value;
            TicksPerItemOverride = config.Bind("Features", "MaterialReformerTicksPerItem", 0,
                "调试用：单件转化耗时（tick）覆盖（0 = 60，即 1.0s/件 = 60 件/分）。").Value;
            if (InputCapacityOverride < 0) InputCapacityOverride = 0;
            if (OutputCapacityOverride < 0) OutputCapacityOverride = 0;
            if (CoreCapacityOverride < 0) CoreCapacityOverride = 0;
            if (CorePerBatchOverride < 0) CorePerBatchOverride = 0;
            if (TicksPerItemOverride < 0) TicksPerItemOverride = 0;
        }
    }
}
