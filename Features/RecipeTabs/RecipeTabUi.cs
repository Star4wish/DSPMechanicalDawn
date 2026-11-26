using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 合成/配方窗口 `UIReplicatorWindow` 的「熔炼」「制造」两个自定义页（task-5，Lead 定案 4 页签）。
    ///
    /// 引擎事实（GameFull.cs 反编译行号见 NOTES.md）：
    /// - `_OnCreate` 里只有 `typeButton1`/`typeButton2` 两个 SerializeField 按钮（:521483-521487），data 写死 1/2；
    /// - `RefreshRecipeIcons` 按 `GridIndex/1000 == currentType` 把配方落到 `row*14+col` 槽位（:522228-522235）。
    ///
    /// 本类做四件事：
    /// 1. `_OnCreate` 后克隆 `typeButton2` 两次 → 第 3/4 个按钮（data=3「熔炼」、data=4「制造」），等距摆放；
    /// 2. `RefreshRecipeIcons` 后置：currentType==3 顺序铺「熔炼」（Type∈{1,20} 且 GridIndex>=1101）；
    ///    currentType==4 顺序铺「制造」（MOD 配方里 Type∉{1,20} 的部分）；
    ///    **第 1/2 页完全不碰**（引擎原样填原版配方，issue 3 错位/issue 5 重复随数据迁移自然消失）；
    /// 3. `OnTypeButtonClick` 后置：修正 4 个按钮的高亮/可交互（原方法只认 1/2）；
    /// 4. `SetSelectedRecipe` 前缀：点击「配方里的物品」要跳到该物品的配方时，若目标在自定义页，
    ///    直接切页 + 定位槽位并选中（原版路径按 GridIndex 千位切页，对 3xxx/4xxx 的自定义页会失败 —— issue 4）。
    /// </summary>
    internal static class RecipeTabUi
    {
        internal const int Cols = 14;
        internal const int Rows = 8;
        internal const int MaxSlots = Cols * Rows;

        internal const int PageItems = 1;
        internal const int PageBuildings = 2;
        internal const int PageSmelt = 3;
        internal const int PageCraft = 4;

        private static readonly FieldInfo FCurrentType = AccessTools.Field(typeof(UIReplicatorWindow), "currentType");
        private static readonly FieldInfo FIndexArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeIndexArray");
        private static readonly FieldInfo FStateArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeStateArray");
        private static readonly FieldInfo FProtoArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeProtoArray");
        private static readonly MethodInfo MTypeClick = AccessTools.Method(typeof(UIReplicatorWindow), "OnTypeButtonClick");
        private static readonly MethodInfo MRefresh = AccessTools.Method(typeof(UIReplicatorWindow), "RefreshRecipeIcons");
        private static readonly MethodInfo MSelectIndex = AccessTools.Method(typeof(UIReplicatorWindow), "SetSelectedRecipeIndex");

        private static UIButton _tabSmelt;
        private static UIButton _tabCraft;
        private static UIReplicatorWindow _window;
        private static bool _warnedMissingFields;
        private static bool _warnedSmeltOverflow;
        private static bool _warnedCraftOverflow;
        private static List<RecipeProto> _smeltCache;
        private static List<RecipeProto> _craftCache;
        private static int _cacheFrame = -1;

        /// <summary>当前是否已注入成功（日志/自检用）。</summary>
        internal static bool TabInjected { get { return _tabSmelt != null && _tabCraft != null; } }

        internal static string DumpFile { get { return Path.Combine(DevConsole.DevDir, "tabs_dump.txt"); } }

        // ------------------------------------------------------------------
        // 1. 注入第 3/4 个标签按钮
        // ------------------------------------------------------------------

        internal static void EnsureTabs(UIReplicatorWindow win)
        {
            if (win == null || _tabSmelt != null || !RecipeTabsFeature.Enabled)
            {
                return;
            }
            UIButton template = win.typeButton2 != null ? win.typeButton2 : win.typeButton1;
            if (template == null)
            {
                WarnMissing("[RecipeTabs] 合成窗口没有 typeButton1/typeButton2，无法克隆自定义页签。");
                return;
            }
            try
            {
                Vector3 delta = Vector3.zero;
                if (win.typeButton1 != null && win.typeButton2 != null)
                {
                    delta = win.typeButton2.transform.localPosition - win.typeButton1.transform.localPosition;
                }
                _tabSmelt = CloneTab(win, template, PageSmelt, RecipeTabsFeature.SmeltTabLabel, delta, 1);
                _tabCraft = CloneTab(win, template, PageCraft, RecipeTabsFeature.CraftTabLabel, delta, 2);
                _window = win;
                if (TabInjected)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[RecipeTabs] 已注入第 {0}/{1} 个标签「{2}」「{3}」（克隆 {4}，无新美术资源）",
                        PageSmelt, PageCraft, RecipeTabsFeature.SmeltTabLabel, RecipeTabsFeature.CraftTabLabel, template.name));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] 注入自定义页签失败（已隔离，原 UI 不受影响）：" + ex);
            }
        }

        private static UIButton CloneTab(UIReplicatorWindow win, UIButton template, int data, string label,
            Vector3 delta, int step)
        {
            GameObject clone = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
            clone.name = "MechDawnTab" + data;
            if (win.typeButton1 != null && win.typeButton2 != null)
            {
                clone.transform.localPosition = win.typeButton2.transform.localPosition + delta * step;
            }
            UIButton button = clone.GetComponent<UIButton>();
            if (button == null)
            {
                UnityEngine.Object.Destroy(clone);
                WarnMissing("[RecipeTabs] 克隆出的对象上没有 UIButton 组件，放弃该页签。");
                return null;
            }
            button.data = data;
            // Unity Instantiate 不复制运行期事件订阅（委托不参与序列化），克隆体的 onClick 是空的，
            // 直接挂自己的处理即可；不需要也无法用 `-=` 清空原按钮的闭包。
            button.onClick += OnTabClicked;
            UnityEngine.UI.Text text = clone.GetComponentInChildren<UnityEngine.UI.Text>(true);
            if (text != null)
            {
                Component localizer = text.GetComponent("Localizer");
                if (localizer != null)
                {
                    UnityEngine.Object.Destroy(localizer);
                }
                text.text = label;
            }
            button.highlighted = false;
            if (button.button != null)
            {
                button.button.interactable = true;
            }
            return button;
        }

        private static void OnTabClicked(int data)
        {
            try
            {
                UIReplicatorWindow win = _window != null ? _window : ResolveWindow();
                if (win == null || MTypeClick == null)
                {
                    return;
                }
                MTypeClick.Invoke(win, new object[] { data });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] 切换页失败：" + ex.Message);
            }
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

        // ------------------------------------------------------------------
        // 2. 页内容：第 3/4 页填充；第 1/2 页不动
        // ------------------------------------------------------------------

        internal static void AfterRefresh(UIReplicatorWindow win)
        {
            if (win == null || !RecipeTabsFeature.Enabled)
            {
                return;
            }
            uint[] indexArray = FIndexArray != null ? FIndexArray.GetValue(win) as uint[] : null;
            uint[] stateArray = FStateArray != null ? FStateArray.GetValue(win) as uint[] : null;
            RecipeProto[] protoArray = FProtoArray != null ? FProtoArray.GetValue(win) as RecipeProto[] : null;
            if (indexArray == null || stateArray == null || protoArray == null)
            {
                WarnMissing("[RecipeTabs] 合成窗口的私有数组字段名与预期不符（游戏版本变更？），自定义页停用。");
                return;
            }
            int page = GetCurrentType(win);
            if (page == PageSmelt)
            {
                FillPage(win, GetSmeltRecipes(win.isInstantItem), indexArray, stateArray, protoArray, ref _warnedSmeltOverflow, "熔炼");
            }
            else if (page == PageCraft)
            {
                FillPage(win, GetCraftRecipes(win.isInstantItem), indexArray, stateArray, protoArray, ref _warnedCraftOverflow, "制造");
            }
            // 第 1/2 页：引擎原样填充，本类不清理、不重排（这是 issue 3/5 的修复点）
        }

        private static void FillPage(UIReplicatorWindow win, List<RecipeProto> recipes,
            uint[] indexArray, uint[] stateArray, RecipeProto[] protoArray, ref bool warnedOverflow, string tabName)
        {
            IconSet iconSet = GameMain.iconSet;
            if (iconSet == null || iconSet.recipeIconIndex == null)
            {
                return;
            }
            // 引擎刚按 GridIndex 千位填过本页（数据迁移后 3xxx/4xxx 会命中），这里清空后按清单顺序重铺
            Array.Clear(indexArray, 0, indexArray.Length);
            Array.Clear(stateArray, 0, stateArray.Length);
            Array.Clear(protoArray, 0, protoArray.Length);

            uint[] icons = iconSet.recipeIconIndex;
            int count = recipes.Count;
            if (count > MaxSlots)
            {
                if (!warnedOverflow)
                {
                    warnedOverflow = true;
                    Plugin.Log.LogWarning(string.Format(
                        "[RecipeTabs]「{0}」页配方 {1} 条超过单页 {2} 格，只显示前 {2} 条（可诊断命令 tabs 查看完整清单，或后续加分页）。",
                        tabName, count, MaxSlots));
                }
                count = MaxSlots;
            }
            for (int i = 0; i < count; i++)
            {
                if (i >= indexArray.Length || i >= stateArray.Length || i >= protoArray.Length)
                {
                    break;
                }
                RecipeProto recipe = recipes[i];
                indexArray[i] = SmeltIcon(recipe, icons, iconSet);
                stateArray[i] = (recipe.Handcraft || win.isInstantItem) ? 0u : 8u;
                protoArray[i] = recipe;
            }
        }

        private static uint SmeltIcon(RecipeProto recipe, uint[] icons, IconSet iconSet)
        {
            if (recipe.ID >= 0 && recipe.ID < icons.Length && icons[recipe.ID] != 0u)
            {
                return icons[recipe.ID];
            }
            // 兜底：配方图标缺失时用产物物品图标（冶炼类配方两者本就一致）
            try
            {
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

        private static List<RecipeProto> GetSmeltRecipes(bool instantItem)
        {
            RefreshCache(instantItem);
            return _smeltCache;
        }

        private static List<RecipeProto> GetCraftRecipes(bool instantItem)
        {
            RefreshCache(instantItem);
            return _craftCache;
        }

        private static void RefreshCache(bool instantItem)
        {
            int frame = Time.frameCount;
            if (_cacheFrame == frame && _smeltCache != null && _craftCache != null)
            {
                return;
            }
            _smeltCache = SmeltRecipeClassifier.CollectSmelt(instantItem);
            _craftCache = SmeltRecipeClassifier.CollectCraft(instantItem);
            _cacheFrame = frame;
        }

        // ------------------------------------------------------------------
        // 3. 按钮高亮 / 可交互修正
        // ------------------------------------------------------------------

        internal static void AfterTypeClick(UIReplicatorWindow win, int type)
        {
            if (win == null || _tabSmelt == null || _tabCraft == null)
            {
                return;
            }
            ApplyButtonState(win.typeButton1, PageItems, type);
            ApplyButtonState(win.typeButton2, PageBuildings, type);
            ApplyButtonState(_tabSmelt, PageSmelt, type);
            ApplyButtonState(_tabCraft, PageCraft, type);
        }

        private static void ApplyButtonState(UIButton button, int page, int currentType)
        {
            if (button == null)
            {
                return;
            }
            bool selected = page == currentType;
            button.highlighted = selected;
            if (button.button != null)
            {
                button.button.interactable = !selected;
            }
        }

        // ------------------------------------------------------------------
        // 4. 点击配方里的物品 → 跳到该物品的配方（issue 4）
        // ------------------------------------------------------------------

        /// <summary>
        /// `UIReplicatorWindow.SetSelectedRecipe(RecipeProto, bool)` 前缀的实现：
        /// 目标配方属于「熔炼」/「制造」页时，切到对应页并按清单索引定位，返回 true = 已处理（跳过原方法）。
        /// 返回 false = 交回原版逻辑（原版配方仍走 GridIndex 千位 1/2 页）。
        /// </summary>
        internal static bool TrySelectInCustomTab(UIReplicatorWindow win, RecipeProto recipe, bool notify)
        {
            if (win == null || recipe == null || !RecipeTabsFeature.Enabled || !TabInjected)
            {
                return false;
            }
            int page;
            List<RecipeProto> list;
            if (SmeltRecipeClassifier.IsSmelting(recipe))
            {
                page = PageSmelt;
                RefreshCache(win.isInstantItem);
                list = _smeltCache;
            }
            else if (SmeltRecipeClassifier.IsCraftTabRecipe(recipe))
            {
                page = PageCraft;
                RefreshCache(win.isInstantItem);
                list = _craftCache;
            }
            else
            {
                return false;
            }
            if (list == null)
            {
                return false;
            }
            int index = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].ID == recipe.ID)
                {
                    index = i;
                    break;
                }
            }
            if (index < 0 || index >= MaxSlots)
            {
                return false;
            }
            try
            {
                if (GetCurrentType(win) != page && MTypeClick != null)
                {
                    MTypeClick.Invoke(win, new object[] { page });
                }
                else
                {
                    AfterRefresh(win);
                }
                if (MSelectIndex != null)
                {
                    MSelectIndex.Invoke(win, new object[] { index, notify });
                }
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] 跳转选中失败（回退原版逻辑，已隔离）：" + ex.Message);
                return false;
            }
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        internal static int GetCurrentType(UIReplicatorWindow win)
        {
            if (win == null || FCurrentType == null)
            {
                return PageItems;
            }
            object value = FCurrentType.GetValue(win);
            return value is int ? (int)value : PageItems;
        }

        internal static void SetCurrentType(UIReplicatorWindow win, int page)
        {
            if (win != null && FCurrentType != null)
            {
                FCurrentType.SetValue(win, page);
            }
        }

        /// <summary>
        /// 诊断（DevConsole `tabs`）：逐页 dump 槽位内容并写 `_dev\tabs_dump.txt`。
        /// 不调用引擎 `OnTypeButtonClick`（窗口刚创建时其内部组件可能未就绪），
        /// 直接把私有 `currentType` 写成目标页再走 `RefreshRecipeIcons`。
        /// </summary>
        internal static string DiagnosePages()
        {
            UIReplicatorWindow win = ResolveWindow();
            if (win == null)
            {
                return "  合成窗口未打开（先执行 openui replicator）";
            }
            if (FCurrentType == null || FIndexArray == null || FProtoArray == null)
            {
                return "  私有成员缺失（currentType/recipeIndexArray/recipeProtoArray）";
            }
            if (FIndexArray.GetValue(win) == null || FProtoArray.GetValue(win) == null)
            {
                return "  合成窗口尚未完成初始化（等 1–2 秒再执行一次 tabs）";
            }
            RefreshCache(win.isInstantItem);
            int originalType = GetCurrentType(win);
            StringBuilder sb = new StringBuilder();
            StringBuilder summary = new StringBuilder();
            sb.AppendLine("===== 合成器页签 dump " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            sb.AppendLine(string.Format("Enabled={0} TabInjected={1} 熔炼清单={2} 条 制造清单={3} 条 单页上限={4}",
                RecipeTabsFeature.Enabled, TabInjected, _smeltCache.Count, _craftCache.Count, MaxSlots));
            summary.AppendLine(string.Format("  熔炼清单={0} 条 / 制造清单={1} 条 / 单页上限={2}",
                _smeltCache.Count, _craftCache.Count, MaxSlots));

            int[] pages = new int[] { PageItems, PageBuildings, PageSmelt, PageCraft };
            List<int>[] pageIds = new List<int>[pages.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                pageIds[i] = new List<int>();
            }
            for (int pi = 0; pi < pages.Length; pi++)
            {
                int page = pages[pi];
                try
                {
                    SetCurrentType(win, page);
                    if (MRefresh != null)
                    {
                        MRefresh.Invoke(win, null);
                    }
                    uint[] indexArray = FIndexArray.GetValue(win) as uint[];
                    RecipeProto[] protoArray = FProtoArray.GetValue(win) as RecipeProto[];
                    sb.AppendLine();
                    sb.AppendLine("---- 页 " + page + " ----");
                    int nonEmpty = 0;
                    if (indexArray != null && protoArray != null)
                    {
                        int n = Math.Min(indexArray.Length, protoArray.Length);
                        for (int slot = 0; slot < n; slot++)
                        {
                            RecipeProto recipe = protoArray[slot];
                            if (indexArray[slot] == 0u || recipe == null)
                            {
                                continue;
                            }
                            nonEmpty++;
                            pageIds[pi].Add(recipe.ID);
                            sb.AppendLine(string.Format("  ({0},{1}) slot={2}: {3}",
                                slot / Cols, slot % Cols, slot, RecipePickerDiagBrief(recipe)));
                        }
                    }
                    sb.AppendLine("  非空格=" + nonEmpty);
                    summary.AppendLine("  页 " + page + " 非空格=" + nonEmpty);
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  页 " + page + " dump 异常：ex:" + ex.Message);
                    summary.AppendLine("  页 " + page + " dump 异常：" + ex.Message);
                }
            }

            // 重复检测：同一 recipe ID 出现在两页
            HashSet<int> seen = new HashSet<int>();
            List<int> duplicates = new List<int>();
            for (int pi = 0; pi < pages.Length; pi++)
            {
                for (int i = 0; i < pageIds[pi].Count; i++)
                {
                    if (!seen.Add(pageIds[pi][i]))
                    {
                        duplicates.Add(pageIds[pi][i]);
                    }
                }
            }
            summary.AppendLine("  跨页重复配方数=" + duplicates.Count
                + (duplicates.Count > 0 ? "（" + string.Join(",", ToStrings(duplicates)) + "）" : ""));
            sb.AppendLine();
            sb.AppendLine("跨页重复配方：" + (duplicates.Count == 0 ? "无" : string.Join(",", ToStrings(duplicates))));

            // ---- 验收摘要（Lead 指定格式）----
            List<int> p1 = pageIds[0];
            List<int> p2 = pageIds[1];
            List<int> p3 = pageIds[2];
            List<int> p4 = pageIds[3];
            summary.AppendLine("  页条数：page1=" + p1.Count + " page2=" + p2.Count + " page3=" + p3.Count + " page4=" + p4.Count);
            StringBuilder first12 = new StringBuilder();
            for (int i = 0; i < p1.Count && i < 12; i++)
            {
                if (i > 0)
                {
                    first12.Append(',');
                }
                first12.Append(p1[i]);
            }
            summary.AppendLine("  page1 前 12 格 ID=[" + first12 + "]");
            summary.AppendLine("  page3 熔点页明细 ID=[" + JoinIds(p3) + "]");
            summary.AppendLine("  page4 制造页明细 ID=[" + JoinIds(p4) + "]");
            summary.AppendLine(string.Format("  交集：page3∩page4={0}，page3∩(page1∪page2)={1}，page4∩(page1∪page2)={2}",
                CountIntersect(p3, p4), CountIntersect(p3, p1) + CountIntersect(p3, p2),
                CountIntersect(p4, p1) + CountIntersect(p4, p2)));
            sb.AppendLine();
            sb.AppendLine("---- 验收摘要 ----");
            sb.AppendLine("  page1 前 12 格 ID=[" + first12 + "]");
            sb.AppendLine("  page3 明细 ID=[" + JoinIds(p3) + "]");
            sb.AppendLine("  page4 明细 ID=[" + JoinIds(p4) + "]");

            // 复位
            try
            {
                SetCurrentType(win, originalType);
                if (MRefresh != null)
                {
                    MRefresh.Invoke(win, null);
                }
            }
            catch
            {
            }

            try
            {
                File.WriteAllText(DumpFile, sb.ToString(), new UTF8Encoding(false));
                summary.AppendLine("  完整逐槽 dump → " + DumpFile);
            }
            catch (Exception ex)
            {
                summary.AppendLine("  写 dump 文件失败：" + ex.Message);
            }
            return summary.ToString();
        }

        /// <summary>
        /// 程序化切到某一页（诊断/取证用：`uitab 3` 后 `shot` 截图）。
        /// 走引擎 `OnTypeButtonClick(page)`，因此高亮/填充/选中清理都按真实点击路径执行。
        /// </summary>
        internal static string SelectPage(int page)
        {
            UIReplicatorWindow win = ResolveWindow();
            if (win == null)
            {
                return "  合成窗口不存在（先 openui replicator）";
            }
            if (page < PageItems || page > PageCraft)
            {
                return "  用法：uitab 1|2|3|4";
            }
            if (!TabInjected && page > PageBuildings)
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
                MTypeClick.Invoke(win, new object[] { page });
                AfterTypeClick(win, page);
                int nonEmpty = 0;
                RecipeProto[] protoArray = FProtoArray != null ? FProtoArray.GetValue(win) as RecipeProto[] : null;
                uint[] indexArray = FIndexArray != null ? FIndexArray.GetValue(win) as uint[] : null;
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
                return string.Format("  已切到第 {0} 页：currentType={1} 非空格={2}", page, GetCurrentType(win), nonEmpty);
            }
            catch (Exception ex)
            {
                return "  切页失败：" + ex.GetType().Name + ": " + ex.Message;
            }
        }

        private static string RecipePickerDiagBrief(RecipeProto r)
        {
            string name;
            try
            {
                name = r.Name.Translate();
            }
            catch
            {
                name = r.Name;
            }
            return string.Format("{0}({1},T{2},G{3})", r.ID, name, (byte)r.Type, r.GridIndex);
        }

        private static string[] ToStrings(List<int> list)
        {
            string[] result = new string[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                result[i] = list[i].ToString();
            }
            return result;
        }

        private static string JoinIds(List<int> list)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }
                sb.Append(list[i]);
            }
            return sb.ToString();
        }

        private static int CountIntersect(List<int> a, List<int> b)
        {
            if (a.Count == 0 || b.Count == 0)
            {
                return 0;
            }
            HashSet<int> set = new HashSet<int>(b);
            int count = 0;
            for (int i = 0; i < a.Count; i++)
            {
                if (set.Contains(a[i]))
                {
                    count++;
                }
            }
            return count;
        }

        internal static void ResetForSession()
        {
            _tabSmelt = null;
            _tabCraft = null;
            _window = null;
            _smeltCache = null;
            _craftCache = null;
            _cacheFrame = -1;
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
