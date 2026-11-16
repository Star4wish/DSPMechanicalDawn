using System;
using HarmonyLib;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 「熔炼」标签页的 Harmony 补丁点（全部为后置，原逻辑先跑完再修正，失败不影响原 UI）。
    ///
    /// 目标方法均为 `UIReplicatorWindow`（GameFull.cs:521435）的私有/受保护成员；
    /// 由 Plugin.cs 的 `harmony.PatchAll(Assembly)` 统一挂载，因此这里不加 `Install` 方法。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "_OnCreate")]
    internal static class RecipeTabsOnCreatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(UIReplicatorWindow __instance)
        {
            try
            {
                SmeltTabUi.EnsureTabButton(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] _OnCreate 后置异常（已隔离）：" + ex);
            }
        }
    }

    /// <summary>
    /// `RefreshRecipeIcons`：原版按 `GridIndex/1000 == currentType` 填 8×14 数组（GameFull.cs:522214-522243）。
    /// 后置里：第 3 页填充熔炼配方；其它页把熔炼配方从原槽位清掉（实现「从原配方页移出去」）。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "RefreshRecipeIcons")]
    internal static class RecipeTabsRefreshPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UIReplicatorWindow __instance)
        {
            try
            {
                SmeltTabUi.AfterRefresh(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] RefreshRecipeIcons 后置异常（已隔离）：" + ex);
            }
        }
    }

    /// <summary>
    /// `OnTypeButtonClick(int)`：原版只处理 1/2 两个按钮的高亮与可交互（GameFull.cs:522245-522254）。
    /// 后置里修正第 3 个按钮；参数用 `__0` 绑定，避免依赖原参数名。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "OnTypeButtonClick")]
    internal static class RecipeTabsTypeClickPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UIReplicatorWindow __instance, int __0)
        {
            try
            {
                SmeltTabUi.AfterTypeClick(__instance, __0);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] OnTypeButtonClick 后置异常（已隔离）：" + ex);
            }
        }
    }
}
