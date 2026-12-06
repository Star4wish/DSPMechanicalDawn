using System;

#pragma warning disable 0649 // 数据文件：字段由编辑器源码写回填充

namespace DSPMechDawn.Data
{
    /// <summary>
    /// 页签布局默认数据（v1.1 P3）。编辑器「源码写回」会重写本文件；
    /// 运行期 `editor-config.json` 的 tabs 覆盖优先于这里。
    /// </summary>
    internal struct UiTabDef
    {
        public string Name;
        public string Icon;
        public int PageIndex;
        public int Visible;
    }

    internal struct UiMachineTabDef
    {
        public string Key;
        public UiTabDef[] Tabs;
    }

    internal static class GeneratedUiLayout
    {
        internal static readonly UiTabDef[] ReplicatorTabs = new UiTabDef[]
        {
            new UiTabDef { Name = "物品", Icon = "", PageIndex = 1, Visible = 1 },
            new UiTabDef { Name = "建筑", Icon = "", PageIndex = 2, Visible = 1 },
            new UiTabDef { Name = "熔炼", Icon = "", PageIndex = 3, Visible = 1 },
            new UiTabDef { Name = "化工", Icon = "", PageIndex = 4, Visible = 1 },
        };

        internal static readonly UiTabDef[] ItemPickerTabs = new UiTabDef[]
        {
            new UiTabDef { Name = "物品", Icon = "", PageIndex = 1, Visible = 1 },
            new UiTabDef { Name = "建筑", Icon = "", PageIndex = 2, Visible = 1 },
            new UiTabDef { Name = "机械黎明", Icon = "item_6100", PageIndex = 9, Visible = 1 },
        };

        /// <summary>按机器 filter 键（ERecipeType 名）覆盖页签；空 = 用现有派生逻辑。</summary>
        internal static readonly UiMachineTabDef[] MachineTabs = new UiMachineTabDef[0];
    }
}

#pragma warning restore 0649
