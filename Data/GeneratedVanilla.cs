using System;

namespace DSPMechDawn.Data
{
    internal struct RenameDef
    {
        public int ItemId;
        public string OldKey;
        public string En;
        public string Cn;
    }

    internal static class GeneratedVanilla
    {
        internal static readonly RenameDef[] Renames = new RenameDef[]
        {
            new RenameDef { ItemId = 1001, OldKey = "铁矿", En = "Magnetite", Cn = "磁铁矿" },
            new RenameDef { ItemId = 1002, OldKey = "铜矿", En = "Chalcopyrite", Cn = "黄铜矿" },
            new RenameDef { ItemId = 1003, OldKey = "硅石", En = "Silica", Cn = "硅石" },
            new RenameDef { ItemId = 1004, OldKey = "钛石", En = "Ilmenite", Cn = "钛铁矿" },
            new RenameDef { ItemId = 1005, OldKey = "石矿", En = "Limestone", Cn = "石灰岩" },
            new RenameDef { ItemId = 1006, OldKey = "煤矿", En = "Bituminous Coal", Cn = "烟煤" },
            new RenameDef { ItemId = 1011, OldKey = "可燃冰", En = "Meteoric Iron", Cn = "陨铁" },
            new RenameDef { ItemId = 1016, OldKey = "单极磁石", En = "Unipolar Magnet", Cn = "单极磁石" },
        };
    }
}
