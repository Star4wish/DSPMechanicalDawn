using System;
using System.Collections.Generic;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 配方分页归类规则（4 页签方案：物品 / 建筑 / 熔炼 / 制造）。
    ///
    /// 引擎事实（GameFull.cs 反编译行号见 NOTES.md）：
    /// - 合成器 `UIReplicatorWindow.RefreshRecipeIcons` 只按 `GridIndex / 1000 == currentType` 落格（:522228-522235），
    ///   所以「页」在数据层就是 GridIndex 的千位；
    /// - 机器选择器 `UIRecipePicker.RefreshIcons` 先按 `Type == filter` 等值过滤，再按 GridIndex 千位分页（:435185-435195）。
    ///
    /// 本 MOD 的分页约定（task-5 定案，Lead 决策）：
    /// | 页 | 名称 | 内容 | 实现 |
    /// |----|------|------|------|
    /// | 1 | 物品 | **原版**配方（GridIndex 11xx–16xx），引擎原样填 | 不改数组 |
    /// | 2 | 建筑 | **原版**配方（GridIndex 21xx–2xxx），引擎原样填 | 不改数组 |
    /// | 3 | 熔炼 | `Type ∈ {Smelt(1), 元素熔炉(20)}` 且 `GridIndex >= 1101`（原版 8 条 + MOD 冶炼） | 本类顺序铺格 |
    /// | 4 | 制造 | **MOD 配方**（运行期 ID 8001–8999）里 `Type ∉ {1,20}` 的部分 | 本类顺序铺格 |
    ///
    /// 第 1/2 页完全交给引擎：不清理、不重排、不挪位，因此 issue 3（建筑页首行错位）与 issue 5（跨页重复）
    /// 在数据层把 MOD 配方移出 1/2 页后自然消失；本类只负责 3/4 两页的内容与顺序。
    /// </summary>
    internal static class SmeltRecipeClassifier
    {
        /// <summary>ERecipeType.Smelt。</summary>
        internal const byte TypeSmelt = 1;

        /// <summary>本 MOD 元素熔炉专属类型（文档 Type=20）。</summary>
        internal const byte TypeElementFurnace = 20;

        /// <summary>本 MOD 配方运行期 ID 区间（文档 46xxx → 运行期 8001–8999）。</summary>
        internal const int ModRecipeIdMin = 8001;

        internal const int ModRecipeIdMax = 8999;

        /// <summary>是否「钠炼性质」配方：原版冶炼 + 元素熔炉专属（进入第 3 页）。</summary>
        internal static bool IsSmelting(RecipeProto recipe)
        {
            if (recipe == null)
            {
                return false;
            }
            byte type = (byte)recipe.Type;
            return type == TypeSmelt || type == TypeElementFurnace;
        }

        /// <summary>是否本 MOD 新增配方（运行期 ID 8001–8999）。</summary>
        internal static bool IsModRecipe(RecipeProto recipe)
        {
            return recipe != null && recipe.ID >= ModRecipeIdMin && recipe.ID <= ModRecipeIdMax;
        }

        /// <summary>是否进「制造」页：MOD 配方 且 不是冶炼类。</summary>
        internal static bool IsCraftTabRecipe(RecipeProto recipe)
        {
            return IsModRecipe(recipe) && !IsSmelting(recipe);
        }

        /// <summary>与引擎一致的可显示门槛：GridIndex &lt; 1101 的配方不进任何配方页。</summary>
        internal static bool IsDisplayable(RecipeProto recipe)
        {
            return recipe != null && recipe.GridIndex >= 1101;
        }

        /// <summary>
        /// 「熔炼」页（第 3 页）配方：Type ∈ {1,20} 且可显示；解锁过滤与原版一致
        /// （未解锁不显示，除非沙盒「即时物品」打开）。按 (GridIndex, ID) 稳定排序。
        ///
        /// 口径（Lead 定案）：**全量收**，不做任何页号过滤 ——
        /// 数据层已把「本 MOD 冶炼配方 + 本 MOD 接管的 8 条原版冶炼（1/2/3/4/17/34/59/65）
        /// + 原版 6 条 Type=1（37 晶格硅 / 57 玻璃 / 60 金刚石 / 61 金刚石高效 / 63 钢材 / 66 钛合金）」
        /// 全部移到 GridIndex 3xxx，因此「全量 Type∈{1,20}」与「原版 1/2 页」天然无交集，不存在跨页重复（issue 5）。
        /// </summary>
        internal static List<RecipeProto> CollectSmelt(bool instantItem)
        {
            return Collect(instantItem, true);
        }

        /// <summary>「制造」页（第 4 页）配方：MOD 配方中 Type ∉ {1,20} 的部分，排序口径同上。</summary>
        internal static List<RecipeProto> CollectCraft(bool instantItem)
        {
            return Collect(instantItem, false);
        }

        /// <summary>兼容旧调用（0.3.x 只有熔炼页）：等价于 <see cref="CollectSmelt"/>。</summary>
        internal static List<RecipeProto> Collect(bool instantItem)
        {
            return Collect(instantItem, true);
        }

        private static List<RecipeProto> Collect(bool instantItem, bool smeltTab)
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
                if (!IsDisplayable(recipe))
                {
                    continue;
                }
                bool match = smeltTab ? IsSmelting(recipe) : IsCraftTabRecipe(recipe);
                if (!match)
                {
                    continue;
                }
                if (!instantItem && (history == null || !history.RecipeUnlocked(recipe.ID)))
                {
                    continue;
                }
                list.Add(recipe);
            }
            list.Sort(delegate (RecipeProto a, RecipeProto b)
            {
                if (a.GridIndex != b.GridIndex)
                {
                    return a.GridIndex.CompareTo(b.GridIndex);
                }
                return a.ID.CompareTo(b.ID);
            });
            return list;
        }
    }
}
