using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using DSPMechDawn.Features.ElementFurnace;

namespace DSPMechDawn.Features.RecipePicker
{
    /// <summary>
    /// 机器配方选择器 `UIRecipePicker` 的分页接管（task-5 issue 1/2/9，Lead 决策 Q4B）。
    ///
    /// 引擎事实（GameFull.cs:435176-435212）：
    ///   `RefreshIcons` 先按 `filter == proto.Type` 等值过滤，再按 `GridIndex/1000 == currentType` 落格；
    ///   只有 `typeButton1/2` 两个翻页按钮（data = 1/2），页号写死在 GridIndex 千位里。
    /// 数据层本次把 MOD 配方移出原版 1/2 页（Type∈{1,20}→3xxx，其它 MOD→4xxx），
    /// 于是**原版引擎按页过滤后一条 MOD 配方都看不到**（issue 1「熔炉只有物品/建筑两页」、issue 9 的成因）。
    ///
    /// 本类接管规则（`filter != None`、且**不是** 2713 元素熔炉时）：
    ///   - 忽略 GridIndex 千位，改成「该 filter 类型下**全部已解锁**配方」按 (GridIndex, ID) 排序，
    ///     112 格/页顺序铺满；原版 typeButton1/2 复用为「上一页 / 下一页」（装得下时两个都不可点 = 单页）。
    ///
    /// **2713 元素熔炉不归本类管**：它的选择器由 `ElementFurnacePickerLayer` 负责
    /// （页①全部 Smelt / 页②14 条 Type=20 专属）。判定用 Lead 提供的
    /// `ElementFurnacePickerLayer.FurnacePickerActive`（Popup 原始 filter==20 时置位）。
    ///
    /// 兼容性：字段/方法缺失时 WARN 并完全回退原版行为；任何异常只降级、不影响选择器打开。
    /// </summary>
    internal static class RecipePickerPageUi
    {
        internal const int Cols = 14;
        internal const int Rows = 8;
        internal const int CellCount = Cols * Rows;

        private static readonly FieldInfo FFilter = AccessTools.Field(typeof(UIRecipePicker), "filter");
        private static readonly FieldInfo FCurrentType = AccessTools.Field(typeof(UIRecipePicker), "currentType");
        private static readonly FieldInfo FIndexArray = AccessTools.Field(typeof(UIRecipePicker), "indexArray");
        private static readonly FieldInfo FProtoArray = AccessTools.Field(typeof(UIRecipePicker), "protoArray");

        private static bool _active;
        private static int _filterType = -1;
        private static int _page = 1;
        private static int _totalPages = 1;
        private static int _totalRecipes;
        private static List<int> _pages = new List<int>();
        private static bool _warnedMissingFields;
        private static int _lastLogFrame = -1;

        internal static bool TakeoverActive { get { return _active; } }

        internal static int CurrentPage { get { return _page; } }

        internal static int TotalPages { get { return _totalPages; } }

        internal static int TotalRecipes { get { return _totalRecipes; } }

        private static bool FurnaceOwnsPicker
        {
            get
            {
                try
                {
                    return ElementFurnacePickerLayer.FurnacePickerActive;
                }
                catch
                {
                    return false;
                }
            }
        }

        // ==================================================================
        // Popup 前缀：记录本次选择器的「原始 filter」，决定是否接管
        // （优先级 300：早于 ElementFurnacePatches 的默认 400，才能看到 20 这个原始值）
        // ==================================================================
        [HarmonyPatch(typeof(UIRecipePicker), "Popup",
            new Type[] { typeof(UnityEngine.Vector2), typeof(Action<RecipeProto>), typeof(ERecipeType) })]
        [HarmonyPriority(300)]
        internal static class PopupWithFilterPatch
        {
            [HarmonyPrefix]
            private static void Prefix(ref ERecipeType _filter)
            {
                try
                {
                    int original = (byte)_filter;
                    if (original == ElementFurnaceConsts.CustomRecipeType)
                    {
                        // 2713 元素熔炉：交给 ElementFurnacePickerLayer（页①Smelt / 页②专属）
                        _active = false;
                        _filterType = -1;
                    }
                    else if (original != 0)
                    {
                        _active = true;
                        _filterType = original;
                    }
                    else
                    {
                        _active = false;
                        _filterType = -1;
                    }
                    _page = 1;
                    _totalPages = 1;
                    _totalRecipes = 0;
                }
                catch (Exception ex)
                {
                    _active = false;
                    Plugin.Log.LogWarning("[配方选择器] Popup 前缀失败（回退原版）：" + ex.Message);
                }
            }
        }

        /// <summary>无 filter 的 Popup（其它 MOD 的通用选择器）：本类完全不介入。</summary>
        [HarmonyPatch(typeof(UIRecipePicker), "Popup",
            new Type[] { typeof(UnityEngine.Vector2), typeof(Action<RecipeProto>) })]
        internal static class PopupWithoutFilterPatch
        {
            [HarmonyPrefix]
            private static void Prefix()
            {
                _active = false;
                _filterType = -1;
                _page = 1;
            }
        }

        // ==================================================================
        // _OnOpen 前缀：每次打开都从第 1 页开始
        // ==================================================================
        [HarmonyPatch(typeof(UIRecipePicker), "_OnOpen")]
        internal static class OnOpenPatch
        {
            [HarmonyPrefix]
            private static void Prefix(UIRecipePicker __instance)
            {
                try
                {
                    if (!_active || FurnaceOwnsPicker)
                    {
                        return;
                    }
                    _page = 1;
                    if (FCurrentType != null)
                    {
                        FCurrentType.SetValue(__instance, 1);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogDebug("[配方选择器] _OnOpen 前缀异常（已隔离）：" + ex.Message);
                }
            }
        }

        // ==================================================================
        // RefreshIcons 前缀：接管渲染（不再走引擎的 GridIndex 页号过滤）
        // ==================================================================
        [HarmonyPatch(typeof(UIRecipePicker), "RefreshIcons")]
        internal static class RefreshIconsPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(UIRecipePicker __instance)
            {
                if (!_active || FurnaceOwnsPicker)
                {
                    return true;
                }
                try
                {
                    Render(__instance);
                    return false;
                }
                catch (Exception ex)
                {
                    LogOnce("[配方选择器] RefreshIcons 接管失败，回退引擎实现（MOD 配方可能看不到）：" + ex);
                    _active = false;
                    return true;
                }
            }
        }

        // ==================================================================
        // OnTypeButtonClick 前缀：typeButton1/2 改作「上一页/下一页」
        // ==================================================================
        [HarmonyPatch(typeof(UIRecipePicker), "OnTypeButtonClick")]
        [HarmonyPriority(300)]
        internal static class TypeButtonClickPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(UIRecipePicker __instance, int type)
            {
                if (!_active || FurnaceOwnsPicker)
                {
                    return true;
                }
                try
                {
                    // 〔0.4.1〕两个按钮不再固定当「上一页/下一页」：
                    //   ≤2 页时直接跳到第 1/2 页（按钮上写的是「物品」「建筑」「熔炼」…）；
                    //   >2 页时当上一页/下一页（首尾循环）。
                    if (type == 1)
                    {
                        _page = _totalPages > 2 ? _page - 1 : 1;
                    }
                    else if (type == 2)
                    {
                        _page = _totalPages > 2 ? _page + 1 : 2;
                    }
                    else if (type > 0)
                    {
                        _page = type;
                    }
                    if (_page < 1)
                    {
                        _page = Math.Max(1, _totalPages);
                    }
                    if (_page > _totalPages)
                    {
                        _page = 1;
                    }
                    if (FCurrentType != null)
                    {
                        FCurrentType.SetValue(__instance, _page);
                    }
                    Render(__instance);
                    return false;
                }
                catch (Exception ex)
                {
                    LogOnce("[配方选择器] OnTypeButtonClick 接管失败，回退原版：" + ex);
                    _active = false;
                    return true;
                }
            }
        }

        // ==================================================================
        // 渲染
        // ==================================================================

        private static void Render(UIRecipePicker picker)
        {
            if (picker == null)
            {
                return;
            }
            uint[] indexArray = FIndexArray != null ? FIndexArray.GetValue(picker) as uint[] : null;
            RecipeProto[] protoArray = FProtoArray != null ? FProtoArray.GetValue(picker) as RecipeProto[] : null;
            if (indexArray == null || protoArray == null)
            {
                if (!_warnedMissingFields)
                {
                    _warnedMissingFields = true;
                    Plugin.Log.LogWarning("[配方选择器] indexArray/protoArray 字段名与预期不符，接管停用（回退原版）。");
                }
                _active = false;
                return;
            }
            Array.Clear(indexArray, 0, indexArray.Length);
            Array.Clear(protoArray, 0, protoArray.Length);

            // 〔0.4.1〕不再「全部配方按顺序塞满」：改成与合成器一致——
            // 先按 GridIndex 千位分页（物品/建筑/熔炼…），每页内部按原格位摆放（保留空洞）。
            _pages = CollectPages();
            _totalPages = Math.Max(1, _pages.Count);
            if (_page < 1)
            {
                _page = 1;
            }
            if (_page > _totalPages)
            {
                _page = _totalPages;
            }
            if (FCurrentType != null)
            {
                FCurrentType.SetValue(picker, _page);
            }

            int page = _pages.Count > 0 ? _pages[_page - 1] : 1;
            _totalRecipes = FillPage(page, indexArray, protoArray);
            UpdateButtons(picker, page);
        }

        /// <summary>该 filter 类型下出现过的页号（GridIndex 千位），升序。页号 → 页签文案见 <see cref="PageLabel"/>。</summary>
        private static List<int> CollectPages()
        {
            List<int> pages = new List<int>(4);
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null)
            {
                return pages;
            }
            GameHistoryData history = GameMain.history;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (!IsVisible(recipe, history))
                {
                    continue;
                }
                int page = recipe.GridIndex / 1000;
                if (!pages.Contains(page))
                {
                    pages.Add(page);
                }
            }
            pages.Sort();
            return pages;
        }

        private static bool IsVisible(RecipeProto recipe, GameHistoryData history)
        {
            if (recipe == null || recipe.GridIndex < 1101)
            {
                return false;
            }
            if ((byte)recipe.Type != (byte)_filterType)
            {
                return false;
            }
            if (history != null && !history.RecipeUnlocked(recipe.ID))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// 按**原格位**填一页（row = 百位-1，col = 末两位-1，8×14），保留空洞。
        /// 这是第 4 项的核心：选择器里的排列顺序与合成器完全一致，不再「挤满所有空格」。
        /// </summary>
        private static int FillPage(int page, uint[] indexArray, RecipeProto[] protoArray)
        {
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all == null)
            {
                return 0;
            }
            GameHistoryData history = GameMain.history;
            IconSet iconSet = GameMain.iconSet;
            int count = 0;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (!IsVisible(recipe, history))
                {
                    continue;
                }
                if (recipe.GridIndex / 1000 != page)
                {
                    continue;
                }
                int row = (recipe.GridIndex - page * 1000) / 100 - 1;
                int col = recipe.GridIndex % 100 - 1;
                if (row < 0 || row >= Rows || col < 0 || col >= Cols)
                {
                    continue;
                }
                int slot = row * Cols + col;
                if (slot < 0 || slot >= indexArray.Length || slot >= protoArray.Length)
                {
                    continue;
                }
                indexArray[slot] = ResolveIcon(recipe, iconSet);
                protoArray[slot] = recipe;
                count++;
            }
            return count;
        }

        /// <summary>页号 → 页签文案（与合成器页签同名）。</summary>
        private static string PageLabel(int page)
        {
            switch (page)
            {
                case 1:
                    return "物品";
                case 2:
                    return "建筑";
                case 3:
                    return "熔炼";
                case 4:
                    return "制造";
                default:
                    return "第 " + page + " 页";
            }
        }

        private static uint ResolveIcon(RecipeProto recipe, IconSet iconSet)
        {
            try
            {
                if (iconSet != null && iconSet.recipeIconIndex != null
                    && recipe.ID >= 0 && recipe.ID < iconSet.recipeIconIndex.Length)
                {
                    uint icon = iconSet.recipeIconIndex[recipe.ID];
                    if (icon != 0u)
                    {
                        return icon;
                    }
                }
                if (iconSet != null && iconSet.itemIconIndex != null && recipe.Results != null && recipe.Results.Length > 0)
                {
                    int itemId = recipe.Results[0];
                    if (itemId >= 0 && itemId < iconSet.itemIconIndex.Length)
                    {
                        return iconSet.itemIconIndex[itemId];
                    }
                }
            }
            catch
            {
            }
            return 0u;
        }

        private static void UpdateButtons(UIRecipePicker picker, int page)
        {
            try
            {
                bool many = _totalPages > 2;
                string label1;
                string label2;
                if (_totalPages <= 1)
                {
                    label1 = PageLabel(page);
                    label2 = PageLabel(page);
                }
                else if (!many)
                {
                    label1 = PageLabel(_pages[0]);
                    label2 = PageLabel(_pages[1]);
                }
                else
                {
                    label1 = "◀ 上一页";
                    label2 = "下一页 ▶";
                }

                if (picker.typeButton1 != null)
                {
                    picker.typeButton1.gameObject.SetActive(true);
                    SetButtonLabel(picker.typeButton1, label1);
                    picker.typeButton1.highlighted = (_totalPages <= 1) || (!many && _page == 1);
                    if (picker.typeButton1.button != null)
                    {
                        picker.typeButton1.button.interactable = _totalPages > 1;
                    }
                }
                if (picker.typeButton2 != null)
                {
                    bool show = _totalPages > 1;
                    picker.typeButton2.gameObject.SetActive(show);
                    if (show)
                    {
                        SetButtonLabel(picker.typeButton2, label2);
                        picker.typeButton2.highlighted = !many && _page == 2;
                        if (picker.typeButton2.button != null)
                        {
                            picker.typeButton2.button.interactable = true;
                        }
                    }
                }
                UpdatePageLabel(picker, page);
            }
            catch
            {
            }
        }

        /// <summary>把页签按钮上的文案换成本页名（合成器里它们是「物品/建筑」，这里是「熔炼」等）。</summary>
        private static void SetButtonLabel(UIButton button, string label)
        {
            if (button == null || string.IsNullOrEmpty(label))
            {
                return;
            }
            try
            {
                UnityEngine.UI.Text text = button.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (text == null)
                {
                    return;
                }
                if (text.text == label)
                {
                    return;
                }
                Component localizer = text.GetComponent("Localizer");
                if (localizer != null)
                {
                    UnityEngine.Object.Destroy(localizer);
                }
                text.text = label;
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------------
        // 「第 X/Y 页 · N 条」页码文本（仅在多页时出现，避免改变原版单页外观）
        // ------------------------------------------------------------------

        private static UnityEngine.UI.Text _pageLabel;
        private static GameObject _pageLabelGo;

        private static void UpdatePageLabel(UIRecipePicker picker, int page)
        {
            // ≤2 页时按钮上已经写着页名，不再叠一行页码；>2 页才显示「第 x/y 页」。
            if (_totalPages <= 2)
            {
                if (_pageLabelGo != null)
                {
                    _pageLabelGo.SetActive(false);
                }
                return;
            }
            if (_pageLabelGo == null)
            {
                if (picker == null || picker.iconImage == null)
                {
                    return;
                }
                try
                {
                    RectTransform iconRect = picker.iconImage.rectTransform;
                    _pageLabelGo = new GameObject("MechDawnPickerPageLabel", typeof(RectTransform));
                    RectTransform rect = (RectTransform)_pageLabelGo.transform;
                    rect.SetParent(iconRect, false);
                    rect.anchorMin = new Vector2(0f, 1f);
                    rect.anchorMax = new Vector2(0f, 1f);
                    rect.pivot = new Vector2(0f, 1f);
                    rect.sizeDelta = new Vector2(360f, 20f);
                    rect.anchoredPosition = new Vector2(2f, -(iconRect.rect.height + 4f));
                    UnityEngine.UI.Text text = _pageLabelGo.AddComponent<UnityEngine.UI.Text>();
                    text.font = FindFont(picker);
                    text.fontSize = 12;
                    text.alignment = TextAnchor.MiddleLeft;
                    text.color = new Color(1f, 0.92f, 0.72f, 1f);
                    text.raycastTarget = false;
                    text.horizontalOverflow = HorizontalWrapMode.Overflow;
                    text.verticalOverflow = VerticalWrapMode.Overflow;
                    _pageLabel = text;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogDebug("[配方选择器] 页码文本创建失败（不影响翻页）：" + ex.Message);
                    _pageLabelGo = null;
                    return;
                }
            }
            if (_pageLabelGo != null)
            {
                _pageLabelGo.SetActive(true);
            }
            if (_pageLabel != null)
            {
                _pageLabel.text = "第 " + _page + "/" + _totalPages + " 页 · " + PageLabel(page) + " · " + _totalRecipes + " 条";
            }
        }

        private static Font FindFont(UIRecipePicker picker)
        {
            try
            {
                UnityEngine.UI.Text text = picker.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (text != null && text.font != null)
                {
                    return text.font;
                }
                if (UIRoot.instance != null)
                {
                    text = UIRoot.instance.GetComponentInChildren<UnityEngine.UI.Text>(true);
                    if (text != null && text.font != null)
                    {
                        return text.font;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>诊断：dump 当前选择器接管状态与当前页配方（DevConsole `picker` 命令会调本方法）。</summary>
        internal static string Describe()
        {
            StringBuilder sb = new StringBuilder();
            ERecipeType filter = ERecipeType.None;
            try
            {
                UIRecipePicker picker = UIRoot.instance != null && UIRoot.instance.uiGame != null
                    ? UIRoot.instance.uiGame.recipePicker
                    : null;
                if (picker != null && FFilter != null)
                {
                    object value = FFilter.GetValue(picker);
                    if (value is ERecipeType)
                    {
                        filter = (ERecipeType)value;
                    }
                }
            }
            catch
            {
            }
            sb.AppendLine(string.Format("  [选择器接管] active={0} furnace={1} filter={2}({3}) 页={4}/{5} 本页配方={6} 条 页组=[{7}]",
                _active, FurnaceOwnsPicker, (int)filter, filter, _page, _totalPages, _totalRecipes, JoinPages()));
            if (!_active)
            {
                sb.AppendLine("  （未接管：filter==None 或 2713 元素熔炉，走原版/ElementFurnacePickerLayer）");
                return sb.ToString();
            }
            int page = _pages.Count > 0 ? _pages[_page - 1] : 1;
            sb.AppendLine("  当前页「" + PageLabel(page) + "」按原格位摆放（与合成器一致）：");
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            if (all != null)
            {
                GameHistoryData history = GameMain.history;
                for (int i = 0; i < all.Length; i++)
                {
                    RecipeProto recipe = all[i];
                    if (!IsVisible(recipe, history) || recipe.GridIndex / 1000 != page)
                    {
                        continue;
                    }
                    int row = (recipe.GridIndex - page * 1000) / 100 - 1;
                    int col = recipe.GridIndex % 100 - 1;
                    sb.AppendLine("    (" + row + "," + col + ") " + RecipePickerDiag.RecipeBrief(recipe));
                }
            }
            return sb.ToString();
        }

        private static string JoinPages()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _pages.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }
                sb.Append(_pages[i]).Append(':').Append(PageLabel(_pages[i]));
            }
            return sb.ToString();
        }

        private static void LogOnce(string message)
        {
            if (_lastLogFrame == UnityEngine.Time.frameCount)
            {
                return;
            }
            _lastLogFrame = UnityEngine.Time.frameCount;
            Plugin.Log.LogWarning(message);
        }
    }
}
