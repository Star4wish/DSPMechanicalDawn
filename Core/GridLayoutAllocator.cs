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
    /// DSPCore 规范的唯一最终落格点。
    ///
    /// - 自定义物品/配方的目标页来自启动时保存的 TabSlot；
    /// - 生成表只保存 preferred row/index（1..8 / 1..14），本类在 DataFinalFixes 扫描此时已注册的全部外部原型，
    ///   避开旧式 raw 整数占格后，用 目标 TabSlot + row/index 重新编码并写一次最终 GridIndex；
    /// - 后半段任何后期逻辑不得再用数字覆盖（停用项置 0 除外）。
    /// </summary>
    internal static class GridLayoutAllocator
    {
        private const string Tag = "[DSPCore/GridIndex]";
        private const int Rows = 8;
        private const int Cols = 14;
        private const int Capacity = Rows * Cols;

        private struct Cell
        {
            internal int Row;
            internal int Index;
            internal Cell(int row, int index) { Row = row; Index = index; }
        }

        private static readonly Cell[] SparseOrder = BuildSparseOrder();
        private static string lastReport = "(not assigned)";
        internal static string LastReport { get { return lastReport; } }

        private static Cell[] BuildSparseOrder()
        {
            // 稀疏棋盘：先所有 (row+index) 为偶数的格（每行7格、互不相邻），再填奇偶格的空洞。
            // 例：row1 -> c1,3,5,7,9,11,13；row2 -> c2,4,...14。N<=56 时整页至少一半保持空格。
            Cell[] order = new Cell[Capacity];
            int n = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int row = 1; row <= Rows; row++)
                {
                    for (int index = 1; index <= Cols; index++)
                    {
                        bool even = ((row + index) & 1) == 0;
                        if ((pass == 0 && even) || (pass == 1 && !even))
                        {
                            order[n++] = new Cell(row, index);
                        }
                    }
                }
            }
            return order;
        }

        internal static void AssignFinalGridIndexes()
        {
            if (LDB.items == null || LDB.recipes == null || !RecipeTabsFeature.TabsRegistered)
            {
                throw new InvalidOperationException("LDB 或 DSPCore TabSlot 尚未就绪，拒绝为自定义原型分配 GridIndex。");
            }

            HashSet<int> ownItemIds = new HashSet<int>();
            foreach (ItemDef def in GeneratedItems.Materials) ownItemIds.Add(def.Id);
            foreach (ItemDef def in GeneratedItems.Buildings) ownItemIds.Add(def.Id);
            HashSet<int> ownRecipeIds = new HashSet<int>();
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes) ownRecipeIds.Add(def.Id);

            HashSet<int> externalItems = new HashSet<int>();
            foreach (ItemProto item in LDB.items.dataArray)
            {
                if (item != null && !ownItemIds.Contains(item.ID) && item.GridIndex > 0) externalItems.Add(item.GridIndex);
            }
            HashSet<int> externalRecipes = new HashSet<int>();
            foreach (RecipeProto recipe in LDB.recipes.dataArray)
            {
                if (recipe != null && !ownRecipeIds.Contains(recipe.ID) && recipe.GridIndex > 0) externalRecipes.Add(recipe.GridIndex);
            }

            HashSet<int> usedItems = new HashSet<int>();
            HashSet<int> usedRecipes = new HashSet<int>();
            StringBuilder report = new StringBuilder(32768);
            report.AppendLine("Mechanical Dawn final GridIndex report (TabSlot-derived; runtime actuals)");
            report.AppendLine("generated=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            int itemFallbacks = 0;
            int recipeFallbacks = 0;

            TabSlot itemTab = RecipeTabsFeature.RequireItemPickerTab();
            report.AppendLine("TAB " + RecipeTabsFeature.TabIdItemPicker + " slot=" + itemTab.Value + " kind=Item");
            foreach (ItemDef def in GeneratedItems.Materials) AssignItem(def, itemTab, externalItems, usedItems, report, ref itemFallbacks);
            foreach (ItemDef def in GeneratedItems.Buildings) AssignItem(def, itemTab, externalItems, usedItems, report, ref itemFallbacks);

            // 明确不入页的项只记录一次：Research 排除项保持注册但无页；Retired 后续由停用逻辑关闭。
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                if (def.Placement != RecipePlacement.None && !def.Retired) continue;
                RecipeProto skipped = LDB.recipes.Select(def.Id);
                if (skipped != null) skipped.GridIndex = 0;
                report.AppendLine("recipe " + def.Id + " placement=None retired=" + (def.Retired ? "true" : "false") + " finalGridIndex=0 (intentionally not placed)");
            }

            foreach (RecipeCategory category in new RecipeCategory[]
            {
                RecipeCategory.Items, RecipeCategory.Buildings, RecipeCategory.Smelt, RecipeCategory.Chemical
            })
            {
                TabSlot tab = RecipeTabsFeature.RecipeTabFor(category);
                report.AppendLine("TAB " + RecipeTabsFeature.TabIdFor(category) + " slot=" + tab.Value + " kind=Recipe category=" + category);
                foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
                {
                    if (def.Placement == RecipePlacement.None || def.Retired) continue;
                    if (def.Placement.ToString() != category.ToString())
                    {
                        continue;
                    }
                    RecipeCategory ownCategory;
                    if (!RecipeTabsFeature.TryGetRecipeCategory(tab, out ownCategory) || ownCategory != category)
                    {
                        throw new InvalidOperationException("配方 " + def.Id + " 的目标页签映射不一致。");
                    }
                    // 最低优先级校验：不要把错误的页签排布带进运行时。
                    if (def.Placement != RecipePlacement.None && RecipeTabsFeature.RecipeTabFor(def.Placement).Value != tab.Value)
                    {
                        throw new InvalidOperationException("配方 " + def.Id + " placement=" + def.Placement + " 未映射到当前类别页签。");
                    }
                    AssignRecipe(def, category, tab, externalRecipes, usedRecipes, report, ref recipeFallbacks);
                }
            }

            string summary = ValidateAndSummarize(tab: null, externalItems, usedItems, externalRecipes, usedRecipes, report, itemFallbacks, recipeFallbacks);
            lastReport = report.ToString() + summary;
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
            Plugin.Log.LogInfo(summary.TrimEnd('\r', '\n'));
        }

        private static void AssignItem(ItemDef def, TabSlot tab, HashSet<int> external, HashSet<int> used, StringBuilder report, ref int fallbacks)
        {
            ItemProto proto = LDB.items.Select(def.Id);
            if (proto == null) throw new InvalidOperationException("找不到待落格的物品 " + def.Id);
            if (def.Row < 1 || def.Row > Rows || def.Index < 1 || def.Index > Cols)
                throw new InvalidOperationException("物品 " + def.Id + " 的 preferred row/index=" + def.Row + "/" + def.Index + " 越界（要求1..8 / 1..14）。");
            Cell chosen = Allocate(tab, def.Row, def.Index, external, used, "item " + def.Id, report, ref fallbacks);
            proto.SetGridIndex(tab, chosen.Row, chosen.Index);
            report.AppendLine(string.Format("item {0} tab={1} slot={2} row={3} index={4} gridIndex={5} preferred={6},{7} fallback={8}",
                def.Id, RecipeTabsFeature.TabIdItemPicker, tab.Value, chosen.Row, chosen.Index, proto.GridIndex, def.Row, def.Index, chosen.Row != def.Row || chosen.Index != def.Index));
        }

        private static void AssignRecipe(RecipeDef def, RecipeCategory category, TabSlot tab, HashSet<int> external, HashSet<int> used, StringBuilder report, ref int fallbacks)
        {
            RecipeProto proto = LDB.recipes.Select(def.Id);
            if (proto == null) throw new InvalidOperationException("找不到待落格的配方 " + def.Id);
            if (def.Row < 1 || def.Row > Rows || def.Index < 1 || def.Index > Cols)
                throw new InvalidOperationException("配方 " + def.Id + " 的 preferred row/index=" + def.Row + "/" + def.Index + " 越界（要求1..8 / 1..14）。");
            Cell chosen = Allocate(tab, def.Row, def.Index, external, used, "recipe " + def.Id, report, ref fallbacks);
            proto.SetGridIndex(tab, chosen.Row, chosen.Index);
            report.AppendLine(string.Format("recipe {0} tab={1} slot={2} category={3} row={4} index={5} gridIndex={6} preferred={7},{8} fallback={9}",
                def.Id, RecipeTabsFeature.TabIdFor(category), tab.Value, category, chosen.Row, chosen.Index, proto.GridIndex, def.Row, def.Index, chosen.Row != def.Row || chosen.Index != def.Index));
        }

        private static Cell Allocate(TabSlot tab, int preferredRow, int preferredIndex, HashSet<int> external, HashSet<int> used, string label, StringBuilder report, ref int fallbacks)
        {
            Cell preferred = new Cell(preferredRow, preferredIndex);
            if (TryClaim(tab, preferred, external, used, out int preferredRaw))
            {
                return preferred;
            }
            report.AppendLine(string.Format("  AVOID {0}: preferred tab={1} slot={2} row={3} index={4} raw={5} 已被外部 raw 占用或本页已用，改选稀疏空闲格。",
                label, "?", tab.Value, preferredRow, preferredIndex, preferredRaw));
            for (int i = 0; i < SparseOrder.Length; i++)
            {
                if (TryClaim(tab, SparseOrder[i], external, used, out int raw))
                {
                    fallbacks++;
                    report.AppendLine(string.Format("  RESOLVED {0}: fallback row={1} index={2} raw={3}", label, SparseOrder[i].Row, SparseOrder[i].Index, raw));
                    return SparseOrder[i];
                }
            }
            throw new InvalidOperationException("页签 slot=" + tab.Value + " 稀疏空闲格已耗尽，无法放置 " + label + "；必须拆新页签。");
        }

        private static bool TryClaim(TabSlot tab, Cell cell, HashSet<int> external, HashSet<int> used, out int raw)
        {
            raw = tab.GridIndex(cell.Row, cell.Index);
            if (external.Contains(raw) || used.Contains(raw)) return false;
            used.Add(raw);
            return true;
        }

        private static string ValidateAndSummarize(object tab, HashSet<int> externalItems, HashSet<int> usedItems, HashSet<int> externalRecipes, HashSet<int> usedRecipes, StringBuilder report, int itemFallbacks, int recipeFallbacks)
        {
            int itemChecked = 0, recipeChecked = 0;
            Dictionary<int, List<string>> itemOwners = new Dictionary<int, List<string>>();
            Dictionary<int, List<string>> recipeOwners = new Dictionary<int, List<string>>();

            foreach (ItemProto item in LDB.items.dataArray)
            {
                if (item == null || item.GridIndex <= 0) continue;
                if (!itemOwners.TryGetValue(item.GridIndex, out List<string> owners)) itemOwners[item.GridIndex] = owners = new List<string>();
                owners.Add("item:" + item.ID);
            }
            foreach (RecipeProto recipe in LDB.recipes.dataArray)
            {
                if (recipe == null || recipe.GridIndex <= 0) continue;
                if (!recipeOwners.TryGetValue(recipe.GridIndex, out List<string> owners)) recipeOwners[recipe.GridIndex] = owners = new List<string>();
                owners.Add("recipe:" + recipe.ID);
            }

            StringBuilder summary = new StringBuilder();
            TabSlot itemTab = RecipeTabsFeature.RequireItemPickerTab();
            HashSet<int> ownItemIds = new HashSet<int>();
            foreach (ItemDef def in GeneratedItems.Materials) { ownItemIds.Add(def.Id); ValidateOne(LDB.items.Select(def.Id), itemTab, def.Row, def.Index, "item", report, ref itemChecked, itemOwners); }
            foreach (ItemDef def in GeneratedItems.Buildings) { ownItemIds.Add(def.Id); ValidateOne(LDB.items.Select(def.Id), itemTab, def.Row, def.Index, "item", report, ref itemChecked, itemOwners); }

            HashSet<int> ownRecipeIds = new HashSet<int>();
            int excluded = 0, retired = 0;
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                ownRecipeIds.Add(def.Id);
                RecipeProto proto = LDB.recipes.Select(def.Id);
                if (def.Placement == RecipePlacement.None || def.Retired)
                {
                    if (def.Retired) retired++; else excluded++;
                    if (proto == null || proto.GridIndex != 0) throw new InvalidOperationException("未入页的配方 " + def.Id + " 最终 GridIndex 必须为0。");
                    continue;
                }
                TabSlot tabSlot = RecipeTabsFeature.RecipeTabFor(def.Placement);
                ValidateOne(proto, tabSlot, def.Row, def.Index, "recipe", report, ref recipeChecked, recipeOwners);
            }

            int duplicatesInvolvingOwn = 0;
            int duplicatesExternalOnly = 0;
            foreach (KeyValuePair<int, List<string>> pair in itemOwners)
            {
                if (pair.Value.Count <= 1) continue;
                bool involvesOwn = false;
                foreach (string owner in pair.Value) if (ownItemIds.Contains(int.Parse(owner.Substring(owner.IndexOf(':') + 1)))) involvesOwn = true;
                if (involvesOwn) duplicatesInvolvingOwn++; else duplicatesExternalOnly++;
            }
            foreach (KeyValuePair<int, List<string>> pair in recipeOwners)
            {
                if (pair.Value.Count <= 1) continue;
                bool involvesOwn = false;
                foreach (string owner in pair.Value) if (ownRecipeIds.Contains(int.Parse(owner.Substring(owner.IndexOf(':') + 1)))) involvesOwn = true;
                if (involvesOwn) duplicatesInvolvingOwn++; else duplicatesExternalOnly++;
            }

            if (itemChecked != GeneratedItems.Materials.Length + GeneratedItems.Buildings.Length)
                throw new InvalidOperationException("物品落格校验数量不符：" + itemChecked);
            if (recipeChecked != RecipeCountActive())
                throw new InvalidOperationException("配方落格校验数量不符：" + recipeChecked);
            if (duplicatesInvolvingOwn != 0)
                throw new InvalidOperationException("最终 GridIndex 存在涉及机械黎明的重复：" + duplicatesInvolvingOwn + " 组。");

            summary.AppendLine(Tag + " 最终落格校验 PASS：物品 " + itemChecked + "/" + (GeneratedItems.Materials.Length + GeneratedItems.Buildings.Length)
                + "、启用配方 " + recipeChecked + "/" + RecipeCountActive() + "；越界0、页签错配0、涉及本MOD的重复0；"
                + "外部原有重复组(未参与本MOD)=" + duplicatesExternalOnly + "；preferred避让 物品" + itemFallbacks + "/配方" + recipeFallbacks
                + "；未入页：Research排除" + excluded + " / 已停用" + retired + "。");
            foreach (RecipeCategory category in new RecipeCategory[] { RecipeCategory.Items, RecipeCategory.Buildings, RecipeCategory.Smelt, RecipeCategory.Chemical })
            {
                TabSlot slot = RecipeTabsFeature.RecipeTabFor(category);
                int count = 0; List<string> cells = new List<string>();
                foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
                {
                    if (def.Retired || def.Placement == RecipePlacement.None || def.Placement.ToString() != category.ToString()) continue;
                    RecipeProto p = LDB.recipes.Select(def.Id);
                    count++; cells.Add("r" + ((p.GridIndex % 1000) / 100) + "c" + (p.GridIndex % 100));
                }
                summary.AppendLine(Tag + " " + category + "：tab=" + RecipeTabsFeature.TabIdFor(category) + " TabSlot=" + slot.Value
                    + " recipes=" + count + "/" + Capacity + " occupied=" + string.Join(",", cells.ToArray()));
            }
            List<string> itemCells = new List<string>();
            foreach (ItemDef def in GeneratedItems.Materials) { ItemProto p = LDB.items.Select(def.Id); itemCells.Add("r" + ((p.GridIndex % 1000) / 100) + "c" + (p.GridIndex % 100)); }
            foreach (ItemDef def in GeneratedItems.Buildings) { ItemProto p = LDB.items.Select(def.Id); itemCells.Add("r" + ((p.GridIndex % 1000) / 100) + "c" + (p.GridIndex % 100)); }
            summary.AppendLine(Tag + " ItemPicker：tab=" + RecipeTabsFeature.TabIdItemPicker + " TabSlot=" + itemTab.Value
                + " items=" + itemChecked + "/" + Capacity + " occupied=" + string.Join(",", itemCells.ToArray()));
            report.Append(summary);
            return summary.ToString();
        }

        private static int RecipeCountActive()
        {
            int n = 0;
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes) if (!def.Retired && def.Placement != RecipePlacement.None) n++;
            return n;
        }

        private static void ValidateOne(ItemProto proto, TabSlot tab, int preferredRow, int preferredIndex, string kind, StringBuilder report, ref int checkedCount, Dictionary<int, List<string>> owners)
        {
            if (proto == null) throw new InvalidOperationException("物品落格校验缺失");
            ValidateGrid(proto.GridIndex, tab, kind + " " + proto.ID, report, ref checkedCount, owners);
        }

        private static void ValidateOne(RecipeProto proto, TabSlot tab, int preferredRow, int preferredIndex, string kind, StringBuilder report, ref int checkedCount, Dictionary<int, List<string>> owners)
        {
            if (proto == null) throw new InvalidOperationException("配方落格校验缺失");
            ValidateGrid(proto.GridIndex, tab, kind + " " + proto.ID, report, ref checkedCount, owners);
        }

        private static void ValidateGrid(int raw, TabSlot target, string label, StringBuilder report, ref int checkedCount, Dictionary<int, List<string>> owners)
        {
            int page = raw / 1000;
            int row = (raw % 1000) / 100;
            int index = raw % 100;
            if (raw < 1101 || page != target.Value || row < 1 || row > Rows || index < 1 || index > Cols)
                throw new InvalidOperationException(label + " 最终 GridIndex=" + raw + " 解码 page=" + page + " row=" + row + " index=" + index + " 不符合目标 TabSlot=" + target.Value + " 或8×14范围。");
            if (owners != null && owners.TryGetValue(raw, out List<string> list) && list.Count > 1)
                throw new InvalidOperationException(label + " 最终 GridIndex=" + raw + " 重复：" + string.Join(",", list.ToArray()));
            checkedCount++;
        }
    }
}
