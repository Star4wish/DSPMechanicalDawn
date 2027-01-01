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
    [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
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

    // DSPCore 0.3.0 起 UIReplicatorWindow.RefreshRecipeIcons 已由框架按实际 GridIndex 动态扩列/扩行填充，
    // 自定义页（currentType == TabSlot.Value）按 GridIndex/1000 自动匹配；本 MOD 不再全量接管该方法，
    // 避免固定 14 列 stride 与框架动态列宽冲突。

    /// <summary>
    /// `_OnOpen`：窗口重新打开时 DSPCore / PhotonStockExchange 可能再次调整页签显隐；
    /// 后置里重跑幂等的页签绑定/过滤/紧凑排布，保证打开后不残留空位。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "_OnOpen")]
    [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
    internal static class RecipeTabsOnOpenPatch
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
                Plugin.Log.LogError("[RecipeTabs] _OnOpen 后置异常（已隔离）：" + ex);
            }
        }
    }

    /// <summary>
    /// `OnTypeButtonClick(int)`：原版只处理 1/2 两个按钮（:522245-522254）；后置里统一修正 4 个页签的高亮/可交互。
    /// </summary>
    [HarmonyPatch(typeof(UIReplicatorWindow), "OnTypeButtonClick")]
    [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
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

    // DSPCore 0.3.0 已原生支持按 GridIndex 与动态列宽解析自定义页的 SetSelectedRecipe 跳转，
    // 本 MOD 不再拦截该方法，统一交给 PickerSurfaceUpgrade.Select 处理。
}
