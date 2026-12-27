using System;
using System.Collections.Generic;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 兼容层：0.3/0.4 时代 DevConsole 的 `smelt` 命令与旧调用点仍在用
    /// `CollectSmelt/CollectCraft/IsSmelting/IsDisplayable`。0.5.0 的真实分类与排序在
    /// <see cref="RecipeCategoryLayout"/>，这里只做语义等价转发，避免改 DevConsole（不归本任务改）。
    ///
    /// - CollectSmelt = 熔炼页（Type 1+20）
    /// - CollectCraft = 物品页（制造台配方；旧「制造页」已并入物品/建筑页）
    /// - IsSmelting   = Type∈{1,20}
    /// </summary>
    internal static class SmeltRecipeClassifier
    {
        /// <summary>ERecipeType.Smelt。</summary>
        internal const byte TypeSmelt = 1;

        /// <summary>本 MOD 元素熔炉专属类型（运行期旧式槽 26；数据表标记 20 由 Injector 映射）。</summary>
        internal const byte TypeElementFurnace = DSPMechDawn.Features.ElementFurnace.ElementFurnaceConsts.CustomRecipeType;

        /// <summary>本 MOD 配方运行期 ID 区间（文档 46xxx → 运行期 8001–8999）。</summary>
        internal const int ModRecipeIdMin = 8001;

        internal const int ModRecipeIdMax = 8999;

        internal static bool IsSmelting(RecipeProto recipe)
        {
            return recipe != null && RecipeCategoryLayout.IsSmeltingType((byte)recipe.Type);
        }

        internal static bool IsModRecipe(RecipeProto recipe)
        {
            return recipe != null && recipe.ID >= ModRecipeIdMin && recipe.ID <= ModRecipeIdMax;
        }

        internal static bool IsDisplayable(RecipeProto recipe)
        {
            return recipe != null && recipe.GridIndex >= 1101;
        }

        /// <summary>熔炼页（第 3 页）清单。</summary>
        internal static List<RecipeProto> CollectSmelt(bool instantItem)
        {
            return RecipeCategoryLayout.Collect(RecipeCategory.Smelt, instantItem);
        }

        /// <summary>物品页（第 1 页）清单（旧「制造页」语义已合并进物品/建筑页）。</summary>
        internal static List<RecipeProto> CollectCraft(bool instantItem)
        {
            return RecipeCategoryLayout.Collect(RecipeCategory.Items, instantItem);
        }

        /// <summary>化工页（第 4 页）清单。</summary>
        internal static List<RecipeProto> CollectChemical(bool instantItem)
        {
            return RecipeCategoryLayout.Collect(RecipeCategory.Chemical, instantItem);
        }

        /// <summary>建筑页（第 2 页）清单。</summary>
        internal static List<RecipeProto> CollectBuildings(bool instantItem)
        {
            return RecipeCategoryLayout.Collect(RecipeCategory.Buildings, instantItem);
        }

        /// <summary>兼容旧签名（0.3.x 只有熔炼页）。</summary>
        internal static List<RecipeProto> Collect(bool instantItem)
        {
            return CollectSmelt(instantItem);
        }
    }
}
