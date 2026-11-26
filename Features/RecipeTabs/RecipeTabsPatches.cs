using System;
using HarmonyLib;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 4 页签（物品 / 建筑 / 熔炼 / 制造）的 Harmony 补丁点。
    ///
    /// 目标方法均为 `UIReplicatorWindow`（GameFull.cs:521435）的私有/公有成员；
    /// 由 Plugin.cs 的 `harmony.PatchAll(Assembly)` 统一挂载，因此这里不加 `Install` 方法。
    /// 所有补丁都以「失败只降级、不影响原版 UI」为前提。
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
    /// `RefreshRecipeIcons`：引擎按 `GridIndex/1000 == currentType` 填 8×14 数组（GameFull.cs:522214-522243）。
    /// 后置里只补第 3/4 页；第 1/2 页保持引擎结果（不再清格/挪位）。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "RefreshRecipeIcons")]
    internal static class RecipeTabsRefreshPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UIReplicatorWindow __instance)
        {
            try
            {
                RecipeTabUi.AfterRefresh(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] RefreshRecipeIcons 后置异常（已隔离）：" + ex);
            }
        }
    }

    /// <summary>
    /// `OnTypeButtonClick(int)`：原版只处理 1/2 两个按钮的高亮与可交互（GameFull.cs:522245-522254）。
    /// 后置里把 3/4 两个克隆按钮一起修正。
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
    /// issue 4「点击配方里的物品 → 跳到该物品的配方」：原版 `SetSelectedRecipe` 用
    /// `OnTypeButtonClick(GridIndex/1000)` + GridIndex 反算槽位（GameFull.cs:522473-522504），
    /// 目标配方在自定义页（3xxx/4xxx）时必然定位失败。前缀在目标属于「熔炼」「制造」页时接管，
    /// 返回 false 跳过原方法；其它情况返回 true 交回原版。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "SetSelectedRecipe")]
    internal static class RecipeTabsSelectRecipePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(UIReplicatorWindow __instance, RecipeProto recipe, bool notify)
        {
            try
            {
                if (RecipeTabUi.TrySelectInCustomTab(__instance, recipe, notify))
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
