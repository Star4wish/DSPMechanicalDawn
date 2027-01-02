using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DSPCore;
using DSPMechDawn.Data;
using DSPMechDawn.Features.RecipeTabs;

namespace DSPMechDawn
{
    /// <summary>
    /// DSPCore 规范的唯一最终落格点（WP4 合成器 4 标签页 + 过滤器 1:1 同步）。
    ///
    /// - 物品/建筑：GeneratedItems 提供 MOD 物品的 preferred row/index；63 座原版建筑的格子来自本类内置精确表 2。
    /// - 配方：156 条原版配方来自本类内置精确表 1；177 条 MOD 配方读取 GeneratedRecipes 的 Placement/Row/Index。
    /// - 停用原版 {29,32,35,69,100,112} 与退役 MOD {8002,8035,8037,8042} 一律置 0。
    /// - 6007（物品）与 163（配方）由 MolecularHub 注册在 Vanilla(2) R4C10 = 2410；本类保留/保护该格，不重新分配。
    /// - 在 DataFinalFixes 阶段一次性覆盖旧原版 GridIndex（旧索引不再阻塞新表），只对第三方 MOD 实际占格回退。
    /// - PostLoad 末尾由 VerifyAndEnforceAfterLoad() 复核并恢复被外部旧缓存（如 LDBTool.CustomGridIndex.cfg）改写的格子。
    /// </summary>
    internal static class GridLayoutAllocator
    {
        private const string Tag = "[DSPCore/GridIndex]";
        private const int Rows = 8;
        private const int Cols = 14;
        private const int Capacity = Rows * Cols;

        private const int HubItemId = 6007;
        private const int HubRecipeId = 163;
        private const int HubRaw = 2410;

        private const int ExpectedVanillaBuildingCount = 63;
        private const int ExpectedVanillaRecipeCount = 156;
        private const int ExpectedModBuildingCount = 9;
        private const int ExpectedModMaterialCount = 83;
        private const int ExpectedRetiredModRecipeCount = 6;
        private const int ExpectedDisabledVanillaRecipeCount = 6;
        private const int ExpectedActiveRecipeCount = 362;

        private struct GridEntry
        {
            internal int Id;
            internal int Row;
            internal int Col;
            internal GridEntry(int id, int row, int col) { Id = id; Row = row; Col = col; }
        }

        private struct Cell
        {
            internal int Row;
            internal int Col;
            internal Cell(int row, int col) { Row = row; Col = col; }
        }

        // ---- 精确表 2：63 项原版建筑（不含 8 座 MOD 建筑与 6007）----
        private static readonly GridEntry[] VanillaBuildings = new GridEntry[]
        {
            new GridEntry(2201, 1, 1),
            new GridEntry(2202, 1, 2),
            new GridEntry(2212, 1, 3),
            new GridEntry(2203, 1, 4),
            new GridEntry(2204, 1, 5),
            new GridEntry(2205, 1, 6),
            new GridEntry(2206, 1, 7),
            new GridEntry(2213, 1, 8),
            new GridEntry(2211, 1, 9),
            new GridEntry(2209, 1, 10),
            new GridEntry(2208, 1, 11),
            new GridEntry(2210, 1, 12),
            new GridEntry(2001, 2, 1),
            new GridEntry(2002, 2, 2),
            new GridEntry(2003, 2, 3),
            new GridEntry(2020, 2, 4),
            new GridEntry(2040, 2, 5),
            new GridEntry(2030, 2, 6),
            new GridEntry(2313, 2, 7),
            new GridEntry(2101, 2, 8),
            new GridEntry(2102, 2, 9),
            new GridEntry(2106, 2, 10),
            new GridEntry(2107, 2, 11),
            new GridEntry(2103, 2, 12),
            new GridEntry(2104, 2, 13),
            new GridEntry(2105, 2, 14),
            new GridEntry(2011, 3, 1),
            new GridEntry(2012, 3, 2),
            new GridEntry(2013, 3, 3),
            new GridEntry(2014, 3, 4),
            new GridEntry(2301, 3, 5),
            new GridEntry(2316, 3, 6),
            new GridEntry(2306, 3, 8),
            new GridEntry(2307, 3, 9),
            new GridEntry(2308, 3, 10),
            new GridEntry(2314, 3, 11),
            new GridEntry(2309, 3, 12),
            new GridEntry(2317, 3, 13),
            new GridEntry(2310, 3, 14),
            new GridEntry(2302, 4, 1),
            new GridEntry(2315, 4, 2),
            new GridEntry(2319, 4, 3),
            new GridEntry(2303, 4, 5),
            new GridEntry(2304, 4, 6),
            new GridEntry(2305, 4, 7),
            new GridEntry(2318, 4, 8),
            new GridEntry(2901, 4, 11),
            new GridEntry(2902, 4, 12),
            new GridEntry(2401, 4, 13),
            new GridEntry(3001, 5, 1),
            new GridEntry(3005, 5, 2),
            new GridEntry(3003, 5, 3),
            new GridEntry(3002, 5, 4),
            new GridEntry(3004, 5, 5),
            new GridEntry(3010, 5, 6),
            new GridEntry(3009, 5, 7),
            new GridEntry(3006, 5, 8),
            new GridEntry(3007, 5, 9),
            new GridEntry(3008, 5, 10),
            new GridEntry(2311, 5, 11),
            new GridEntry(2312, 5, 12),
            new GridEntry(1131, 6, 1),
            new GridEntry(2207, 6, 2),
        };

        // ---- 精确表 1：156 条原版配方（不含 163 与 8xxx MOD 配方）----
        private static readonly GridEntry[] VanillaRecipeItems = new GridEntry[]
        {
            new GridEntry(106, 1, 10),
            new GridEntry(107, 1, 11),
            new GridEntry(108, 1, 12),
            new GridEntry(136, 1, 13),
            new GridEntry(144, 1, 14),
            new GridEntry(133, 2, 12),
            new GridEntry(137, 2, 13),
            new GridEntry(145, 2, 14),
            new GridEntry(5, 3, 1),
            new GridEntry(6, 3, 2),
            new GridEntry(97, 3, 3),
            new GridEntry(98, 3, 4),
            new GridEntry(103, 3, 5),
            new GridEntry(99, 3, 6),
            new GridEntry(11, 3, 8),
            new GridEntry(68, 3, 9),
            new GridEntry(105, 3, 11),
            new GridEntry(138, 3, 13),
            new GridEntry(146, 3, 14),
            new GridEntry(50, 4, 1),
            new GridEntry(53, 4, 2),
            new GridEntry(51, 4, 3),
            new GridEntry(38, 4, 4),
            new GridEntry(52, 4, 5),
            new GridEntry(62, 4, 7),
            new GridEntry(30, 4, 8),
            new GridEntry(26, 4, 9),
            new GridEntry(20, 4, 10),
            new GridEntry(21, 4, 11),
            new GridEntry(123, 4, 12),
            new GridEntry(142, 4, 13),
            new GridEntry(139, 4, 14),
            new GridEntry(12, 5, 1),
            new GridEntry(36, 5, 3),
            new GridEntry(28, 5, 4),
            new GridEntry(42, 5, 5),
            new GridEntry(54, 5, 6),
            new GridEntry(70, 5, 7),
            new GridEntry(80, 5, 9),
            new GridEntry(94, 5, 11),
            new GridEntry(96, 5, 12),
            new GridEntry(143, 5, 13),
            new GridEntry(140, 5, 14),
            new GridEntry(101, 6, 1),
            new GridEntry(162, 6, 2),
            new GridEntry(78, 6, 3),
            new GridEntry(79, 6, 4),
            new GridEntry(81, 6, 5),
            new GridEntry(83, 6, 6),
            new GridEntry(19, 6, 7),
            new GridEntry(41, 6, 8),
            new GridEntry(44, 6, 9),
            new GridEntry(156, 6, 10),
            new GridEntry(150, 6, 11),
            new GridEntry(151, 6, 12),
            new GridEntry(158, 6, 13),
            new GridEntry(141, 6, 14),
            new GridEntry(147, 7, 1),
            new GridEntry(148, 7, 2),
            new GridEntry(149, 7, 3),
            new GridEntry(159, 7, 13),
            new GridEntry(9, 8, 1),
            new GridEntry(18, 8, 2),
            new GridEntry(27, 8, 3),
            new GridEntry(55, 8, 5),
            new GridEntry(102, 8, 6),
            new GridEntry(75, 8, 7),
        };
        private static readonly GridEntry[] VanillaRecipeBuildings = new GridEntry[]
        {
            new GridEntry(8, 1, 1),
            new GridEntry(13, 1, 2),
            new GridEntry(73, 1, 3),
            new GridEntry(7, 1, 4),
            new GridEntry(64, 1, 5),
            new GridEntry(67, 1, 6),
            new GridEntry(76, 1, 7),
            new GridEntry(118, 1, 8),
            new GridEntry(113, 1, 9),
            new GridEntry(77, 1, 10),
            new GridEntry(72, 1, 11),
            new GridEntry(43, 1, 12),
            new GridEntry(84, 2, 1),
            new GridEntry(89, 2, 2),
            new GridEntry(92, 2, 3),
            new GridEntry(87, 2, 4),
            new GridEntry(120, 2, 5),
            new GridEntry(117, 2, 6),
            new GridEntry(109, 2, 7),
            new GridEntry(86, 2, 8),
            new GridEntry(91, 2, 9),
            new GridEntry(114, 2, 10),
            new GridEntry(122, 2, 11),
            new GridEntry(93, 2, 12),
            new GridEntry(95, 2, 13),
            new GridEntry(111, 2, 14),
            new GridEntry(85, 3, 1),
            new GridEntry(88, 3, 2),
            new GridEntry(90, 3, 3),
            new GridEntry(160, 3, 4),
            new GridEntry(48, 3, 5),
            new GridEntry(119, 3, 6),
            new GridEntry(49, 3, 8),
            new GridEntry(14, 3, 9),
            new GridEntry(15, 3, 10),
            new GridEntry(110, 3, 11),
            new GridEntry(22, 3, 12),
            new GridEntry(124, 3, 13),
            new GridEntry(39, 3, 14),
            new GridEntry(56, 4, 1),
            new GridEntry(116, 4, 2),
            new GridEntry(155, 4, 3),
            new GridEntry(45, 4, 5),
            new GridEntry(46, 4, 6),
            new GridEntry(47, 4, 7),
            new GridEntry(154, 4, 8),
            new GridEntry(10, 4, 11),
            new GridEntry(153, 4, 12),
            new GridEntry(161, 4, 13),
            new GridEntry(125, 5, 1),
            new GridEntry(129, 5, 2),
            new GridEntry(127, 5, 3),
            new GridEntry(126, 5, 4),
            new GridEntry(128, 5, 5),
            new GridEntry(157, 5, 6),
            new GridEntry(152, 5, 7),
            new GridEntry(130, 5, 8),
            new GridEntry(131, 5, 9),
            new GridEntry(132, 5, 10),
            new GridEntry(71, 5, 11),
            new GridEntry(82, 5, 12),
        };
        private static readonly GridEntry[] VanillaRecipeSmelt = new GridEntry[]
        {
            new GridEntry(63, 1, 7),
            new GridEntry(66, 2, 14),
            new GridEntry(37, 3, 6),
            new GridEntry(60, 4, 3),
            new GridEntry(61, 4, 4),
            new GridEntry(57, 4, 10),
            new GridEntry(1, 6, 1),
            new GridEntry(2, 6, 2),
            new GridEntry(3, 6, 3),
            new GridEntry(4, 6, 4),
            new GridEntry(17, 6, 5),
            new GridEntry(34, 6, 6),
            new GridEntry(59, 6, 7),
            new GridEntry(65, 6, 8),
        };
        private static readonly GridEntry[] VanillaRecipeChemical = new GridEntry[]
        {
            new GridEntry(16, 1, 1),
            new GridEntry(58, 1, 2),
            new GridEntry(121, 1, 3),
            new GridEntry(23, 2, 9),
            new GridEntry(24, 3, 1),
            new GridEntry(25, 3, 3),
            new GridEntry(31, 3, 5),
            new GridEntry(33, 3, 6),
            new GridEntry(134, 6, 1),
            new GridEntry(135, 6, 2),
            new GridEntry(115, 6, 4),
            new GridEntry(40, 6, 6),
            new GridEntry(104, 6, 7),
            new GridEntry(74, 6, 8),
        };

        private static readonly int[] DisabledVanillaRecipes = new int[] { 29, 32, 35, 69, 100, 112 };

        private static readonly Cell[] SparseOrder = BuildSparseOrder();

        /// <summary>本 MOD 负责落格的物品 id → 最终 GridIndex（不含 MolecularHub 的 6007）。</summary>
        internal static readonly Dictionary<int, int> expectedItemGrid = new Dictionary<int, int>();
        /// <summary>本 MOD 负责落格的配方 id → 最终 GridIndex（停用/退役项为 0；不含 MolecularHub 的 163）。</summary>
        internal static readonly Dictionary<int, int> expectedRecipeGrid = new Dictionary<int, int>();

        private static string lastReport = "(not assigned)";
        internal static string LastReport { get { return lastReport; } }

        private static Cell[] BuildSparseOrder()
        {
            // 稀疏棋盘：先所有 (row+col) 为偶数的格（每行7格、互不相邻），再填奇偶格的空洞。
            Cell[] order = new Cell[Capacity];
            int n = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int row = 1; row <= Rows; row++)
                {
                    for (int col = 1; col <= Cols; col++)
                    {
                        bool even = ((row + col) & 1) == 0;
                        if ((pass == 0 && even) || (pass == 1 && !even))
                        {
                            order[n++] = new Cell(row, col);
                        }
                    }
                }
            }
            return order;
        }

        internal static void AssignFinalGridIndexes()
        {
            expectedItemGrid.Clear();
            expectedRecipeGrid.Clear();
            if (LDB.items == null || LDB.recipes == null || !RecipeTabsFeature.TabsRegistered)
            {
                throw new InvalidOperationException("LDB 或 DSPCore TabSlot 尚未就绪，拒绝分配 GridIndex。");
            }

            TabSlot itemsTab = new TabSlot(1);
            TabSlot buildingsTab = new TabSlot(2);
            TabSlot itemPickerTab = RecipeTabsFeature.RequireItemPickerTab();
            TabSlot smeltTab = RecipeTabsFeature.RecipeTabFor(RecipeCategory.Smelt);
            TabSlot chemicalTab = RecipeTabsFeature.RecipeTabFor(RecipeCategory.Chemical);

            // 页签规范：物品/建筑配方页已回归原版 Vanilla(1)/(2)。
            if (RecipeTabsFeature.RecipeTabFor(RecipeCategory.Items).Value != itemsTab.Value
                || RecipeTabsFeature.RecipeTabFor(RecipeCategory.Buildings).Value != buildingsTab.Value)
            {
                throw new InvalidOperationException("RecipeTabsFeature 必须把 Items/Buildings 映射到原版 TabSlot.Vanilla(1)/(2)。");
            }

            ValidateTableCounts();

            Dictionary<int, int> newExpectedItemGrid = new Dictionary<int, int>();
            Dictionary<int, int> newExpectedRecipeGrid = new Dictionary<int, int>();

            // 本 MOD 接管（可整体重排）的 ID 集合；未接管的原型现有 GridIndex 才视为第三方占用。
            HashSet<int> managedItemIds = new HashSet<int>();
            foreach (GridEntry e in VanillaBuildings) managedItemIds.Add(e.Id);
            foreach (ItemDef def in GeneratedItems.Materials) managedItemIds.Add(def.Id);
            foreach (ItemDef def in GeneratedItems.Buildings) managedItemIds.Add(def.Id);

            HashSet<int> managedRecipeIds = new HashSet<int>();
            foreach (GridEntry e in VanillaRecipeItems) managedRecipeIds.Add(e.Id);
            foreach (GridEntry e in VanillaRecipeBuildings) managedRecipeIds.Add(e.Id);
            foreach (GridEntry e in VanillaRecipeSmelt) managedRecipeIds.Add(e.Id);
            foreach (GridEntry e in VanillaRecipeChemical) managedRecipeIds.Add(e.Id);
            foreach (int id in DisabledVanillaRecipes) managedRecipeIds.Add(id);
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes) managedRecipeIds.Add(Injector.ResolveRecipeId(def.Id));

            HashSet<int> thirdPartyItemRaws = CollectThirdPartyItemRaws(managedItemIds);
            HashSet<int> thirdPartyRecipeRaws = CollectThirdPartyRecipeRaws(managedRecipeIds);

            // 2410 预留给 6007/163，本 MOD 自己的任何物品/配方都不得占用。
            HashSet<int> claimedItemRaws = new HashSet<int> { HubRaw };
            HashSet<int> claimedRecipeRaws = new HashSet<int> { HubRaw };

            // 预先登记所有受管物品与活跃配方的首选格（raw），回退时跳过这些格，
            // 防止先处理项的回退抢占后续受管项的首选格（Issue #2）。
            HashSet<int> reservedItemRaws = new HashSet<int>();
            foreach (GridEntry e in VanillaBuildings)
                reservedItemRaws.Add(DspCoreCompat.GridIndex(buildingsTab, e.Row, e.Col));
            foreach (ItemDef def in GeneratedItems.Materials)
                reservedItemRaws.Add(DspCoreCompat.GridIndex(itemPickerTab, def.Row, def.Index));
            foreach (ItemDef def in GeneratedItems.Buildings)
                reservedItemRaws.Add(DspCoreCompat.GridIndex(buildingsTab, def.Row, def.Index));

            HashSet<int> reservedRecipeRaws = new HashSet<int>();
            foreach (GridEntry e in VanillaRecipeItems)
                reservedRecipeRaws.Add(DspCoreCompat.GridIndex(itemsTab, e.Row, e.Col));
            foreach (GridEntry e in VanillaRecipeBuildings)
                reservedRecipeRaws.Add(DspCoreCompat.GridIndex(buildingsTab, e.Row, e.Col));
            foreach (GridEntry e in VanillaRecipeSmelt)
                reservedRecipeRaws.Add(DspCoreCompat.GridIndex(smeltTab, e.Row, e.Col));
            foreach (GridEntry e in VanillaRecipeChemical)
                reservedRecipeRaws.Add(DspCoreCompat.GridIndex(chemicalTab, e.Row, e.Col));
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                if (def.Retired || def.Placement == RecipePlacement.None) continue;
                TabSlot tab = RecipeTabsFeature.RecipeTabFor(def.Placement);
                reservedRecipeRaws.Add(DspCoreCompat.GridIndex(tab, def.Row, def.Index));
            }

            StringBuilder report = new StringBuilder(65536);
            report.AppendLine("Mechanical Dawn final GridIndex report (WP4 统一协调落格)");
            report.AppendLine("generated=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("TAB " + RecipeTabsFeature.TabIdItemPicker + " slot=" + itemPickerTab.Value + " kind=Item");
            report.AppendLine("TAB vanilla.buildings slot=" + buildingsTab.Value + " kind=Item");
            report.AppendLine("TAB vanilla.items slot=" + itemsTab.Value + " kind=Recipe");
            report.AppendLine("TAB vanilla.buildings slot=" + buildingsTab.Value + " kind=Recipe");
            report.AppendLine("TAB " + RecipeTabsFeature.TabIdFor(RecipeCategory.Smelt) + " slot=" + smeltTab.Value + " kind=Recipe");
            report.AppendLine("TAB " + RecipeTabsFeature.TabIdFor(RecipeCategory.Chemical) + " slot=" + chemicalTab.Value + " kind=Recipe");

            int itemFallbacks = 0;
            int recipeFallbacks = 0;

            // ---- 物品：63 原版建筑 + 7 MOD 建筑 → Vanilla(2)；81 MOD 材料 → ItemPickerTab ----
            foreach (GridEntry e in VanillaBuildings)
                AssignItem(e.Id, buildingsTab, e.Row, e.Col, thirdPartyItemRaws, claimedItemRaws, reservedItemRaws, report, newExpectedItemGrid, ref itemFallbacks);
            foreach (ItemDef def in GeneratedItems.Buildings)
                AssignItem(def.Id, buildingsTab, def.Row, def.Index, thirdPartyItemRaws, claimedItemRaws, reservedItemRaws, report, newExpectedItemGrid, ref itemFallbacks);
            foreach (ItemDef def in GeneratedItems.Materials)
                AssignItem(def.Id, itemPickerTab, def.Row, def.Index, thirdPartyItemRaws, claimedItemRaws, reservedItemRaws, report, newExpectedItemGrid, ref itemFallbacks);

            // ---- 配方：157 原版（表 1）+ 176 MOD（读 GeneratedRecipes 的 Placement/Row/Index）----
            foreach (GridEntry e in VanillaRecipeItems)
                AssignRecipe(e.Id, itemsTab, e.Row, e.Col, thirdPartyRecipeRaws, claimedRecipeRaws, reservedRecipeRaws, report, newExpectedRecipeGrid, ref recipeFallbacks);
            foreach (GridEntry e in VanillaRecipeBuildings)
                AssignRecipe(e.Id, buildingsTab, e.Row, e.Col, thirdPartyRecipeRaws, claimedRecipeRaws, reservedRecipeRaws, report, newExpectedRecipeGrid, ref recipeFallbacks);
            foreach (GridEntry e in VanillaRecipeSmelt)
                AssignRecipe(e.Id, smeltTab, e.Row, e.Col, thirdPartyRecipeRaws, claimedRecipeRaws, reservedRecipeRaws, report, newExpectedRecipeGrid, ref recipeFallbacks);
            foreach (GridEntry e in VanillaRecipeChemical)
                AssignRecipe(e.Id, chemicalTab, e.Row, e.Col, thirdPartyRecipeRaws, claimedRecipeRaws, reservedRecipeRaws, report, newExpectedRecipeGrid, ref recipeFallbacks);

            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                int runtimeId = Injector.ResolveRecipeId(def.Id);
                RecipeProto proto = LDB.recipes.Select(runtimeId);
                if (proto == null) throw new InvalidOperationException("找不到待落格的配方 " + def.Id + "（运行期 ID " + runtimeId + "）");
                if (def.Retired || def.Placement == RecipePlacement.None)
                {
                    proto.GridIndex = 0;
                    AddExpected(newExpectedRecipeGrid, runtimeId, 0, "配方");
                    report.AppendLine("recipe " + runtimeId + " retired-or-not-placed finalGridIndex=0");
                    continue;
                }
                TabSlot tab = RecipeTabsFeature.RecipeTabFor(def.Placement);
                AssignRecipe(runtimeId, tab, def.Row, def.Index, thirdPartyRecipeRaws, claimedRecipeRaws, reservedRecipeRaws, report, newExpectedRecipeGrid, ref recipeFallbacks);
            }

            // 停用原版高效配方 → 0
            foreach (int id in DisabledVanillaRecipes)
            {
                RecipeProto proto = LDB.recipes.Select(id);
                if (proto == null) throw new InvalidOperationException("找不到要停用的原版配方 " + id);
                proto.GridIndex = 0;
                AddExpected(newExpectedRecipeGrid, id, 0, "配方");
                report.AppendLine("recipe " + id + " disabled-vanilla finalGridIndex=0");
            }

            string summary = ValidateAfterAssign(newExpectedItemGrid, newExpectedRecipeGrid, itemFallbacks, recipeFallbacks);
            expectedItemGrid.Clear();
            expectedRecipeGrid.Clear();
            foreach (KeyValuePair<int, int> kv in newExpectedItemGrid) expectedItemGrid[kv.Key] = kv.Value;
            foreach (KeyValuePair<int, int> kv in newExpectedRecipeGrid) expectedRecipeGrid[kv.Key] = kv.Value;
            lastReport = report.ToString() + summary;
#if MECHDAWN_DEV
            try
            {
                if (DevConsole.Enabled)
                {
                    Directory.CreateDirectory(DevConsole.DevDir);
                    File.WriteAllText(Path.Combine(DevConsole.DevDir, "gridindex-runtime-report.txt"), lastReport, new UTF8Encoding(false));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 写入 GridIndex 运行期报告失败（不影响布局）：" + ex.Message);
            }
#endif
            Plugin.Log.LogInfo(summary.TrimEnd('\r', '\n'));
        }

        /// <summary>
        /// PostLoad 末尾的缓存保护：逐项比对 expectedItemGrid / expectedRecipeGrid，
        /// 被外部旧缓存（如 LDBTool.CustomGridIndex.cfg）改写的格子立即恢复并 Warning 统计。
        /// 物品与配方各自的 GridIndex 编号空间互不冲突；2410 单独做 6007/163 的共同检查。
        /// </summary>
        internal static void VerifyAndEnforceAfterLoad()
        {
            if (expectedItemGrid.Count == 0 && expectedRecipeGrid.Count == 0)
            {
                Plugin.Log.LogWarning(Tag + " PostLoad GridIndex 校验跳过：expected 表为空（AssignFinalGridIndexes 未执行）。");
                return;
            }

            int restoredItems = 0;
            int restoredRecipes = 0;
            int restoredHub = 0;
            int missing = 0;
            StringBuilder recovered = new StringBuilder();
            const int DetailLimit = 20;

            foreach (KeyValuePair<int, int> kv in expectedItemGrid)
            {
                ItemProto proto = LDB.items.Select(kv.Key);
                if (proto == null)
                {
                    missing++;
                    if (missing <= DetailLimit) recovered.AppendLine("  missing item " + kv.Key);
                    continue;
                }
                if (proto.GridIndex != kv.Value)
                {
                    if (restoredItems + restoredRecipes + restoredHub < DetailLimit)
                        recovered.AppendLine("  item " + kv.Key + ": " + proto.GridIndex + " -> " + kv.Value);
                    proto.GridIndex = kv.Value;
                    restoredItems++;
                }
            }
            foreach (KeyValuePair<int, int> kv in expectedRecipeGrid)
            {
                RecipeProto proto = LDB.recipes.Select(kv.Key);
                if (proto == null)
                {
                    missing++;
                    if (missing <= DetailLimit) recovered.AppendLine("  missing recipe " + kv.Key);
                    continue;
                }
                if (proto.GridIndex != kv.Value)
                {
                    if (restoredItems + restoredRecipes + restoredHub < DetailLimit)
                        recovered.AppendLine("  recipe " + kv.Key + ": " + proto.GridIndex + " -> " + kv.Value);
                    proto.GridIndex = kv.Value;
                    restoredRecipes++;
                }
            }

            // 6007/163 不属于本 MOD 的 expected 表，但 2410 是两者的共同保留格；被缓存改写时一并复位。
            ItemProto hubItem = LDB.items.Select(HubItemId);
            if (hubItem != null && hubItem.GridIndex != HubRaw)
            {
                recovered.AppendLine("  hub item " + HubItemId + ": " + hubItem.GridIndex + " -> " + HubRaw);
                hubItem.GridIndex = HubRaw;
                restoredHub++;
            }
            RecipeProto hubRecipe = LDB.recipes.Select(HubRecipeId);
            if (hubRecipe != null && hubRecipe.GridIndex != HubRaw)
            {
                recovered.AppendLine("  hub recipe " + HubRecipeId + ": " + hubRecipe.GridIndex + " -> " + HubRaw);
                hubRecipe.GridIndex = HubRaw;
                restoredHub++;
            }

            string hubDetail;
            bool hubOk = CheckHubCell(out hubDetail);
            bool expectedOk = AllExpectedMatch(out int mismatched);
            bool ok = missing == 0 && hubOk && expectedOk;

            int totalRestored = restoredItems + restoredRecipes + restoredHub;
            if (totalRestored > 0 || missing > 0)
            {
                Plugin.Log.LogWarning(Tag + " PostLoad GridIndex 缓存保护：恢复 物品=" + restoredItems
                    + " / 配方=" + restoredRecipes + " / 枢纽(6007/163)=" + restoredHub
                    + " 项" + (missing > 0 ? "；缺失原型=" + missing + " 项" : "")
                    + "。外部旧缓存（如 LDBTool.CustomGridIndex.cfg）的改写已按预期表恢复。");
                if (recovered.Length > 0)
                    Plugin.Log.LogWarning(Tag + " 恢复明细（最多列 " + DetailLimit + " 项）：\n" + recovered.ToString().TrimEnd());
            }

            if (ok)
            {
                Plugin.Log.LogInfo(Tag + " PostLoad GridIndex 校验 PASS：物品 " + expectedItemGrid.Count
                    + " 项、配方 " + expectedRecipeGrid.Count + " 项（含停用/退役 0 项）全部与预期一致；"
                    + "2410 仅属 6007/163（" + hubDetail + "）。");
            }
            else
            {
                Plugin.Log.LogWarning(Tag + " PostLoad GridIndex 校验未通过：缺失=" + missing
                    + " / 期望仍不一致=" + mismatched + " / hubOk=" + hubOk + "（" + hubDetail + "）。");
            }
        }

        private static void ValidateTableCounts()
        {
            if (VanillaBuildings.Length != ExpectedVanillaBuildingCount)
                throw new InvalidOperationException("内置原版建筑表数量=" + VanillaBuildings.Length + "，应为 " + ExpectedVanillaBuildingCount + "。");
            int vanillaRecipes = VanillaRecipeItems.Length + VanillaRecipeBuildings.Length + VanillaRecipeSmelt.Length + VanillaRecipeChemical.Length;
            if (vanillaRecipes != ExpectedVanillaRecipeCount)
                throw new InvalidOperationException("内置原版配方表数量=" + vanillaRecipes + "，应为 " + ExpectedVanillaRecipeCount + "。");
            if (GeneratedItems.Buildings.Length != ExpectedModBuildingCount)
                throw new InvalidOperationException("GeneratedItems.Buildings 数量=" + GeneratedItems.Buildings.Length + "，应为 " + ExpectedModBuildingCount + "。");
            if (GeneratedItems.Materials.Length != ExpectedModMaterialCount)
                throw new InvalidOperationException("GeneratedItems.Materials 数量=" + GeneratedItems.Materials.Length + "，应为 " + ExpectedModMaterialCount + "。");

            int retiredMod = 0;
            int activeMod = 0;
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                if (def.Retired || def.Placement == RecipePlacement.None) retiredMod++;
                else activeMod++;
            }
            if (retiredMod != ExpectedRetiredModRecipeCount)
                throw new InvalidOperationException("GeneratedRecipes 退役/未入页配方数量=" + retiredMod + "，应为 " + ExpectedRetiredModRecipeCount + "。");
            if (DisabledVanillaRecipes.Length != ExpectedDisabledVanillaRecipeCount)
                throw new InvalidOperationException("停用原版配方表数量=" + DisabledVanillaRecipes.Length + "，应为 " + ExpectedDisabledVanillaRecipeCount + "。");
            if (vanillaRecipes + activeMod != ExpectedActiveRecipeCount)
                throw new InvalidOperationException("活跃配方总数=" + (vanillaRecipes + activeMod) + "，应为 " + ExpectedActiveRecipeCount + "。");
        }

        private static void AssignItem(int id, TabSlot tab, int row, int col, HashSet<int> thirdParty, HashSet<int> claimed, HashSet<int> reservedPreferred, StringBuilder report, Dictionary<int, int> expected, ref int fallbacks)
        {
            ItemProto proto = LDB.items.Select(id);
            if (proto == null) throw new InvalidOperationException("找不到待落格的物品 " + id);
            ValidatePreferred(id, row, col, "物品");

            int raw = DspCoreCompat.GridIndex(tab, row, col);
            if (raw == HubRaw)
                throw new InvalidOperationException("物品 " + id + " 目标格 GridIndex=" + raw + " 占用了保留格(2410)。");

            bool fallback = false;
            if (thirdParty.Contains(raw) || claimed.Contains(raw))
            {
                int preferredRaw = raw;
                bool thirdPartyHit = thirdParty.Contains(raw);
                bool internalHit = claimed.Contains(raw);
                if (!TryFindFallback(tab, thirdParty, claimed, reservedPreferred, out row, out col))
                    throw new InvalidOperationException("物品 " + id + " 所在页签 slot=" + tab.Value + " 已无空闲格可回退（原目标格 GridIndex=" + preferredRaw + "）。");
                raw = DspCoreCompat.GridIndex(tab, row, col);
                fallback = true;
                fallbacks++;
                string reason = (thirdPartyHit && internalHit) ? "被第三方 MOD 与本 MOD 内部同时占用"
                    : thirdPartyHit ? "被第三方 MOD 占用"
                    : "已被本 MOD 内部其它物品占用";
                Plugin.Log.LogWarning(Tag + " 物品 " + id + " 的目标格 GridIndex=" + preferredRaw + " " + reason
                    + "，已回退到 row=" + row + " index=" + col + " GridIndex=" + raw + "。");
            }

            claimed.Add(raw);
            proto.SetGridIndex(tab, row, col);
            if (proto.GridIndex != raw)
                throw new InvalidOperationException("物品 " + id + " 写入后 GridIndex=" + proto.GridIndex + " 与目标 " + raw + " 不一致。");
            AddExpected(expected, id, raw, "物品");
            report.AppendLine("item " + id + " slot=" + tab.Value + " row=" + row + " index=" + col + " gridIndex=" + raw
                + " fallback=" + (fallback ? "true" : "false"));
        }

        private static void AssignRecipe(int id, TabSlot tab, int row, int col, HashSet<int> thirdParty, HashSet<int> claimed, HashSet<int> reservedPreferred, StringBuilder report, Dictionary<int, int> expected, ref int fallbacks)
        {
            RecipeProto proto = LDB.recipes.Select(id);
            if (proto == null) throw new InvalidOperationException("找不到待落格的配方 " + id);
            ValidatePreferred(id, row, col, "配方");

            int raw = DspCoreCompat.GridIndex(tab, row, col);
            if (raw == HubRaw)
                throw new InvalidOperationException("配方 " + id + " 目标格 GridIndex=" + raw + " 占用了保留格(2410)。");

            bool fallback = false;
            if (thirdParty.Contains(raw) || claimed.Contains(raw))
            {
                int preferredRaw = raw;
                bool thirdPartyHit = thirdParty.Contains(raw);
                bool internalHit = claimed.Contains(raw);
                if (!TryFindFallback(tab, thirdParty, claimed, reservedPreferred, out row, out col))
                    throw new InvalidOperationException("配方 " + id + " 所在页签 slot=" + tab.Value + " 已无空闲格可回退（原目标格 GridIndex=" + preferredRaw + "）。");
                raw = DspCoreCompat.GridIndex(tab, row, col);
                fallback = true;
                fallbacks++;
                string reason = (thirdPartyHit && internalHit) ? "被第三方 MOD 与本 MOD 内部同时占用"
                    : thirdPartyHit ? "被第三方 MOD 占用"
                    : "已被本 MOD 内部其它配方占用";
                Plugin.Log.LogWarning(Tag + " 配方 " + id + " 的目标格 GridIndex=" + preferredRaw + " " + reason
                    + "，已回退到 row=" + row + " index=" + col + " GridIndex=" + raw + "。");
            }

            claimed.Add(raw);
            proto.SetGridIndex(tab, row, col);
            if (proto.GridIndex != raw)
                throw new InvalidOperationException("配方 " + id + " 写入后 GridIndex=" + proto.GridIndex + " 与目标 " + raw + " 不一致。");
            AddExpected(expected, id, raw, "配方");
            report.AppendLine("recipe " + id + " slot=" + tab.Value + " row=" + row + " index=" + col + " gridIndex=" + raw
                + " fallback=" + (fallback ? "true" : "false"));
        }

        private static bool TryFindFallback(TabSlot tab, HashSet<int> thirdParty, HashSet<int> claimed, HashSet<int> reservedPreferred, out int row, out int col)
        {
            for (int i = 0; i < SparseOrder.Length; i++)
            {
                Cell cell = SparseOrder[i];
                int raw = DspCoreCompat.GridIndex(tab, cell.Row, cell.Col);
                if (raw == HubRaw || claimed.Contains(raw) || thirdParty.Contains(raw)) continue;
                if (reservedPreferred != null && reservedPreferred.Contains(raw)) continue;
                row = cell.Row;
                col = cell.Col;
                return true;
            }
            row = 0;
            col = 0;
            return false;
        }

        private static HashSet<int> CollectThirdPartyItemRaws(HashSet<int> managedItemIds)
        {
            HashSet<int> raws = new HashSet<int>();
            foreach (ItemProto item in LDB.items.dataArray)
            {
                if (item == null || item.GridIndex <= 0) continue;
                if (item.ID == HubItemId || managedItemIds.Contains(item.ID)) continue;
                raws.Add(item.GridIndex);
            }
            return raws;
        }

        private static HashSet<int> CollectThirdPartyRecipeRaws(HashSet<int> managedRecipeIds)
        {
            HashSet<int> raws = new HashSet<int>();
            foreach (RecipeProto recipe in LDB.recipes.dataArray)
            {
                if (recipe == null || recipe.GridIndex <= 0) continue;
                if (recipe.ID == HubRecipeId || managedRecipeIds.Contains(recipe.ID)) continue;
                raws.Add(recipe.GridIndex);
            }
            return raws;
        }

        private static void ValidatePreferred(int id, int row, int col, string kind)
        {
            if (row < 1 || row > Rows || col < 1 || col > Cols)
                throw new InvalidOperationException(kind + " " + id + " 的 row/index=" + row + "/" + col + " 越界（要求 1..8 / 1..14）。");
        }

        private static void AddExpected(Dictionary<int, int> map, int id, int raw, string kind)
        {
            if (map.ContainsKey(id))
                throw new InvalidOperationException(kind + " " + id + " 在 expected 表中重复登记。");
            map[id] = raw;
        }

        private static void ValidateRaw(int raw, string label)
        {
            int page = raw / 1000;
            int row = (raw % 1000) / 100;
            int col = raw % 100;
            if (page < 1 || row < 1 || row > Rows || col < 1 || col > Cols)
                throw new InvalidOperationException(label + " 的 GridIndex=" + raw + " 解码越界：page=" + page + " row=" + row + " col=" + col + "。");
        }

        private static string ValidateAfterAssign(Dictionary<int, int> expectedItems, Dictionary<int, int> expectedRecipes, int itemFallbacks, int recipeFallbacks)
        {
            StringBuilder summary = new StringBuilder();
            HashSet<int> itemRaws = new HashSet<int>();
            HashSet<int> recipeRaws = new HashSet<int>();
            int itemCount = 0;
            int activeRecipeCount = 0;
            int zeroRecipeCount = 0;

            foreach (KeyValuePair<int, int> kv in expectedItems)
            {
                ItemProto proto = LDB.items.Select(kv.Key);
                if (proto == null) throw new InvalidOperationException("物品落格校验缺失：" + kv.Key);
                if (proto.GridIndex != kv.Value)
                    throw new InvalidOperationException("物品 " + kv.Key + " 实际 GridIndex=" + proto.GridIndex + "，expected=" + kv.Value + "。");
                if (kv.Value <= 0) throw new InvalidOperationException("物品 " + kv.Key + " 的最终 GridIndex 必须大于 0。");
                if (kv.Value == HubRaw) throw new InvalidOperationException("物品 " + kv.Key + " 不允许占用 2410。");
                ValidateRaw(kv.Value, "物品 " + kv.Key);
                if (!itemRaws.Add(kv.Value))
                    throw new InvalidOperationException("物品最终 GridIndex 重复：" + kv.Value + "（涉及 " + kv.Key + "）。");
                itemCount++;
            }

            foreach (KeyValuePair<int, int> kv in expectedRecipes)
            {
                RecipeProto proto = LDB.recipes.Select(kv.Key);
                if (proto == null) throw new InvalidOperationException("配方落格校验缺失：" + kv.Key);
                if (proto.GridIndex != kv.Value)
                    throw new InvalidOperationException("配方 " + kv.Key + " 实际 GridIndex=" + proto.GridIndex + "，expected=" + kv.Value + "。");
                if (kv.Value == 0)
                {
                    zeroRecipeCount++;
                    continue;
                }
                if (kv.Value == HubRaw) throw new InvalidOperationException("配方 " + kv.Key + " 不允许占用 2410。");
                ValidateRaw(kv.Value, "配方 " + kv.Key);
                if (!recipeRaws.Add(kv.Value))
                    throw new InvalidOperationException("配方最终 GridIndex 重复：" + kv.Value + "（涉及 " + kv.Key + "）。");
                activeRecipeCount++;
            }

            int expectedItemCount = VanillaBuildings.Length + GeneratedItems.Materials.Length + GeneratedItems.Buildings.Length;
            int expectedZero = DisabledVanillaRecipes.Length + ExpectedRetiredModRecipeCount;
            if (itemCount != expectedItemCount)
                throw new InvalidOperationException("物品落格数量=" + itemCount + "，应为 " + expectedItemCount + "（遗漏）。");
            if (activeRecipeCount != ExpectedActiveRecipeCount)
                throw new InvalidOperationException("活跃配方落格数量=" + activeRecipeCount + "，应为 " + ExpectedActiveRecipeCount + "（遗漏）。");
            if (zeroRecipeCount != expectedZero)
                throw new InvalidOperationException("停用/退役配方归零数量=" + zeroRecipeCount + "，应为 " + expectedZero + "（遗漏）。");

            string hubDetail;
            bool hubOk = CheckHubCell(out hubDetail);
            if (!hubOk)
                Plugin.Log.LogWarning(Tag + " 2410 共同检查未通过：" + hubDetail + "（6007 物品与 163 配方应共同占据 Vanilla(2) R4C10）。");

            summary.AppendLine(Tag + " 最终落格校验 PASS：物品 " + itemCount + "/" + expectedItemCount
                + "（原版建筑 " + VanillaBuildings.Length + " + MOD 建筑 " + GeneratedItems.Buildings.Length + " + MOD 材料 " + GeneratedItems.Materials.Length + "）"
                + "、活跃配方 " + activeRecipeCount + "/" + ExpectedActiveRecipeCount
                + "（原版 " + ExpectedVanillaRecipeCount + " + MOD " + (ExpectedActiveRecipeCount - ExpectedVanillaRecipeCount) + "）"
                + "、停用/退役归零 " + zeroRecipeCount + "/" + expectedZero
                + "；越界=0、重复=0、遗漏=0；fallback 物品=" + itemFallbacks + " / 配方=" + recipeFallbacks
                + "；2410 共同检查=" + (hubOk ? "PASS" : "WARN") + "（" + hubDetail + "）。");
            return summary.ToString();
        }

        /// <summary>
        /// 2410 共同检查：物品 6007 与配方 163 共同占据 Vanilla(2) R4C10；且物品/配方各自只有它们占用 2410。
        /// 物品空间与配方空间相互独立，允许同一原始编号 2410 分别归属两者。
        /// </summary>
        private static bool CheckHubCell(out string detail)
        {
            ItemProto hubItem = LDB.items.Select(HubItemId);
            RecipeProto hubRecipe = LDB.recipes.Select(HubRecipeId);

            int itemOwnersAtHub = 0;
            bool otherItem = false;
            foreach (ItemProto item in LDB.items.dataArray)
            {
                if (item == null || item.GridIndex != HubRaw) continue;
                itemOwnersAtHub++;
                if (item.ID != HubItemId) otherItem = true;
            }
            int recipeOwnersAtHub = 0;
            bool otherRecipe = false;
            foreach (RecipeProto recipe in LDB.recipes.dataArray)
            {
                if (recipe == null || recipe.GridIndex != HubRaw) continue;
                recipeOwnersAtHub++;
                if (recipe.ID != HubRecipeId) otherRecipe = true;
            }

            bool itemOk = hubItem != null && hubItem.GridIndex == HubRaw && itemOwnersAtHub == 1 && !otherItem;
            bool recipeOk = hubRecipe != null && hubRecipe.GridIndex == HubRaw && recipeOwnersAtHub == 1 && !otherRecipe;
            detail = "item6007=" + (hubItem == null ? "missing" : hubItem.GridIndex.ToString())
                + " itemOwners=" + itemOwnersAtHub + " otherItem=" + otherItem
                + " recipe163=" + (hubRecipe == null ? "missing" : hubRecipe.GridIndex.ToString())
                + " recipeOwners=" + recipeOwnersAtHub + " otherRecipe=" + otherRecipe;
            return itemOk && recipeOk;
        }

        private static bool AllExpectedMatch(out int mismatched)
        {
            mismatched = 0;
            foreach (KeyValuePair<int, int> kv in expectedItemGrid)
            {
                ItemProto proto = LDB.items.Select(kv.Key);
                if (proto == null || proto.GridIndex != kv.Value) mismatched++;
            }
            foreach (KeyValuePair<int, int> kv in expectedRecipeGrid)
            {
                RecipeProto proto = LDB.recipes.Select(kv.Key);
                if (proto == null || proto.GridIndex != kv.Value) mismatched++;
            }
            return mismatched == 0;
        }
    }
}
