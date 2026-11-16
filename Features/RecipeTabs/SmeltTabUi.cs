using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 「熔炼」标签页的 UI 注入与页内容填充（原型）。
    ///
    /// 引擎事实（GameFull.cs 反编译行号见 NOTES.md）：
    /// - 合成/配方页 `UIReplicatorWindow` 只有 **2 个** SerializeField 标签按钮：
    ///   `typeButton1`/`typeButton2`（GameFull.cs:521483-521487），`_OnCreate` 里写死 `data = 1 / 2`（521677-521678）；
    /// - 页号判定 = `GridIndex / 1000`，且要求 `num == currentType`（522228-522235），`currentType` 是私有 int；
    /// - 每帧 `_OnUpdate` 会 `SetBufferData()` 把 `recipeIndexArray/recipeStateArray` 上传 GPU（521920、522135-522141），
    ///   所以在 `RefreshRecipeIcons` 之后改写数组即可立刻生效；
    /// - 引擎**没有**「增加一页」的运行时 API。新增第 3 个按钮的做法是**克隆已有按钮 GameObject**
    ///   （ProjectOrbitalRing 同法：POR-UIAssemblerWindowPatch.cs:77-117 用 Instantiate + 复制现有 Sprite/Text，
    ///   不需要任何新美术资源）。
    ///
    /// 本类只做三件事：
    /// 1. `_OnCreate` 后克隆 `typeButton2`，改文案为「熔炼」、`data = 3`、接管 `onClick`；
    /// 2. `RefreshRecipeIcons` 后：第 3 页按顺序填充熔炼配方；其它页把熔炼配方从原槽位清掉（「移出去」）；
    /// 3. `OnTypeButtonClick` 后：修正三个按钮的高亮/可交互状态（原方法只认 1/2）。
    /// </summary>
    internal static class SmeltTabUi
    {
        internal const int TabPage = 3;
        internal const int Cols = 14;
        internal const int Rows = 8;
        internal const int MaxSlots = Cols * Rows;

        private static readonly FieldInfo FCurrentType = AccessTools.Field(typeof(UIReplicatorWindow), "currentType");
        private static readonly FieldInfo FIndexArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeIndexArray");
        private static readonly FieldInfo FStateArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeStateArray");
        private static readonly FieldInfo FProtoArray = AccessTools.Field(typeof(UIReplicatorWindow), "recipeProtoArray");
        private static readonly MethodInfo MTypeClick = AccessTools.Method(typeof(UIReplicatorWindow), "OnTypeButtonClick");

        private static UIButton _tabButton;
        private static UIReplicatorWindow _window;
        private static bool _warnedMissingFields;
        private static bool _warnedOverflow;
        private static List<RecipeProto> _cache;
        private static int _cacheFrame = -1;

        /// <summary>当前是否已注入成功（供日志/自检）。</summary>
        internal static bool TabInjected
        {
            get { return _tabButton != null; }
        }

        // ------------------------------------------------------------------
        // 1. 注入第 3 个标签按钮
        // ------------------------------------------------------------------

        internal static void EnsureTabButton(UIReplicatorWindow win)
        {
            if (win == null || _tabButton != null)
            {
                return;
            }
            if (!RecipeTabsFeature.Enabled)
            {
                return;
            }
            UIButton template = win.typeButton2 != null ? win.typeButton2 : win.typeButton1;
            if (template == null)
            {
                LogOnceWarning("[RecipeTabs] 合成窗口没有 typeButton1/typeButton2，无法克隆「熔炼」标签。");
                return;
            }
            try
            {
                GameObject clone = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                clone.name = "MechDawnSmeltTab";
                // 位置：沿 typeButton1 → typeButton2 的位移方向再推一格（不依赖具体坐标）
                if (win.typeButton1 != null && win.typeButton2 != null)
                {
                    Vector3 delta = win.typeButton2.transform.localPosition - win.typeButton1.transform.localPosition;
                    clone.transform.localPosition = win.typeButton2.transform.localPosition + delta;
                }

                UIButton button = clone.GetComponent<UIButton>();
                if (button == null)
                {
                    UnityEngine.Object.Destroy(clone);
                    LogOnceWarning("[RecipeTabs] 克隆出的对象上没有 UIButton 组件，放弃注入。");
                    return;
                }
                button.data = TabPage;
                button.onClick += OnTabClicked;

                // 文案：克隆体的 Text 上可能挂着 Localizer，先摘掉再写死，避免被本地化覆盖
                UnityEngine.UI.Text label = clone.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (label != null)
                {
                    Component localizer = label.GetComponent("Localizer");
                    if (localizer != null)
                    {
                        UnityEngine.Object.Destroy(localizer);
                    }
                    label.text = RecipeTabsFeature.TabLabel;
                }
                button.highlighted = false;

                _tabButton = button;
                _window = win;
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 已注入第 {0} 个标签「{1}」（克隆自 {2}，无新美术资源）",
                    TabPage, RecipeTabsFeature.TabLabel, template.name));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] 注入「熔炼」标签失败（已隔离，原 UI 不受影响）：" + ex);
            }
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
                MTypeClick.Invoke(win, new object[] { TabPage });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] 切换「熔炼」页失败：" + ex.Message);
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
        // 2. 页内容：第 3 页填充 / 其它页移除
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
                if (!_warnedMissingFields)
                {
                    _warnedMissingFields = true;
                    Plugin.Log.LogWarning("[RecipeTabs] 合成窗口的私有数组字段名与预期不符（游戏版本变更？），熔炼页停用。");
                }
                return;
            }

            int page = GetCurrentType(win);
            List<RecipeProto> recipes = GetSmeltRecipes(win.isInstantItem);
            if (page == TabPage)
            {
                FillSmeltPage(win, recipes, indexArray, stateArray, protoArray);
            }
            else
            {
                RemoveSmeltFromPage(page, recipes, indexArray, stateArray, protoArray);
            }
        }

        private static void FillSmeltPage(UIReplicatorWindow win, List<RecipeProto> recipes,
            uint[] indexArray, uint[] stateArray, RecipeProto[] protoArray)
        {
            IconSet iconSet = GameMain.iconSet;
            if (iconSet == null || iconSet.recipeIconIndex == null)
            {
                return;
            }
            uint[] icons = iconSet.recipeIconIndex;
            int count = recipes.Count;
            if (count > MaxSlots)
            {
                if (!_warnedOverflow)
                {
                    _warnedOverflow = true;
                    Plugin.Log.LogWarning(string.Format(
                        "[RecipeTabs] 熔炼配方 {0} 条超过单页 {1} 格，只显示前 {1} 条（后续需加分页）。",
                        count, MaxSlots));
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
                if (recipe.ID < 0 || recipe.ID >= icons.Length)
                {
                    continue;
                }
                indexArray[i] = icons[recipe.ID];
                stateArray[i] = (recipe.Handcraft || win.isInstantItem) ? 0u : 8u;
                protoArray[i] = recipe;
            }
        }

        private static void RemoveSmeltFromPage(int page, List<RecipeProto> recipes,
            uint[] indexArray, uint[] stateArray, RecipeProto[] protoArray)
        {
            for (int i = 0; i < recipes.Count; i++)
            {
                RecipeProto recipe = recipes[i];
                int GridIndex = recipe.GridIndex;
                int recipePage = GridIndex / 1000;
                if (recipePage != page)
                {
                    continue;
                }
                int row = (GridIndex - recipePage * 1000) / 100 - 1;
                int col = GridIndex % 100 - 1;
                if (row < 0 || col < 0 || row >= Rows || col >= Cols)
                {
                    continue;
                }
                int slot = row * Cols + col;
                if (slot < 0 || slot >= indexArray.Length || slot >= stateArray.Length || slot >= protoArray.Length)
                {
                    continue;
                }
                indexArray[slot] = 0u;
                stateArray[slot] = 0u;
                protoArray[slot] = null;
            }
        }

        private static List<RecipeProto> GetSmeltRecipes(bool instantItem)
        {
            // 同一帧内重复刷新（_OnOpen 会连调 OnTypeButtonClick + SetBufferData）时复用缓存，跨帧失效以反映解锁变化
            int frame = Time.frameCount;
            if (_cache != null && _cacheFrame == frame)
            {
                return _cache;
            }
            _cache = SmeltRecipeClassifier.Collect(instantItem);
            _cacheFrame = frame;
            return _cache;
        }

        // ------------------------------------------------------------------
        // 3. 按钮高亮 / 可交互修正
        // ------------------------------------------------------------------

        internal static void AfterTypeClick(UIReplicatorWindow win, int type)
        {
            if (win == null || _tabButton == null)
            {
                return;
            }
            bool selected = type == TabPage;
            _tabButton.highlighted = selected;
            if (_tabButton.button != null)
            {
                _tabButton.button.interactable = !selected;
            }
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        internal static int GetCurrentType(UIReplicatorWindow win)
        {
            if (win == null || FCurrentType == null)
            {
                return 1;
            }
            object value = FCurrentType.GetValue(win);
            return value is int ? (int)value : 1;
        }

        /// <summary>
        /// 诊断（DevConsole `tabs`）：程序化切到第 1/2/3 页并 dump 每页实际槽位内容，
        /// 用于在鼠标注入受限的环境里验证「第 3 页=全部熔炼配方、第 1 页不再出现熔炼配方」。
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
            List<RecipeProto> smeltRecipes = GetSmeltRecipes(win.isInstantItem);
            HashSet<int> smeltIds = new HashSet<int>();
            for (int i = 0; i < smeltRecipes.Count; i++)
            {
                smeltIds.Add(smeltRecipes[i].ID);
            }
            if (FIndexArray.GetValue(win) == null || FProtoArray.GetValue(win) == null)
            {
                return "  合成窗口尚未完成初始化（等 1–2 秒再执行一次 tabs）";
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("  分类器 {0} 条；逐页 dump（非空格/其中熔炼配方数/前 12 个配方 ID）：".Replace("{0}", smeltRecipes.Count.ToString()));
            foreach (int page in new int[] { 1, 2, TabPage })
            {
                try
                {
                    // 不调用引擎 OnTypeButtonClick（窗口刚创建时它内部的 UI 组件/图标刷新可能未就绪 → NRE）。
                    // 直接把私有 currentType 写成目标页，然后走本 MOD 的 AfterRefresh 填/清数组。
                    if (FCurrentType != null)
                    {
                        FCurrentType.SetValue(win, page);
                    }
                    AfterRefresh(win);
                    uint[] indexArray = FIndexArray.GetValue(win) as uint[];
                    RecipeProto[] protoArray = FProtoArray.GetValue(win) as RecipeProto[];
                    int nonEmpty = 0;
                    int smeltOnPage = 0;
                    List<int> ids = new List<int>();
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
                            if (smeltIds.Contains(recipe.ID))
                            {
                                smeltOnPage++;
                            }
                            if (ids.Count < 12)
                            {
                                ids.Add(recipe.ID);
                            }
                        }
                    }
                    sb.AppendLine(string.Format("  page={0} currentType={1} 非空格={2} 熔炼配方数={3} 前12=[{4}]",
                        page, GetCurrentType(win), nonEmpty, smeltOnPage, string.Join(",", ids.ToArray())));
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  page=" + page + " 诊断异常：" + ex.GetType().Name + ": " + ex.Message);
                }
            }
            // 复位到第 1 页并重刷，避免影响玩家
            try
            {
                if (FCurrentType != null)
                {
                    FCurrentType.SetValue(win, 1);
                }
                AfterRefresh(win);
            }
            catch
            {
            }
            return sb.ToString();
        }

        internal static void ResetForSession()
        {
            _tabButton = null;
            _window = null;
            _cache = null;
            _cacheFrame = -1;
        }

        private static void LogOnceWarning(string message)
        {
            if (!_warnedMissingFields)
            {
                _warnedMissingFields = true;
                Plugin.Log.LogWarning(message);
            }
        }
    }
}
