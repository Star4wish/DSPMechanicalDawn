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
    /// 机器配方选择器 `UIRecipePicker` 的页签化接管。
    ///
    /// 用户口径（issue#2）：**页签 = GridIndex 千位**（1xxx 物品 / 2xxx 建筑 / 3xxx 熔炼 / 4xxx 化工），
    /// 机器配方选择器**不得再有页内分页**；某配方若因 GridIndex 落错页导致机器选不到，应改数据（GridIndex），
    /// 而不是加页内分页。
    ///
    /// 引擎事实（GameFull.cs:434878-435212）：原版只有 `typeButton1/typeButton2` 两个翻页按钮（data=1/2），
    /// `RefreshIcons` 先按 `filter == proto.Type` 等值过滤、再按 `GridIndex/1000 == currentType` 落格 ——
    /// 页签集合被硬编码成「物品/建筑两页」。
    ///
    /// 本文件做法（task-17）：
    /// - 隐藏原版两个按钮，用 `typeButton1` 克隆出 N 个页签按钮；**页签 = GridIndex 页 1..4 中，该机器有可接受配方的页**；
    /// - 标签沿用 物品/建筑/熔炼/化工（由页号决定，见 <see cref="RecipeCategoryLayout.CategoryOfPage"/>）；
    /// - 页内容 = 该 GridIndex 页全部配方中机器可接受的那些，严格按 `gridIndex%1000` 落 14×8，
    ///   碰撞/越界 fallback 到同页空格（与合成器 `BuildGridPages` 规则一致）；
    /// - **无子页**：不再显示 ◀/▶ 与「第 X/Y 页」，`_subPage` 恒 1，页签切换即 GridIndex 页切换；
    /// - 保留：元素熔炉 2713 特殊（Popup 原始 filter=20 → 接受 Type ∈ {1,20}）、未知 filter 兜底
    ///   （按该 Type 实际存在的页建页签）、异常时降级回原版两页行为（`_active=false`，引擎自行渲染）。
    ///
    /// 机器 filter → 可接受 Type：
    /// - 熔炉类 filter=Smelt(1) → Type 1；
    /// - 元素熔炉 2713 原始 filter=20 → Type ∈ {1,20}；
    /// - 化工类 filter ∈ {Chemical(2), Refine(3), Particle(5), Fractionate(8)} → 对应 Type；
    /// - 制造台 45/46/47/154 filter=Assemble(4) → Type 4（配方分散在 GridIndex 页 1/2，各成页签）；
    /// - filter=None(0)（6007 分子装配枢纽等通用机）→ 全部可显示配方（排除 Exchange/PhotonStore/Research）。
    /// </summary>
    internal static class RecipePickerPageUi
    {
        internal const int CellCount = RecipeCategoryLayout.PageSize;

        /// <summary>页签最大数量（GridIndex 页 1..4）。</summary>
        private const int MaxTabs = 4;

        private static readonly FieldInfo FFilter = AccessTools.Field(typeof(UIRecipePicker), "filter");
        private static readonly FieldInfo FCurrentType = AccessTools.Field(typeof(UIRecipePicker), "currentType");
        private static readonly FieldInfo FIndexArray = AccessTools.Field(typeof(UIRecipePicker), "indexArray");
        private static readonly FieldInfo FProtoArray = AccessTools.Field(typeof(UIRecipePicker), "protoArray");

        /// <summary>一个页签 = 一个 GridIndex 页。</summary>
        private sealed class TabSpec
        {
            /// <summary>GridIndex 千位（1..4）。</summary>
            internal int Page;
            /// <summary>机器可接受的 Type 集合；null = 通用机（全部可显示配方）。</summary>
            internal byte[] Types;
            /// <summary>页号对应的类别（仅用于标签/图标）。</summary>
            internal RecipeCategory Category;

            internal TabSpec(int page, byte[] types)
            {
                Page = page;
                Types = types;
                Category = RecipeCategoryLayout.CategoryOfPage(page);
            }
        }

        private static bool _active;
        private static int _filterOriginal = -1;
        private static List<TabSpec> _tabs = new List<TabSpec>();
        private static int _tabIndex;
        private static int _totalRecipes;
        private static int _totalAccepted;
        private static int _warnedMissingFields;
        private static int _lastLogFrame = -1;

        private static readonly List<GameObject> _created = new List<GameObject>();
        private static readonly List<UIButton> _tabButtons = new List<UIButton>();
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

        /// <summary>子分页已移除（页签 = GridIndex 页），恒为 1，保留只为兼容旧诊断代码。</summary>
        internal static int CurrentSubPage { get { return 1; } }

        // ==================================================================
        // Harmony：Popup / _OnOpen / RefreshIcons / OnTypeButtonClick / _OnClose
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
                    List<TabSpec> tabs = BuildTabs(_filterOriginal);
                    Plugin.Log.LogInfo("[配方选择器] 打开：原始 filter=" + _filterOriginal + "（"
                        + FilterName(_filterOriginal) + "）→ 页签 " + tabs.Count + " 个"
                        + TabsBrief(tabs));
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
            }
        }

        /// <summary>`_OnOpen` 前缀：重建页签 → 选第一个有内容的页签（页签构建时已保证有内容）→ 预渲染。</summary>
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
                    if (_tabs.Count == 0)
                    {
                        // 该机器没有任何可接受配方（或 LDB 未就绪）：降级回原版行为，不接管渲染。
                        Plugin.Log.LogWarning("[配方选择器] filter=" + _filterOriginal + " 没有可接受配方/页签，降级回原版两页行为");
                        _active = false;
                        return;
                    }
                    BuildTabButtons(__instance);
                    _tabIndex = FindFirstNonEmptyTab(__instance);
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
        // 页签集合（GridIndex 页 1..4）
        // ==================================================================

        /// <summary>机器 filter → 可接受 Type 集合；null = 通用机（全部可显示配方）。</summary>
        private static byte[] AcceptableTypes(int filter)
        {
            if (filter == 0)
            {
                return null;
            }
            if (filter == 20)
            {
                // 元素熔炉：与熔炉一致，但保留 Type=20 专属（§B #7）
                return new byte[] { 1, 20 };
            }
            return new byte[] { (byte)filter };
        }

        /// <summary>
        /// 页签 = GridIndex 千位 1..4 中「该页存在该机器可接受且已解锁配方」的页；
        /// 制造台 4：配方分散在页 1/2 → 「物品」「建筑」两个页签；不会再出现页内分页。
        /// </summary>
        private static List<TabSpec> BuildTabs(int filter)
        {
            List<TabSpec> tabs = new List<TabSpec>(MaxTabs);
            byte[] types = AcceptableTypes(filter);
            try
            {
                for (int page = 1; page <= MaxTabs; page++)
                {
                    RecipeCategoryLayout.PickerPage pageData = RecipeCategoryLayout.BuildPickerPage(page, types, false);
                    if (pageData.Accepted <= 0)
                    {
                        continue;
                    }
                    tabs.Add(new TabSpec(page, types));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[配方选择器] 构建页签失败（filter=" + filter + "）：" + ex.Message);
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
            return RecipeCategoryLayout.Label(tab.Category);
        }

        private static string TabsBrief(List<TabSpec> tabs)
        {
            if (tabs == null || tabs.Count == 0)
            {
                return "（无）";
            }
            StringBuilder sb = new StringBuilder("：");
            for (int i = 0; i < tabs.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(" / ");
                }
                sb.Append("页").Append(tabs[i].Page).Append("「").Append(TabLabel(tabs[i])).Append("」");
            }
            return sb.ToString();
        }

        private static int FindFirstNonEmptyTab(UIRecipePicker picker)
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (RecipeCategoryLayout.BuildPickerPage(_tabs[i].Page, _tabs[i].Types, false).Accepted > 0)
                {
                    return i;
                }
            }
            return 0;
        }

        // ==================================================================
        // 渲染（单页，无页内分页）
        // ==================================================================

        private static void Render(UIRecipePicker picker)
        {
            if (picker == null || _tabs.Count == 0)
            {
                return;
            }
            uint[] indexArray = FIndexArray != null ? FIndexArray.GetValue(picker) as uint[] : null;
            RecipeProto[] protoArray = FProtoArray != null ? FProtoArray.GetValue(picker) as RecipeProto[] : null;
            if (indexArray == null || protoArray == null)
            {
                if (_warnedMissingFields == 0)
                {
                    _warnedMissingFields = 1;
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
            RecipeCategoryLayout.PickerPage page = RecipeCategoryLayout.BuildPickerPage(tab.Page, tab.Types, false);
            _totalRecipes = page.Placed;
            _totalAccepted = page.Accepted;

            IconSet iconSet = GameMain.iconSet;
            int limit = Math.Min(page.Slots.Count, Math.Min(CellCount, Math.Min(indexArray.Length, protoArray.Length)));
            for (int slot = 0; slot < limit; slot++)
            {
                RecipeProto recipe = page.Slots[slot];
                if (recipe == null)
                {
                    continue;
                }
                indexArray[slot] = ResolveIcon(recipe, iconSet);
                protoArray[slot] = recipe;
            }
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
        // 页签 UI 构建（只有页签，无翻页箭头/页码）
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

            // v1.1 P3：编辑器按机器配置页签名/图标/可见（默认无配置 → 不改变）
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
                SetCurrentType(picker, _tabIndex + 1);
                Render(picker);
                UpdateTabButtons();
            }
            catch (Exception ex)
            {
                LogOnce("[配方选择器] 切换页签失败：" + ex);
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
        // 诊断命令入口（DevConsole）
        //   picker / pickertab / pickerpage(已废弃) / machinepicker 为既有命令；
        //   pickerplan <filter> 由 Lead 接到本文件的 DumpPlan。
        // ==================================================================

        internal static string Describe()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format("  [选择器页签] active={0} 原始filter={1}({2}) 页签 {3} 个 当前第 {4} 个「{5}」 当前页配方 {6} 条（可接受 {7}）子页=无",
                _active, _filterOriginal, FilterName(_filterOriginal), _tabs.Count,
                _tabIndex + 1, _tabs.Count > 0 && _tabIndex >= 0 && _tabIndex < _tabs.Count ? TabLabel(_tabs[_tabIndex]) : "-",
                _totalRecipes, _totalAccepted));
            if (!_active)
            {
                sb.AppendLine("  （未接管：字段缺失或已回退原版；页签规则=GridIndex 页 1..4）");
                return sb.ToString();
            }
            for (int i = 0; i < _tabs.Count; i++)
            {
                RecipeCategoryLayout.PickerPage data = RecipeCategoryLayout.BuildPickerPage(_tabs[i].Page, _tabs[i].Types, false);
                sb.AppendLine(string.Format("    页签{0}「{1}」页号={2} 类型={3} 可接受配方={4} 落格={5} 首条={6}",
                    i + 1, TabLabel(_tabs[i]), _tabs[i].Page, TypesText(_tabs[i]), data.Accepted, data.Placed,
                    FirstRecipeText(data.Slots)));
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
                return "全部可显示";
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

        private static string FirstRecipeText(List<RecipeProto> slots)
        {
            if (slots == null)
            {
                return "-";
            }
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] != null)
                {
                    return RecipeTabUi.Brief(slots[i]);
                }
            }
            return "-";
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

        /// <summary>
        /// 〔task-17〕DevConsole `pickerplan &lt;filter&gt;`：离线打印某机器 filter 的页签规划
        /// （页签 = GridIndex 千位；无子页），用于验收页签数量与落格。
        /// 纯只读，不改 UI 状态、不打开选择器。
        /// </summary>
        internal static string DumpPlan(int filter)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("===== pickerplan filter=" + filter + "（" + FilterName(filter) + "） =====");
            byte[] types = AcceptableTypes(filter);
            sb.AppendLine("接受类型: " + (types == null
                ? "全部可显示配方（排除 Exchange/PhotonStore/Research）"
                : TypesTextOf(types)));
            sb.AppendLine("页签规则: GridIndex 千位 1=物品 2=建筑 3=熔炼 4=化工；页签即 GridIndex 页，子页=无");
            if (LDB.recipes == null || LDB.recipes.dataArray == null)
            {
                sb.AppendLine("  LDB.recipes 未就绪，无法统计（菜单/加载阶段不可用，进游戏后再试）");
                return sb.ToString();
            }
            int tabCount = 0;
            for (int page = 1; page <= MaxTabs; page++)
            {
                RecipeCategoryLayout.PickerPage data = RecipeCategoryLayout.BuildPickerPage(page, types, false);
                string label = RecipeCategoryLayout.Label(RecipeCategoryLayout.CategoryOfPage(page));
                if (data.Accepted <= 0)
                {
                    sb.AppendLine(string.Format("  页{0}「{1}」：该页无可接受配方 → 不建页签（可接受={2} 落格={3}）",
                        page, label, data.Accepted, data.Placed));
                    continue;
                }
                tabCount++;
                sb.AppendLine(string.Format("  页签{0} 页号={1} 标签={2} 可接受配方={3} 落格={4} 首条={5}",
                    tabCount, page, label, data.Accepted, data.Placed, FirstRecipeText(data.Slots)));
            }
            sb.AppendLine(string.Format("页签合计: {0} 个（无子页/无「第 X/Y 页」控件）", tabCount));
            // 若选择器正打开且 filter 相同，补运行态
            if (_active && _filterOriginal == filter)
            {
                sb.AppendLine(string.Format("运行态: 当前页签 {0}/{1} 当前位置页号={2} 当前页落格={3}",
                    _tabIndex + 1, _tabs.Count,
                    _tabIndex >= 0 && _tabIndex < _tabs.Count ? _tabs[_tabIndex].Page : -1, _totalRecipes));
            }
            return sb.ToString();
        }

        private static string TypesTextOf(byte[] types)
        {
            if (types == null)
            {
                return "全部";
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < types.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append('/');
                }
                sb.Append(types[i]);
            }
            return sb.ToString();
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
            if (_window != null)
            {
                SetCurrentType(_window, _tabIndex + 1);
                Render(_window);
                UpdateTabButtons();
            }
            return string.Format("  已切到页签 {0}「{1}」（GridIndex 页 {2}）：配方 {3} 条",
                tabNumber, TabLabel(_tabs[index]), _tabs[index].Page, _totalRecipes);
        }

        /// <summary>DevConsole `pickerpage`：子分页已移除，保留命令给出明确提示（不会报错）。</summary>
        internal static string SelectSubPage(int subPage)
        {
            return "  子分页已移除：页签 = GridIndex 页（1xxx/2xxx/3xxx/4xxx），不再有「第 X/Y 页」翻页控件。";
        }

        /// <summary>
        /// DevConsole `machinepicker`：遍历代表性机器，打印「机器 → filter → 页签数组 → 每页签可接受/落格/首条」。
        /// 纯文本、只读（不改 UI 状态，不打开选择器），可以在任意时刻调用。
        /// </summary>
        internal static string DumpMachines()
        {
            int[] machines = new int[] { 56, 116, 155, 2713, 22, 124, 15, 110, 39, 45, 46, 47, 154, 6007, 2705 };
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("===== 机器选择器页签 dump " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            sb.AppendLine("（机器 ID → 实际 filter → 页签集合；页签 = GridIndex 千位，无子页；6007 由 hub 以 filter=None 打开）");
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
                    RecipeCategoryLayout.PickerPage data = RecipeCategoryLayout.BuildPickerPage(tabs[t].Page, tabs[t].Types, false);
                    sb.AppendLine(string.Format("    页签{0}「{1}」页号={2} 类型={3} 可接受配方={4} 落格={5} 首条={6}",
                        t + 1, TabLabel(tabs[t]), tabs[t].Page, TypesText(tabs[t]), data.Accepted, data.Placed,
                        FirstRecipeText(data.Slots)));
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
            if (_warnedMissingFields != 0)
            {
                return;
            }
            _warnedMissingFields = 1;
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
