using System;
using HarmonyLib;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 0.5.0 合成器 4 页签的 Harmony 补丁点（目标均为 `UIReplicatorWindow`，GameFull.cs:521435）。
    /// 由 Plugin.cs 的 `PatchAll(Assembly)` 统一挂载，因此这里不加 `Install`。
    /// 所有补丁以「异常只降级、不影响原版 UI」为前提。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "_OnCreate")]
    internal static class RecipeTabsOnCreatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(UIReplicatorWindow __instance)
        {
            try
            {
                RecipeTabUi.EnsureTabs(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] _OnCreate 后置异常（已隔离）：" + ex);
            }
        }
    }

    /// <summary>
    /// `RefreshRecipeIcons`（引擎按 `GridIndex/1000 == currentType` 落格，:522214-522243）。
    /// 0.5.0 改为**前缀全量接管**：4 个页签的内容由 <see cref="RecipeCategoryLayout"/> 的分类+排序决定，
    /// 引擎的 GridIndex 分页在类型分页语义下无法复用；currentType 不在 1..4 时返回 true 交回引擎。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "RefreshRecipeIcons")]
    internal static class RecipeTabsRefreshPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(UIReplicatorWindow __instance)
        {
            try
            {
                return !RecipeTabUi.BeforeRefresh(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] RefreshRecipeIcons 前缀异常（回退原版，已隔离）：" + ex);
                return true;
            }
        }
    }

    /// <summary>
    /// `OnTypeButtonClick(int)`：原版只处理 1/2 两个按钮（:522245-522254）；后置里统一修正 4 个页签的高亮/可交互。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "OnTypeButtonClick")]
    internal static class RecipeTabsTypeClickPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UIReplicatorWindow __instance, int __0)
        {
            try
            {
                RecipeTabUi.AfterTypeClick(__instance, __0);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] OnTypeButtonClick 后置异常（已隔离）：" + ex);
            }
        }
    }

    /// <summary>
    /// 「点击配方里的物品 → 跳到该物品的配方」：原版按 `GridIndex/1000` 切页 + GridIndex 反算槽位（:522473-522504），
    /// 在类型分页下必然定位失败；前缀对 4 个页签内的目标直接按我们的清单索引定位。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "SetSelectedRecipe")]
    internal static class RecipeTabsSelectRecipePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(UIReplicatorWindow __instance, RecipeProto recipe, bool notify)
        {
            try
            {
                if (RecipeTabUi.TrySelectRecipe(__instance, recipe, notify))
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] 跳转接管失败（回退原版，已隔离）：" + ex.Message);
            }
            return true;
        }
    }
}
