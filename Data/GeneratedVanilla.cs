using System;

namespace DSPMechDawn.Data
{
    internal struct RenameDef
    {
        public int ItemId;

        public string OldKey;

        public string En;

        public string Cn;

        // ------------------------------------------------------------------
        // v1.13 新增（可燃冰 1011 → 陨铁 的完整改造；其它条目留默认值即可）
        // ------------------------------------------------------------------

        /// <summary>
        /// 矿簇名 / 物品「来源」文案用的中文名（如「陨铁矿」）。空 = 不处理矿簇与来源文案。
        /// 说明：矿簇名来自 `VeinProto.Name`（独立本地化键），物品「来源」来自 `ItemProto.MiningFrom`
        /// （也是独立键，值形如「可燃冰矿（珍奇）」），两者都不随物品名 `ItemProto.Name` 的改名而变。
        /// </summary>
        public string VeinNameCn;

        /// <summary>矿簇名 / 物品「来源」文案用的英文名（如「Meteoric Iron Vein」）。</summary>
        public string VeinNameEn;

        /// <summary>
        /// true = 按「矿石」惯例清掉燃料语义：`HeatValue/FuelType/ReactorInc` 归零 + `DescFields` 收敛为
        /// `{0,40}`（只留「来源 + 增产剂效果」，与 1001/1004/1012/1013/1014/1016 等原版矿石一致）。
        /// 只对「原版里是燃料、MOD 里要当矿石」的物品打开。
        /// </summary>
        public bool ClearFuel;
    }

    internal static class GeneratedVanilla
    {
        internal static readonly RenameDef[] Renames = new RenameDef[]
        {
            new RenameDef { ItemId = 1001, OldKey = "铁矿", En = "Magnetite", Cn = "磁铁矿" },
            // 〔0.8.0〕原生铜铜矿身份对调：原版 1002 改为「单质铜 / Native Copper」，
            // 黄铜矿改用 MOD 物品 6180（见 GeneratedItems/GeneratedText 45081）。
            new RenameDef { ItemId = 1002, OldKey = "铜矿", En = "Native Copper", Cn = "单质铜" },
            new RenameDef { ItemId = 1003, OldKey = "硅石", En = "Silica", Cn = "硅石" },
            new RenameDef { ItemId = 1004, OldKey = "钛石", En = "Ilmenite", Cn = "钛铁矿" },
            new RenameDef { ItemId = 1005, OldKey = "石矿", En = "Limestone", Cn = "石灰岩" },
            new RenameDef { ItemId = 1006, OldKey = "煤矿", En = "Bituminous Coal", Cn = "烟煤" },
            new RenameDef
            {
                ItemId = 1011,
                OldKey = "可燃冰",
                En = "Meteoric Iron",
                Cn = "陨铁",
                VeinNameCn = "陨铁矿",
                VeinNameEn = "Meteoric Iron Vein",
                ClearFuel = true,
            },
            new RenameDef { ItemId = 1016, OldKey = "单极磁石", En = "Unipolar Magnet", Cn = "单极磁石" },
            new RenameDef { ItemId = 2308, OldKey = "原油精炼厂", En = "Refinery", Cn = "精炼厂" },
        };

        /// <summary>按原版物品 ID 找改名条目（找不到返回 false）。</summary>
        internal static bool TryFind(int itemId, out RenameDef def)
        {
            for (int i = 0; i < Renames.Length; i++)
            {
                if (Renames[i].ItemId == itemId)
                {
                    def = Renames[i];
                    return true;
                }
            }
            def = default(RenameDef);
            return false;
        }
    }
}
