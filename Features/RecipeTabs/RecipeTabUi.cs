using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using DSPMechDawn.Features.Editor;
using UnityEngine;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 合成/配方窗口 `UIReplicatorWindow` 的 4 页签（0.5.0，用户第 3 轮 #4）：
    /// 物品（制造台配方，排除建筑）/ 建筑（只留建筑）/ 熔炼（Type 1+20）/ 化工（Type 2/3/5/8）。
    ///
    /// 引擎事实（GameFull.cs:521435，反编译行号见 NOTES.md）：
    /// - `_OnCreate` 里只有 `typeButton1`/`typeButton2` 两个 SerializeField 按钮（:521483-521487），data 写死 1/2；
    /// - `RefreshRecipeIcons` 按 `GridIndex/1000 == currentType` 落格（:522228-522235）—— 页签内容完全由数据格决定，
    ///   无法表达「物品/建筑/熔炼/化工」这种按配方类型 + 产物性质的分页。
    ///
    /// 因此本类**全量接管** `RefreshRecipeIcons`（前缀返回 false，不清引擎的格）：
    /// 1. 克隆 `typeButton2` 两次，新增第 3/4 个页签「熔炼」「化工」（data=3/4；原 1/2 保留为「物品」「建筑」）；
    /// 2. 页 1/2 交回原版；页 3/4 按 GridIndex 的 page/row/col 精确铺 112 格（不排序、不重排）；
    ///    超过 112 时页内分页（`_subPage` 记忆每页签当前页，翻页按钮见同目录 PageBar，或由 `uipage` 命令驱动）；
    /// 3. `OnTypeButtonClick` 后置修正 4 个按钮的高亮/可交互；
    /// 4. `SetSelectedRecipe` 前缀：点击「配方里的物品」跳转到该配方时，按我们自己的页/槽映射定位
    ///    （原版按 GridIndex 千位切页，对类型分页必然失败 —— 第 2 轮 issue 4 的同类问题）。
    /// </summary>
    internal static class RecipeTabUi
    {
        internal const int Cols = 14;
        internal const int Rows = 8;
        internal const int MaxSlots = Cols * Rows;

        internal const int PageItems = 1;
        internal const int PageBuildings = 2;
        internal const int PageSmelt = 3;
        internal const int PageChemical = 4;
        internal const int PageCount = 4;

        private static readonly FieldInfo FCurrentType = AccessTools.Field(typeof(UIReplicatorWindow), "currentType");
        private static readonly FieldInfo FIndexArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeIndexArray");
        private static readonly FieldInfo FStateArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeStateArray");
        private static readonly FieldInfo FProtoArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeProtoArray");
        private static readonly MethodInfo MTypeClick = AccessTools.Method(typeof(UIReplicatorWindow), "OnTypeButtonClick");
        private static readonly MethodInfo MRefresh = AccessTools.Method(typeof(UIReplicatorWindow), "RefreshRecipeIcons");
        private static readonly MethodInfo MSelectIndex = AccessTools.Method(typeof(UIReplicatorWindow), "SetSelectedRecipeIndex");

        private static UIButton _tabItems;
        private static UIButton _tabBuildings;
        private static UIButton _tabSmelt;
        private static UIButton _tabChemical;
        private static UIReplicatorWindow _window;
        private static bool _warnedMissingFields;

        private static readonly int[] _subPage = new int[PageCount + 1];
        private static readonly List<List<RecipeProto>>[] _pages = new List<List<RecipeProto>>[PageCount + 1];
        private static int _cacheFrame = -1;
        private static bool _cacheInstant;

        internal static bool TabInjected
        {
            get { return _tabItems != null && _tabBuildings != null && _tabSmelt != null && _tabChemical != null; }
        }

        /// <summary>v1.1 P3：配置应用后对已创建的窗口做一次幂等重刷（名称/图标/可见）。</summary>
        internal static void ReapplyLayout()
        {
            try
            {
                if (_window != null && TabInjected)
                {
                    DspCoreTabPolicy.ShowOnly(_window,
                        RecipeTabsFeature.TabIdRecipeItems, RecipeTabsFeature.TabIdRecipeBuildings,
                        RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] DSPCore 合成器页签显隐刷新失败：" + ex.Message);
            }
        }

        internal static string DumpFile { get { return Path.Combine(DevConsole.DevDir, "tabs_dump.txt"); } }

        // ==================================================================
        // 1. 页签注入
        // ==================================================================

        internal static void EnsureTabs(UIReplicatorWindow win)
        {
            if (win == null || !RecipeTabsFeature.Enabled)
            {
                return;
            }
            if (_window == win && TabInjected)
            {
                ShowOwnRecipeTabs(win);
                return;
            }
            try
            {
                if (!RecipeTabsFeature.TabsRegistered)
                {
                    WarnMissing("[RecipeTabs] DSPCore TabRegistry 尚未注册页签，跳过合成器原生页签绑定。");
                    return;
                }
                // DSPCore 0.3.0 TabRuntime 已在本窗口 _OnCreate 后置创建了 dspcore-tab-<id> 按钮；
                // 这里只取得 DSPCore 创建的按钮引用用于刷新/选中，绝不自行克隆按钮。
                _tabItems = DspCoreTabPolicy.Find(win, RecipeTabsFeature.TabIdRecipeItems);
                _tabBuildings = DspCoreTabPolicy.Find(win, RecipeTabsFeature.TabIdRecipeBuildings);
                _tabSmelt = DspCoreTabPolicy.Find(win, RecipeTabsFeature.TabIdSmelt);
                _tabChemical = DspCoreTabPolicy.Find(win, RecipeTabsFeature.TabIdChemical);
                if (!TabInjected)
                {
                    WarnMissing("[RecipeTabs] 未找到 DSPCore 创建的合成器页签按钮（TabSlot=" + RecipeTabsFeature.RecipeItemsTab.Value + "/" + RecipeTabsFeature.RecipeBuildingsTab.Value
                        + "/" + RecipeTabsFeature.SmeltTab.Value + "/" + RecipeTabsFeature.ChemicalTab.Value
                        + "；按钮=" + DspCoreTabPolicy.DumpButtons(win) + "）。请确认 DSPCore 0.3.0 已加载。");
                    return;
                }
                _window = win;
                ShowOwnRecipeTabs(win);
                for (int i = 0; i <= PageCount; i++)
                {
                    _subPage[i] = 1;
                }
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 已绑定 4 个 DSPCore RegisterTab 返回的 TabSlot：{0}=slot {1} / {2}=slot {3} / {4}=slot {5} / {6}=slot {7}；物品筛选器专用 {8}=slot {9} 在合成器隐藏。按钮={10}",
                    RecipeTabsFeature.TabIdRecipeItems, RecipeTabsFeature.RecipeItemsTab.Value,
                    RecipeTabsFeature.TabIdRecipeBuildings, RecipeTabsFeature.RecipeBuildingsTab.Value,
                    RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.SmeltTab.Value,
                    RecipeTabsFeature.TabIdChemical, RecipeTabsFeature.ChemicalTab.Value,
                    RecipeTabsFeature.TabIdItemPicker, RecipeTabsFeature.ItemPickerTab.Value,
                    DspCoreTabPolicy.DumpButtons(win)));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] 绑定 DSPCore 页签失败（已隔离，原 UI 不受影响）：" + ex);
            }
        }

        internal static void SetTabText(UIButton button, string text)
        {
            if (button == null || string.IsNullOrEmpty(text))
            {
                return;
            }
            try
            {
                UnityEngine.UI.Text label = null;
                if (button.transitions != null && button.transitions.Length > 2)
                {
                    label = button.transitions[2].target as UnityEngine.UI.Text;
                }
                if (label == null)
                {
                    label = button.GetComponentInChildren<UnityEngine.UI.Text>(true);
                }
                if (label != null)
                {
                    Component localizer = label.GetComponent("Localizer");
                    if (localizer != null)
                    {
                        UnityEngine.Object.Destroy(localizer);
                    }
                    label.text = text;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[RecipeTabs] 设置页签文案失败：" + ex.Message);
            }
        }

        private static void ShowOwnRecipeTabs(UIReplicatorWindow win)
        {
            DspCoreTabPolicy.ShowOnly(win,
                RecipeTabsFeature.TabIdRecipeItems, RecipeTabsFeature.TabIdRecipeBuildings,
                RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical);
        }

        internal static void SetTabIcon(UIButton button, Sprite sprite)
        {
            if (button == null || sprite == null)
            {
                return;
            }
            try
            {
                if (button.transitions != null && button.transitions.Length > 1)
                {
                    UnityEngine.UI.Image image = button.transitions[1].target as UnityEngine.UI.Image;
                    if (image != null)
                    {
                        image.sprite = sprite;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[RecipeTabs] 设置页签图标失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------ readback
        /// <summary>供编辑器快照导出：读取某页签当前的文本/图标名（窗口未创建时返回 null）。</summary>
        internal static UIButton GetTabButton(int page)
        {
            if (_window == null)
            {
                return null;
            }
            if (page == 1) return _window.typeButton1;
            if (page == 2) return _window.typeButton2;
            if (page == PageSmelt) return _tabSmelt;
            if (page == PageChemical) return _tabChemical;
            return null;
        }

        /// <summary>UI 未创建时的默认图标名（仅熔炼/化工有分类图标；物品/建筑用原版页签图标，返回 null）。</summary>
        internal static string GetDefaultIconName(int page)
        {
            try
            {
                if (page == PageSmelt)
                {
                    Sprite s = RecipeCategoryLayout.Icon(RecipeCategory.Smelt);
                    return s != null ? s.name : null;
                }
                if (page == PageChemical)
                {
                    Sprite s = RecipeCategoryLayout.Icon(RecipeCategory.Chemical);
                    return s != null ? s.name : null;
                }
            }
            catch
            {
            }
            return null;
        }

        internal static string GetTabText(UIButton button)
        {
            if (button == null)
            {
                return null;
            }
            try
            {
                UnityEngine.UI.Text label = null;
                if (button.transitions != null && button.transitions.Length > 2)
                {
                    label = button.transitions[2].target as UnityEngine.UI.Text;
                }
                if (label == null)
                {
                    label = button.GetComponentInChildren<UnityEngine.UI.Text>(true);
                }
                return label != null ? label.text : null;
            }
            catch
            {
                return null;
            }
        }

        internal static string GetTabIconName(UIButton button)
        {
            if (button == null)
            {
                return null;
            }
            try
            {
                if (button.transitions != null && button.transitions.Length > 1)
                {
                    UnityEngine.UI.Image image = button.transitions[1].target as UnityEngine.UI.Image;
                    if (image != null && image.sprite != null)
                    {
                        return image.sprite.name;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        internal static RecipeCategory CategoryOfLogicalPage(int logicalPage)
        {
            switch (logicalPage)
            {
                case PageItems: return RecipeCategory.Items;
                case PageBuildings: return RecipeCategory.Buildings;
                case PageSmelt: return RecipeCategory.Smelt;
                case PageChemical: return RecipeCategory.Chemical;
                default: throw new InvalidOperationException("未知配方逻辑页 " + logicalPage);
            }
        }

        internal static int PageOf(RecipeCategory category)
        {
            switch (category)
            {
                case RecipeCategory.Items: return PageItems;
                case RecipeCategory.Buildings: return PageBuildings;
                case RecipeCategory.Smelt: return PageSmelt;
                case RecipeCategory.Chemical: return PageChemical;
                default: throw new InvalidOperationException("类别 " + category + " 没有配方页。");
            }
        }

        /// <summary>内部逻辑页(1..4) → 注册时保存的目标 TabSlot.Value。只取 TabSlot.Value，绝不回退裸数字。</summary>
        internal static int ToRuntimeType(int logicalPage)
        {
            return RecipeTabsFeature.RecipeTabFor(CategoryOfLogicalPage(logicalPage)).Value;
        }

        /// <summary>引擎 currentType / GridIndex 高位 → 本 MOD 的内部逻辑页；原版或其它 MOD 页返回0。</summary>
        internal static int ToLogicalPage(int runtimeType)
        {
            RecipeCategory category;
            return RecipeTabsFeature.TryGetRecipeCategory(runtimeType, out category) ? PageOf(category) : 0;
        }

        private static UIReplicatorWindow ResolveWindow()
        {
            try
            {
                if (UIRoot.instance != null && UIRoot.instance.uiGame != null)
                {
                    return UIRoot.instance.uiGame.replicator;
                }
            }
            catch
            {
            }
            return null;
        }

        // ==================================================================
        // 2. 页内容：全量接管 RefreshRecipeIcons
        // ==================================================================

        /// <summary>
        /// `RefreshRecipeIcons` 前缀：返回 true = 已接管（跳过引擎原方法）。
        /// currentType 不在 1..4（其它 MOD 加的页签）时返回 false，交回引擎。
        /// </summary>
        internal static bool BeforeRefresh(UIReplicatorWindow win)
        {
            if (win == null || !RecipeTabsFeature.Enabled)
            {
                return false;
            }
            uint[] indexArray = FIndexArray != null ? FIndexArray.GetValue(win) as uint[] : null;
            uint[] stateArray = FStateArray != null ? FStateArray.GetValue(win) as uint[] : null;
            RecipeProto[] protoArray = FProtoArray != null ? FProtoArray.GetValue(win) as RecipeProto[] : null;
            if (indexArray == null || stateArray == null || protoArray == null)
            {
                WarnMissing("[RecipeTabs] 合成窗口的私有数组字段名与预期不符（游戏版本变更？），自定义页停用。");
                return false;
            }
            int page = GetCurrentType(win);
            if (page < PageItems || page > PageChemical)
            {
                return false;
            }
            // 0.8.5：四个页签全部按 GridIndex 千位显示，不再把页 1/2 交回原版分类过滤。
            Array.Clear(indexArray, 0, indexArray.Length);
            Array.Clear(stateArray, 0, stateArray.Length);
            Array.Clear(protoArray, 0, protoArray.Length);
            try
            {
                FillPage(win, page, indexArray, stateArray, protoArray);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] 页填充异常（已隔离，回退引擎）：" + ex);
                return false;
            }
            return true;
        }

        private static void FillPage(UIReplicatorWindow win, int page,
            uint[] indexArray, uint[] stateArray, RecipeProto[] protoArray)
        {
            IconSet iconSet = GameMain.iconSet;
            if (iconSet == null || iconSet.recipeIconIndex == null)
            {
                return;
            }
            List<List<RecipeProto>> pages = GetPages(page, win.isInstantItem);
            int totalPages = RecipeCategoryLayout.PageCount(pages);
            if (_subPage[page] < 1)
            {
                _subPage[page] = 1;
            }
            if (_subPage[page] > totalPages)
            {
                _subPage[page] = totalPages;
            }
            // 页数据按 row*14+col 组织，null = 空槽，保持空着
            List<RecipeProto> pageData = pages[_subPage[page] - 1];
            uint[] icons = iconSet.recipeIconIndex;
            int limit = Math.Min(pageData.Count, Math.Min(indexArray.Length, Math.Min(stateArray.Length, protoArray.Length)));
            for (int slot = 0; slot < limit; slot++)
            {
                RecipeProto recipe = pageData[slot];
                if (recipe == null)
                {
                    continue;
                }
                indexArray[slot] = ResolveIcon(recipe, icons, iconSet);
                stateArray[slot] = (recipe.Handcraft || win.isInstantItem) ? 0u : 8u;
                protoArray[slot] = recipe;
            }
            int pageRecipes = 0;
            for (int i = 0; i < pages.Count; i++)
            {
                pageRecipes += RecipeCategoryLayout.CountNonEmpty(pages[i]);
            }
            RecipeTabPageBar.Update(win, page, _subPage[page], totalPages, pageRecipes);
        }

        private static uint ResolveIcon(RecipeProto recipe, uint[] icons, IconSet iconSet)
        {
            try
            {
                if (recipe.ID >= 0 && recipe.ID < icons.Length && icons[recipe.ID] != 0u)
                {
                    return icons[recipe.ID];
                }
                if (iconSet.itemIconIndex != null && recipe.Results != null && recipe.Results.Length > 0)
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
        // 3. 清单缓存
        // ==================================================================

        /// <summary>某页签的 GridIndex 页数据（缓存到当帧）。</summary>
        internal static List<List<RecipeProto>> GetPages(int page, bool instantItem)
        {
            int frame = Time.frameCount;
            if (_cacheFrame != frame || _cacheInstant != instantItem || _pages[page] == null)
            {
                RefreshCache(instantItem);
            }
            return _pages[page] ?? new List<List<RecipeProto>>();
        }

        /// <summary>某页签的扁平静态清单（诊断/统计用，保持 LDB 原始顺序）。</summary>
        internal static List<RecipeProto> GetList(int page, bool instantItem)
        {
            int frame = Time.frameCount;
            if (_cacheFrame != frame || _cacheInstant != instantItem || _flatLists[page] == null)
            {
                RefreshCache(instantItem);
            }
            return _flatLists[page] ?? new List<RecipeProto>();
        }

        private static readonly List<RecipeProto>[] _flatLists = new List<RecipeProto>[PageCount + 1];

        private static void RefreshCache(bool instantItem)
        {
            _cacheInstant = instantItem;
            _flatLists[PageItems] = RecipeCategoryLayout.Collect(RecipeCategory.Items, instantItem);
            _flatLists[PageBuildings] = RecipeCategoryLayout.Collect(RecipeCategory.Buildings, instantItem);
            _flatLists[PageSmelt] = RecipeCategoryLayout.Collect(RecipeCategory.Smelt, instantItem);
            _flatLists[PageChemical] = RecipeCategoryLayout.Collect(RecipeCategory.Chemical, instantItem);
            _pages[PageItems] = RecipeCategoryLayout.BuildGridPages(RecipeCategory.Items, instantItem);
            _pages[PageBuildings] = RecipeCategoryLayout.BuildGridPages(RecipeCategory.Buildings, instantItem);
            _pages[PageSmelt] = RecipeCategoryLayout.BuildGridPages(RecipeCategory.Smelt, instantItem);
            _pages[PageChemical] = RecipeCategoryLayout.BuildGridPages(RecipeCategory.Chemical, instantItem);
            _cacheFrame = Time.frameCount;
        }

        // ==================================================================
        // 4. 按钮高亮 / 可交互
        // ==================================================================

        internal static void AfterTypeClick(UIReplicatorWindow win, int runtimeType)
        {
            if (win == null || !TabInjected)
            {
                return;
            }
            // 原版两个按钮属于引擎原生页，不参与本 MOD 自定义页高亮；DSPCore.TabRuntime 负责全局绑定。
            ApplyButtonState(_tabItems, ToRuntimeType(PageItems), runtimeType);
            ApplyButtonState(_tabBuildings, ToRuntimeType(PageBuildings), runtimeType);
            ApplyButtonState(_tabSmelt, ToRuntimeType(PageSmelt), runtimeType);
            ApplyButtonState(_tabChemical, ToRuntimeType(PageChemical), runtimeType);
        }

        private static void ApplyButtonState(UIButton button, int runtimeSlot, int currentRuntimeType)
        {
            if (button == null)
            {
                return;
            }
            bool selected = runtimeSlot == currentRuntimeType;
            button.highlighted = selected;
            if (button.button != null)
            {
                button.button.interactable = !selected;
            }
        }

        // ==================================================================
        // 5. 点击配方里的物品 → 跳到该物品的配方
        // ==================================================================

        /// <summary>
        /// `UIReplicatorWindow.SetSelectedRecipe(RecipeProto, bool)` 前缀的实现：
        /// 目标配方属于 4 个页签之一时，切到对应页/页内页并按清单索引定位；返回 true = 已处理（跳过原方法）。
        /// </summary>
        internal static bool TrySelectRecipe(UIReplicatorWindow win, RecipeProto recipe, bool notify)
        {
            if (win == null || recipe == null || !RecipeTabsFeature.Enabled || !TabInjected)
            {
                return false;
            }
            RecipeCategory category;
            // 归属只看最终 GridIndex 的真实高位是否等于某个注册 TabSlot，不再按 Type/产物猜页。
            if (recipe.GridIndex < 1101 || !RecipeTabsFeature.TryGetRecipeCategory(recipe.GridIndex / 1000, out category))
            {
                return false;
            }
            int page = PageOf(category);
            List<List<RecipeProto>> pages = GetPages(page, win.isInstantItem);
            int foundPage = -1;
            int foundSlot = -1;
            for (int pi = 0; pi < pages.Count && foundPage < 0; pi++)
            {
                List<RecipeProto> pageData = pages[pi];
                for (int slot = 0; slot < pageData.Count; slot++)
                {
                    RecipeProto candidate = pageData[slot];
                    if (candidate != null && candidate.ID == recipe.ID)
                    {
                        foundPage = pi;
                        foundSlot = slot;
                        break;
                    }
                }
            }
            if (foundPage < 0)
            {
                return false;
            }
            try
            {
                _subPage[page] = foundPage + 1;
                if (GetCurrentType(win) != page && MTypeClick != null)
                {
                    MTypeClick.Invoke(win, new object[] { ToRuntimeType(page) });
                }
                else if (MRefresh != null)
                {
                    MRefresh.Invoke(win, null);
                }
                if (MSelectIndex != null)
                {
                    MSelectIndex.Invoke(win, new object[] { foundSlot, notify });
                }
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] 跳转选中失败（回退原版逻辑，已隔离）：" + ex.Message);
                return false;
            }
        }

        // ==================================================================
        // 6. 工具 / 诊断命令入口
        // ==================================================================

        internal static int GetCurrentType(UIReplicatorWindow win)
        {
            if (win == null || FCurrentType == null) return 0;
            object value = FCurrentType.GetValue(win);
            return value is int ? ToLogicalPage((int)value) : 0;
        }

        internal static void SetCurrentType(UIReplicatorWindow win, int page)
        {
            if (win != null && FCurrentType != null)
            {
                FCurrentType.SetValue(win, ToRuntimeType(page));
            }
        }

        /// <summary>读取某页签当前页内页（1 起）。</summary>
        internal static int GetSubPage(int page)
        {
            if (page < PageItems || page > PageChemical)
            {
                return 1;
            }
            return _subPage[page] < 1 ? 1 : _subPage[page];
        }

        internal static string CategoryName(int page)
        {
            switch (page)
            {
                case PageBuildings: return RecipeCategoryLayout.Label(RecipeCategory.Buildings);
                case PageSmelt: return RecipeCategoryLayout.Label(RecipeCategory.Smelt);
                case PageChemical: return RecipeCategoryLayout.Label(RecipeCategory.Chemical);
                default: return RecipeCategoryLayout.Label(RecipeCategory.Items);
            }
        }

        /// <summary>程序化切页（DevConsole `uitab`）。</summary>
        internal static string SelectPage(int page)
        {
            UIReplicatorWindow win = ResolveWindow();
            if (win == null)
            {
                return "  合成窗口不存在（先 openui replicator）";
            }
            if (page < PageItems || page > PageChemical)
            {
                return "  用法：uitab 1|2|3|4（1=物品 2=建筑 3=熔炼 4=化工）";
            }
            if (!TabInjected)
            {
                return "  自定义页签未注入（Features/EnableRecipeTabs 被关？）";
            }
            try
            {
                if (!win.active)
                {
                    win._Open();
                }
                if (MTypeClick == null)
                {
                    return "  找不到 OnTypeButtonClick";
                }
                int runtimeType = ToRuntimeType(page);
                MTypeClick.Invoke(win, new object[] { runtimeType });
                AfterTypeClick(win, runtimeType);
                return string.Format("  已切到第 {0} 页「{1}」：currentType={2} 非空格={3} 页内页={4}/{5}",
                    page, CategoryName(page), GetCurrentType(win), CountNonEmpty(win),
                    _subPage[page], RecipeCategoryLayout.PageCount(GetPages(page, win.isInstantItem)));
            }
            catch (Exception ex)
            {
                return "  切页失败：" + ex.GetType().Name + ": " + ex.Message;
            }
        }

        /// <summary>程序化翻页内页（DevConsole `uipage`）。</summary>
        internal static string SelectSubPage(int subPage)
        {
            UIReplicatorWindow win = ResolveWindow();
            if (win == null)
            {
                return "  合成窗口不存在（先 openui replicator）";
            }
            int page = GetCurrentType(win);
            if (page < PageItems || page > PageChemical)
            {
                return "  当前页签不在 1..4，无法翻页（currentType=" + page + "）";
            }
            List<RecipeProto> list = GetList(page, win.isInstantItem);
            int total = RecipeCategoryLayout.PageCount(list.Count);
            if (subPage < 1)
            {
                subPage = 1;
            }
            if (subPage > total)
            {
                subPage = total;
            }
            _subPage[page] = subPage;
            try
            {
                if (MRefresh != null)
                {
                    MRefresh.Invoke(win, null);
                }
                return string.Format("  「{0}」已翻到第 {1}/{2} 页（共 {3} 条配方，本页 {4} 格）",
                    CategoryName(page), subPage, total, list.Count,
                    Math.Min(MaxSlots, Math.Max(0, list.Count - (subPage - 1) * MaxSlots)));
            }
            catch (Exception ex)
            {
                return "  翻页失败：" + ex.GetType().Name + ": " + ex.Message;
            }
        }

        private static int CountNonEmpty(UIReplicatorWindow win)
        {
            try
            {
                uint[] indexArray = FIndexArray != null ? FIndexArray.GetValue(win) as uint[] : null;
                RecipeProto[] protoArray = FProtoArray != null ? FProtoArray.GetValue(win) as RecipeProto[] : null;
                if (indexArray == null || protoArray == null)
                {
                    return 0;
                }
                int n = 0;
                int limit = Math.Min(indexArray.Length, protoArray.Length);
                for (int i = 0; i < limit; i++)
                {
                    if (indexArray[i] != 0u && protoArray[i] != null)
                    {
                        n++;
                    }
                }
                return n;
            }
            catch
            {
                return 0;
            }
        }

        internal static string Brief(RecipeProto recipe)
        {
            if (recipe == null)
            {
                return "-";
            }
            string name;
            try
            {
                name = recipe.Name.Translate();
            }
            catch
            {
                name = recipe.Name;
            }
            int outItem = recipe.Results != null && recipe.Results.Length > 0 ? recipe.Results[0] : 0;
            return string.Format("{0}({1},T{2},产物{3})", recipe.ID, name, (byte)recipe.Type, outItem);
        }

        // ------------------------------------------------------------------
        // 验收 dump（DevConsole `tabs` / Lead 的 `dumptabs`）
        // ------------------------------------------------------------------

        /// <summary>
        /// 0.8.5 验收 dump（DevConsole `dumptabs`）：按 GridIndex 输出 4 页签，
        /// 并检查 ①跨页签重复 ②同产物纵向同列 ③同族横向相邻（列顺序）④rank 单调 ⑤#5 舰船不在建筑页。
        /// </summary>
        internal static string DumpAll()
        {
            UIReplicatorWindow win = ResolveWindow();
            bool instant = win != null && win.isInstantItem;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("===== 合成器 4 页签 dump（0.8.5 GridIndex page/row/col 精确落格）"
                + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            sb.AppendLine("Enabled=" + RecipeTabsFeature.Enabled + " TabInjected=" + TabInjected
                + " 列×行=" + RecipeCategoryLayout.Cols + "×" + RecipeCategoryLayout.Rows
                + " 每页=" + RecipeCategoryLayout.PageSize + " isInstantItem=" + instant);
            RefreshCache(instant);

            List<List<RecipeProto>>[] pageData = new List<List<RecipeProto>>[PageCount + 1];
            List<List<List<RecipeProto>>>[] colGroups = new List<List<List<RecipeProto>>>[PageCount + 1];
            List<int>[] ids = new List<int>[PageCount + 1];
            int[] totalRecipes = new int[PageCount + 1];
            int[] totalPages = new int[PageCount + 1];

            for (int page = PageItems; page <= PageChemical; page++)
            {
                pageData[page] = _pages[page] ?? new List<List<RecipeProto>>();
                totalPages[page] = RecipeCategoryLayout.PageCount(pageData[page]);
                ids[page] = new List<int>();
                colGroups[page] = new List<List<List<RecipeProto>>>();
                int count = 0;
                for (int pi = 0; pi < pageData[page].Count; pi++)
                {
                    count += RecipeCategoryLayout.CountNonEmpty(pageData[page][pi]);
                }
                totalRecipes[page] = count;
                sb.AppendLine();
                sb.AppendLine(string.Format("---- 页 {0}「{1}」：{2} 条 / {3} 页（{4} 列 × {5} 行 = {6} 格/页）----",
                    page, CategoryName(page), count, totalPages[page], RecipeCategoryLayout.Cols,
                    RecipeCategoryLayout.Rows, RecipeCategoryLayout.PageSize));
                for (int pi = 0; pi < pageData[page].Count; pi++)
                {
                    List<RecipeProto> pd = pageData[page][pi];
                    if (totalPages[page] > 1)
                    {
                        sb.AppendLine("  [页内页 " + (pi + 1) + "/" + totalPages[page] + "]");
                    }
                    List<List<RecipeProto>> cols = new List<List<RecipeProto>>(RecipeCategoryLayout.Cols);
                    for (int c = 0; c < RecipeCategoryLayout.Cols; c++)
                    {
                        cols.Add(new List<RecipeProto>(RecipeCategoryLayout.Rows));
                    }
                    for (int slot = 0; slot < pd.Count; slot++)
                    {
                        RecipeProto r = pd[slot];
                        if (r == null)
                        {
                            continue;
                        }
                        int row = slot / RecipeCategoryLayout.Cols;
                        int col = slot % RecipeCategoryLayout.Cols;
                        if (row >= 0 && row < RecipeCategoryLayout.Rows && col >= 0 && col < RecipeCategoryLayout.Cols)
                        {
                            cols[col].Add(r);
                        }
                        ids[page].Add(r.ID);
                    }
                    for (int c = 0; c < cols.Count; c++)
                    {
                        List<RecipeProto> colRecipes = cols[c];
                        if (colRecipes.Count == 0)
                        {
                            continue;
                        }
                        int key = RecipeCategoryLayout.OutputKey(colRecipes[0]);
                        int fam = RecipeCategoryLayout.FamilyKey(key);
                        StringBuilder items = new StringBuilder();
                        for (int r = 0; r < colRecipes.Count; r++)
                        {
                            if (r > 0)
                            {
                                items.Append(" ↓ ");
                            }
                            items.Append(Brief(colRecipes[r]));
                        }
                        sb.AppendLine(string.Format("  列{0,2}: 族「{1}」 产物 {2} → {3}",
                            c, RecipeCategoryLayout.FamilyName(fam), ItemText(key), items.ToString()));
                    }
                    List<List<RecipeProto>> pageCols = new List<List<RecipeProto>>();
                    for (int c = 0; c < cols.Count; c++)
                    {
                        if (cols[c].Count > 0)
                        {
                            pageCols.Add(cols[c]);
                        }
                    }
                    colGroups[page].Add(pageCols);
                }
            }

            sb.AppendLine();
            sb.AppendLine("---- 检查 1：跨页签重复配方 ----");
            Dictionary<int, int> seen = new Dictionary<int, int>();
            int dup = 0;
            for (int page = PageItems; page <= PageChemical; page++)
            {
                for (int i = 0; i < ids[page].Count; i++)
                {
                    int id = ids[page][i];
                    if (seen.ContainsKey(id))
                    {
                        dup++;
                        sb.AppendLine(string.Format("  重复：配方 {0} 同时在页 {1} 与页 {2}", id, seen[id], page));
                    }
                    else
                    {
                        seen[id] = page;
                    }
                }
            }
            sb.AppendLine("  跨页签重复配方数=" + dup);

            sb.AppendLine();
            sb.AppendLine("---- 检查 2：同产物配方是否纵向同列（组内自上而下；组内 >8 条时换下一列继续）----");
            int columnViolations = 0;
            for (int page = PageItems; page <= PageChemical; page++)
            {
                for (int pi = 0; pi < pageData[page].Count; pi++)
                {
                    List<RecipeProto> pd = pageData[page][pi];
                    Dictionary<int, List<int>> pos = new Dictionary<int, List<int>>();
                    for (int slot = 0; slot < pd.Count; slot++)
                    {
                        RecipeProto r = pd[slot];
                        if (r == null)
                        {
                            continue;
                        }
                        int key = RecipeCategoryLayout.OutputKey(r);
                        int row = slot / RecipeCategoryLayout.Cols;
                        int col = slot % RecipeCategoryLayout.Cols;
                        List<int> list;
                        if (!pos.TryGetValue(key, out list))
                        {
                            list = new List<int>();
                            pos[key] = list;
                        }
                        list.Add(row * 100 + col);
                    }
                    foreach (KeyValuePair<int, List<int>> kv in pos)
                    {
                        List<int> cells = kv.Value;
                        if (cells.Count <= 1)
                        {
                            continue;
                        }
                        int col0 = cells[0] % 100;
                        for (int i = 0; i < cells.Count; i++)
                        {
                            int col = cells[i] % 100;
                            int row = cells[i] / 100;
                            int expectCol = col0 + i / RecipeCategoryLayout.Rows;
                            int expectRow = i % RecipeCategoryLayout.Rows;
                            if (col != expectCol || row != expectRow)
                            {
                                columnViolations++;
                                sb.AppendLine(string.Format(
                                    "  页{0} 页内页{1}：产物 {2} 的第 {3} 条配方在（行{4},列{5}），期望（行{6},列{7}）",
                                    page, pi + 1, ItemText(kv.Key), i, row, col, expectRow, expectCol));
                                break;
                            }
                        }
                    }
                }
            }
            sb.AppendLine("  同产物不同列/断行的位置数=" + columnViolations);

            sb.AppendLine();
            sb.AppendLine("---- 检查 3：同族物品的列是否横向紧邻（列顺序按族升序）----");
            int familyViolations = 0;
            int globalCol = 0;
            for (int page = PageItems; page <= PageChemical; page++)
            {
                // 每个页签独立族空间：族顺序检查必须按页签重置（跨页签重复的族不是「被隔开」）
                int lastFamily = int.MinValue;
                HashSet<int> closedFamilies = new HashSet<int>();
                for (int pi = 0; pi < colGroups[page].Count; pi++)
                {
                    List<List<RecipeProto>> cols = colGroups[page][pi];
                    for (int c = 0; c < cols.Count; c++)
                    {
                        int key = RecipeCategoryLayout.OutputKey(cols[c][0]);
                        int fam = RecipeCategoryLayout.FamilyKey(key);
                        if (fam != lastFamily)
                        {
                            if (lastFamily != int.MinValue)
                            {
                                closedFamilies.Add(lastFamily);
                            }
                            if (closedFamilies.Contains(fam))
                            {
                                familyViolations++;
                                sb.AppendLine(string.Format(
                                    "  页{0} 页内页{1} 列{2}：族「{3}」的列被其它族隔开（产物 {4}）",
                                    page, pi + 1, c, RecipeCategoryLayout.FamilyName(fam), ItemText(key)));
                            }
                            lastFamily = fam;
                        }
                        globalCol++;
                    }
                }
            }
            sb.AppendLine("  同族被隔开的列数=" + familyViolations + "（总列数=" + globalCol + "）");

            sb.AppendLine();
            sb.AppendLine("---- 检查 4：解锁顺序 rank 单调 ----");
            int rankViolations = 0;
            for (int page = PageItems; page <= PageChemical; page++)
            {
                int lastFamily = int.MinValue;
                int lastGroupRank = int.MinValue;
                for (int pi = 0; pi < colGroups[page].Count; pi++)
                {
                    foreach (List<RecipeProto> group in colGroups[page][pi])
                    {
                        int fam = RecipeCategoryLayout.FamilyKey(RecipeCategoryLayout.OutputKey(group[0]));
                        int groupRank = RecipeCategoryLayout.Rank(group[0]);
                        if (fam == lastFamily && lastGroupRank != int.MinValue && groupRank < lastGroupRank)
                        {
                            rankViolations++;
                            sb.AppendLine(string.Format("  页{0}：族「{1}」产物 {2} 的组 rank {3} < 上一组 rank {4}",
                                page, RecipeCategoryLayout.FamilyName(fam), ItemText(RecipeCategoryLayout.OutputKey(group[0])),
                                groupRank, lastGroupRank));
                        }
                        lastFamily = fam;
                        lastGroupRank = groupRank;
                        int prev = int.MinValue;
                        for (int i = 0; i < group.Count; i++)
                        {
                            int rank = RecipeCategoryLayout.Rank(group[i]);
                            if (prev != int.MinValue && rank < prev)
                            {
                                rankViolations++;
                                sb.AppendLine(string.Format("  页{0}：组内（产物 {1}）配方 {2} rank {3} < 前一条 {4}",
                                    page, ItemText(RecipeCategoryLayout.OutputKey(group[0])), group[i].ID, rank, prev));
                            }
                            prev = rank;
                        }
                    }
                }
            }
            sb.AppendLine("  rank 逆序处=" + rankViolations);

            sb.AppendLine();
            sb.AppendLine("---- 检查 5：#5 舰船/无人机/弹药不在建筑页 ----");
            int shipInBuilding = 0;
            for (int i = 0; i < ids[PageBuildings].Count; i++)
            {
                RecipeProto r = LDB.recipes.Select(ids[PageBuildings][i]);
                if (r == null || r.Results == null || r.Results.Length == 0)
                {
                    continue;
                }
                int itemId = r.Results[0];
                bool vehicle = RecipeCategoryLayout.IsVehicleItemId(itemId);
                ItemProto item = LDB.items.Select(itemId);
                bool building = RecipeCategoryLayout.IsBuildingItem(item);
                if (vehicle || !building)
                {
                    shipInBuilding++;
                    sb.AppendLine(string.Format("  ⚠ 建筑页出现非建筑产物：{0}（载具={1} 是建筑={2}）",
                        ItemText(itemId), vehicle, building));
                }
            }
            sb.AppendLine("  建筑页非建筑产物数=" + shipInBuilding);
            sb.AppendLine(string.Format("  页条数：物品 {0} 条/{1} 页；建筑 {2} 条/{3} 页；熔炼 {4} 条/{5} 页；化工 {6} 条/{7} 页",
                totalRecipes[PageItems], totalPages[PageItems], totalRecipes[PageBuildings], totalPages[PageBuildings],
                totalRecipes[PageSmelt], totalPages[PageSmelt], totalRecipes[PageChemical], totalPages[PageChemical]));

            try
            {
                File.WriteAllText(DumpFile, sb.ToString(), new UTF8Encoding(false));
                sb.AppendLine("完整 dump 已写入：" + DumpFile);
            }
            catch (Exception ex)
            {
                sb.AppendLine("写文件失败：" + ex.Message);
            }
            return sb.ToString();
        }

        private static string ItemText(int itemId)
        {
            if (itemId <= 0)
            {
                return itemId.ToString();
            }
            try
            {
                ItemProto item = LDB.items.Select(itemId);
                if (item != null)
                {
                    return itemId + "(" + item.Name.Translate() + ")";
                }
            }
            catch
            {
            }
            return itemId.ToString();
        }

        /// <summary>DevConsole `tabs` 的简短摘要（明细见 DumpAll/DumpFile）。</summary>
        internal static string DiagnosePages()
        {
            UIReplicatorWindow win = ResolveWindow();
            if (win == null)
            {
                return "  合成窗口未打开（先 openui replicator）";
            }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("  4 页签（GridIndex page/row/col 精确落格）条数与页内页：");
            bool instant = win.isInstantItem;
            RefreshCache(instant);
            for (int page = PageItems; page <= PageChemical; page++)
            {
                List<List<RecipeProto>> pages = _pages[page] ?? new List<List<RecipeProto>>();
                int total = 0;
                for (int i = 0; i < pages.Count; i++)
                {
                    total += RecipeCategoryLayout.CountNonEmpty(pages[i]);
                }
                int cols = 0;
                if (pages.Count > 0)
                {
                    for (int c = 0; c < RecipeCategoryLayout.Cols; c++)
                    {
                        for (int r = 0; r < RecipeCategoryLayout.Rows; r++)
                        {
                            if (pages[0][r * RecipeCategoryLayout.Cols + c] != null)
                            {
                                cols++;
                                break;
                            }
                        }
                    }
                }
                sb.AppendLine(string.Format("    页{0}「{1}」：{2} 条 / {3} 页（首页 {4} 列；当前页内页 {5}）",
                    page, CategoryName(page), total, RecipeCategoryLayout.PageCount(pages), cols, _subPage[page]));
            }
            return sb.ToString();
        }

        internal static void ResetForSession()
        {
            _tabSmelt = null;
            _tabChemical = null;
            _window = null;
            _cacheFrame = -1;
            for (int i = 0; i <= PageCount; i++)
            {
                _subPage[i] = 1;
                _pages[i] = null;
                _flatLists[i] = null;
            }
        }

        private static void WarnMissing(string message)
        {
            if (!_warnedMissingFields)
            {
                _warnedMissingFields = true;
                Plugin.Log.LogWarning(message);
            }
        }
    }
}
