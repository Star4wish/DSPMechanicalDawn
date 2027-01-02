using System;
using System.Collections.Generic;
using DSPCore;
using DSPMechDawn.Data;
using UnityEngine;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// DSPCore GridIndex 规范的布局消费/诊断层（2026-12-20）。
    ///
    /// - 页签归属只认启动时 AddTab 返回的 TabSlot：最终 GridIndex/1000 == TabSlot.Value；
    /// - 每条配方在生成表里只有语义目标 + 自己的 row/index，运行时由 GridLayoutAllocator 选择稀疏空闲格并编码；
    /// - 本类不再按 ERecipeType、标题或产物类型推断/写入页号，只按最终 GridIndex 精确呈现；
    /// - 旧的原版1/2/3/4 页分类、BuildPickerPage、BuildGridPagesForPicker、LogClassificationsOnce 已删除。
    /// ERecipeType 只保留给机器兼容判断（SmeltRecipeClassifier/元素熔炉等）。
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
        internal static readonly byte[] ChemicalTypes = new byte[] { 2, 3, 5, 8, 27 };

        /// <summary>明确不进任何页签的类型（Exchange=6 / PhotonStore=7 / Research=15）。</summary>
        internal static readonly byte[] ExcludedTypes = new byte[] { 6, 7, 15 };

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
            new FamilyDef("物流仓储族", 2101, 2102, 2106, 2107, 2103, 2104, 2105, 2706, 2715),
            new FamilyDef("电力族", 2201, 2202, 2212, 2203, 2204, 2205, 2211, 2213, 2206, 2209, 2208, 2210, 2710, 2711),
            new FamilyDef("采集族", 2301, 2316, 2306, 2307, 2714, 2716),
            new FamilyDef("熔炉族", 2302, 2315, 2319, 2713),
            new FamilyDef("制造台族", 2303, 2304, 2305, 2318, 2705),
            new FamilyDef("化工族", 2308, 2309, 2317, 2314, 2310, 2717),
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
            new FamilyDef("机械黎明材料族", 6011, 6100, 6101, 6103, 6104, 6105, 6106, 6107, 6108, 6109,
                6110, 6111, 6112, 6113, 6115, 6116, 6117, 6118, 6119, 6120, 6121, 6122, 6123, 6124,
                6130, 6131, 6132, 6133, 6134, 6140, 6141, 6142, 6143, 6145, 6150, 6151, 6152, 6153, 6154,
                6160, 6161, 6162, 6163, 6164, 6165, 6166, 6167, 6168, 6169, 6170, 6171, 6172, 6173, 6174,
                6175, 6176, 6177, 6178, 6179, 6180, 6183, 6184, 6185, 6186, 6187, 6188, 6189,
                6194, 6195, 6196, 6197,
                6201, 6202, 6203, 6204, 6205, 6206, 6207, 6208, 6209, 6210, 6211, 6212),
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
            return type == 1 || type == SmeltRecipeClassifier.TypeElementFurnace;
        }

        internal static bool IsChemicalType(byte type)
        {
            return Array.IndexOf(ChemicalTypes, type) >= 0;
        }

        internal static bool IsExcludedType(byte type)
        {
            return Array.IndexOf(ExcludedTypes, type) >= 0;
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

        /// <summary>
        /// 某个语义类别在其目标 TabSlot 上的实际配方（正常模式只取已解锁）。
        /// 原版页 Vanilla(1)/(2) 与原版/自定义页混排的原版配方都会按 GridIndex 正常收录；
        /// 归属完全由最终 GridIndex / 1000 == TabSlot.Value 判定，不按 ERecipeType、标题或产物反推页签。
        /// </summary>
        internal static List<RecipeProto> Collect(RecipeCategory category, bool instantItem)
        {
            return CollectOnTab(RecipeTabsFeature.RecipeTabFor(category), instantItem);
        }

        internal static List<RecipeProto> CollectOnTab(TabSlot tab, bool instantItem)
        {
            List<RecipeProto> list = new List<RecipeProto>(112);
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null || tab.Value <= 0) return list;
            GameHistoryData history = GameMain.history;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (recipe == null || recipe.GridIndex < 1101 || recipe.GridIndex / 1000 != tab.Value) continue;
                if (!IsOwnPlacedRecipe(recipe.ID, tab.Value)) continue;
                if (!instantItem && history != null && !history.RecipeUnlocked(recipe.ID)) continue;
                list.Add(recipe);
            }
            return list;
        }

        /// <summary>
        /// 该配方是否应显示在 runtimeSlot 对应的页签上。
        /// 归属以**最终 GridIndex**（/1000 == runtimeSlot）为唯一依据：
        /// - 原版页 Vanilla(1)/(2) 上是原版 + MOD 混合配方；
        /// - 熔炼/化工自定义页上同样同时存在原版配方（元素熔炉直熔、精炼厂等）与 MOD 配方；
        /// 因此不能再用 GeneratedRecipes.NewRecipes 的 ID 白名单过滤，否则原版配方会被全部丢掉、统计为 0。
        /// 仅对已退役/停用的 MOD 配方按数据表兜底拦截（其 GridIndex 已被清零）。
        /// </summary>
        internal static bool IsOwnPlacedRecipe(int recipeId, int runtimeSlot)
        {
            if (runtimeSlot <= 0)
            {
                return false;
            }
            RecipeProto recipe = LDB.recipes != null ? LDB.recipes.Select(recipeId) : null;
            if (recipe == null || recipe.GridIndex < 1101 || recipe.GridIndex / 1000 != runtimeSlot)
            {
                return false;
            }
            for (int i = 0; i < GeneratedRecipes.NewRecipes.Length; i++)
            {
                RecipeDef def = GeneratedRecipes.NewRecipes[i];
                if (Injector.ResolveRecipeId(def.Id) != recipeId) continue;
                return !def.Retired && def.Placement != RecipePlacement.None;
            }
            // 原版配方（可能落在原版页，也可能被精确落格到熔炼/化工页）。
            return true;
        }

        /// <summary>按目标 TabSlot 精确呈现：只收最终 GridIndex/1000 == TabSlot.Value 的配方（原版 + MOD），按 row/col 落格。</summary>
        internal static List<List<RecipeProto>> BuildGridPages(RecipeCategory category, bool instantItem)
        {
            TabSlot target = RecipeTabsFeature.RecipeTabFor(category);
            List<RecipeProto> list = CollectOnTab(target, instantItem);
            List<RecipeProto> pageData = NewPage();
            int placed = 0;
            for (int i = 0; i < list.Count; i++)
            {
                RecipeProto r = list[i];
                if (r == null)
                {
                    continue;
                }
                int rem = r.GridIndex % 1000;
                int row = rem / 100 - 1;
                int col = rem % 100 - 1;
                if (row < 0 || row >= Rows || col < 0 || col >= Cols)
                {
                    // 文档里可能存在非法列（如 4115/4116 的 col=15）：不能丢，放到同页最近的空格。
                    int fallback = FindFreeSlot(pageData);
                    if (fallback >= 0)
                    {
                        pageData[fallback] = r;
                        placed++;
                        Plugin.Log.LogWarning("[RecipeTabs] 配方 " + r.ID + " GridIndex=" + r.GridIndex
                            + " 越界，改落同页 slot=" + fallback);
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[RecipeTabs] 配方 " + r.ID + " GridIndex=" + r.GridIndex + " 越界且同页无空格，跳过");
                    }
                    continue;
                }
                int slot = row * Cols + col;
                if (pageData[slot] != null)
                {
                    // CSV 文档里存在重复 GridIndex（1305/1509/2501 等）：不丢配方，
                    // 后到的一条改落同页空格；原槽位保留先到者。
                    int fallback = FindFreeSlot(pageData);
                    if (fallback >= 0)
                    {
                        pageData[fallback] = r;
                        placed++;
                        Plugin.Log.LogWarning("[RecipeTabs] 配方 " + r.ID + " GridIndex=" + r.GridIndex
                            + " 撞格，改落同页 slot=" + fallback);
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[RecipeTabs] 配方 " + r.ID + " 与 " + pageData[slot].ID
                            + " 在 GridIndex " + r.GridIndex + " 撞格且同页无空格，跳过");
                    }
                    continue;
                }
                pageData[slot] = r;
                placed++;
            }
            _lastPlacedRecipes = placed;
            List<List<RecipeProto>> pages = new List<List<RecipeProto>>(1);
            pages.Add(pageData);
            return pages;
        }

        /// <summary>同页第一个空槽；没有返回 -1。</summary>
        private static int FindFreeSlot(List<RecipeProto> pageData)
        {
            for (int i = 0; i < pageData.Count; i++)
            {
                if (pageData[i] == null)
                {
                    return i;
                }
            }
            return -1;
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
                    return Translate("MechDawn_Tab_Buildings", "机械建筑");
                case RecipeCategory.Smelt:
                    return Translate("MechDawn_Tab_Smelt", "熔炼");
                case RecipeCategory.Chemical:
                    return Translate("MechDawn_Tab_Chemical", "化工");
                case RecipeCategory.All:
                    return Translate("MechDawn_Tab_All", "全部");
                default:
                    return Translate("MechDawn_Tab_Items", "机械物品");
            }
        }

        /// <summary>加载完成：直接报告各目标 TabSlot（含原版 Vanilla(1)/(2)）上实际落格的原版 + MOD 配方及占用格。</summary>
        internal static void LogPlacedSummary()
        {
            Plugin.Log.LogInfo("[RecipeTabs] DSPCore TabSlot 实际布局（非类型推断）：");
            foreach (RecipeCategory category in new RecipeCategory[] { RecipeCategory.Items, RecipeCategory.Buildings, RecipeCategory.Smelt, RecipeCategory.Chemical })
            {
                TabSlot slot = RecipeTabsFeature.RecipeTabFor(category);
                List<RecipeProto> list = CollectOnTab(slot, true);
                int placed = 0;
                string cells = "";
                for (int i = 0; i < list.Count; i++)
                {
                    int g = list[i].GridIndex;
                    if (g / 1000 != slot.Value) continue;
                    placed++;
                    if (cells.Length > 0) cells += ",";
                    cells += "r" + ((g % 1000) / 100) + "c" + (g % 100);
                }
                Plugin.Log.LogInfo(string.Format("  {0}：tab={1} TabSlot={2} 已落格={3}/{4} 占用格=[{5}]",
                    category, RecipeTabsFeature.TabIdFor(category), slot.Value, placed, PageSize, cells));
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
                text = UiText.T("第 " + page + "/" + totalPages + " 页", "Page " + page + "/" + totalPages);
            }
            return text + UiText.T(" · " + totalRecipes + " 条", " · " + totalRecipes + " recipes");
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

        // ==================================================================
        // 本地化（DSPCore 0.3.0：全模组统一声明 zh-CN / en-US；其它语言交给框架回退链）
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
            ok &= Register("MechDawn_Tab_Items", "Mech Items", "机械物品", "Objets mécaniques", "Maschinengüter", "Objetos mecánicos", "機械物品", "기계 물품", "Мех. предметы");
            ok &= Register("MechDawn_Tab_Buildings", "Mech Buildings", "机械建筑", "Bâtiments mécaniques", "Maschinenbauten", "Edificios mecánicos", "機械建築", "기계 건축물", "Мех. здания");
            ok &= Register("MechDawn_Tab_All", "All", "全部", "Tout", "Alle", "Todo", "すべて", "전체", "Все");
            ok &= Register("MechDawn_ItemPickerTab", "Mechanical Dawn", "机械黎明", "Aube Mécanique",
                "Mechanische Dämmerung", "Amanecer Mecánico", "機械の夜明け", "기계의 새벽", "Механический рассвет");
            ok &= Register("MechDawn_Ui_PageFormat", "Page {0}/{1}", "第 {0}/{1} 页", "Page {0}/{1}",
                "Seite {0}/{1}", "Página {0}/{1}", "{0}/{1} ページ", "{0}/{1} 페이지", "Стр. {0}/{1}");
            _textRegistered = ok;
            if (ok)
            {
                Plugin.Log.LogInfo("[RecipeTabs] 页签/页码文案本地化已注册（zh-CN / en-US；其它语言由 DSPCore 回退）");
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
                // DSPCore 0.3.0 会检查「同模组已声明语言集合」内每个词条是否齐全；
                // 全模组内容只有 zh-CN/en-US 两套，故此处只声明这两套，避免上百条
                // localization.language.incomplete 告警；其它语言的页签文本由框架回退链提供。
                DspCoreLocalization.Register(key, en, zh);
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
