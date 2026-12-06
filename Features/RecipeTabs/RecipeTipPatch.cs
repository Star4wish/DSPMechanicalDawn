using System;
using HarmonyLib;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 〔0.8.5〕配方选择器提示：原版 UIItemTip.SetTip 用**正数** itemId 时优先按物品取名称/描述，
    /// 而 UIRecipePicker 传入的是 recipeId；当 recipeId 与某个物品 ID 重合（如原版 1/2/3 或 MOD 编辑配方）
    /// 时，提示就显示物品名称/描述。这里在 isRecipe=true 时把 recipeId 改成正数取反，使其走配方分支。
    /// </summary>
    internal static class RecipeTipPatch
    {
        [HarmonyPatch(typeof(UIItemTip), "SetTip")]
        internal static class SetTipPrefix
        {
            [HarmonyPrefix]
            private static void Prefix(ref int itemId, bool isRecipe)
            {
                try
                {
                    if (!isRecipe || itemId <= 0 || LDB.recipes == null)
                    {
                        return;
                    }
                    if (LDB.recipes.Select(itemId) != null)
                    {
                        itemId = -itemId;
                    }
                }
                catch
                {
                }
            }
        }
    }
}
