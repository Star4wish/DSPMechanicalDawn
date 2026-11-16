using System;
using System.Collections.Generic;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 「矿物熔炼性质配方」的判定规则。
    ///
    /// 为什么按 Type 判定（而不是 GridIndex）：
    /// - 原版合成/配方页的分页只看 `GridIndex / 1000`（GameFull.cs:522228、435189），
    ///   而「是不是冶炼」这件事在数据上由 `RecipeProto.Type` 表达（ERecipeType.Smelt = 1）；
    /// - 本 MOD 的元素熔炉专属配方用自定义 Type=20（MechDawnConst.ElementFurnaceRecipeType），
    ///   它们同样是「矿物熔炼性质」（原矿直熔/完美熔炼），必须一起归类。
    ///
    /// 判定：Type ∈ {Smelt(1), 自定义 20}；且 GridIndex ≥ 1101（低于此值的配方引擎根本不显示，
    /// 见 UIReplicatorWindow/UIRecipePicker 的刷新循环前置判断）。
    /// </summary>
    internal static class SmeltRecipeClassifier
    {
        /// <summary>ERecipeType.Smelt。</summary>
        internal const byte TypeSmelt = 1;

        /// <summary>本 MOD 元素熔炉专属类型（文档 Type=20）。</summary>
        internal const byte TypeElementFurnace = 20;

        internal static bool IsSmelting(RecipeProto recipe)
        {
            if (recipe == null)
            {
                return false;
            }
            byte type = (byte)recipe.Type;
            return type == TypeSmelt || type == TypeElementFurnace;
        }

        /// <summary>与引擎一致的可显示门槛：GridIndex &lt; 1101 的配方不进任何配方页。</summary>
        internal static bool IsDisplayable(RecipeProto recipe)
        {
            return recipe != null && recipe.GridIndex >= 1101;
        }

        /// <summary>
        /// 收集当前应显示在「熔炼」页的配方，按 (GridIndex, ID) 稳定排序。
        /// 解锁过滤与原版一致：未解锁不显示，除非沙盒的「即时物品」开关打开。
        /// </summary>
        internal static List<RecipeProto> Collect(bool instantItem)
        {
            List<RecipeProto> list = new List<RecipeProto>(128);
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null)
            {
                return list;
            }
            GameHistoryData history = GameMain.history;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (!IsSmelting(recipe) || !IsDisplayable(recipe))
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
