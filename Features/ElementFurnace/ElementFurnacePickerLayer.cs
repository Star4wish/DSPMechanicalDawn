using System;
using HarmonyLib;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 元素熔炉配方选择器的状态记录层（0.5.0 起**不再自己填页**）。
    ///
    /// 0.4.x 这里做过「页①Smelt / 页②14 条专属」的两页补位；0.5.0 按用户第 3 轮 #7「元素熔炉配方选择界面
    /// 改成与熔炉一致」改为：由统一的 <see cref="DSPMechDawn.Features.RecipePicker.RecipePickerPageUi"/>
    /// 生成**单页签「熔炼」**（内容 Type∈{1,20}）。本类只保留两个用途：
    /// 1. 记录「本次选择器是不是 2713 打开的」（`FurnacePickerActive`），供日志/诊断区分；
    /// 2. 保持 `ElementFurnacePatches` 里既有调用的方法名不变（避免改动该文件）。
    ///
    /// 注意：`ElementFurnacePatches.RecipePickerPopupPatch` 仍会把 filter 20 改写成 Smelt(1)（保持
    /// 现有配置语义 `ElementFurnaceShowSmeltRecipes`），统一选择器在 Popup 前缀（Priority=300）里
    /// 已经先捕获到**原始**值 20，因此仍能生成「熔炼」页签并纳入 Type=20 专属配方。
    /// </summary>
    internal static class ElementFurnacePickerLayer
    {
        private static bool _furnacePickerActive;
        private static int _currentPage;

        /// <summary>2713 配方选择器是否正在打开（只读，日志/诊断用）。</summary>
        internal static bool FurnacePickerActive
        {
            get { return _furnacePickerActive; }
        }

        /// <summary>0.4.x 的页号状态（保留兼容，0.5.0 选择器已页签化，此值仅供参考）。</summary>
        internal static int CurrentPage
        {
            get { return _currentPage; }
        }

        internal static void OnFurnacePickerOpening(bool smeltRewritten)
        {
            _furnacePickerActive = true;
            _currentPage = 1;
            Plugin.Log.LogInfo("[元素熔炉] 2713 选择器打开（统一自定义页签按 DSPCore 0.3.0 动态 GridIndex 展示；专属类型槽 26）");
        }

        internal static void OnOtherPickerOpening()
        {
            _furnacePickerActive = false;
            _currentPage = 0;
        }

        /// <summary>0.4.x 的页号捕获（保留方法签名；0.5.0 不再依赖页号）。</summary>
        internal static void OnPageChanged(int type)
        {
            if (!_furnacePickerActive)
            {
                return;
            }
            _currentPage = type;
        }

        /// <summary>0.4.x 的补页入口，0.5.0 起为 no-op（页签内容由统一选择器负责）。</summary>
        internal static void AfterRefreshIcons(UIRecipePicker picker)
        {
        }

        // 说明：旧的两个 Harmony 补丁类（RefreshIcons 补页② / OnTypeButtonClick 页号捕获）已删除，
        // 避免与统一选择器（RecipePickerPageUi）抢占 UIRecipePicker.RefreshIcons / OnTypeButtonClick。
    }
}
