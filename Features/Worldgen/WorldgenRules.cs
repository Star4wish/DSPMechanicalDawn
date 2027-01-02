using System;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 一条矿脉规则：某个矿种在目标星球上应有的「矿脉组数 / 每组储量 / 落位」。
    /// 引擎侧一个 VeinGroup 对应「一组细胞」（同 groupIndex 的 VeinData 之和），
    /// 文献里的「2 脉 × 165,000」= 2 组、每组 165,000（详见 NOTES.md §4.3）。
    /// </summary>
    internal sealed class VeinRule
    {
        /// <summary>日志用中文名。</summary>
        public readonly string Label;

        /// <summary>挖矿产物 item id（VeinData.productId）。</summary>
        public readonly int ProductId;

        /// <summary>矿脉组数。</summary>
        public readonly int Groups;

        /// <summary>每组总储量。</summary>
        public readonly long AmountPerGroup;

        /// <summary>每组细胞数（决定矿脉外观大小与单体储量）。</summary>
        public readonly int CellsPerGroup;

        /// <summary>true = 布局在出生点附近（复用原版 birthResourcePoint0/1 与 birthPoint）。</summary>
        public readonly bool NearLanding;

        /// <summary>true = 布局在出生点中近圈（约 44–90 m，避开 4 片起始矿场）。</summary>
        public readonly bool MidNearLanding;

        /// <summary>找不到「产物→矿脉类型」映射时借用的外观类型（0 = 不允许借用）。</summary>
        public readonly int FallbackVeinType;

        public VeinRule(string label, int productId, int groups, long amountPerGroup,
            int cellsPerGroup, bool nearLanding, int fallbackVeinType, bool midNearLanding = false)
        {
            Label = label;
            ProductId = productId;
            Groups = groups;
            AmountPerGroup = amountPerGroup;
            CellsPerGroup = cellsPerGroup;
            NearLanding = nearLanding;
            MidNearLanding = midNearLanding;
            FallbackVeinType = fallbackVeinType;
        }

        public long TotalAmount
        {
            get { return AmountPerGroup * Groups; }
        }
    }

    /// <summary>
    /// 规则表。数值来自 `_analysis/spec-world.md` §6.5（行 667–674，v1.11 地中海珍奇 14 脉）。
    /// 口径冲突提醒：§2.4 的「3–5 脉 / 60–80 磁线圈」已作废，实现取 §6.5。
    /// </summary>
    internal static class WorldgenRules
    {
        // ---- 产物 item id（实测，见 NOTES.md §2 表）----
        public const int ItemMeteoricIron = 1011;     // 陨铁（原版可燃冰矿脉产物，GeneratedVanilla.cs:23 改名）
        public const int ItemKimberlite = 1012;       // 金伯利（原版金伯利矿）
        public const int ItemFractalSilicon = 1013;   // 分形硅石（原版分形硅矿）
        public const int ItemGratingCrystal = 1014;   // 光栅石（原版光栅石矿）
        public const int ItemStalagmite = 1015;       // 刺笋（本 MOD 不用）
        public const int ItemUnipolarMagnet = 1016;   // 单极磁石（原版单极磁矿）
        // 〔0.8.0〕1002 ↔ 6180 身份对调：1002 = 单质铜（原版铜矿改名），6180 = 黄铜矿（MOD 物品，DocId 45081）。
        public const int ItemNaturalCopper = 1002;    // 单质铜：原版 1002 改名，出生星「单质铜脉」产物
        public const int ItemChalcopyrite = 6180;     // 黄铜矿：本 MOD 新增物品，其它星球普通铜脉产物
        public const int ItemCrudeOil = 1007;         // 原油（原版 1007）

        public const string TableFull = "Full";
        public const string TableSmallMines = "SmallMines";

        // §6.5 每行 → 一组规则；CellsPerGroup 统一 8（原版小矿 6、普通矿 20~70；8 兼顾观感与单体储量）
        // 落位（v0.3.5 用户第 2 轮反馈第 10 项）：蓝糖阶段三矿 陨铁 1011 / 光栅石 1014 / 单极磁石 1016
        // 全部改到出生点附近（NearLanding=true）；金伯利/分形硅石仍在远处。
        private static readonly VeinRule[] FullTable =
        {
            // 出生点附近：开局手搓三片小矿 + 蓝糖阶段光栅石（电磁矩阵 46191 的原料）
            new VeinRule("陨铁",     ItemMeteoricIron,    2, 165000L, 8, true,  0),
            new VeinRule("天然铜",   ItemNaturalCopper,   2, 110000L, 8, true,  (int)EVeinType.Copper),
            new VeinRule("单极磁石", ItemUnipolarMagnet,  2,  25000L, 8, true,  0),
            new VeinRule("光栅石",   ItemGratingCrystal,  2,   4400L, 8, true,  0),
            // 后续珍奇：分形硅石放得离出生点近一些（中近圈 ~44–90 m），金伯利分布在远处
            new VeinRule("金伯利",   ItemKimberlite,      3,  44000L, 8, false, 0),
            new VeinRule("分形硅石", ItemFractalSilicon,  3,  22000L, 8, false, 0, midNearLanding: true),
            // 原油涌泉：3 组 × 1 细胞 = 3 座油井（150000 × oilSpeedMultiplier 4e-5 = 6.00/s/座，合计 18.00/s）。
            // 分布在出生点周围 100 m 半径内，见 VeinClusterPlanner.BuildOilField。
            new VeinRule("原油涌泉", ItemCrudeOil, 3, 150000L, 1, false, (int)EVeinType.Oil),
        };

        private static readonly VeinRule[] SmallMineTable =
        {
            new VeinRule("陨铁",     ItemMeteoricIron,   2, 165000L, 6, true,  0),
            new VeinRule("天然铜",   ItemNaturalCopper,  2, 110000L, 6, true,  (int)EVeinType.Copper),
            new VeinRule("单极磁石", ItemUnipolarMagnet, 2,  25000L, 6, true,  0),
        };

        /// <summary>按配置名取规则表；未知名字回退 Full 并记录。</summary>
        internal static VeinRule[] Get(string tableName)
        {
            if (string.Equals(tableName, TableSmallMines, StringComparison.OrdinalIgnoreCase))
            {
                return SmallMineTable;
            }
            if (!string.IsNullOrEmpty(tableName)
                && !string.Equals(tableName, TableFull, StringComparison.OrdinalIgnoreCase))
            {
                Plugin.Log.LogWarning(string.Format(
                    "[Worldgen] 未知的 Worldgen.Table=\"{0}\"，回退按 Full 处理。", tableName));
            }
            return FullTable;
        }

        /// <summary>表描述（日志用）：14 组 / 112 细胞 / 总储量 806,800。</summary>
        internal static string Describe(VeinRule[] table)
        {
            if (table == null || table.Length == 0)
            {
                return "<空表>";
            }
            int groups = 0;
            int cells = 0;
            long amount = 0L;
            for (int i = 0; i < table.Length; i++)
            {
                groups += table[i].Groups;
                cells += table[i].Groups * table[i].CellsPerGroup;
                amount += table[i].TotalAmount;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append(groups).Append(" 组 / ").Append(cells).Append(" 细胞，总储量 ").Append(amount.ToString("N0"));
            sb.Append("（");
            for (int i = 0; i < table.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append("、");
                }
                sb.Append(table[i].Label).Append(' ').Append(table[i].TotalAmount.ToString("N0"));
            }
            sb.Append("）");
            return sb.ToString();
        }

        /// <summary>
        /// 产物 item id → 矿脉外观类型（EVeinType）。
        /// 依据：`PlanetModelingManager.veinProducts[VeinProto.ID] = VeinProto.MiningItem`（GameFull.cs:551361-551376），
        /// 而 VeinProto.ID 与 EVeinType 数值一一对应，故可直接反查，无需硬编码枚举。
        /// 天然铜等「没有对应矿脉类型」的新物品会走 FallbackVeinType 借用外观（产物仍由 productId 决定）。
        /// </summary>
        internal static bool TryResolveVeinType(VeinRule rule, out EVeinType type, out int modelBase, out int modelCount)
        {
            type = EVeinType.None;
            modelBase = 0;
            modelCount = 0;

            int[] products = PlanetModelingManager.veinProducts;
            int[] modelIndexs = PlanetModelingManager.veinModelIndexs;
            int[] modelCounts = PlanetModelingManager.veinModelCounts;

            if (products != null)
            {
                // 注意：不要用 (int)EVeinType.Max 截断——`Max` 是哨兵，单质铜脉故意占用 Max 之后空闲的 15，
                // 数组长度由 PlanetModelingManager.PrepareWorks 按 max(VeinProto.ID)+1 构建（注册后为 16）。
                int upper = products.Length;
                for (int t = 1; t < upper; t++)
                {
                    if (products[t] != rule.ProductId)
                    {
                        continue;
                    }
                    type = (EVeinType)t;
                    if (modelIndexs != null && t < modelIndexs.Length)
                    {
                        modelBase = modelIndexs[t];
                    }
                    if (modelCounts != null && t < modelCounts.Length && modelCounts[t] > 0)
                    {
                        modelCount = modelCounts[t];
                    }
                    return type != EVeinType.None;
                }
            }

            if (rule.FallbackVeinType > 0 && rule.FallbackVeinType < (int)EVeinType.Max)
            {
                if (rule.ProductId == ItemNaturalCopper)
                {
                    Plugin.Log.LogWarning("[Worldgen] 单质铜脉原型未就绪，单质铜回退借用 Copper(2) 外观（产物仍是 1002，名称会是「黄铜矿脉」）。");
                }
            }
            if (rule.FallbackVeinType > 0 && rule.FallbackVeinType < (int)EVeinType.Max)
            {
                type = (EVeinType)rule.FallbackVeinType;
                if (modelIndexs != null && rule.FallbackVeinType < modelIndexs.Length)
                {
                    modelBase = modelIndexs[rule.FallbackVeinType];
                }
                if (modelCounts != null && rule.FallbackVeinType < modelCounts.Length && modelCounts[rule.FallbackVeinType] > 0)
                {
                    modelCount = modelCounts[rule.FallbackVeinType];
                }
                return true;
            }

            Plugin.Log.LogError(string.Format(
                "[Worldgen] 找不到产物 {0}（{1}）对应的矿脉类型，且没有配置 FallbackVeinType，该规则跳过。",
                rule.ProductId, rule.Label));
            return false;
        }

        /// <summary>物品是否已注册（防止 MOD 数据层注入失败时写出指向不存在物品的矿脉）。</summary>
        internal static bool ItemExists(int itemId)
        {
            try
            {
                return LDB.items != null && LDB.items.Select(itemId) != null;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Worldgen] 校验物品 " + itemId + " 失败：" + ex.Message);
                return true; // 校验本身出错时按「存在」处理，避免误跳过
            }
        }
    }
}
