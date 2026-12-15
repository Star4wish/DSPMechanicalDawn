using System;
using System.Collections.Generic;
using CommonAPI.Systems.ModLocalization;
using UnityEngine;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 0.8.5：配方页分类 + GridIndex 精确落格（用户要求恢复游戏原生 page/row/col）。
    ///
    /// 分类（互斥、无重复）：
    /// - 熔炼 Smelt    = Type ∈ {Smelt(1), 元素熔炉(20)}
    /// - 化工 Chemical = Type ∈ {Chemical(2), Refine(3), Particle(5), Fractionate(8)}
    /// - 建筑 Buildings = 产物是**可建造建筑**（详见 <see cref="IsBuildingItem"/>）
    /// - 物品 Items    = 制造台配方：Type==Assemble(4) 且产物不是建筑；以及其它未归类类型兜底
    /// - **排除**：Exchange(6) / PhotonStore(7) / Research(15) 不进任何页签（加载时 WARN 列出）
    ///
    /// 落格（0.8.5 起，**不再排序/分组/重排**）：
    /// - 页号 = GridIndex/1000，行 = (GridIndex%1000)/100-1，列 = GridIndex%100-1；
    /// - 页 1/2 交回原版引擎；页 3/4 由 <see cref="BuildGridPages"/> 直接按 row/col 填格；
    /// - 生产建筑选择器由 <see cref="BuildGridPagesForPicker"/> 按实际 GridIndex 页建页/落格。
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

        /// <summary>某一页签的全部配方（已解锁；沙盒即时物品除外），保持 LDB 原始顺序（不再排序）。</summary>
        internal static List<RecipeProto> Collect(RecipeCategory category, bool instantItem)
        {
            return CollectRaw(category, instantItem);
        }

        /// <summary>机器选择器用：指定 Type 集合的全部配方（已解锁），保持 LDB 原始顺序。</summary>
        internal static List<RecipeProto> CollectTypes(byte[] types, bool instantItem)
        {
            return CollectTypesRaw(types, instantItem);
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

        internal static int PageOfCategory(RecipeCategory category)
        {
            switch (category)
            {
                case RecipeCategory.Buildings: return 2;
                case RecipeCategory.Smelt: return 3;
                case RecipeCategory.Chemical: return 4;
                case RecipeCategory.Items: return 1;
                default: return 0;
            }
        }

        /// <summary>
        /// 页号（GridIndex 千位）→ 页签类别：1 物品 / 2 建筑 / 3 熔炼 / 4 化工。
        /// 〔task-17〕机器选择器页签完全按 GridIndex 页建，标签/图标由本方法映射。
        /// </summary>
        internal static RecipeCategory CategoryOfPage(int page)
        {
            switch (page)
            {
                case 1: return RecipeCategory.Items;
                case 2: return RecipeCategory.Buildings;
                case 3: return RecipeCategory.Smelt;
                case 4: return RecipeCategory.Chemical;
                default: return RecipeCategory.All;
            }
        }

        // ==================================================================
        // 〔task-17〕机器配方选择器：页签 = GridIndex 千位，单页严格落格（无页内分页）
        // ==================================================================

        /// <summary>机器选择器的一个 GridIndex 页：槽位数组 + 统计（供 UI 渲染与诊断命令）。</summary>
        internal sealed class PickerPage
        {
            /// <summary>GridIndex 千位（1..4）。</summary>
            internal int PageNo;
            /// <summary>14×8 槽位；null = 空格。</summary>
            internal List<RecipeProto> Slots;
            /// <summary>该页「机器可接受且已解锁」的配方数（落格前）。</summary>
            internal int Accepted;
            /// <summary>实际落格数（碰撞/越界 fallback 后）。</summary>
            internal int Placed;
        }

        /// <summary>
        /// 机器选择器单页构建：收集 GridIndex 千位 == <paramref name="pageNo"/> 且机器可接受的配方，
        /// 严格按 `gridIndex%1000` 的 row=(rem/100)-1、col=(rem%100)-1 落 14×8；
        /// 碰撞/越界 fallback 到同页第一个空格（与合成器 <see cref="BuildGridPages"/> 规则一致）。
        ///
        /// <paramref name="types"/> == null 表示通用机（filter=None）：接受全部可显示配方
        /// （<see cref="Classify"/> != null，即排除 Exchange/PhotonStore/Research）。
        /// </summary>
        internal static PickerPage BuildPickerPage(int pageNo, byte[] types, bool instantItem)
        {
            PickerPage page = new PickerPage
            {
                PageNo = pageNo,
                Slots = NewPage(),
            };
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null || pageNo <= 0)
            {
                return page;
            }
            GameHistoryData history = GameMain.history;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (recipe == null || recipe.GridIndex < 1101 || recipe.GridIndex / 1000 != pageNo)
                {
                    continue;
                }
                if (!PickerAccepts(recipe, types))
                {
                    continue;
                }
                if (!instantItem && history != null && !history.RecipeUnlocked(recipe.ID))
                {
                    continue;
                }
                page.Accepted++;
                int rem = recipe.GridIndex % 1000;
                int row = rem / 100 - 1;
                int col = rem % 100 - 1;
                if (row < 0 || row >= Rows || col < 0 || col >= Cols)
                {
                    int fallback = FindFreeSlot(page.Slots);
                    if (fallback >= 0)
                    {
                        page.Slots[fallback] = recipe;
                        page.Placed++;
                        Plugin.Log.LogWarning("[RecipePicker] 配方 " + recipe.ID + " GridIndex=" + recipe.GridIndex
                            + " 越界，改落同页 slot=" + fallback);
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[RecipePicker] 配方 " + recipe.ID + " GridIndex=" + recipe.GridIndex + " 越界且同页无空格，跳过");
                    }
                    continue;
                }
                int slot = row * Cols + col;
                if (page.Slots[slot] != null)
                {
                    int fallback = FindFreeSlot(page.Slots);
                    if (fallback >= 0)
                    {
                        page.Slots[fallback] = recipe;
                        page.Placed++;
                        Plugin.Log.LogWarning("[RecipePicker] 配方 " + recipe.ID + " GridIndex=" + recipe.GridIndex
                            + " 与 " + page.Slots[slot].ID + " 撞格，改落同页 slot=" + fallback);
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[RecipePicker] 配方 " + recipe.ID + " GridIndex=" + recipe.GridIndex + " 撞格且同页无空格，跳过");
                    }
                    continue;
                }
                page.Slots[slot] = recipe;
                page.Placed++;
            }
            return page;
        }

        /// <summary>机器是否接受该配方：types==null → 全部可显示配方；否则 Type ∈ types。</summary>
        internal static bool PickerAccepts(RecipeProto recipe, byte[] types)
        {
            if (recipe == null)
            {
                return false;
            }
            if (types == null)
            {
                return Classify(recipe) != null;
            }
            return Array.IndexOf(types, (byte)recipe.Type) >= 0;
        }

        /// <summary>
        /// 〔0.8.5 严格 GridIndex 落格〕每个页签只看 `GridIndex/1000`：
        /// 页 1/2/3/4 = 所有 GridIndex 千位为该数字的配方，不再按物品/建筑/冶炼/化工分类过滤。
        /// row/col 由 GridIndex 精确决定（row=(g%1000)/100-1, col=g%100-1，14×8），不排序、不重排。
        /// </summary>
        internal static List<List<RecipeProto>> BuildGridPages(RecipeCategory category, bool instantItem)
        {
            int page = PageOfCategory(category);
            List<RecipeProto> list = CollectAllForPage(page, instantItem);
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

        /// <summary>全部有效配方里 GridIndex 千位 = page 的配方；不做分类/解锁过滤（文档视图与游戏一致）。</summary>
        private static List<RecipeProto> CollectAllForPage(int page, bool instantItem)
        {
            List<RecipeProto> list = new List<RecipeProto>(160);
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null || page <= 0)
            {
                return list;
            }
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (recipe == null || recipe.GridIndex < 1101 || recipe.GridIndex / 1000 != page)
                {
                    continue;
                }
                list.Add(recipe);
            }
            return list;
        }

        /// <summary>生产建筑选择器：页签内容按实际 GridIndex 页落格；返回非空页（页签与 GridIndex 页号对齐）。</summary>
        internal static List<List<RecipeProto>> BuildGridPagesForPicker(RecipeCategory category, byte[] types, bool instantItem)
        {
            List<RecipeProto> list = category == RecipeCategory.All
                ? CollectTypesRaw(types, instantItem)
                : CollectRaw(category, instantItem);
            List<RecipeProto> filtered = new List<RecipeProto>();
            for (int i = 0; i < list.Count; i++)
            {
                RecipeProto r = list[i];
                if (r == null)
                {
                    continue;
                }
                if (types != null && Array.IndexOf(types, (byte)r.Type) < 0)
                {
                    continue;
                }
                filtered.Add(r);
            }
            // 按实际出现的 GridIndex 页号升序建页；空页不返回（否则单页签会先落在空白页）。
            List<int> pageNos = new List<int>();
            for (int i = 0; i < filtered.Count; i++)
            {
                int p = filtered[i].GridIndex / 1000;
                if (!pageNos.Contains(p))
                {
                    pageNos.Add(p);
                }
            }
            pageNos.Sort();
            List<List<RecipeProto>> pages = new List<List<RecipeProto>>(pageNos.Count);
            for (int pi = 0; pi < pageNos.Count; pi++)
            {
                int pageNo = pageNos[pi];
                List<RecipeProto> pageData = NewPage();
                for (int i = 0; i < filtered.Count; i++)
                {
                    RecipeProto r = filtered[i];
                    if (r.GridIndex / 1000 != pageNo)
                    {
                        continue;
                    }
                    int rem = r.GridIndex % 1000;
                    int row = rem / 100 - 1;
                    int col = rem % 100 - 1;
                    if (row < 0 || row >= Rows || col < 0 || col >= Cols)
                    {
                        continue;
                    }
                    int slot = row * Cols + col;
                    if (pageData[slot] != null)
                    {
                        Plugin.Log.LogWarning("[RecipePicker] 配方 " + r.ID + " GridIndex 撞格，跳过");
                        continue;
                    }
                    pageData[slot] = r;
                }
                pages.Add(pageData);
            }
            if (pages.Count == 0)
            {
                pages.Add(NewPage());
            }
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

