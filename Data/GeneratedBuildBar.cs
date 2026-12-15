using System;

namespace DSPMechDawn.Data
{
    /// <summary>
    /// 建造快捷栏默认分配（编辑器「源码写回」生成；启动时一次性写入 UIBuildMenu.protos）。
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
        internal static readonly BuildBarSlotDef[] BuildBarDefaults = new BuildBarSlotDef[]
        {
            new BuildBarSlotDef { ItemId = 2201, Category = 1, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2202, Category = 1, Slot = 2, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2212, Category = 1, Slot = 3, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2203, Category = 1, Slot = 4, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2204, Category = 1, Slot = 5, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2205, Category = 1, Slot = 6, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2213, Category = 1, Slot = 7, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2211, Category = 1, Slot = 8, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2206, Category = 1, Slot = 9, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2710, Category = 1, Slot = 10, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2301, Category = 2, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2316, Category = 2, Slot = 2, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2306, Category = 2, Slot = 3, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2307, Category = 2, Slot = 4, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2001, Category = 3, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2002, Category = 3, Slot = 2, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2003, Category = 3, Slot = 3, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2011, Category = 3, Slot = 4, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2012, Category = 3, Slot = 5, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2013, Category = 3, Slot = 6, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2014, Category = 3, Slot = 7, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2020, Category = 3, Slot = 8, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2030, Category = 3, Slot = 9, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2313, Category = 3, Slot = 10, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2101, Category = 4, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2102, Category = 4, Slot = 2, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2106, Category = 4, Slot = 3, Visible = 1 },
            new BuildBarSlotDef { ItemId = 6009, Category = 4, Slot = 10, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2302, Category = 5, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2315, Category = 5, Slot = 2, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2303, Category = 5, Slot = 3, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2304, Category = 5, Slot = 4, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2305, Category = 5, Slot = 5, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2308, Category = 5, Slot = 6, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2314, Category = 5, Slot = 7, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2309, Category = 5, Slot = 8, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2317, Category = 5, Slot = 9, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2310, Category = 5, Slot = 10, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2107, Category = 6, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2040, Category = 6, Slot = 2, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2103, Category = 6, Slot = 3, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2104, Category = 6, Slot = 4, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2105, Category = 6, Slot = 5, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2209, Category = 6, Slot = 6, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3001, Category = 7, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3005, Category = 7, Slot = 2, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3003, Category = 7, Slot = 3, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3002, Category = 7, Slot = 4, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3004, Category = 7, Slot = 5, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3010, Category = 7, Slot = 6, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3009, Category = 7, Slot = 7, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3006, Category = 7, Slot = 8, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3007, Category = 7, Slot = 9, Visible = 1 },
            new BuildBarSlotDef { ItemId = 3008, Category = 7, Slot = 10, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2901, Category = 8, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2311, Category = 8, Slot = 2, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2208, Category = 8, Slot = 3, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2312, Category = 8, Slot = 4, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2210, Category = 8, Slot = 5, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2902, Category = 8, Slot = 6, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2319, Category = 8, Slot = 7, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2318, Category = 8, Slot = 8, Visible = 1 },
            new BuildBarSlotDef { ItemId = 6007, Category = 8, Slot = 10, Visible = 1 },
            new BuildBarSlotDef { ItemId = 1131, Category = 9, Slot = 1, Visible = 1 },
            new BuildBarSlotDef { ItemId = 2401, Category = 9, Slot = 2, Visible = 1 },
        };
    }
}
