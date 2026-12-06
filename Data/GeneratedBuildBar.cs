using System;

#pragma warning disable 0649 // 数据文件：字段由编辑器源码写回填充

namespace DSPMechDawn.Data
{
    /// <summary>
    /// 建造快捷栏默认分配（编辑器「源码写回」生成；启动时一次性写入 UIBuildMenu.protos）。
    /// 说明：0.8.4 起 ItemProto.BuildIndex 恒 0，快捷栏运行期真值是 UIBuildMenu.protos；
    /// 本文件提供的是「随 MOD 发布的默认布局」，玩家在游戏内自行调整后仍以存档/运行期为准。
    /// </summary>
    internal struct BuildBarSlotDef
    {
        public int ItemId;
        public int Category;
        public int Slot;
        public int Visible;
    }

    internal static class GeneratedBuildBar
    {
        internal static readonly BuildBarSlotDef[] BuildBarDefaults = new BuildBarSlotDef[0];
    }
}

#pragma warning restore 0649
