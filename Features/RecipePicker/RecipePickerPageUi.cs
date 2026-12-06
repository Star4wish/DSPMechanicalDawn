using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using DSPMechDawn.Features.Editor;
using UnityEngine;
using DSPMechDawn.Features.ElementFurnace;
using DSPMechDawn.Features.RecipeTabs;

namespace DSPMechDawn.Features.RecipePicker
{
    /// <summary>
    /// 机器配方选择器 `UIRecipePicker` 的页签化接管（0.5.0 §B，用户第 3 轮 #7/#8/#15）。
    ///
    /// 引擎事实（GameFull.cs:434878-435212）：
    /// - 只有 `typeButton1/typeButton2` 两个翻页按钮（data=1/2），`RefreshIcons` 先按 `filter == proto.Type`
    ///   等值过滤、再按 `GridIndex/1000 == currentType` 落格 —— 页签集合被硬编码成「物品/建筑两页」。
    ///
    /// 0.5.0 改为「页签集合由该机器可接受的配方类型决定」（从根源，不硬编码）：
    /// - 熔炉类（电弧熔炉/位面熔炉/负熵熔炉，filter=Smelt(1)）→ 单页签「熔炼」，内容 Type=1；
    /// - 元素熔炉 2713（Popup 原始 filter=20，被 `ElementFurnacePatches` 改写成 Smelt）→ 单页签「熔炼」，内容 Type∈{1,20}；
    /// - 化工厂/量子化工厂/原油精炼厂/分馏塔/微型粒子对撞机（filter 2/3/8/5）→ 单页签「化工」，内容为各自 Type；
    /// - 制造台 45/46/47/154（filter=Assemble(4)）→「物品」+「建筑」两个页签；
    /// - filter==None（分子装配枢纽 6007 等通用机，`UIRecipePicker.Popup(pos, cb, None)`）→ 全部 4 个页签；
    /// - 其它未知类型（如本 MOD 自定义建筑类型）→ 单页签「全部」，内容为该类型。
    ///
    /// UI 做法：隐藏原版两个按钮，用 `typeButton1` 克隆出 N 个页签按钮（等距摆放、复用原版图形），
    /// 多页时在页签右侧再克隆 ◀/▶ 与「第 X/Y 页」文本；单页时不显示翻页控件。
    /// 任何异常只降级为原版两页行为，不影响选择器打开。
    /// </summary>
    internal static class RecipePickerPageUi
    {
        internal const int CellCount = RecipeCategoryLayout.PageSize;

        private static readonly FieldInfo FFilter = AccessTools.Field(typeof(UIRecipePicker), "filter");
        private static readonly FieldInfo FCurrentType = AccessTools.Field(typeof(UIRecipePicker), "currentType");
        private static readonly FieldInfo FIndexArray = AccessTools.Field(typeof(UIRecipePicker), "indexArray");
        private static readonly FieldInfo FProtoArray = AccessTools.Field(typeof(UIRecipePicker), "protoArray");

        /// <summary>一个页签的定义。</summary>
        private sealed class TabSpec
        {
            internal RecipeCategory Category;
            /// <summary>限定 Type（null = 不限定，按 category 分类收集）。</summary>
            internal byte[] Types;

            internal TabSpec(RecipeCategory category, byte[] types)
            {
                Category = category;
                Types = types;
            }
        }

        private static bool _active;
        private static int _filterOriginal = -1;
        private static List<TabSpec> _tabs = new List<TabSpec>();
        private static int _tabIndex;
        private static int _subPage = 1;
        private static int _totalPages = 1;
        private static int _totalRecipes;
        private static bool _warnedMissingFields;
        private static int _lastLogFrame = -1;
        private static int _defaultedTab = -1;

        private static readonly List<GameObject> _created = new List<GameObject>();
        private static readonly List<UIButton> _tabButtons = new List<UIButton>();
        private static UIButton _prevButton;
        private static UIButton _nextButton;
        private static GameObject _pageLabelGo;
        private static UnityEngine.UI.Text _pageLabel;
        private static UIRecipePicker _window;

        /// <summary>v1.1 P3：配置应用后对已创建的机器选择器做一次幂等重刷。</summary>
        internal static void ReapplyLayout()
        {
            try
            {
                if (_window == null || _tabButtons.Count == 0)
                {
                    return;
                }
                string key = _filterOriginal >= 0 ? ((ERecipeType)_filterOriginal).ToString() : "None";
                EditorTabs.ApplyMachinePicker(_tabButtons, key);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[EditorTabs] 机器选择器页签重刷失败：" + ex.Message);
            }
        }

        internal static bool TakeoverActive { get { return _active; } }

        internal static int CurrentTab { get { return _tabIndex; } }

        internal static int CurrentSubPage { get { return _subPage; } }

        // ==================================================================
        // Harmony：Popup / _OnOpen / RefreshIcons / OnTypeButtonClick
        // ==================================================================

        /// <summary>
        /// Popup 前缀（Priority=300，早于 ElementFurnacePatches 的默认 400）：记录**原始** filter，
        /// 决定页签集合；20（元素熔炉）在这里能先看到，随后被熔炉补丁改写成 Smelt 也不影响我们的判定。
        /// </summary>
        [HarmonyPatch(typeof(UIRecipePicker), "Popup",
            new Type[] { typeof(Vector2), typeof(Action<RecipeProto>), typeof(ERecipeType) })]
        [HarmonyPriority(300)]
        internal static class PopupWithFilterPatch
        {
            [HarmonyPrefix]
            private static void Prefix(ref ERecipeType _filter)
            {
                try
                {
                    _filterOriginal = (byte)_filter;
                    _active = true;
                    _tabIndex = 0;
                    _subPage = 1;
                    _defaultedTab = -1;
                    Plugin.Log.LogInfo("[配方选择器] 打开：原始 filter=" + _filterOriginal + "（"
                        + FilterName(_filterOriginal) + "）→ 页签 "
                        + BuildTabs(_filterOriginal).Count + " 个");
                }
                catch (Exception ex)
                {
                    _active = false;
                    Plugin.Log.LogWarning("[配方选择器] Popup 前缀失败（回退原版）：" + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(UIRecipePicker), "Popup",
            new Type[] { typeof(Vector2), typeof(Action<RecipeProto>) })]
        internal static class PopupWithoutFilterPatch
        {
            [HarmonyPrefix]
            private static void Prefix()
            {
                // 2 参 Popup 的语义是 filter=None（6007 分子装配枢纽等通用机走这里）
                _filterOriginal = 0;
                _active = true;
                _tabIndex = 0;
                _subPage = 1;
                _defaultedTab = -1;
            }
        }

        /// <summary>`_OnOpen` 前缀：重建页签 → 选「第一个有内容的页签」→ 预渲染。</summary>
        [HarmonyPatch(typeof(UIRecipePicker), "_OnOpen")]
        internal static class OnOpenPatch
        {
            [HarmonyPrefix]
            private static void Prefix(UIRecipePicker __instance)
            {
                try
                {
                    if (!_active)
                    {
                        return;
                    }
                    _window = __instance;
                    _tabs = BuildTabs(_filterOriginal);
                    DestroyCreated();
                    BuildTabButtons(__instance);
                    _tabIndex = FindFirstNonEmptyTab(__instance);
                    _subPage = 1;
                    SetCurrentType(__instance, _tabIndex + 1);
                }
                catch (Exception ex)
                {
                    LogOnce("[配方选择器] _OnOpen 前缀异常（已隔离，回退原版）：" + ex);
                    _active = false;
                }
            }
        }

        /// <summary>`RefreshIcons` 前缀：接管渲染（不再走引擎的 Type 过滤 + GridIndex 页过滤）。</summary>
        [HarmonyPatch(typeof(UIRecipePicker), "RefreshIcons")]
        internal static class RefreshIconsPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(UIRecipePicker __instance)
            {
                if (!_active)
                {
                    return true;
                }
                try
                {
                    Render(__instance);
                    UpdateTabButtons();
                    return false;
                }
                catch (Exception ex)
                {
                    LogOnce("[配方选择器] RefreshIcons 接管失败，回退引擎实现：" + ex);
                    _active = false;
                    return true;
                }
            }
        }

        /// <summary>
        /// `OnTypeButtonClick` 前缀：接管期间引擎的 currentType 只是「第几个页签」（1 起），
        /// 原版两个按钮已隐藏，但 `_OnOpen` 会调用一次，这里统一按我们的页签重渲染。
        /// </summary>
        [HarmonyPatch(typeof(UIRecipePicker), "OnTypeButtonClick")]
        [HarmonyPriority(300)]
        internal static class TypeButtonClickPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(UIRecipePicker __instance, int type)
            {
                if (!_active)
                {
                    return true;
                }
                try
                {
                    int index = type - 1;
                    if (index >= 0 && index < _tabs.Count)
                    {
                        _tabIndex = index;
                    }
                    _subPage = 1;
                    SetCurrentType(__instance, _tabIndex + 1);
                    Render(__instance);
                    UpdateTabButtons();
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

        /// <summary>`_OnClose` 前缀：销毁自建页签控件并恢复原版两个按钮（避免其它路径使用选择器时按钮缺失）。</summary>
        [HarmonyPatch(typeof(UIRecipePicker), "_OnClose")]
        internal static class OnClosePatch
        {
            [HarmonyPrefix]
            private static void Prefix(UIRecipePicker __instance)
            {
                try
                {
                    DestroyCreated();
                    if (__instance != null)
                    {
                        if (__instance.typeButton1 != null)
                        {
                            __instance.typeButton1.gameObject.SetActive(true);
                        }
                        if (__instance.typeButton2 != null)
                        {
                            __instance.typeButton2.gameObject.SetActive(true);
                        }
                    }
                }
                catch
                {
                }
            }
        }

        // ==================================================================
        // 页签集合
        // ==================================================================

        private static List<TabSpec> BuildTabs(int filter)
        {
            List<TabSpec> tabs = new List<TabSpec>(4);
            if (filter == 20)
            {
                // 元素熔炉：与熔炉一致，但保留 Type=20 专属（§B #7）
                tabs.Add(new TabSpec(RecipeCategory.Smelt, new byte[] { 1, 20 }));
            }
            else if (filter == 1)
            {
                tabs.Add(new TabSpec(RecipeCategory.Smelt, new byte[] { 1 }));
            }
            else if (RecipeCategoryLayout.IsChemicalType((byte)filter))
            {
                tabs.Add(new TabSpec(RecipeCategory.Chemical, new byte[] { (byte)filter }));
            }
            else if (filter == 4)
            {
                tabs.Add(new TabSpec(RecipeCategory.Items, new byte[] { 4 }));
                tabs.Add(new TabSpec(RecipeCategory.Buildings, new byte[] { 4 }));
            }
            else if (filter == 0)
            {
                // 通用机（6007 分子装配枢纽）：全部 4 个页签
                tabs.Add(new TabSpec(RecipeCategory.Items, null));
                tabs.Add(new TabSpec(RecipeCategory.Buildings, null));
                tabs.Add(new TabSpec(RecipeCategory.Smelt, null));
                tabs.Add(new TabSpec(RecipeCategory.Chemical, null));
            }
            else
            {
                tabs.Add(new TabSpec(RecipeCategory.All, new byte[] { (byte)filter }));
            }
            return tabs;
        }

        internal static string FilterName(int filter)
        {
            switch (filter)
            {
                case 0: return "None/通用";
                case 1: return "Smelt/熔炉类";
                case 2: return "Chemical/化工";
                case 3: return "Refine/精炼";
                case 4: return "Assemble/制造台";
                case 5: return "Particle/对撞机";
                case 8: return "Fractionate/分馏";
                case 20: return "元素熔炉专属";
                default: return "Type" + filter;
            }
        }

        private static string TabLabel(TabSpec tab)
        {
            if (tab.Category == RecipeCategory.All)
            {
                return RecipeCategoryLayout.Label(RecipeCategory.All);
            }
            return RecipeCategoryLayout.Label(tab.Category);
        }

        /// <summary>〔0.8.5 恢复 GridIndex〕页签内按 GridIndex 精确落格；All 页签按 1..4 页。</summary>
        private static List<List<RecipeProto>> BuildPagesForTab(TabSpec tab, bool instant)
        {
            return RecipeCategoryLayout.BuildGridPagesForPicker(tab.Category, tab.Types, instant);
        }
        private static int CountTabRecipes(List<List<RecipeProto>> pages)
        {
            int n = 0;
            for (int i = 0; i < pages.Count; i++)
            {
                n += RecipeCategoryLayout.CountNonEmpty(pages[i]);
            }
            return n;
        }

        /// <summary>页签默认打开“内容最多”的 GridIndex 页，避免第一页只有 1 条时看起来像空页。</summary>
        private static int FindRichestPage(List<List<RecipeProto>> pages)
        {
            int best = 0;
            int bestCount = -1;
            for (int i = 0; i < pages.Count; i++)
            {
                int n = RecipeCategoryLayout.CountNonEmpty(pages[i]);
                if (n > bestCount)
                {
                    bestCount = n;
                    best = i;
                }
            }
            return best + 1;
        }

        private static string FirstRecipeText(List<List<RecipeProto>> pages)
        {
            for (int pi = 0; pi < pages.Count; pi++)
            {
                List<RecipeProto> page = pages[pi];
                for (int i = 0; i < page.Count; i++)
                {
                    if (page[i] != null)
                    {
                        return RecipeTabUi.Brief(page[i]);
                    }
                }
            }
            return "-";
        }

        private static int FindFirstNonEmptyTab(UIRecipePicker picker)
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (CountTabRecipes(BuildPagesForTab(_tabs[i], false)) > 0)
                {
                    return i;
                }
            }
            return 0;
        }

        // ==================================================================
        // 渲染
        // ==================================================================

        private static void Render(UIRecipePicker picker)        {
            if (picker == null || _tabs.Count == 0)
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

            if (_tabIndex < 0 || _tabIndex >= _tabs.Count)
            {
                _tabIndex = 0;
            }
            TabSpec tab = _tabs[_tabIndex];
            // 选择器与原版一致：只显示**已解锁**配方（沙盒「即时物品」开关只影响合成器，不影响机器选择器）
            List<List<RecipeProto>> pages = BuildPagesForTab(tab, false);
            _totalRecipes = CountTabRecipes(pages);
            _totalPages = RecipeCategoryLayout.PageCount(pages);
            if (_defaultedTab != _tabIndex)
            {
                _defaultedTab = _tabIndex;
                _subPage = FindRichestPage(pages);
            }
            if (_subPage < 1)
            {
                _subPage = 1;
            }
            if (_subPage > _totalPages)
            {
                _subPage = _totalPages;
            }
            // 列布局：页数据已按 row*14+col 排好（null=空槽）
            List<RecipeProto> pageData = pages[_subPage - 1];
            IconSet iconSet = GameMain.iconSet;
            int limit = Math.Min(pageData.Count, Math.Min(CellCount, Math.Min(indexArray.Length, protoArray.Length)));
            for (int slot = 0; slot < limit; slot++)
            {
                RecipeProto recipe = pageData[slot];
                if (recipe == null)
                {
                    continue;
                }
                indexArray[slot] = ResolveIcon(recipe, iconSet);
                protoArray[slot] = recipe;
            }
            UpdatePageControls(picker);
        }

        private static uint ResolveIcon(RecipeProto recipe, IconSet iconSet)
        {
            try
            {
                if (iconSet != null && iconSet.recipeIconIndex != null
                    && recipe.ID >= 0 && recipe.ID < iconSet.recipeIconIndex.Length
                    && iconSet.recipeIconIndex[recipe.ID] != 0u)
                {
                    return iconSet.recipeIconIndex[recipe.ID];
                }
                if (iconSet != null && iconSet.itemIconIndex != null
                    && recipe.Results != null && recipe.Results.Length > 0)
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

        // ==================================================================
        // 页签/翻页 UI 构建
        // ==================================================================

        private static void DestroyCreated()
        {
            for (int i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                {
                    UnityEngine.Object.Destroy(_created[i]);
                }
            }
            _created.Clear();
            _tabButtons.Clear();
            _prevButton = null;
            _nextButton = null;
            _pageLabelGo = null;
            _pageLabel = null;
        }

        private static void BuildTabButtons(UIRecipePicker picker)
        {
            if (picker.typeButton1 == null || picker.typeButton2 == null)
            {
                WarnOnce("[配方选择器] 缺少 typeButton1/typeButton2 模板，无法生成页签（回退原版两页）。");
                _active = false;
                return;
            }
            Vector3 delta = picker.typeButton2.transform.localPosition - picker.typeButton1.transform.localPosition;
            Sprite itemsIcon = GetButtonIcon(picker.typeButton1);
            Sprite buildingsIcon = GetButtonIcon(picker.typeButton2);

            // 隐藏原版两个页签（改为我们自己的页签行）
            picker.typeButton1.gameObject.SetActive(false);
            picker.typeButton2.gameObject.SetActive(false);

            for (int i = 0; i < _tabs.Count; i++)
            {
                TabSpec tab = _tabs[i];
                GameObject clone = UnityEngine.Object.Instantiate(picker.typeButton1.gameObject,
                    picker.typeButton1.transform.parent);
                clone.name = "MechDawnPickerTab" + i;
                clone.SetActive(true);
                clone.transform.localPosition = picker.typeButton1.transform.localPosition + delta * i;
                UIButton button = clone.GetComponent<UIButton>();
                if (button == null)
                {
                    UnityEngine.Object.Destroy(clone);
                    continue;
                }
                int captured = i;
                button.data = i + 1;
                button.onClick += delegate(int _) { OnTabClicked(captured); };
                RecipeTabUi.SetTabText(button, TabLabel(tab));
                Sprite icon = tab.Category == RecipeCategory.Buildings ? buildingsIcon
                    : tab.Category == RecipeCategory.Items ? itemsIcon
                    : RecipeCategoryLayout.Icon(tab.Category);
                RecipeTabUi.SetTabIcon(button, icon);
                button.highlighted = false;
                if (button.button != null)
                {
                    button.button.interactable = true;
                }
                _created.Add(clone);
                _tabButtons.Add(button);
            }

            // 翻页箭头 + 页码（多页时显示）
            _prevButton = CreateArrow(picker, "MechDawnPickerPrev", "◀", delta, _tabs.Count, -1);
            _nextButton = CreateArrow(picker, "MechDawnPickerNext", "▶", delta, _tabs.Count + 1, 1);
            CreatePageLabel(picker, delta, _tabs.Count + 2);

            // v1.1 P3：编辑器按机器配置页签名/图标/可见
            string key = _filterOriginal >= 0 ? ((ERecipeType)_filterOriginal).ToString() : "None";
            EditorTabs.ApplyMachinePicker(_tabButtons, key);
        }

        private static void OnTabClicked(int index)
        {
            try
            {
                UIRecipePicker picker = _window;
                if (picker == null || index < 0 || index >= _tabs.Count)
                {
                    return;
                }
                _tabIndex = index;
                _subPage = 1;
                SetCurrentType(picker, _tabIndex + 1);
                Render(picker);
                UpdateTabButtons();
            }
            catch (Exception ex)
            {
                LogOnce("[配方选择器] 切换页签失败：" + ex);
            }
        }

        private static UIButton CreateArrow(UIRecipePicker picker, string name, string text, Vector3 delta, int step, int direction)
        {
            GameObject clone = UnityEngine.Object.Instantiate(picker.typeButton1.gameObject, picker.typeButton1.transform.parent);
            clone.name = name;
            clone.SetActive(true);
            clone.transform.localPosition = picker.typeButton1.transform.localPosition + delta * step;
            UIButton button = clone.GetComponent<UIButton>();
            if (button == null)
            {
                UnityEngine.Object.Destroy(clone);
                return null;
            }
            HideIcon(button);
            button.data = 0;
            RecipeTabUi.SetTabText(button, text);
            button.onClick += delegate(int _) { ShiftSubPage(direction); };
            button.highlighted = false;
            _created.Add(clone);
            return button;
        }

        private static void ShiftSubPage(int delta)
        {
            try
            {
                _subPage = Mathf.Clamp(_subPage + delta, 1, Mathf.Max(1, _totalPages));
                if (_window != null)
                {
                    Render(_window);
                    UpdateTabButtons();
                }
            }
            catch (Exception ex)
            {
                LogOnce("[配方选择器] 翻页失败：" + ex);
            }
        }

        private static void CreatePageLabel(UIRecipePicker picker, Vector3 delta, int step)
        {
            try
            {
                GameObject go = new GameObject("MechDawnPickerPageLabel", typeof(RectTransform));
                RectTransform rect = (RectTransform)go.transform;
                rect.SetParent(picker.typeButton1.transform.parent, false);
                rect.localPosition = picker.typeButton1.transform.localPosition + delta * step;
                rect.sizeDelta = new Vector2(140f, 34f);
                UnityEngine.UI.Text text = go.AddComponent<UnityEngine.UI.Text>();
                text.font = FindFont(picker);
                text.fontSize = 13;
                text.alignment = TextAnchor.MiddleCenter;
                text.color = new Color(0.86f, 0.9f, 0.98f, 1f);
                text.raycastTarget = false;
                text.horizontalOverflow = HorizontalWrapMode.Overflow;
                text.verticalOverflow = VerticalWrapMode.Overflow;
                _pageLabelGo = go;
                _pageLabel = text;
                _created.Add(go);
                go.SetActive(false);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[配方选择器] 页码文本创建失败（不影响翻页）：" + ex.Message);
            }
        }

        private static void UpdatePageControls(UIRecipePicker picker)
        {
            bool show = _totalPages > 1 && _prevButton != null && _nextButton != null;
            if (_prevButton != null)
            {
                _prevButton.gameObject.SetActive(show);
                if (_prevButton.button != null)
                {
                    _prevButton.button.interactable = _subPage > 1;
                }
            }
            if (_nextButton != null)
            {
                _nextButton.gameObject.SetActive(show);
                if (_nextButton.button != null)
                {
                    _nextButton.button.interactable = _subPage < _totalPages;
                }
            }
            if (_pageLabelGo != null)
            {
                _pageLabelGo.SetActive(show);
            }
            if (show && _pageLabel != null)
            {
                _pageLabel.text = RecipeCategoryLayout.PageText(_subPage, _totalPages, _totalRecipes);
            }
        }

        private static void UpdateTabButtons()
        {
            for (int i = 0; i < _tabButtons.Count; i++)
            {
                UIButton button = _tabButtons[i];
                if (button == null)
                {
                    continue;
                }
                bool selected = i == _tabIndex;
                button.highlighted = selected;
                if (button.button != null)
                {
                    button.button.interactable = !selected;
                }
            }
        }

        private static Sprite GetButtonIcon(UIButton button)
        {
            try
            {
                if (button != null && button.transitions != null && button.transitions.Length > 1)
                {
                    UnityEngine.UI.Image image = button.transitions[1].target as UnityEngine.UI.Image;
                    if (image != null)
                    {
                        return image.sprite;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static void HideIcon(UIButton button)
        {
            try
            {
                if (button.transitions != null && button.transitions.Length > 1 && button.transitions[1].target != null)
                {
                    button.transitions[1].target.gameObject.SetActive(false);
                }
            }
            catch
            {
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
            }
            catch
            {
            }
            return null;
        }

        private static void SetCurrentType(UIRecipePicker picker, int value)
        {
            try
            {
                if (FCurrentType != null && picker != null)
                {
                    FCurrentType.SetValue(picker, value);
                }
            }
            catch
            {
            }
        }

        private static int GetFilter(UIRecipePicker picker)
        {
            try
            {
                if (FFilter != null && picker != null)
                {
                    object value = FFilter.GetValue(picker);
                    if (value is ERecipeType)
                    {
                        return (byte)(ERecipeType)value;
                    }
                }
            }
            catch
            {
            }
            return -1;
        }

        // ==================================================================
        // 诊断命令入口（DevConsole `picker` / `pickertab` / `pickerpage` / `machinepicker`）
        // ==================================================================

        internal static string Describe()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format("  [选择器页签] active={0} 原始filter={1}({2}) 页签 {3} 个 当前第 {4} 个「{5}」 页内页 {6}/{7} 配方 {8} 条",
                _active, _filterOriginal, FilterName(_filterOriginal), _tabs.Count,
                _tabIndex + 1, _tabs.Count > 0 && _tabIndex >= 0 && _tabIndex < _tabs.Count ? TabLabel(_tabs[_tabIndex]) : "-",
                _subPage, _totalPages, _totalRecipes));
            if (!_active)
            {
                sb.AppendLine("  （未接管：字段缺失或已回退原版）");
                return sb.ToString();
            }
            for (int i = 0; i < _tabs.Count; i++)
            {
                List<List<RecipeProto>> pages = BuildPagesForTab(_tabs[i], false);
                int count = CountTabRecipes(pages);
                string first = FirstRecipeText(pages);
                sb.AppendLine(string.Format("    页签{0}「{1}」类型={2} 配方={3} 页数={4} 首条={5}",
                    i + 1, TabLabel(_tabs[i]), TypesText(_tabs[i]), count,
                    RecipeCategoryLayout.PageCount(pages), first));
            }
            UIRecipePicker picker = UIRoot.instance != null && UIRoot.instance.uiGame != null
                ? UIRoot.instance.uiGame.recipePicker : null;
            if (picker != null)
            {
                RecipeProto[] protoArray = FProtoArray != null ? FProtoArray.GetValue(picker) as RecipeProto[] : null;
                uint[] indexArray = FIndexArray != null ? FIndexArray.GetValue(picker) as uint[] : null;
                int nonEmpty = 0;
                if (protoArray != null && indexArray != null)
                {
                    for (int i = 0; i < protoArray.Length && i < indexArray.Length; i++)
                    {
                        if (protoArray[i] != null && indexArray[i] != 0u)
                        {
                            nonEmpty++;
                        }
                    }
                }
                sb.AppendLine("  UIRecipePicker: active=" + picker.active + " inited=" + picker.inited
                    + " filter=" + GetFilter(picker) + " currentType=" + GetCurrentType(picker)
                    + " 当前页非空格=" + nonEmpty);
            }
            return sb.ToString();
        }

        private static string TypesText(TabSpec tab)
        {
            if (tab.Types == null)
            {
                return "全部";
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < tab.Types.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append('/');
                }
                sb.Append(tab.Types[i]);
            }
            return sb.ToString();
        }

        private static int GetCurrentType(UIRecipePicker picker)
        {
            try
            {
                if (FCurrentType != null && picker != null)
                {
                    object v = FCurrentType.GetValue(picker);
                    if (v is int)
                    {
                        return (int)v;
                    }
                }
            }
            catch
            {
            }
            return -1;
        }

        /// <summary>DevConsole `pickertab`：切到第 n 个页签（1 起）。</summary>
        internal static string SelectTab(int tabNumber)
        {
            if (!_active || _tabs.Count == 0)
            {
                return "  选择器未接管或未打开（先 pickeropen <filter>）";
            }
            int index = tabNumber - 1;
            if (index < 0 || index >= _tabs.Count)
            {
                return "  用法：pickertab 1.." + _tabs.Count;
            }
            _tabIndex = index;
            _subPage = 1;
            if (_window != null)
            {
                SetCurrentType(_window, _tabIndex + 1);
                Render(_window);
                UpdateTabButtons();
            }
            return string.Format("  已切到页签 {0}「{1}」：配方 {2} 条 / {3} 页",
                tabNumber, TabLabel(_tabs[index]), _totalRecipes, _totalPages);
        }

        /// <summary>DevConsole `pickerpage`：当前页签翻到第 n 页内页（1 起）。</summary>
        internal static string SelectSubPage(int subPage)
        {
            if (!_active || _window == null)
            {
                return "  选择器未接管或未打开（先 pickeropen <filter>）";
            }
            _subPage = Mathf.Clamp(subPage, 1, Mathf.Max(1, _totalPages));
            Render(_window);
            UpdateTabButtons();
            return string.Format("  页签「{0}」已翻到第 {1}/{2} 页（共 {3} 条）",
                _tabs.Count > _tabIndex ? TabLabel(_tabs[_tabIndex]) : "-", _subPage, _totalPages, _totalRecipes);
        }

        /// <summary>
        /// DevConsole `machinepicker`：遍历代表性机器，打印「机器 → 页签数组 → 每页签配方数/首条」。
        /// 纯文本、只读（不改 UI 状态，不打开选择器），可以在任意时刻调用。
        /// </summary>
        internal static string DumpMachines()
        {
            int[] machines = new int[] { 56, 116, 155, 2713, 22, 124, 15, 110, 39, 45, 46, 47, 154, 6007, 2705 };
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("===== 机器选择器页签 dump " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            sb.AppendLine("（机器 ID → 实际 filter → 页签集合 → 每页签配方数/首条；6007 由 hub 以 filter=None 打开）");
            for (int i = 0; i < machines.Length; i++)
            {
                int id = machines[i];
                string machineName = ResolveMachineName(id);
                int filter = ResolveMachineFilter(id, out bool isGeneric);
                if (id == 6007)
                {
                    filter = 0;   // DSP-MolecularHub 固定以 Popup(..., None) 打开
                    isGeneric = true;
                }
                List<TabSpec> tabs = BuildTabs(filter);
                sb.AppendLine();
                sb.AppendLine(string.Format("机器 {0}（{1}）→ filter={2}({3}){4} → {5} 个页签",
                    id, machineName, filter, FilterName(filter), isGeneric ? " [通用机]" : string.Empty, tabs.Count));
                for (int t = 0; t < tabs.Count; t++)
                {
                    List<List<RecipeProto>> pages = BuildPagesForTab(tabs[t], false);
                    int count = CountTabRecipes(pages);
                    string first = FirstRecipeText(pages);
                    sb.AppendLine(string.Format("    页签{0}「{1}」类型={2} 配方={3} 页数={4} 首条={5}",
                        t + 1, TabLabel(tabs[t]), TypesText(tabs[t]), count,
                        RecipeCategoryLayout.PageCount(pages), first));
                }
            }
            return sb.ToString();
        }

        private static string ResolveMachineName(int id)
        {
            try
            {
                ItemProto item = LDB.items != null ? LDB.items.Select(id) : null;
                if (item != null)
                {
                    return item.Name.Translate();
                }
                RecipeProto recipe = LDB.recipes != null ? LDB.recipes.Select(id) : null;
                if (recipe != null)
                {
                    string rn = recipe.Name.Translate();
                    if (recipe.Results != null && recipe.Results.Length > 0)
                    {
                        ItemProto product = LDB.items.Select(recipe.Results[0]);
                        if (product != null)
                        {
                            return rn + "→" + product.Name.Translate();
                        }
                    }
                    return rn;
                }
            }
            catch
            {
            }
            return "未找到（可能已删除）";
        }

        private static int ResolveMachineFilter(int id, out bool isGeneric)
        {
            isGeneric = false;
            try
            {
                ItemProto item = LDB.items != null ? LDB.items.Select(id) : null;
                if (item == null)
                {
                    RecipeProto recipe = LDB.recipes != null ? LDB.recipes.Select(id) : null;
                    if (recipe != null && recipe.Results != null && recipe.Results.Length > 0)
                    {
                        item = LDB.items.Select(recipe.Results[0]);
                    }
                }
                if (item != null)
                {
                    PrefabDesc desc = item.prefabDesc;
                    if (desc != null && desc.isAssembler)
                    {
                        return (byte)desc.assemblerRecipeType;
                    }
                }
            }
            catch
            {
            }
            isGeneric = true;
            return 0;
        }

        private static void WarnOnce(string message)
        {
            if (_warnedMissingFields)
            {
                return;
            }
            _warnedMissingFields = true;
            Plugin.Log.LogWarning(message);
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


