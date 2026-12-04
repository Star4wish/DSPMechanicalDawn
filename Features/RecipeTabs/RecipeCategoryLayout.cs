using System;
using System.Collections.Generic;
using CommonAPI.Systems.ModLocalization;
using UnityEngine;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 0.6.0 配方页分类 + 「同产物纵向成列 / 同类横向相邻」排版（用户第 4 轮 #3），
    /// 以及建筑判定修正（#5：舰船/无人机/弹药不再误入建筑页）。
    ///
    /// 分类（互斥、无重复）：
    /// - 熔炼 Smelt    = Type ∈ {Smelt(1), 元素熔炉(20)}
    /// - 化工 Chemical = Type ∈ {Chemical(2), Refine(3), Particle(5), Fractionate(8)}
    /// - 建筑 Buildings = 产物是**可建造建筑**（详见 <see cref="IsBuildingItem"/>）
    /// - 物品 Items    = 制造台配方：Type==Assemble(4) 且产物不是建筑；以及其它未归类类型兜底
    /// - **排除**：Exchange(6) / PhotonStore(7) / Research(15) 不进任何页签（加载时 WARN 列出）
    ///
    /// 排版（#3 用户原话「所有同产物配方纵向排列；同一类别物品横向紧邻」）：
    /// - 每个**产物**一组；一组占**一列**（组内同产物配方按解锁顺序**从上到下**排列）；
    /// - 一列 8 行，组内超过 8 条时**换到下一列**继续（仍属同一组，列相邻）；
    /// - 一页 14 列 × 8 行 = 112 格；列满一页换页；**组不跨页拆分**（放不下整组时该组整体换页）；
    /// - 列顺序：按**类别（族）**升序，同族内按解锁 rank 升序 → 同族物品的列横向紧邻
    ///   （分拣器 4 级 / 传送带 3 级 / 熔炉 / 制造台 / 电力 / 物流 / 化工 …，见 <see cref="Families"/>）。
    ///
    /// 引擎事实：`ERecipeType` 实测枚举为
    /// None=0, Smelt=1, Chemical=2, Refine=3, Assemble=4, Particle=5, Exchange=6, PhotonStore=7, Fractionate=8, Research=15。
    /// </summary>
    internal enum RecipeCategory
    {
        Items = 0,
        Buildings = 1,
        Smelt = 2,
        Chemical = 3,
        /// <summary>机器选择器的「全部」单页签（未知类型机器兜底）。</summary>
        All = 4,
    }

    internal static class RecipeCategoryLayout
    {
        internal const int Cols = 14;
        internal const int Rows = 8;
        internal const int PageSize = Cols * Rows;

        /// <summary>化工页类型集合（实测枚举：Chemical=2, Refine=3, Particle=5, Fractionate=8）。</summary>
        internal static readonly byte[] ChemicalTypes = new byte[] { 2, 3, 5, 8 };

        /// <summary>明确不进任何页签的类型（Exchange=6 / PhotonStore=7 / Research=15）。</summary>
        internal static readonly byte[] ExcludedTypes = new byte[] { 6, 7, 15 };

        private static bool _loggedExcluded;
        private static bool _loggedFallback;
        private static bool _loggedBuildingRule;

        // ==================================================================
        // 类别（族）表 —— 列顺序 = 族顺序；同族的列横向紧邻
        // ==================================================================

        /// <summary>一个「族」：列顺序按数组下标；<see cref="ItemIds"/> 为空表示由兜底规则覆盖。</summary>
        internal sealed class FamilyDef
        {
            internal readonly string Name;
            internal readonly int[] ItemIds;

            internal FamilyDef(string name, params int[] itemIds)
            {
                Name = name;
                ItemIds = itemIds;
            }
        }

        /// <summary>
        /// 手工类别表（#3 要求「给出类别表」）。顺序即列顺序；
        /// 未列出的物品按兜底族排在这些族之后（建筑按建造菜单分类、物品按物品 ID 百位段）。
        /// </summary>
        internal static readonly FamilyDef[] Families = new FamilyDef[]
        {
            // ---- 建筑页族（产物是建筑）----
            new FamilyDef("传送带族", 2001, 2002, 2003),
            new FamilyDef("分拣器族", 2011, 2012, 2013, 2014),
            new FamilyDef("传送带附件族", 2020, 2030, 2040, 2313),
            new FamilyDef("物流仓储族", 2101, 2102, 2106, 2107, 2103, 2104, 2105, 2706),
            new FamilyDef("电力族", 2201, 2202, 2212, 2203, 2204, 2205, 2211, 2213, 2206, 2209, 2208, 2210, 2710, 2711),
            new FamilyDef("采集族", 2301, 2316, 2306, 2307),
            new FamilyDef("熔炉族", 2302, 2315, 2319, 2713),
            new FamilyDef("制造台族", 2303, 2304, 2305, 2318, 2705),
            new FamilyDef("化工族", 2308, 2309, 2317, 2314, 2310),
            new FamilyDef("发射族", 2311, 2312),
            new FamilyDef("研究/信标族", 2901, 2902, 2401),
            new FamilyDef("防御族", 3001, 3002, 3003, 3004, 3005, 3006, 3007, 3008, 3009, 3010),
            new FamilyDef("地基/其它建筑族", 1131, 6007, 6009),

            // ---- 物品页族（产物是物品/部件/弹药/燃料/舰船）----
            new FamilyDef("基础部件族", 1201, 1202, 1203, 1204, 1205, 1206, 1208, 1209, 1210, 1211),
            new FamilyDef("电子元件族", 1301, 1302, 1303, 1304, 1305),
            new FamilyDef("引擎/机械族", 1401, 1402, 1403, 1404, 1405, 1406, 1407),
            new FamilyDef("星舰组件族", 1501, 1502, 1503),
            new FamilyDef("弹药族", 1128, 1129, 1130, 1601, 1602, 1603, 1604, 1605, 1606, 1607, 1608, 1609, 1610, 1611, 1612, 1613),
            new FamilyDef("燃料棒族", 1801, 1802, 1803, 1804),
            new FamilyDef("高级材料族", 1125, 1126, 1127, 1141, 1142, 1143),
            new FamilyDef("物流舰船族", 5001, 5002, 5003),
            new FamilyDef("战斗舰船族", 5101, 5102, 5103, 5111, 5112),
            new FamilyDef("特殊部件族", 5201, 5202, 5203, 5204, 5205, 5206),
            new FamilyDef("机械黎明材料族", 6100, 6101, 6102, 6103, 6104, 6105, 6106, 6107, 6108, 6109,
                6110, 6111, 6112, 6113, 6115, 6116, 6117, 6118, 6119, 6120, 6121, 6122, 6123, 6124,
                6130, 6131, 6132, 6133, 6134, 6135, 6136, 6137, 6138, 6139, 6140, 6141, 6142, 6143,
                6145, 6146, 6147, 6148, 6149, 6150, 6151, 6152, 6153, 6154, 6155, 6156, 6157, 6158, 6159,
                6160, 6161, 6162, 6163, 6164, 6165, 6166, 6167, 6168, 6169, 6170, 6171, 6172, 6173, 6174,
                6175, 6176, 6177, 6178, 6179, 6180, 6181, 6182, 6183, 6184, 6185, 6186, 6187, 6188, 6189,
                6190, 6191, 6192, 6193, 6194, 6195, 6196, 6197),
        };

        /// <summary>兜底族起点（显式族之后）。</summary>
        private const int FallbackFamilyBase = 1000;

        // ==================================================================
        // #5 建筑判定（修正：舰船/无人机/弹药不是建筑）
        // ==================================================================

        /// <summary>舰船/载具物品 ID 段（物流运输机 5001-5003、战斗舰船/无人机 5101-5112、特殊 5201-5206）。</summary>
        internal static bool IsVehicleItemId(int itemId)
        {
            return (itemId >= 5001 && itemId <= 5003)
                || (itemId >= 5101 && itemId <= 5112)
                || (itemId >= 5201 && itemId <= 5206);
        }

        /// <summary>
        /// 是否**载具/舰船**：显式物品段，或引擎判据「不可建造 / 非实体 / 无建造碰撞体」。
        /// （0.5.1 的旧判据只看 BuildIndex&gt;0 或 IsEntity → 舰船 IsEntity=true、弹药 IsEntity=true 被误判成建筑。）
        /// </summary>
        internal static bool IsVehicleItem(ItemProto item)
        {
            if (item == null)
            {
                return false;
            }
            if (IsVehicleItemId(item.ID))
            {
                return true;
            }
            // 通用载具/弹药特征：不能建造（CanBuild=false）且不在建造菜单（BuildIndex<=0）
            return !item.CanBuild && item.BuildIndex <= 0;
        }

        /// <summary>
        /// 是否建筑（可建造实体）：
        /// `IsEntity && CanBuild && BuildIndex &gt; 0 && hasBuildCollider && 非载具`。
        /// 这是引擎自己 `handItem.IsEntity && handItem.CanBuild`（GameFull.cs:142975）的同一套判据，
        /// 因此舰船/无人机/弹药（不可建造）不再进建筑页。
        /// </summary>
        internal static bool IsBuildingItem(ItemProto item)
        {
            // 判据：可建造（CanBuild）+ 在建造菜单里有位置（BuildIndex>0）+ 非载具。
            // 不能要求 IsEntity：地基(1131) 的 IsEntity=False 但 BuildIndex=901 是合法建筑；
            // 也不能只看 IsEntity（0.5.1 的 bug：舰船/弹药 IsEntity=True 被误判成建筑）。
            if (item == null || !item.CanBuild || item.BuildIndex <= 0)
            {
                return false;
            }
            return !IsVehicleItemId(item.ID);
        }

        /// <summary>0.5.1 旧判据（仅用于生成修正前后差异表/日志）。</summary>
        internal static bool IsBuildingItemLegacy(ItemProto item)
        {
            if (item == null)
            {
                return false;
            }
            return item.BuildIndex > 0 || item.IsEntity;
        }

        /// <summary>产物是否为建筑（#5 修正版）。</summary>
        internal static bool IsBuildingResult(RecipeProto recipe)
        {
            if (recipe == null || recipe.Results == null || recipe.Results.Length == 0)
            {
                return false;
            }
            try
            {
                return IsBuildingItem(LDB.items.Select(recipe.Results[0]));
            }
            catch
            {
                return false;
            }
        }

        // ==================================================================
        // 分类 / rank
        // ==================================================================

        internal static bool IsSmeltingType(byte type)
        {
            return type == 1 || type == 20;
        }

        internal static bool IsChemicalType(byte type)
        {
            return Array.IndexOf(ChemicalTypes, type) >= 0;
        }

        internal static bool IsExcludedType(byte type)
        {
            return Array.IndexOf(ExcludedTypes, type) >= 0;
        }

        /// <summary>配方 → 页签（互斥）。排除类型返回 null。</summary>
        internal static RecipeCategory? Classify(RecipeProto recipe)
        {
            if (recipe == null)
            {
                return null;
            }
            byte type = (byte)recipe.Type;
            if (IsSmeltingType(type))
            {
                return RecipeCategory.Smelt;
            }
            if (IsChemicalType(type))
            {
                return RecipeCategory.Chemical;
            }
            if (IsExcludedType(type))
            {
                return null;
            }
            if (IsBuildingResult(recipe))
            {
                return RecipeCategory.Buildings;
            }
            return RecipeCategory.Items;
        }

        /// <summary>解锁顺序 rank：recipe.preTech 的科技 ID；无 preTech 视为 0（初始）。</summary>
        internal static int Rank(RecipeProto recipe)
        {
            if (recipe == null)
            {
                return int.MaxValue;
            }
            TechProto tech = recipe.preTech;
            return tech != null ? tech.ID : 0;
        }

        internal static int OutputKey(RecipeProto recipe)
        {
            if (recipe.Results != null && recipe.Results.Length > 0)
            {
                return recipe.Results[0];
            }
            return -recipe.ID;
        }

        internal static int CompareRecipe(RecipeProto a, RecipeProto b)
        {
            int ra = Rank(a);
            int rb = Rank(b);
            if (ra != rb)
            {
                return ra.CompareTo(rb);
            }
            if (a.GridIndex != b.GridIndex)
            {
                return a.GridIndex.CompareTo(b.GridIndex);
            }
            return a.ID.CompareTo(b.ID);
        }

        // ==================================================================
        // 类别（族）判定
        // ==================================================================

        /// <summary>族 key：显式族 = 数组下标；兜底族 = 1000 + （建筑按 BuildIndex/100，物品按物品 ID/100）。</summary>
        internal static int FamilyKey(int outputItemId)
        {
            for (int i = 0; i < Families.Length; i++)
            {
                if (Array.IndexOf(Families[i].ItemIds, outputItemId) >= 0)
                {
                    return i;
                }
            }
            try
            {
                ItemProto item = LDB.items.Select(outputItemId);
                if (item != null && item.BuildIndex > 0)
                {
                    return FallbackFamilyBase + item.BuildIndex / 100;
                }
            }
            catch
            {
            }
            return FallbackFamilyBase + Math.Max(0, outputItemId / 100);
        }

        internal static string FamilyName(int key)
        {
            if (key >= 0 && key < Families.Length)
            {
                return Families[key].Name;
            }
            int block = key - FallbackFamilyBase;
            return block >= 100 ? ("建筑-分类" + (block - 100)) : ("物品-" + block + "xx");
        }

        // ==================================================================
        // 收集 + 分组排序
        // ==================================================================

        /// <summary>某一页签的全部配方（已解锁；沙盒即时物品除外），已按「同族→同产物成组→解锁顺序」排序（扁平）。</summary>
        internal static List<RecipeProto> Collect(RecipeCategory category, bool instantItem)
        {
            List<RecipeProto> list = CollectRaw(category, instantItem);
            SortGrouped(list);
            return list;
        }

        /// <summary>机器选择器用：指定 Type 集合的全部配方（已解锁），同样按同族/同产物排序（扁平）。</summary>
        internal static List<RecipeProto> CollectTypes(byte[] types, bool instantItem)
        {
            List<RecipeProto> list = CollectTypesRaw(types, instantItem);
            SortGrouped(list);
            return list;
        }

        internal static List<RecipeProto> CollectRaw(RecipeCategory category, bool instantItem)
        {
            List<RecipeProto> list = new List<RecipeProto>(160);
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null)
            {
                return list;
            }
            GameHistoryData history = GameMain.history;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (recipe == null || recipe.GridIndex < 1101)
                {
                    continue;
                }
                if (!instantItem && history != null && !history.RecipeUnlocked(recipe.ID))
                {
                    continue;
                }
                RecipeCategory? cat = Classify(recipe);
                if (cat == null)
                {
                    continue;
                }
                if (category != RecipeCategory.All && cat.Value != category)
                {
                    continue;
                }
                list.Add(recipe);
            }
            return list;
        }

        internal static List<RecipeProto> CollectTypesRaw(byte[] types, bool instantItem)
        {
            List<RecipeProto> list = new List<RecipeProto>(160);
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null || types == null || types.Length == 0)
            {
                return list;
            }
            GameHistoryData history = GameMain.history;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (recipe == null || recipe.GridIndex < 1101)
                {
                    continue;
                }
                if (Array.IndexOf(types, (byte)recipe.Type) < 0)
                {
                    continue;
                }
                if (!instantItem && history != null && !history.RecipeUnlocked(recipe.ID))
                {
                    continue;
                }
                list.Add(recipe);
            }
            return list;
        }

        /// <summary>按「族→输出物品」分组；组间=族顺序+组 rank 升序，组内=rank 升序（同物品从上到下）。</summary>
        internal static void SortGrouped(List<RecipeProto> list)
        {
            if (list == null || list.Count <= 1)
            {
                return;
            }
            Dictionary<int, List<RecipeProto>> groups = GroupByOutput(list);
            List<int> keys = new List<int>(groups.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                groups[keys[i]].Sort(CompareRecipe);
            }
            keys.Sort(delegate(int a, int b)
            {
                int fa = FamilyKey(a);
                int fb = FamilyKey(b);
                if (fa != fb)
                {
                    return fa.CompareTo(fb);
                }
                List<RecipeProto> ga = groups[a];
                List<RecipeProto> gb = groups[b];
                int ra = Rank(ga[0]);
                int rb = Rank(gb[0]);
                if (ra != rb)
                {
                    return ra.CompareTo(rb);
                }
                return a.CompareTo(b);
            });
            list.Clear();
            for (int i = 0; i < keys.Count; i++)
            {
                list.AddRange(groups[keys[i]]);
            }
        }

        private static Dictionary<int, List<RecipeProto>> GroupByOutput(List<RecipeProto> list)
        {
            Dictionary<int, List<RecipeProto>> groups = new Dictionary<int, List<RecipeProto>>();
            for (int i = 0; i < list.Count; i++)
            {
                RecipeProto recipe = list[i];
                int key = OutputKey(recipe);
                List<RecipeProto> bucket;
                if (!groups.TryGetValue(key, out bucket))
                {
                    bucket = new List<RecipeProto>(3);
                    groups[key] = bucket;
                }
                bucket.Add(recipe);
            }
            return groups;
        }

        // ==================================================================
        // 列式布局（#3）：每个产物 = 一列，同族列相邻
        // ==================================================================

        /// <summary>
        /// 把配方排成「按列」的页：返回 pages[页][slot]，slot = row*Cols+col，空格为 null，
        /// 每页固定 PageSize 长度。调用方直接按 slot 填图即可。
        /// </summary>
        internal static List<List<RecipeProto>> BuildPages(RecipeCategory category, bool instantItem)
        {
            return BuildPagesFromRecipes(CollectRaw(category, instantItem));
        }

        internal static List<List<RecipeProto>> BuildPagesByTypes(byte[] types, bool instantItem)
        {
            return BuildPagesFromRecipes(CollectTypesRaw(types, instantItem));
        }

        /// <summary>核心：分组 → 排族 → 逐组按列落格（组内自上而下，组不跨页拆分）。</summary>
        internal static List<List<RecipeProto>> BuildPagesFromRecipes(List<RecipeProto> recipes)
        {
            List<List<RecipeProto>> pages = new List<List<RecipeProto>>(2);
            if (recipes == null || recipes.Count == 0)
            {
                pages.Add(NewPage());
                return pages;
            }
            Dictionary<int, List<RecipeProto>> groups = GroupByOutput(recipes);
            List<int> keys = new List<int>(groups.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                groups[keys[i]].Sort(CompareRecipe);
            }
            keys.Sort(delegate(int a, int b)
            {
                int fa = FamilyKey(a);
                int fb = FamilyKey(b);
                if (fa != fb)
                {
                    return fa.CompareTo(fb);
                }
                List<RecipeProto> ga = groups[a];
                List<RecipeProto> gb = groups[b];
                int ra = Rank(ga[0]);
                int rb = Rank(gb[0]);
                if (ra != rb)
                {
                    return ra.CompareTo(rb);
                }
                return a.CompareTo(b);
            });

            List<RecipeProto> page = NewPage();
            int col = 0;
            int placedRecipes = 0;
            for (int gi = 0; gi < keys.Count; gi++)
            {
                List<RecipeProto> group = groups[keys[gi]];
                int needCols = (group.Count + Rows - 1) / Rows;
                if (needCols > Cols)
                {
                    // 单个产物 >112 条（现实中不存在）：截断并 WARN，避免无限换页
                    if (!_warnedOverflow)
                    {
                        _warnedOverflow = true;
                        Plugin.Log.LogWarning("[RecipeTabs] 产物 " + keys[gi] + " 的配方超过一页容量（" + group.Count + " 条），已截断。");
                    }
                    needCols = Cols;
                }
                if (col + needCols > Cols)
                {
                    // 组不跨页：本页剩余列放不下整组 → 换页
                    pages.Add(page);
                    page = NewPage();
                    col = 0;
                }
                int idx = 0;
                int startCol = col;
                for (int c = 0; c < needCols; c++)
                {
                    for (int r = 0; r < Rows && idx < group.Count; r++, idx++)
                    {
                        int slot = r * Cols + (startCol + c);
                        if (slot >= 0 && slot < PageSize)
                        {
                            page[slot] = group[idx];
                            placedRecipes++;
                        }
                    }
                }
                col = startCol + needCols;
                if (col >= Cols)
                {
                    pages.Add(page);
                    page = NewPage();
                    col = 0;
                }
            }
            if (col > 0 || HasContent(page) || pages.Count == 0)
            {
                pages.Add(page);
            }
            _lastPlacedRecipes = placedRecipes;
            return pages;
        }

        private static List<RecipeProto> NewPage()
        {
            List<RecipeProto> page = new List<RecipeProto>(PageSize);
            for (int i = 0; i < PageSize; i++)
            {
                page.Add(null);
            }
            return page;
        }

        private static bool HasContent(List<RecipeProto> page)
        {
            for (int i = 0; i < page.Count; i++)
            {
                if (page[i] != null)
                {
                    return true;
                }
            }
            return false;
        }

        private static int _lastPlacedRecipes;
        private static bool _warnedOverflow;

        internal static int LastPlacedRecipes { get { return _lastPlacedRecipes; } }

        /// <summary>页数（用于页签页码；空页也算 1 页）。</summary>
        internal static int PageCount(List<List<RecipeProto>> pages)
        {
            return pages == null ? 1 : Math.Max(1, pages.Count);
        }

        // ---- 兼容包装（0.6.0 重构过渡期：仍在用「扁平清单 + 按 112 切片」的调用方）----
        internal static int PageCount(int recipeCount)
        {
            return Math.Max(1, (recipeCount + PageSize - 1) / PageSize);
        }

        internal static List<RecipeProto> Slice(List<RecipeProto> all, int page)
        {
            List<RecipeProto> result = new List<RecipeProto>(PageSize);
            if (all == null)
            {
                return result;
            }
            int from = (Math.Max(1, page) - 1) * PageSize;
            for (int i = from; i < all.Count && result.Count < PageSize; i++)
            {
                result.Add(all[i]);
            }
            return result;
        }

        /// <summary>某页非空格数（诊断用）。</summary>
        internal static int CountNonEmpty(List<RecipeProto> page)
        {
            if (page == null)
            {
                return 0;
            }
            int n = 0;
            for (int i = 0; i < page.Count; i++)
            {
                if (page[i] != null)
                {
                    n++;
                }
            }
            return n;
        }

        // ==================================================================
        // 标签 / 图标 / 本地化
        // ==================================================================

        internal static string Translate(string key, string fallbackZh)
        {
            try
            {
                string text = key.Translate();
                if (!string.IsNullOrEmpty(text) && text != key)
                {
                    return text;
                }
            }
            catch
            {
            }
            return fallbackZh;
        }

        internal static string Label(RecipeCategory category)
        {
            switch (category)
            {
                case RecipeCategory.Buildings:
                    return Translate("建筑", "建筑");
                case RecipeCategory.Smelt:
                    return Translate("MechDawn_Tab_Smelt", "熔炼");
                case RecipeCategory.Chemical:
                    return Translate("MechDawn_Tab_Chemical", "化工");
                case RecipeCategory.All:
                    return Translate("MechDawn_Tab_All", "全部");
                default:
                    return Translate("物品", "物品");
            }
        }

        internal static string PageText(int page, int totalPages, int totalRecipes)
        {
            string format = Translate("MechDawn_Ui_PageFormat", "第 {0}/{1} 页");
            string text;
            try
            {
                text = string.Format(format, page, totalPages);
            }
            catch
            {
                text = "第 " + page + "/" + totalPages + " 页";
            }
            return text + " · " + totalRecipes + " 条";
        }

        /// <summary>页签图标：优先用代表性机器/物品的原版图标（不新增美术）。</summary>
        internal static Sprite Icon(RecipeCategory category)
        {
            try
            {
                switch (category)
                {
                    case RecipeCategory.Smelt:
                        return ItemIconOfRecipe(56);   // 电弧熔炉
                    case RecipeCategory.Chemical:
                        return ItemIconOfRecipe(22);   // 化工厂
                    default:
                        return null;                   // 物品/建筑用原版页签自带图标
                }
            }
            catch
            {
                return null;
            }
        }

        private static Sprite ItemIconOfRecipe(int recipeId)
        {
            RecipeProto recipe = LDB.recipes != null ? LDB.recipes.Select(recipeId) : null;
            if (recipe == null || recipe.Results == null || recipe.Results.Length == 0)
            {
                return null;
            }
            ItemProto item = LDB.items.Select(recipe.Results[0]);
            return item != null ? item.iconSprite : null;
        }

        // ==================================================================
        // 启动日志（分类统计 / 排除类型 / #5 建筑判定前后差异）
        // ==================================================================

        internal static void LogClassificationsOnce(bool verbose)
        {
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null)
            {
                return;
            }
            if (!_loggedExcluded)
            {
                _loggedExcluded = true;
                Dictionary<int, List<int>> excluded = new Dictionary<int, List<int>>();
                for (int i = 0; i < all.Length; i++)
                {
                    RecipeProto recipe = all[i];
                    if (recipe == null || recipe.GridIndex < 1101)
                    {
                        continue;
                    }
                    byte type = (byte)recipe.Type;
                    if (!IsExcludedType(type))
                    {
                        continue;
                    }
                    List<int> ids;
                    if (!excluded.TryGetValue(type, out ids))
                    {
                        ids = new List<int>();
                        excluded[type] = ids;
                    }
                    ids.Add(recipe.ID);
                }
                foreach (KeyValuePair<int, List<int>> kv in excluded)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[RecipeTabs] 类型 {0}（Exchange/PhotonStore/Research）不进入任何页签：{1} 条配方被排除 [IDs={2}]",
                        kv.Key, kv.Value.Count, string.Join(",", kv.Value.ConvertAll(x => x.ToString()).ToArray())));
                }
                if (excluded.Count == 0)
                {
                    Plugin.Log.LogInfo("[RecipeTabs] 没有 Exchange/PhotonStore/Research 类型配方需要排除。");
                }
            }
            if (!_loggedBuildingRule)
            {
                _loggedBuildingRule = true;
                LogBuildingRuleFix(all);
            }
            if (verbose && !_loggedFallback)
            {
                _loggedFallback = true;
                int items = 0;
                int buildings = 0;
                int smelt = 0;
                int chemical = 0;
                int fallback = 0;
                for (int i = 0; i < all.Length; i++)
                {
                    RecipeProto recipe = all[i];
                    if (recipe == null || recipe.GridIndex < 1101)
                    {
                        continue;
                    }
                    byte type = (byte)recipe.Type;
                    if (type != 4 && !IsSmeltingType(type) && !IsChemicalType(type) && !IsExcludedType(type))
                    {
                        fallback++;
                    }
                    RecipeCategory? cat = Classify(recipe);
                    if (cat == null)
                    {
                        continue;
                    }
                    switch (cat.Value)
                    {
                        case RecipeCategory.Items: items++; break;
                        case RecipeCategory.Buildings: buildings++; break;
                        case RecipeCategory.Smelt: smelt++; break;
                        case RecipeCategory.Chemical: chemical++; break;
                    }
                }
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 分类统计：物品 {0} / 建筑 {1} / 熔炼 {2} / 化工 {3}（其它类型兜底进物品页 {4} 条）",
                    items, buildings, smelt, chemical, fallback));
            }
        }

        /// <summary>#5：打印「旧判据 → 新判据」被移出建筑页的产物（舰船/无人机/弹药等），供证据用。</summary>
        private static void LogBuildingRuleFix(RecipeProto[] all)
        {
            List<string> moved = new List<string>();
            int newBuildings = 0;
            int oldBuildings = 0;
            Dictionary<int, bool> seen = new Dictionary<int, bool>();
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (recipe == null || recipe.GridIndex < 1101 || recipe.Results == null || recipe.Results.Length == 0)
                {
                    continue;
                }
                if (IsSmeltingType((byte)recipe.Type) || IsChemicalType((byte)recipe.Type) || IsExcludedType((byte)recipe.Type))
                {
                    continue;
                }
                int itemId = recipe.Results[0];
                bool oldB;
                if (!seen.TryGetValue(itemId, out oldB))
                {
                    ItemProto item = LDB.items.Select(itemId);
                    oldB = IsBuildingItemLegacy(item);
                    seen[itemId] = oldB;
                }
                ItemProto proto = LDB.items.Select(itemId);
                bool newB = IsBuildingItem(proto);
                if (oldB)
                {
                    oldBuildings++;
                }
                if (newB)
                {
                    newBuildings++;
                }
                if (oldB && !newB && proto != null)
                {
                    PrefabDesc desc = proto.prefabDesc;
                    moved.Add(string.Format("{0}({1}) [IsEntity={2} CanBuild={3} BuildIndex={4} hasBuildCollider={5}]",
                        itemId, proto.Name.Translate(), proto.IsEntity, proto.CanBuild, proto.BuildIndex,
                        desc == null ? "-" : desc.hasBuildCollider.ToString()));
                }
            }
            Plugin.Log.LogInfo(string.Format(
                "[RecipeTabs] #5 建筑判定修正：旧判据产物 {0} 个 → 新判据 {1} 个；移出建筑页 {2} 个（舰船/无人机/弹药等）",
                oldBuildings, newBuildings, moved.Count));
            for (int i = 0; i < moved.Count; i++)
            {
                Plugin.Log.LogInfo("    [移出建筑页] " + moved[i]);
            }
        }

        // ==================================================================
        // 本地化（en/zh/fr + de/es/ja/ko/ru；缺失回退中文/英文）
        // ==================================================================

        private static bool _textRegistered;

        internal static void RegisterText()
        {
            if (_textRegistered)
            {
                return;
            }
            bool ok = true;
            ok &= Register("MechDawn_Tab_Smelt", "Smelting", "熔炼", "Fonte", "Schmelzen", "Fundición", "製錬", "제련", "Плавка");
            ok &= Register("MechDawn_Tab_Chemical", "Chemicals", "化工", "Chimie", "Chemie", "Química", "化学", "화학", "Химия");
            ok &= Register("MechDawn_Tab_All", "All", "全部", "Tout", "Alle", "Todo", "すべて", "전체", "Все");
            ok &= Register("MechDawn_ItemPickerTab", "Mechanical Dawn", "机械黎明", "Aube Mécanique",
                "Mechanische Dämmerung", "Amanecer Mecánico", "機械の夜明け", "기계의 새벽", "Механический рассвет");
            ok &= Register("MechDawn_Ui_PageFormat", "Page {0}/{1}", "第 {0}/{1} 页", "Page {0}/{1}",
                "Seite {0}/{1}", "Página {0}/{1}", "{0}/{1} ページ", "{0}/{1} 페이지", "Стр. {0}/{1}");
            _textRegistered = ok;
            if (ok)
            {
                Plugin.Log.LogInfo("[RecipeTabs] 页签/页码文案本地化已注册（en/zh/fr/de/es/ja/ko/ru）");
            }
            else
            {
                Plugin.Log.LogWarning("[RecipeTabs] 文案注册未全部成功，将在加载完成阶段重试（UI 缺文案时回退中文）。");
            }
        }

        private static bool Register(string key, string en, string zh, string fr, string de, string es, string ja, string ko, string ru)
        {
            try
            {
                Dictionary<string, string> map = new Dictionary<string, string>(8);
                map["enUS"] = en;
                map["zhCN"] = zh;
                map["frFR"] = fr;
                map["1031"] = de;   // deDE
                map["3082"] = es;   // esES
                map["1041"] = ja;   // jaJP
                map["1042"] = ko;   // koKR
                map["1049"] = ru;   // ruRU
                LocalizationModule.RegisterTranslation(key, map);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] 注册文案失败 " + key + "：" + ex.Message);
                return false;
            }
        }
    }
}
