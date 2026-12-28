using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using DSPMechDawn.Features.Slingshot.Ui;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕2715 的目标选择窗口 —— FE（FractionateEverything）风格**独立自建窗口**。
    ///
    /// 与旧方案的区别（用户反馈：顶部字体发光刺眼、下拉互相遮盖）：
    ///   · 旧方案改写原版 `UIEjectorWindow` 的既有控件（隐藏原版文本、把自绘控件塞进原版窗口），
    ///     既脆弱又会继承原版 5x Bloom 发光材质；
    ///   · 新方案**完全不修改原版窗口的任何控件**：判定当前查看的是 2715 时，把原版窗口根节点
    ///     `SetActive(false)` 隐藏，另开一个克隆原版 inserterWindow 底板的 FE 风格窗口。
    ///
    /// 为什么不是 `_OnOpen` Prefix 返回 false 直接跳过：
    ///   `ManualBehaviour._Open()` 先置 `active = true` 才调 `_OnOpen()`，而 `UIGame._OnUpdate` 只在
    ///   `inspectEjectorId` 从 0 → 非 0 的跳变时才调 `OpenEjectorWindow()`。若 Prefix 返回 false，
    ///   原版窗口 `active = true` 但 `factory/player` 未初始化，切到 2311 时 `ejectorId` setter 会走
    ///   `OnEjectorIdChange → factory == null → _Close()`，`_OnClose` 内对 null player 取
    ///   `player.controller` 抛异常（Unity 记 LogError），且 2311 之后不再自动打开。
    ///   因此这里放行 `_OnOpen` 让其完成状态初始化（不产生可见副作用），只隐藏根节点：
    ///   原版 2311 全程走原版生命周期，零侵入。
    ///
    /// 三个补丁 + 自建窗口自身的 Update 组成完整状态机：
    ///   U1 `_OnOpen` Prefix        → 2715：隐藏原版根节点 + 打开自建窗口（0 → 2715 首次打开）
    ///   U2 `_OnUpdate` Postfix     → 2311 → 2715 切换（UIGame 只改 ejectorId，不触发 _Open）
    ///   U3 `_OnClose` Postfix      → 关闭自建窗口
    ///   自建窗口 Update            → 2715 → 2311 切换：关闭自建窗口并恢复原版根节点显示
    ///   `_OnOpen` Finalizer        → 早期存档无太阳帆轨道时原版 orbitPicker 会抛异常，吞掉并让窗口照常
    ///
    /// 文案与控件全部走 FE 移植件：<see cref="FeUiText"/>（material = null，杜绝 5x 过曝）、
    /// <see cref="FeRoundedSprite"/>（运行时圆角九宫格）、<see cref="FeFlatButton"/>、
    /// <see cref="FeComboBox"/>（独立无 Mask Overlay + SetAsLastSibling，展开列表永远在最上层）。
    /// </summary>
    internal static class SlingshotWindow
    {
        // ------------------------------------------------------------------ 窗口与布局常量（窗口左上角为原点）
        private const float WindowWidth = 520f;
        private const float WindowHeight = 320f;
        private const float Margin = 18f;
        private const float LabelWidth = 78f;
        private const float FieldLeft = Margin + LabelWidth + 12f;
        private const float FieldWidth = WindowWidth - FieldLeft - Margin;
        private const float ControlHeight = 30f;
        private const float RowStarTop = 44f;
        private const float RowPlanetTop = 80f;
        private const float LaunchTop = 118f;
        private const float LaunchHeight = 42f;
        private const float CardTop = 172f;
        private const float CardHeight = 96f;
        private const float CardWidth = WindowWidth - Margin * 2f;
        private const float PowerTop = 278f;
        // 〔提示换行〕提示行最多 6 行（长电网提示约 5 行）；换行后窗口/卡片/供电行按 delta 动态下移并扩高。
        private const int HintMaxLines = 6;
        private const float HintLineHeight = 18f;

        private const int LogIntervalTicks = 300;

        // ------------------------------------------------------------------ 自建窗口与控件
        private static FeWindow _window;
        private static FeFlatButton _starButton;
        private static FeFlatButton _planetButton;
        private static RectTransform _starPage;
        private static Text _starPageHeader;
        private static Text _starPageRange;
        private static FeFlatButton _starPageUp;
        private static FeFlatButton _starPageDown;
        private static readonly List<FeFlatButton> _starRows = new List<FeFlatButton>();
        private static int _starPageIndex;
        private const int ListPageRows = 9;
        private const float ListRowHeight = 26f;
        private const float ListTop = 40f;
        // 行星下拉（不分页；行星通常 5 颗，>7 时用滚轮/范围提示兜底）
        private static RectTransform _planetDropRoot;
        private static Text _planetDropRange;
        private static readonly List<FeFlatButton> _planetDropRows = new List<FeFlatButton>();
        private static int _planetFirstRow;
        private static bool _planetDropOpen;
        private static Canvas _windowCanvas;
        private const int PlanetDropRows = 7;
        private const float PlanetDropRowHeight = 26f;
        private const float PlanetDropPadding = 4f;
        private static FeFlatButton _launchButton;
        private static RectTransform _card;
        private static Text _powerLabel;
        private static float _appliedHintHeight = -1f;
        private static Text _phaseValue;
        private static Text _targetValue;
        private static Text _etaValue;
        private static Text _hintValue;
        private static Text _powerValue;

        // ------------------------------------------------------------------ 绑定的原版窗口与建筑状态
        private static UIEjectorWindow _boundWindow;
        private static int _boundEntityId;
        private static SlingshotBuildingState _boundState;

        // ------------------------------------------------------------------ 目标选择（UI 侧）
        private static readonly List<StarData> _stars = new List<StarData>();
        private static readonly List<string> _starLabels = new List<string>();
        private static readonly List<PlanetData> _planets = new List<PlanetData>();
        private static readonly List<string> _planetLabels = new List<string>();
        private static int _uiStarId;
        private static int _uiPlanetId;
        private static string _lastHint = "选择目标星球后点击「弹射」（同星系/跨星系均可）。";
        private static float _nextRebuildTime;
        private static long _lastWarnTick;

        // ------------------------------------------------------------------ 挂载

        /// <summary>
        /// 挂载本窗口的 U1/U2/U3 三个补丁 + U0 finalizer。目标方法缺失时逐项降级（不影响建筑/航行）。
        /// 由 <see cref="SlingshotPatches.Attach"/> 调用，签名保持不变。
        /// </summary>
        internal static void Attach(Harmony harmony)
        {
            try
            {
                if (harmony == null)
                {
                    Plugin.Log.LogWarning("[Slingshot] Harmony 为空，目标选择窗口补丁未挂载");
                    return;
                }
                MethodInfo onOpen = AccessTools.Method(typeof(UIEjectorWindow), "_OnOpen", Type.EmptyTypes);
                MethodInfo onUpdate = AccessTools.Method(typeof(UIEjectorWindow), "_OnUpdate", Type.EmptyTypes);
                MethodInfo onClose = AccessTools.Method(typeof(UIEjectorWindow), "_OnClose", Type.EmptyTypes);

                HarmonyMethod openPrefix = MethodOf(nameof(OnOpenPrefix));
                HarmonyMethod updatePostfix = MethodOf(nameof(OnUpdatePostfix));
                HarmonyMethod closePostfix = MethodOf(nameof(OnClosePostfix));
                HarmonyMethod openFinalizer = MethodOf(nameof(OnOpenFinalizer));

                PatchHook(harmony, onOpen, openPrefix, null, openFinalizer, "U1 UIEjectorWindow._OnOpen.Prefix+Finalizer");
                PatchHook(harmony, onUpdate, null, updatePostfix, null, "U2 UIEjectorWindow._OnUpdate.Postfix");
                PatchHook(harmony, onClose, null, closePostfix, null, "U3 UIEjectorWindow._OnClose.Postfix");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 挂载目标选择窗口补丁失败（已降级，不影响建筑与 DevConsole 发射）：" + ex);
            }
        }

        private static HarmonyMethod MethodOf(string name)
        {
            MethodInfo method = typeof(SlingshotWindow).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
            return method == null ? null : new HarmonyMethod(method);
        }

        private static void PatchHook(Harmony harmony, MethodInfo target, HarmonyMethod prefix, HarmonyMethod postfix,
            HarmonyMethod finalizer, string label)
        {
            try
            {
                if (target == null)
                {
                    Plugin.Log.LogWarning("[Slingshot] 找不到补丁目标（" + label + " 降级；游戏版本可能不匹配）");
                    return;
                }
                harmony.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer);
                Plugin.Log.LogInfo("[Slingshot] 已挂载补丁 " + label);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 挂载补丁失败 " + label + "（已降级）：" + ex);
            }
        }

        // ------------------------------------------------------------------ 补丁方法

        /// <summary>U1：0 → 2715 首次打开。隐藏原版根节点（不碰任何原版控件），立即打开自建窗口。</summary>
        private static void OnOpenPrefix(UIEjectorWindow __instance)
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                int entityId;
                SlingshotBuildingState state;
                if (!TryResolve(__instance, out entityId, out state))
                {
                    return;
                }
                HideVanillaWindow(__instance);
                EnsureWindow(__instance, entityId, state);
            }
            catch (Exception ex)
            {
                LogWarnThrottled("U1 _OnOpen.Prefix", ex);
            }
        }

        /// <summary>U2：2311 → 2715 切换（UIGame 只改 ejectorId，不会重新调 _Open）。</summary>
        private static void OnUpdatePostfix(UIEjectorWindow __instance)
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                int entityId;
                SlingshotBuildingState state;
                if (!TryResolve(__instance, out entityId, out state))
                {
                    return;
                }
                HideVanillaWindow(__instance);
                EnsureWindow(__instance, entityId, state);
            }
            catch (Exception ex)
            {
                LogWarnThrottled("U2 _OnUpdate.Postfix", ex);
            }
        }

        /// <summary>U3：原版窗口关闭 → 自建窗口一起关闭（不在屏幕上残留）。</summary>
        private static void OnClosePostfix(UIEjectorWindow __instance)
        {
            try
            {
                CloseWindow();
                _boundWindow = null;
                _boundEntityId = 0;
                _boundState = null;
            }
            catch (Exception ex)
            {
                LogWarnThrottled("U3 _OnClose.Postfix", ex);
            }
        }

        /// <summary>U0：早期存档可能还没有戴森云/太阳帆轨道，原版 _OnOpen 会抛 IndexOutOfRange，吞掉让窗口照常打开。</summary>
        private static Exception OnOpenFinalizer(Exception __exception)
        {
            if (__exception != null)
            {
                Plugin.Log.LogWarning("[Slingshot] UIEjectorWindow._OnOpen 异常（已兜底，窗口继续打开）：" + __exception);
            }
            return null;
        }

        // ------------------------------------------------------------------ 每帧刷新（自建窗口 Update 回调）

        private static void OnWindowRefresh()
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    CloseWindow();
                    return;
                }
                UIEjectorWindow win = _boundWindow != null ? _boundWindow : CurrentVanillaWindow();
                int entityId;
                SlingshotBuildingState state;
                if (!TryResolve(win, out entityId, out state))
                {
                    // 2715 → 2311 切换或建造被拆：关闭自建窗口，把原版窗口还给原版生命周期。
                    RestoreVanillaWindow(win);
                    CloseWindow();
                    _boundWindow = null;
                    _boundEntityId = 0;
                    _boundState = null;
                    return;
                }
                _boundWindow = win;
                _boundEntityId = entityId;
                _boundState = state;
                HideVanillaWindow(win);
                SyncSelection(state);
                RefreshContent(state);
            }
            catch (Exception ex)
            {
                LogWarnThrottled("窗口刷新", ex);
            }
        }

        // ------------------------------------------------------------------ 窗口生命周期

        private static UIEjectorWindow CurrentVanillaWindow()
        {
            try
            {
                UIRoot root = UIRoot.instance;
                if (root != null && root.uiGame != null)
                {
                    return root.uiGame.ejectorWindow;
                }
            }
            catch
            {
            }
            return null;
        }

        private static void HideVanillaWindow(UIEjectorWindow win)
        {
            if (win == null || win.gameObject == null)
            {
                return;
            }
            if (win.gameObject.activeSelf)
            {
                win.gameObject.SetActive(false);
            }
        }

        private static void RestoreVanillaWindow(UIEjectorWindow win)
        {
            if (win == null || win.gameObject == null)
            {
                return;
            }
            // 只在原版窗口自身仍处于打开态（active）时恢复显示，避免把已经关掉的窗口点亮。
            if (win.active && !win.gameObject.activeSelf)
            {
                win.gameObject.SetActive(true);
            }
        }

        private static void EnsureWindow(UIEjectorWindow win, int entityId, SlingshotBuildingState state)
        {
            if (state == null)
            {
                return;
            }
            if (_window == null || _window.RootObject == null)
            {
                _window = null;
                _window = FeWindow.Create("MechDawnSlingshotWindow", "引力弹弓 · 目标选择",
                    WindowWidth, WindowHeight, RequestCloseFromUi, OnWindowRefresh);
                if (_window == null)
                {
                    Plugin.Log.LogWarning("[Slingshot] 自建目标选择窗口创建失败（原版窗口已被隐藏，"
                        + "可先用 DevConsole 的 slingtarget/slinglaunch 操作）");
                    // 失败兜底：把原版窗口还给玩家，避免"窗口消失且无法操作"。
                    RestoreVanillaWindow(win);
                    return;
                }
                BuildContent();
                Plugin.Log.LogInfo("[Slingshot] 已创建 FE 风格自建目标选择窗口（" + WindowWidth + "x" + WindowHeight + "）");
            }
            _boundWindow = win;
            _boundEntityId = entityId;
            _boundState = state;
            if (!_window.IsOpen)
            {
                _window.AlignTo(win != null ? win.windowTrans : null);
                _window.Open();
                // 打开后立即强制一次设计尺寸（外部曾把根节点宽度改回 290，导致右侧控件溢出）。
                _window.EnforceLayout();
                _lastHint = state.TargetPlanetId > 0
                    ? "已恢复上次目标：" + state.TargetLabel()
                    : "选择目标星球后点击「弹射」（同星系/跨星系均可）。";
            }
            SyncSelection(state);
            RefreshContent(state);
            // 首次打开且存档还没有目标时，默认把下拉里选中的第一颗行星提交为目标，
            // 避免"下拉显示行星、状态行却显示未选择"的不一致（玩家仍可改选）。
            if (state.TargetPlanetId <= 0)
            {
                CommitSelection(state);
                RefreshContent(state);
            }
        }

        private static void CloseWindow()
        {
            if (_window != null)
            {
                _window.Close();
            }
            HideSelectionPages();
            ClosePlanetDropdown();
        }

        /// <summary>右上角关闭按钮：先清除"正在查看"状态，再让原版关闭窗口（否则下一帧会被 UIGame 重新打开）。</summary>
        private static void RequestCloseFromUi()
        {
            try
            {
                Player player = GameMain.mainPlayer;
                if (player != null && player.controller != null && player.controller.actionInspect != null)
                {
                    player.controller.actionInspect.InspectNothing();
                }
            }
            catch (Exception ex)
            {
                LogWarnThrottled("关闭窗口-清除查看目标", ex);
            }
            try
            {
                UIRoot root = UIRoot.instance;
                if (root != null && root.uiGame != null)
                {
                    root.uiGame.ShutEjectorWindow();
                }
            }
            catch (Exception ex)
            {
                LogWarnThrottled("关闭窗口-ShutEjectorWindow", ex);
            }
            CloseWindow();
            _boundWindow = null;
            _boundEntityId = 0;
            _boundState = null;
        }

        // ------------------------------------------------------------------ 内容构建

        private static void BuildContent()
        {
            if (_window == null)
            {
                return;
            }
            RectTransform content = _window.Content;
            if (content == null)
            {
                return;
            }
            // 窗口重建后必须重算提示高度（否则会命中上一窗口的高度缓存而跳过布局）。
            _appliedHintHeight = -1f;
            // 行 1：目标星系（点击打开"选择目标星系"页）
            CreateLabel(content, "star-label", "目标星系", Margin, RowStarTop, LabelWidth, 15,
                FeTextTone.Muted, TextAnchor.MiddleLeft);
            _starButton = FeFlatButton.Create(content, "star-selector", string.Empty, 15,
                new Vector2(FieldWidth, ControlHeight), new Color(1f, 1f, 1f, 0.10f), FeTextTone.Body,
                TextAnchor.MiddleLeft, ShowStarPage);
            if (_starButton != null)
            {
                _starButton.Rect.anchoredPosition = new Vector2(FieldLeft, -RowStarTop);
                _starButton.SetLabel(" （未选择）  ▸");
            }
            // 行 2：目标行星（点击打开"选择目标行星"页）
            CreateLabel(content, "planet-label", "目标行星", Margin, RowPlanetTop, LabelWidth, 15,
                FeTextTone.Muted, TextAnchor.MiddleLeft);
            _planetButton = FeFlatButton.Create(content, "planet-selector", string.Empty, 15,
                new Vector2(FieldWidth, ControlHeight), new Color(1f, 1f, 1f, 0.10f), FeTextTone.Body,
                TextAnchor.MiddleLeft, TogglePlanetDropdown);
            if (_planetButton != null)
            {
                _planetButton.Rect.anchoredPosition = new Vector2(FieldLeft, -RowPlanetTop);
                _planetButton.SetLabel(" （未选择）  ▸");
            }
            // 行 3：弹射按钮
            _launchButton = FeFlatButton.Create(content, "launch-button", "弹射", 18,
                new Vector2(CardWidth, LaunchHeight), new Color(0.55f, 0.27f, 0.07f, 0.95f), FeTextTone.Gold,
                TextAnchor.MiddleCenter, LaunchCurrentTarget);
            if (_launchButton != null)
            {
                _launchButton.Rect.anchoredPosition = new Vector2(Margin, -LaunchTop);
            }
            // 状态卡片（装饰底板）与 4 行状态文本（直接挂 content 层）
            _card = CreateCard(content, Margin, CardTop, CardWidth, CardHeight);
            _phaseValue = CreateStatusRow(content, 0, "阶段");
            _targetValue = CreateStatusRow(content, 1, "目标");
            _etaValue = CreateStatusRow(content, 2, "剩余");
            _hintValue = CreateStatusRow(content, 3, "提示");
            // 供电状态
            _powerLabel = CreateLabel(content, "power-label", "供电", Margin, PowerTop, LabelWidth, 15,
                FeTextTone.Muted, TextAnchor.MiddleLeft);
            _powerValue = FeUiText.Create(content, "power-value", "—", 15, FeTextTone.Body, TextAnchor.MiddleLeft);
            if (_powerValue != null)
            {
                _powerValue.rectTransform.anchoredPosition = new Vector2(FieldLeft, -PowerTop);
                _powerValue.rectTransform.sizeDelta = new Vector2(FieldWidth, ControlHeight);
            }
            // 选择页：与主界面同一批创建（构建期一次建好，运行期只切 active/刷新文字），
            // 彻底避开"运行期动态创建悬浮弹层文字不渲染"的环境问题。
            _starPage = BuildListPage(content, "star-page", "选择目标星系", _starRows,
                OnStarRowClicked, StarPageUp, StarPageDown, HideSelectionPages,
                out _starPageHeader, out _starPageRange, out _starPageUp, out _starPageDown);
            if (_starPage != null)
            {
                _starPage.gameObject.SetActive(false);
            }
            _windowCanvas = _window.Root != null ? _window.Root.GetComponentInParent<Canvas>() : null;
            BuildPlanetDropdown(content);
        }

        /// <summary>
        /// 构建一个"选择页"：不透明整页底板 + 标题 + 返回 + 11 行列表 + 上/下页 + 范围提示。
        /// 所有控件都在窗口构建期创建，运行期只做 SetActive / SetLabel / 换色。
        /// </summary>
        private static RectTransform BuildListPage(RectTransform content, string name, string title,
            List<FeFlatButton> rows, Action<int> onRow, Action onUp, Action onDown, Action onBack,
            out Text header, out Text rangeText, out FeFlatButton up, out FeFlatButton down)
        {
            header = null;
            rangeText = null;
            up = null;
            down = null;
            GameObject pageGo = new GameObject(name, typeof(RectTransform));
            RectTransform page = pageGo.transform as RectTransform;
            page.SetParent(content, false);
            page.anchorMin = new Vector2(0f, 1f);
            page.anchorMax = new Vector2(0f, 1f);
            page.pivot = new Vector2(0f, 1f);
            page.anchoredPosition = Vector2.zero;
            page.sizeDelta = new Vector2(WindowWidth, WindowHeight);

            GameObject bgGo = new GameObject("page-bg", typeof(RectTransform));
            RectTransform bg = bgGo.transform as RectTransform;
            bg.SetParent(page, false);
            bg.anchorMin = Vector2.zero;
            bg.anchorMax = Vector2.one;
            bg.offsetMin = Vector2.zero;
            bg.offsetMax = Vector2.zero;
            Image bgImage = bgGo.AddComponent<Image>();
            bgImage.sprite = FeRoundedSprite.GetFillSprite();
            bgImage.type = Image.Type.Sliced;
            bgImage.color = new Color(0.03f, 0.038f, 0.055f, 0.995f);
            bgImage.raycastTarget = true;

            header = FeUiText.Create(page, name + "-header", title, 16, FeTextTone.Title, TextAnchor.MiddleLeft);
            if (header != null)
            {
                header.rectTransform.anchoredPosition = new Vector2(Margin, -8f);
                header.rectTransform.sizeDelta = new Vector2(300f, 26f);
            }
            FeFlatButton back = FeFlatButton.Create(page, name + "-back", "返回", 14,
                new Vector2(62f, 24f), new Color(0.18f, 0.20f, 0.26f, 0.95f), FeTextTone.Body,
                TextAnchor.MiddleCenter, onBack);
            if (back != null)
            {
                back.Rect.anchoredPosition = new Vector2(WindowWidth - Margin - 62f, -8f);
            }
            rows.Clear();
            for (int i = 0; i < ListPageRows; i++)
            {
                int rowIndex = i;
                FeFlatButton row = FeFlatButton.Create(page, name + "-row" + i, string.Empty, 13,
                    new Vector2(WindowWidth - Margin * 2f, ListRowHeight - 1f),
                    new Color(1f, 1f, 1f, 0.10f), FeTextTone.Body, TextAnchor.MiddleLeft,
                    () => onRow(rowIndex));
                if (row == null)
                {
                    break;
                }
                row.Rect.anchoredPosition = new Vector2(Margin, -(ListTop + i * ListRowHeight));
                // 关键：FeFlatButton 的 label 默认带 6px 垂直内边距，行高小时会被压到 13px，
                // 配合 Truncate 会把 14 号字整行裁掉。这里显式给足高度并允许溢出，保证字形可见。
                if (row.Label != null)
                {
                    row.Label.fontSize = 13;
                    row.Label.verticalOverflow = VerticalWrapMode.Overflow;
                    RectTransform labelRect = row.Label.rectTransform;
                    labelRect.offsetMin = new Vector2(10f, 2f);
                    labelRect.offsetMax = new Vector2(-10f, -2f);
                }
                rows.Add(row);
            }
            float barTop = ListTop + ListPageRows * ListRowHeight + 8f;
            up = FeFlatButton.Create(page, name + "-up", "上页", 14, new Vector2(66f, 24f),
                new Color(0.18f, 0.34f, 0.55f, 0.90f), FeTextTone.Accent, TextAnchor.MiddleCenter, onUp);
            if (up != null)
            {
                up.Rect.anchoredPosition = new Vector2(Margin, -barTop);
            }
            down = FeFlatButton.Create(page, name + "-down", "下页", 14, new Vector2(66f, 24f),
                new Color(0.18f, 0.34f, 0.55f, 0.90f), FeTextTone.Accent, TextAnchor.MiddleCenter, onDown);
            if (down != null)
            {
                down.Rect.anchoredPosition = new Vector2(Margin + 74f, -barTop);
            }
            rangeText = FeUiText.Create(page, name + "-range", string.Empty, 13, FeTextTone.Muted,
                TextAnchor.MiddleRight);
            if (rangeText != null)
            {
                rangeText.rectTransform.anchoredPosition = new Vector2(WindowWidth - Margin - 220f, -barTop);
                rangeText.rectTransform.sizeDelta = new Vector2(220f, 24f);
            }
            return page;
        }

        // ------------------------------------------------------------------ 选择页交互

        private static void ShowStarPage()
        {
            ReceiveStarPage(false);
        }

        // ------------------------------------------------------------------ 行星下拉（构建期预热，不分页）

        /// <summary>
        /// 在窗口构建期就把行星下拉全部建好（底板 + 7 行固定行高 26 + 行 label 显式 rect 高 22 + 范围提示），
        /// 展开只切 SetActive / 刷文字，避免运行期动态创建 Text 的渲染问题。
        /// 字体完整性：行 label 显式 offsetMin(10,2)/offsetMax(-10,-2)（高 22）、字号 13、双向 Overflow。
        /// </summary>
        private static void BuildPlanetDropdown(RectTransform content)
        {
            if (content == null)
            {
                return;
            }
            float height = PlanetDropPadding * 2f + PlanetDropRows * PlanetDropRowHeight;
            GameObject rootGo = new GameObject("planet-dropdown", typeof(RectTransform));
            _planetDropRoot = rootGo.transform as RectTransform;
            _planetDropRoot.SetParent(content, false);
            _planetDropRoot.anchorMin = new Vector2(0f, 1f);
            _planetDropRoot.anchorMax = new Vector2(0f, 1f);
            _planetDropRoot.pivot = new Vector2(0f, 1f);
            _planetDropRoot.anchoredPosition = new Vector2(FieldLeft, -(RowPlanetTop + ControlHeight));
            _planetDropRoot.sizeDelta = new Vector2(FieldWidth, height);

            // 不透明底板：必须给真 sprite（sprite=null 的 Image 在本工程实测不绘制）。
            GameObject bgGo = new GameObject("backdrop", typeof(RectTransform));
            RectTransform bg = bgGo.transform as RectTransform;
            bg.SetParent(_planetDropRoot, false);
            bg.anchorMin = Vector2.zero;
            bg.anchorMax = Vector2.one;
            bg.offsetMin = Vector2.zero;
            bg.offsetMax = Vector2.zero;
            Image bgImage = bgGo.AddComponent<Image>();
            bgImage.sprite = FeRoundedSprite.GetFillSprite();
            bgImage.type = Image.Type.Sliced;
            bgImage.color = new Color(0.03f, 0.038f, 0.055f, 0.99f);
            bgImage.raycastTarget = true;

            GameObject borderGo = new GameObject("border", typeof(RectTransform));
            RectTransform borderRect = borderGo.transform as RectTransform;
            borderRect.SetParent(_planetDropRoot, false);
            borderRect.anchorMin = Vector2.zero;
            borderRect.anchorMax = Vector2.one;
            borderRect.offsetMin = Vector2.zero;
            borderRect.offsetMax = Vector2.zero;
            Image border = borderGo.AddComponent<Image>();
            border.sprite = FeRoundedSprite.GetBorderSprite();
            border.type = Image.Type.Sliced;
            border.color = new Color(0.45f, 0.68f, 0.95f, 0.42f);
            border.raycastTarget = false;

            _planetDropRows.Clear();
            for (int i = 0; i < PlanetDropRows; i++)
            {
                int rowIndex = i;
                FeFlatButton row = FeFlatButton.Create(_planetDropRoot, "planet-row" + i, string.Empty, 13,
                    new Vector2(FieldWidth - PlanetDropPadding * 2f, PlanetDropRowHeight - 2f),
                    new Color(1f, 1f, 1f, 0.10f), FeTextTone.Body, TextAnchor.MiddleLeft,
                    () => OnPlanetDropRowClicked(rowIndex));
                if (row == null)
                {
                    break;
                }
                row.Rect.anchorMin = new Vector2(0f, 1f);
                row.Rect.anchorMax = new Vector2(0f, 1f);
                row.Rect.pivot = new Vector2(0f, 1f);
                row.Rect.anchoredPosition = new Vector2(PlanetDropPadding, -(PlanetDropPadding + i * PlanetDropRowHeight));
                if (row.Label != null)
                {
                    row.Label.fontSize = 13;
                    row.Label.alignment = TextAnchor.MiddleLeft;
                    row.Label.horizontalOverflow = HorizontalWrapMode.Overflow;
                    row.Label.verticalOverflow = VerticalWrapMode.Overflow;
                    row.Label.rectTransform.anchorMin = Vector2.zero;
                    row.Label.rectTransform.anchorMax = Vector2.one;
                    row.Label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                    row.Label.rectTransform.offsetMin = new Vector2(10f, 2f);
                    row.Label.rectTransform.offsetMax = new Vector2(-10f, -2f);
                }
                _planetDropRows.Add(row);
            }

            _planetDropRange = FeUiText.Create(_planetDropRoot, "planet-dropdown-range", string.Empty, 11,
                FeTextTone.Muted, TextAnchor.MiddleRight);
            if (_planetDropRange != null)
            {
                _planetDropRange.rectTransform.anchorMin = new Vector2(0f, 1f);
                _planetDropRange.rectTransform.anchorMax = new Vector2(0f, 1f);
                _planetDropRange.rectTransform.pivot = new Vector2(0f, 1f);
                _planetDropRange.rectTransform.anchoredPosition = new Vector2(PlanetDropPadding, -height + PlanetDropPadding);
                _planetDropRange.rectTransform.sizeDelta = new Vector2(FieldWidth - PlanetDropPadding * 2f, 14f);
            }
            _planetDropRoot.gameObject.SetActive(false);
            _planetDropOpen = false;
        }

        private static void TogglePlanetDropdown()
        {
            if (_planetDropOpen)
            {
                ClosePlanetDropdown();
                return;
            }
            if (_planetDropRoot == null)
            {
                return;
            }
            if (_starPage != null && _starPage.gameObject.activeSelf)
            {
                _starPage.gameObject.SetActive(false);
            }
            RebuildPlanets();
            int selected = IndexOfPlanet(_uiPlanetId);
            int maxFirst = Mathf.Max(0, _planets.Count - PlanetDropRows);
            _planetFirstRow = selected >= PlanetDropRows ? Mathf.Clamp(selected - PlanetDropRows + 1, 0, maxFirst) : 0;
            RefreshPlanetDropdown();
            _planetDropRoot.gameObject.SetActive(true);
            _planetDropRoot.SetAsLastSibling();
            _planetDropOpen = true;
            UpdateSelectorLabels();
        }

        private static void ClosePlanetDropdown()
        {
            if (!_planetDropOpen)
            {
                return;
            }
            _planetDropOpen = false;
            if (_planetDropRoot != null)
            {
                _planetDropRoot.gameObject.SetActive(false);
            }
            UpdateSelectorLabels();
        }

        /// <summary>每帧：滚轮滚动（行星>7 时）+ 点空白收起。</summary>
        private static void TickPlanetDropdown()
        {
            if (!_planetDropOpen || _planetDropRoot == null)
            {
                return;
            }
            try
            {
                if (_planets.Count > PlanetDropRows)
                {
                    float wheel = 0f;
                    try
                    {
                        wheel = Input.mouseScrollDelta.y;
                    }
                    catch
                    {
                    }
                    try
                    {
                        float axis = Input.GetAxis("Mouse ScrollWheel");
                        if (Mathf.Abs(axis) > Mathf.Abs(wheel))
                        {
                            wheel = axis;
                        }
                    }
                    catch
                    {
                    }
                    if (Mathf.Abs(wheel) > 0.01f)
                    {
                        int maxFirst = Mathf.Max(0, _planets.Count - PlanetDropRows);
                        int next = Mathf.Clamp(_planetFirstRow + (wheel > 0f ? -1 : 1), 0, maxFirst);
                        if (next != _planetFirstRow)
                        {
                            _planetFirstRow = next;
                            RefreshPlanetDropdown();
                        }
                    }
                }
                if (!Input.GetMouseButtonDown(0))
                {
                    return;
                }
                Vector2 mouse = Input.mousePosition;
                Camera camera = _windowCanvas != null && _windowCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? _windowCanvas.worldCamera
                    : null;
                if (RectTransformUtility.RectangleContainsScreenPoint(_planetDropRoot, mouse, camera))
                {
                    return;
                }
                if (_planetButton != null
                    && RectTransformUtility.RectangleContainsScreenPoint(_planetButton.Rect, mouse, camera))
                {
                    return;
                }
                ClosePlanetDropdown();
            }
            catch
            {
            }
        }

        private static void RefreshPlanetDropdown()
        {
            if (_planetDropRoot == null)
            {
                return;
            }
            int visible = Mathf.Min(_planets.Count, PlanetDropRows);
            if (visible <= 0)
            {
                ClosePlanetDropdown();
                return;
            }
            int maxFirst = Mathf.Max(0, _planets.Count - PlanetDropRows);
            _planetFirstRow = Mathf.Clamp(_planetFirstRow, 0, maxFirst);
            float height = PlanetDropPadding * 2f + visible * PlanetDropRowHeight;
            _planetDropRoot.sizeDelta = new Vector2(FieldWidth, height);
            int selected = IndexOfPlanet(_uiPlanetId);
            for (int i = 0; i < _planetDropRows.Count; i++)
            {
                FeFlatButton row = _planetDropRows[i];
                if (row == null)
                {
                    continue;
                }
                int idx = _planetFirstRow + i;
                bool has = i < visible && idx < _planets.Count;
                row.SetVisible(has);
                if (!has)
                {
                    continue;
                }
                row.SetLabel((idx + 1) + "  " + _planetLabels[idx]);
                bool isSelected = idx == selected;
                row.SetTone(isSelected ? FeTextTone.Title : FeTextTone.Body);
                row.SetBaseColor(isSelected
                    ? new Color(0.24f, 0.55f, 0.92f, 0.62f)
                    : new Color(1f, 1f, 1f, 0.10f));
                row.Rect.sizeDelta = new Vector2(FieldWidth - PlanetDropPadding * 2f, PlanetDropRowHeight - 2f);
                row.Rect.anchoredPosition = new Vector2(PlanetDropPadding,
                    -(PlanetDropPadding + i * PlanetDropRowHeight));
            }
            if (_planetDropRange != null)
            {
                bool showRange = _planets.Count > PlanetDropRows;
                _planetDropRange.gameObject.SetActive(showRange);
                if (showRange)
                {
                    int first = _planetFirstRow + 1;
                    int last = Mathf.Min(_planets.Count, _planetFirstRow + PlanetDropRows);
                    _planetDropRange.text = first + "-" + last + " / " + _planets.Count;
                    _planetDropRange.rectTransform.anchoredPosition =
                        new Vector2(PlanetDropPadding, -height + PlanetDropPadding);
                }
            }
        }

        private static void OnPlanetDropRowClicked(int rowIndex)
        {
            int idx = _planetFirstRow + rowIndex;
            if (idx < 0 || idx >= _planets.Count)
            {
                return;
            }
            _uiPlanetId = _planets[idx].id;
            SlingshotBuildingState state = _boundState;
            if (state != null)
            {
                CommitSelection(state);
            }
            ClosePlanetDropdown();
            UpdateSelectorLabels();
        }

        private static string DescribePlanetDropdown()
        {
            if (_planetDropRoot == null)
            {
                return "null";
            }
            int maxFirst = Mathf.Max(0, _planets.Count - PlanetDropRows);
            int first = Mathf.Clamp(_planetFirstRow, 0, maxFirst) + 1;
            int last = Mathf.Min(_planets.Count, Mathf.Clamp(_planetFirstRow, 0, maxFirst) + PlanetDropRows);
            return "open=" + _planetDropOpen + " count=" + _planets.Count
                + " rows=" + PlanetDropRows + " range="
                + (_planets.Count > 0 ? (first + "-" + last + " / " + _planets.Count) : "0 / 0");
        }

        private static void ReceiveStarPage(bool hideOnly)
        {
            ClosePlanetDropdown();
            RebuildLists();
            _starPageIndex = Mathf.Max(0, IndexOfStar(_uiStarId)) / ListPageRows;
            RefreshStarPage();
            if (_starPage != null)
            {
                _starPage.gameObject.SetActive(true);
                _starPage.SetAsLastSibling();
            }
        }

        private static void HideSelectionPages()
        {
            if (_starPage != null)
            {
                _starPage.gameObject.SetActive(false);
            }
        }

        private static void StarPageUp()
        {
            ChangeStarPage(-1);
        }

        private static void StarPageDown()
        {
            ChangeStarPage(1);
        }

        private static int StarPageCount()
        {
            return Mathf.Max(1, Mathf.CeilToInt((float)_stars.Count / ListPageRows));
        }

        private static void ChangeStarPage(int delta)
        {
            _starPageIndex = Mathf.Clamp(_starPageIndex + delta, 0, StarPageCount() - 1);
            RefreshStarPage();
        }

        private static void RefreshStarPage()
        {
            if (_starPage == null)
            {
                return;
            }
            int pageCount = StarPageCount();
            _starPageIndex = Mathf.Clamp(_starPageIndex, 0, pageCount - 1);
            int first = _starPageIndex * ListPageRows;
            int last = Mathf.Min(_stars.Count, first + ListPageRows);
            int selected = IndexOfStar(_uiStarId);
            for (int i = 0; i < _starRows.Count; i++)
            {
                FeFlatButton row = _starRows[i];
                if (row == null)
                {
                    continue;
                }
                int idx = first + i;
                bool has = idx < last;
                row.SetVisible(has);
                if (!has)
                {
                    continue;
                }
                row.SetLabel((idx + 1) + "  " + _starLabels[idx]);
                bool isSelected = idx == selected;
                row.SetTone(isSelected ? FeTextTone.Title : FeTextTone.Body);
                row.SetBaseColor(isSelected ? new Color(0.24f, 0.55f, 0.92f, 0.55f) : new Color(1f, 1f, 1f, 0.10f));
            }
            if (_starPageHeader != null)
            {
                _starPageHeader.text = "选择目标星系（第 " + (_starPageIndex + 1) + "/" + pageCount + " 页）";
            }
            if (_starPageRange != null)
            {
                _starPageRange.text = _stars.Count > 0
                    ? ((first + 1) + "-" + last + " / " + _stars.Count)
                    : "0 / 0";
            }
            if (_starPageUp != null)
            {
                _starPageUp.SetInteractable(_starPageIndex > 0);
            }
            if (_starPageDown != null)
            {
                _starPageDown.SetInteractable(_starPageIndex < pageCount - 1);
            }
        }

        private static void OnStarRowClicked(int rowIndex)
        {
            int idx = _starPageIndex * ListPageRows + rowIndex;
            if (idx < 0 || idx >= _stars.Count)
            {
                return;
            }
            _uiStarId = _stars[idx].id;
            _uiPlanetId = 0;
            RebuildPlanets();
            SlingshotBuildingState state = _boundState;
            if (state != null)
            {
                if (_uiPlanetId > 0)
                {
                    CommitSelection(state);
                }
                else
                {
                    _lastHint = "该星系没有可选的目标行星（弹弓所在星球不可选）";
                }
            }
            HideSelectionPages();
        }

        private static void UpdateSelectorLabels()
        {
            if (_starButton != null)
            {
                int index = IndexOfStar(_uiStarId);
                string label = index >= 0 && index < _starLabels.Count ? _starLabels[index] : "（未选择）";
                _starButton.SetLabel(" " + label + "  ▸");
            }
            if (_planetButton != null)
            {
                int index = IndexOfPlanet(_uiPlanetId);
                string label = index >= 0 && index < _planetLabels.Count ? _planetLabels[index] : "（未选择）";
                _planetButton.SetLabel(" " + label + (_planetDropOpen ? "  ▴" : "  ▸"));
            }
        }

        private static Text CreateLabel(RectTransform parent, string name, string text, float left, float top,
            float width, int fontSize, FeTextTone tone, TextAnchor alignment)
        {
            Text label = FeUiText.Create(parent, name, text, fontSize, tone, alignment);
            if (label == null)
            {
                return null;
            }
            RectTransform rect = label.rectTransform;
            rect.anchoredPosition = new Vector2(left, -top);
            rect.sizeDelta = new Vector2(width, ControlHeight);
            return label;
        }

        /// <summary>圆角卡片底板（FeRoundedSprite 填充 + 描边），返回卡片容器。</summary>
        private static RectTransform CreateCard(RectTransform parent, float left, float top, float width, float height)
        {
            GameObject cardGo = new GameObject("status-card", typeof(RectTransform));
            RectTransform card = cardGo.transform as RectTransform;
            card.SetParent(parent, false);
            card.anchorMin = new Vector2(0f, 1f);
            card.anchorMax = new Vector2(0f, 1f);
            card.pivot = new Vector2(0f, 1f);
            card.anchoredPosition = new Vector2(left, -top);
            card.sizeDelta = new Vector2(width, height);
            Image background = cardGo.AddComponent<Image>();
            background.sprite = FeRoundedSprite.GetFillSprite();
            background.type = Image.Type.Sliced;
            background.color = new Color(1f, 1f, 1f, 0.045f);
            background.raycastTarget = false;

            GameObject borderGo = new GameObject("border", typeof(RectTransform));
            RectTransform borderRect = borderGo.transform as RectTransform;
            borderRect.SetParent(card, false);
            borderRect.anchorMin = Vector2.zero;
            borderRect.anchorMax = Vector2.one;
            borderRect.pivot = new Vector2(0.5f, 0.5f);
            borderRect.offsetMin = Vector2.zero;
            borderRect.offsetMax = Vector2.zero;
            Image border = borderGo.AddComponent<Image>();
            border.sprite = FeRoundedSprite.GetBorderSprite();
            border.type = Image.Type.Sliced;
            border.color = new Color(0.55f, 0.72f, 1f, 0.16f);
            border.raycastTarget = false;
            return card;
        }

        /// <summary>
        /// 一行状态文字（左侧语义标签 + 右侧内容值），两者都直接挂在 content 层。
        /// 实机反馈：挂在卡片容器下的 value Text 不渲染（同内容挂 content 层则正常），
        /// 因此这里统一走"绝对坐标 + content 层"，卡片只当装饰底板。
        /// </summary>
        private static Text CreateStatusRow(RectTransform parent, int index, string label)
        {
            float top = CardTop + 8f + index * 22f;
            CreateLabel(parent, "status-" + index + "-label", label, Margin + 12f, top, 46f, 14,
                FeTextTone.Muted, TextAnchor.MiddleLeft);
            Text value = FeUiText.Create(parent, "status-" + index + "-value", "—", 14,
                FeTextTone.Body, TextAnchor.MiddleLeft);
            if (value == null)
            {
                return null;
            }
            value.enabled = true;
            bool isHint = index >= 3;
            if (isHint)
            {
                // 「提示」：自动换行、最多 6 行，不做 Overflow/截断；高度由 ApplyHintLayout 动态算。
                value.horizontalOverflow = HorizontalWrapMode.Wrap;
                value.verticalOverflow = VerticalWrapMode.Overflow;
            }
            else
            {
                // 阶段/目标/剩余：保持单行。
                value.horizontalOverflow = HorizontalWrapMode.Overflow;
                value.verticalOverflow = VerticalWrapMode.Truncate;
            }
            value.rectTransform.anchoredPosition = new Vector2(Margin + 62f, -top);
            float width = isHint
                ? WindowWidth - (Margin + 62f) - Margin
                : WindowWidth - Margin - (Margin + 62f) - 12f;
            value.rectTransform.sizeDelta = new Vector2(width, ControlHeight);
            return value;
        }

        /// <summary>
        /// 提示行自适应：按当前换行结果测量提示高度，把状态卡/供电行/窗口一起下移扩高；
        /// 提示为空或单行时 delta=0，恢复原始 320 高（满足"提示为空恢复原高度"）。
        /// </summary>
        private static void ApplyHintLayout(string hint)
        {
            if (_hintValue == null)
            {
                return;
            }
            float width = WindowWidth - (Margin + 62f) - Margin;
            float hintHeight = MeasureWrapHeight(_hintValue, hint, width,
                ControlHeight, HintMaxLines * HintLineHeight + 6f);
            if (Mathf.Abs(hintHeight - _appliedHintHeight) < 0.5f)
            {
                return;
            }
            _appliedHintHeight = hintHeight;
            _hintValue.rectTransform.sizeDelta = new Vector2(width, hintHeight);
            float delta = Mathf.Max(0f, hintHeight - ControlHeight);
            if (_card != null)
            {
                _card.sizeDelta = new Vector2(CardWidth, CardHeight + delta);
            }
            if (_powerLabel != null)
            {
                _powerLabel.rectTransform.anchoredPosition = new Vector2(Margin, -(PowerTop + delta));
            }
            if (_powerValue != null)
            {
                _powerValue.rectTransform.anchoredPosition = new Vector2(FieldLeft, -(PowerTop + delta));
            }
            float windowHeight = WindowHeight + delta;
            if (_window != null)
            {
                _window.SetDesignHeight(windowHeight);
            }
            if (_starPage != null)
            {
                // 星系选择页是整页覆盖层，必须跟随窗口高度，否则底部留白/被裁。
                _starPage.sizeDelta = new Vector2(WindowWidth, windowHeight);
            }
        }

        /// <summary>
        /// 用 uGUI 的布局文本生成器测"按指定宽度换行后"的高度（不触发 Canvas 重建）。
        /// 结果夹在 [minHeight, maxHeight]，异常时退回单行高度。
        /// </summary>
        private static float MeasureWrapHeight(Text text, string content, float width, float minHeight,
            float maxHeight)
        {
            if (text == null)
            {
                return minHeight;
            }
            try
            {
                TextGenerationSettings settings = text.GetGenerationSettings(new Vector2(width, 0f));
                settings.horizontalOverflow = HorizontalWrapMode.Wrap;
                settings.verticalOverflow = VerticalWrapMode.Overflow;
                float height = text.cachedTextGeneratorForLayout
                    .GetPreferredHeight(content ?? string.Empty, settings) / text.pixelsPerUnit;
                return Mathf.Clamp(height, minHeight, maxHeight);
            }
            catch
            {
                return minHeight;
            }
        }

        // ------------------------------------------------------------------ 数据同步

        /// <summary>把逻辑层的目标行星同步到下拉选择，并按 0.5s 节流重建候选列表（距离/航时会缓慢变化）。</summary>
        private static void SyncSelection(SlingshotBuildingState state)
        {
            if (state == null)
            {
                return;
            }
            int targetPlanetId = state.TargetPlanetId;
            if (targetPlanetId > 0 && targetPlanetId != _uiPlanetId)
            {
                _uiPlanetId = targetPlanetId;
                PlanetData target = SlingshotBuildingCore.PlanetById(targetPlanetId);
                _uiStarId = target != null && target.star != null ? target.star.id : 0;
            }
            bool due = Time.realtimeSinceStartup >= _nextRebuildTime;
            if (due)
            {
                _nextRebuildTime = Time.realtimeSinceStartup + 0.5f;
                RebuildLists();
            }
        }

        /// <summary>
        /// 重建候选星系/行星列表与显示文案（v3.0：含本星系，星系按距当前星系由近到远；
        /// 行星由 <see cref="SlingshotBuildingCore.PlanetsOfStar"/> 按距玩家距离排序）。
        /// </summary>
        private static void RebuildLists()
        {
            try
            {
                List<StarData> stars = SlingshotBuildingCore.CandidateStars();
                _stars.Clear();
                _stars.AddRange(stars);
                _starLabels.Clear();
                StarData current = SlingshotBuildingCore.CurrentStar();
                for (int i = 0; i < _stars.Count; i++)
                {
                    StarData star = _stars[i];
                    if (current != null && star.id == current.id)
                    {
                        _starLabels.Add(SlingshotBuildingCore.StarName(star) + "（本星系）");
                        continue;
                    }
                    double ly = SlingshotBuildingCore.StarDistanceLY(current, star);
                    _starLabels.Add(SlingshotBuildingCore.StarName(star) + "（" + ly.ToString("0.0") + " ly）");
                }
                if (_uiStarId <= 0 || IndexOfStar(_uiStarId) < 0)
                {
                    _uiStarId = _stars.Count > 0 ? _stars[0].id : 0;
                }
                RebuildPlanets();
            }
            catch (Exception ex)
            {
                LogWarnThrottled("重建目标列表", ex);
            }
        }

        private static void RebuildPlanets()
        {
            _planets.Clear();
            _planetLabels.Clear();
            StarData star = null;
            for (int i = 0; i < _stars.Count; i++)
            {
                if (_stars[i].id == _uiStarId)
                {
                    star = _stars[i];
                    break;
                }
            }
            if (star != null)
            {
                // 排除弹弓所在星球（同星系其他行星/卫星仍全部可选；跨星系不受影响）。
                int sourcePlanetId = _boundState != null ? _boundState.PlanetId : 0;
                if (sourcePlanetId <= 0 && GameMain.localPlanet != null)
                {
                    sourcePlanetId = GameMain.localPlanet.id;
                }
                _planets.AddRange(SlingshotBuildingCore.PlanetsOfStar(star, sourcePlanetId));
                for (int i = 0; i < _planets.Count; i++)
                {
                    PlanetData planet = _planets[i];
                    string name = string.IsNullOrEmpty(planet.displayName) ? ("星球#" + planet.id) : planet.displayName;
                    string type = string.IsNullOrEmpty(planet.typeString) ? string.Empty : (" · " + planet.typeString);
                    double au = SlingshotBuildingCore.PlanetDistanceAU(planet);
                    _planetLabels.Add(name + type + "（" + au.ToString("0.0") + " AU，约 "
                        + SlingshotVoyage.EtaText(au) + "）");
                }
            }
            if (_uiPlanetId <= 0 || IndexOfPlanet(_uiPlanetId) < 0)
            {
                _uiPlanetId = _planets.Count > 0 ? _planets[0].id : 0;
            }
        }

        private static int IndexOfStar(int starId)
        {
            for (int i = 0; i < _stars.Count; i++)
            {
                if (_stars[i].id == starId)
                {
                    return i;
                }
            }
            return -1;
        }

        private static int IndexOfPlanet(int planetId)
        {
            for (int i = 0; i < _planets.Count; i++)
            {
                if (_planets[i].id == planetId)
                {
                    return i;
                }
            }
            return -1;
        }

        // ------------------------------------------------------------------ 下拉回调

        private static void CommitSelection(SlingshotBuildingState state)
        {
            if (state == null || _uiPlanetId <= 0)
            {
                return;
            }
            string reason;
            if (!SlingshotBuildingCore.IsTargetValid(_uiPlanetId, state.PlanetId, out reason))
            {
                _lastHint = reason;
                return;
            }
            PlanetData target = SlingshotBuildingCore.PlanetById(_uiPlanetId);
            state.TargetPlanetId = _uiPlanetId;
            state.TargetStarId = target != null && target.star != null ? target.star.id : 0;
            if (!SlingshotVoyage.IsCharging)
            {
                state.Status = SlingshotStatus.Idle;
                state.StatusTick = SlingshotBuildingCore.CurrentTick;
            }
            _lastHint = "已选择目标：" + SlingshotBuildingCore.PlanetName(_uiPlanetId)
                + "（" + SlingshotBuildingCore.StarName(target != null ? target.star : null) + "）";
            Plugin.Log.LogInfo("[Slingshot] UI 选择目标：planet=" + _uiPlanetId + "（"
                + SlingshotBuildingCore.PlanetName(_uiPlanetId) + "）");
        }

        /// <summary>〔0.13.0〕把发射结果（成功/拒绝原因）回显到窗口「提示」行；供 DevConsole 验证长文本换行与动态扩高。</summary>
        internal static void NotifyLaunchResult(string message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                _lastHint = message;
            }
        }

        /// <summary>「弹射」按钮：校验并进入蓄能/发射（仍走 SlingshotVoyage.TryStartCharge 的 2m→3m 校验链）。</summary>
        private static void LaunchCurrentTarget()
        {
            try
            {
                SlingshotBuildingState state = _boundState;
                if (state == null)
                {
                    UIRealtimeTip.PopupAhead("找不到引力弹弓建筑状态");
                    return;
                }
                PlanetData localPlanet = GameMain.localPlanet;
                PlanetFactory factory = localPlanet != null && localPlanet.factory != null
                    ? localPlanet.factory
                    : SlingshotVoyage.FindFactory(state.PlanetId);
                if (factory == null)
                {
                    _lastHint = "必须在引力弹弓所在星球的地表发射";
                    UIRealtimeTip.PopupAhead(_lastHint);
                    return;
                }
                CommitSelection(state);
                string message;
                if (!SlingshotVoyage.TryStartCharge(factory, state, out message))
                {
                    _lastHint = string.IsNullOrEmpty(message) ? "发射被拒绝" : message;
                    Plugin.Log.LogInfo("[Slingshot] 发射被拒绝：" + message);
                    UIRealtimeTip.PopupAhead(_lastHint);
                    return;
                }
                _lastHint = "已开始蓄能：请留在建筑 " + SlingshotConfig.TriggerMeters.ToString("0.#") + " m 内";
                Plugin.Log.LogInfo("[Slingshot] 玩家点击「弹射」：entity=" + state.EntityId
                    + " target=" + state.TargetPlanetId);
            }
            catch (Exception ex)
            {
                LogWarnThrottled("弹射按钮", ex);
            }
        }

        // ------------------------------------------------------------------ 状态文案

        private static void RefreshContent(SlingshotBuildingState state)
        {
            if (state == null)
            {
                return;
            }
            if (_phaseValue != null)
            {
                FeTextTone tone;
                _phaseValue.text = BuildPhaseText(state, out tone);
                FeUiText.Apply(_phaseValue, tone);
            }
            if (_targetValue != null)
            {
                _targetValue.text = BuildTargetText(state);
                FeUiText.Apply(_targetValue, state.TargetPlanetId > 0 ? FeTextTone.Body : FeTextTone.Muted);
            }
            if (_etaValue != null)
            {
                _etaValue.text = BuildEtaText(state);
                FeUiText.Apply(_etaValue, FeTextTone.Accent);
            }
            if (_hintValue != null)
            {
                _hintValue.text = _lastHint;
                FeUiText.Apply(_hintValue, FeTextTone.Muted);
                ApplyHintLayout(_lastHint);
            }
            if (_powerValue != null)
            {
                FeTextTone tone;
                _powerValue.text = BuildPowerText(state, out tone);
                FeUiText.Apply(_powerValue, tone);
            }
            if (_launchButton != null)
            {
                bool busy = SlingshotVoyage.Occupied;
                _launchButton.SetInteractable(!busy);
                _launchButton.SetLabel(SlingshotVoyage.IsCharging ? "蓄能中…"
                    : (SlingshotVoyage.IsActive ? "航行中…" : "弹射"));
                _launchButton.SetTone(busy ? FeTextTone.Muted : FeTextTone.Gold);
            }
            UpdateSelectorLabels();
            if (_starPage != null && _starPage.gameObject.activeSelf)
            {
                RefreshStarPage();
            }
            if (_planetDropOpen)
            {
                RefreshPlanetDropdown();
            }
            TickPlanetDropdown();
        }

        private static string BuildPhaseText(SlingshotBuildingState state, out FeTextTone tone)
        {
            tone = FeTextTone.Body;
            if (SlingshotVoyage.IsCharging)
            {
                tone = FeTextTone.Accent;
                long elapsed = SlingshotBuildingCore.CurrentTick - SlingshotVoyage.PhaseStartTick;
                long total = SlingshotVoyage.ChargeTicksTotal;
                int percent = total > 0 ? (int)Math.Min(100L, elapsed * 100L / total) : 100;
                return "蓄能中 " + percent + "%（请留在建筑 " + SlingshotConfig.TriggerMeters.ToString("0.#") + " m 内）";
            }
            switch (SlingshotVoyage.Phase)
            {
                case VoyagePhase.Takeoff:
                    tone = FeTextTone.Positive;
                    return "弹射离地中…";
                case VoyagePhase.Cruise:
                    tone = FeTextTone.Positive;
                    return "巡航中 · " + SlingshotVoyage.SpeedText();
                case VoyagePhase.Arriving:
                    tone = FeTextTone.Positive;
                    return "到达段 · 原版降速中";
            }
            if (state == null)
            {
                tone = FeTextTone.Warning;
                return "状态未知";
            }
            switch (state.Status)
            {
                case SlingshotStatus.TargetInvalid:
                    tone = FeTextTone.Warning;
                    return "目标无效（请重新选择目标）";
                case SlingshotStatus.NotNear:
                    tone = FeTextTone.Warning;
                    return "不在触发范围内";
                case SlingshotStatus.LowEnergy:
                    tone = FeTextTone.Warning;
                    return "机甲核心能量上限不足";
                case SlingshotStatus.NotOnPlanet:
                    tone = FeTextTone.Warning;
                    return "不在行星表面";
                case SlingshotStatus.NoTarget:
                    tone = FeTextTone.Warning;
                    return "尚未选择目标";
                default:
                    return state.TargetPlanetId > 0 ? "空闲 · 可发射" : "空闲 · 请先选择目标";
            }
        }

        private static string BuildTargetText(SlingshotBuildingState state)
        {
            if (state == null || state.TargetPlanetId <= 0)
            {
                return "（未选择）";
            }
            PlanetData target = SlingshotBuildingCore.PlanetById(state.TargetPlanetId);
            if (target == null)
            {
                return state.TargetLabel();
            }
            double au = SlingshotBuildingCore.PlanetDistanceAU(target);
            return state.TargetLabel() + "（" + au.ToString("0.0") + " AU）";
        }

        private static string BuildEtaText(SlingshotBuildingState state)
        {
            if (SlingshotVoyage.IsActive)
            {
                PlanetData target = SlingshotVoyage.TargetPlanet;
                Player player = GameMain.mainPlayer;
                if (target != null && player != null)
                {
                    double distance = (target.uPosition - player.uPosition).magnitude;
                    double surface = distance - target.realRadius;
                    if (surface < 0.0)
                    {
                        surface = 0.0;
                    }
                    double speed = SlingshotVoyage.PredictedCruiseSpeedU();
                    double seconds = speed > 0.0 ? surface / speed : 0.0;
                    return "剩余 " + FormatSeconds(seconds) + "（距目标 "
                        + (distance / SlingshotConsts.AU).ToString("0.00") + " AU）";
                }
                return "航行中";
            }
            if (state != null && state.TargetPlanetId > 0)
            {
                PlanetData target = SlingshotBuildingCore.PlanetById(state.TargetPlanetId);
                double au = SlingshotBuildingCore.PlanetDistanceAU(target);
                return "预计 " + SlingshotVoyage.EtaText(au) + "（按 "
                    + SlingshotVoyage.SpeedText() + "）";
            }
            return "—";
        }

        private static string BuildPowerText(SlingshotBuildingState state, out FeTextTone tone)
        {
            tone = FeTextTone.Warning;
            if (state == null)
            {
                return "状态未知";
            }
            PlanetFactory factory = SlingshotVoyage.FindFactory(state.PlanetId);
            if (factory == null || factory.factorySystem == null || factory.powerSystem == null)
            {
                return "不在该星球（无法读取电网）";
            }
            EjectorComponent[] ejectorPool = factory.factorySystem.ejectorPool;
            if (ejectorPool == null || state.EjectorId <= 0 || state.EjectorId >= ejectorPool.Length
                || ejectorPool[state.EjectorId].id != state.EjectorId)
            {
                return "建筑组件已失效";
            }
            EjectorComponent ejector = ejectorPool[state.EjectorId];
            PowerSystem powerSystem = factory.powerSystem;
            PowerConsumerComponent[] consumerPool = powerSystem.consumerPool;
            double ratio = 0.0;
            if (consumerPool != null && ejector.pcId > 0 && ejector.pcId < consumerPool.Length)
            {
                int networkId = consumerPool[ejector.pcId].networkId;
                PowerNetwork[] netPool = powerSystem.netPool;
                if (netPool != null && networkId > 0 && networkId < netPool.Length && netPool[networkId] != null)
                {
                    ratio = netPool[networkId].consumerRatio;
                }
            }
            int percent = (int)Math.Round(ratio * 100.0);
            if (percent < 10)
            {
                tone = FeTextTone.Warning;
                return "未供电";
            }
            if (SlingshotVoyage.IsCharging)
            {
                tone = FeTextTone.Accent;
                return "充电中 " + percent + "%";
            }
            tone = FeTextTone.Positive;
            return "电量 " + percent + "%";
        }

        private static string FormatSeconds(double seconds)
        {
            if (seconds < 1.0)
            {
                return "<1 s";
            }
            if (seconds < 60.0)
            {
                return seconds.ToString("0") + " s";
            }
            if (seconds < 3600.0)
            {
                return (seconds / 60.0).ToString("0.0") + " min";
            }
            return (seconds / 3600.0).ToString("0.00") + " h";
        }

        // ------------------------------------------------------------------ 解析

        /// <summary>
        /// 解析"原版弹射器窗口当前查看的是不是 2715"。
        /// U1 阶段（_OnOpen body 尚未执行）`win.factory` 为空，因此回退到当前星球工厂；
        /// 判定用实体 protoId（<see cref="SlingshotBuildingCore.EntityAlive"/>），不依赖原版控件状态。
        /// </summary>
        private static bool TryResolve(UIEjectorWindow win, out int entityId, out SlingshotBuildingState state)
        {
            entityId = 0;
            state = null;
            if (win == null || win.gameObject == null)
            {
                return false;
            }
            int ejectorId = win.ejectorId;
            if (ejectorId <= 0)
            {
                return false;
            }
            PlanetFactory factory = win.factory;
            if (factory == null)
            {
                PlanetData planet = GameMain.localPlanet;
                factory = planet != null ? planet.factory : null;
            }
            if (factory == null || factory.factorySystem == null || factory.entityPool == null)
            {
                return false;
            }
            EjectorComponent[] ejectorPool = factory.factorySystem.ejectorPool;
            if (ejectorPool == null || ejectorId >= ejectorPool.Length)
            {
                return false;
            }
            EjectorComponent ejector = ejectorPool[ejectorId];
            if (ejector.id != ejectorId || ejector.entityId <= 0)
            {
                return false;
            }
            entityId = ejector.entityId;
            if (!SlingshotBuildingCore.EntityAlive(factory, entityId))
            {
                // 不是 2715（例如原版 2311）：原版窗口按原版方式显示，不做任何干预。
                return false;
            }
            state = SlingshotBuildingCore.TryRegister(factory, entityId);
            return state != null;
        }

        // ------------------------------------------------------------------ 诊断

        /// <summary>
        /// 返回自建目标选择窗口的完整状态（供 Lead 的 DevConsole `slingui` 调用核对）。
        /// 说明：旧实现核对的是"原版控件显隐/泄漏"；新实现不修改原版控件，因此改为核对
        /// 自建窗口可见性/层级/下拉状态/文案，以及原版窗口在 2715 下应处于 active=true + GameObject 隐藏。
        /// </summary>
        internal static string DumpUIState()
        {
            StringBuilder sb = new StringBuilder(1800);
            try
            {
                sb.AppendLine("[Slingshot] 自建目标选择窗口（FE 风格）状态");
                if (_window == null)
                {
                    sb.AppendLine("  窗口: 未创建（本次会话还没有打开过 2715 弹射器窗口）");
                }
                else if (_window.RootObject == null)
                {
                    sb.AppendLine("  窗口: 已销毁（场景重建），下次打开会重新克隆");
                }
                else
                {
                    RectTransform root = _window.Root;
                    sb.AppendLine("  窗口: " + (_window.IsOpen ? "可见" : "隐藏")
                        + " size=" + root.sizeDelta.x.ToString("0") + "x" + root.sizeDelta.y.ToString("0")
                        + " rect=" + root.rect.width.ToString("0") + "x" + root.rect.height.ToString("0")
                        + " anchor=" + root.anchorMin.x.ToString("0.##") + "," + root.anchorMin.y.ToString("0.##")
                        + "-" + root.anchorMax.x.ToString("0.##") + "," + root.anchorMax.y.ToString("0.##")
                        + " scale=" + root.localScale.x.ToString("0.##")
                        + " pos=" + root.anchoredPosition.x.ToString("0") + "," + root.anchoredPosition.y.ToString("0")
                        + " parent=" + (root.parent != null ? root.parent.name : "null")
                        + " sibling=" + root.GetSiblingIndex() + "/" + (root.parent != null ? root.parent.childCount : 0));
                    sb.AppendLine("  层级: content=普通控件层 / overlay=下拉弹层（无 Mask，最后一个子节点）");
                }
                sb.AppendLine("  绑定: entity=" + _boundEntityId
                    + " window=" + (_boundWindow == null ? "null" : "ok")
                    + " state=" + (_boundState == null ? "null"
                        : ("planet=" + _boundState.PlanetId + " target=" + _boundState.TargetPlanetId
                            + " status=" + _boundState.Status)));
                sb.AppendLine("  选择页: 星系 " + DescribePage(_starPage, _starPageIndex, _stars.Count)
                    + " / 行星下拉 " + DescribePlanetDropdown());
                sb.AppendLine("  按钮: " + (_launchButton == null ? "null"
                    : (_launchButton.Rect != null && _launchButton.Rect.gameObject.activeSelf ? "可见" : "隐藏")
                      + " 文案=\"" + ShortText(_launchButton.Label != null ? _launchButton.Label.text : "—") + "\""));
                sb.AppendLine("  文案: 阶段=\"" + ShortText(_phaseValue) + "\"");
                sb.AppendLine("        目标=\"" + ShortText(_targetValue) + "\"");
                sb.AppendLine("        剩余=\"" + ShortText(_etaValue) + "\"");
                sb.AppendLine("        提示=\"" + ShortText(_hintValue) + "\"");
                sb.AppendLine("        供电=\"" + ShortText(_powerValue) + "\"");
                sb.AppendLine("  值文本: 阶段" + DescribeText(_phaseValue) + " 目标" + DescribeText(_targetValue)
                    + " 剩余" + DescribeText(_etaValue));
                sb.AppendLine("          提示" + DescribeText(_hintValue) + " 供电" + DescribeText(_powerValue));
                UIEjectorWindow win = CurrentVanillaWindow();
                if (win == null)
                {
                    sb.AppendLine("  原版窗口: null");
                }
                else
                {
                    sb.AppendLine("  原版窗口: active=" + win.active + " gameObject=" + win.gameObject.activeSelf
                        + " ejectorId=" + win.ejectorId + "（2715 下期望 active=True / gameObject=False）");
                    sb.AppendLine("  原版控件: 未做任何修改（旧实现的隐藏/还原逻辑已全部移除）");
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("  [异常] " + ex.GetType().Name + ": " + ex.Message);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 全量转储自建窗口下所有 Text 的渲染状态（供 DevConsole `slingcombodump` 用）：
        /// 一次就能看出是"没创建 / 组件禁用 / 父级隐藏 / 颜色透明 / 字体为空 / 被裁 / 位置异常"。
        /// </summary>
        internal static string DebugDumpTexts()
        {
            StringBuilder sb = new StringBuilder(4096);
            try
            {
                if (_window == null || _window.RootObject == null)
                {
                    return "[Slingshot] 自建窗口尚未创建";
                }
                RectTransform root = _window.Root;
                sb.AppendLine("[Slingshot] 自建窗口 Text 转储（open=" + _window.IsOpen + " size="
                    + root.sizeDelta.x.ToString("0") + "x" + root.sizeDelta.y.ToString("0") + "）");
                Canvas canvas = root.GetComponentInParent<Canvas>();
                if (canvas != null)
                {
                    sb.AppendLine("  canvas=" + canvas.name + " renderMode=" + canvas.renderMode
                        + " sortingOrder=" + canvas.sortingOrder);
                }
                Text[] texts = root.GetComponentsInChildren<Text>(true);
                sb.AppendLine("  text 总数=" + texts.Length + "（最多列 64 条）");
                for (int i = 0; i < texts.Length && i < 64; i++)
                {
                    Text text = texts[i];
                    if (text == null)
                    {
                        sb.AppendLine("  [" + i + "] null");
                        continue;
                    }
                    RectTransform rect = text.rectTransform;
                    CanvasRenderer renderer = text.canvasRenderer;
                    sb.AppendLine("  [" + i + "] " + text.name
                        + " | \"" + ShortText(text.text) + "\""
                        + " | en=" + (text.enabled ? 1 : 0)
                        + " self=" + (text.gameObject.activeSelf ? 1 : 0)
                        + " hier=" + (text.gameObject.activeInHierarchy ? 1 : 0)
                        + " | c=" + text.color.r.ToString("0.00") + "," + text.color.g.ToString("0.00")
                        + "," + text.color.b.ToString("0.00") + "," + text.color.a.ToString("0.00")
                        + " | fs=" + text.fontSize
                        + " font=" + (text.font != null ? text.font.name : "NULL")
                        + " mat=" + (text.material != null ? text.material.name : "null")
                        + " cull=" + (renderer != null ? renderer.cull.ToString() : "?")
                        + " | rect=" + rect.rect.width.ToString("0") + "x" + rect.rect.height.ToString("0")
                        + " ap=" + rect.anchoredPosition.x.ToString("0") + "," + rect.anchoredPosition.y.ToString("0")
                        + " an=" + rect.anchorMin.x.ToString("0.##") + "," + rect.anchorMin.y.ToString("0.##")
                        + "-" + rect.anchorMax.x.ToString("0.##") + "," + rect.anchorMax.y.ToString("0.##")
                        + " pv=" + rect.pivot.x.ToString("0.##") + "," + rect.pivot.y.ToString("0.##")
                        + " scr=" + ScreenPoint(canvas, rect).ToString("0")
                        + " | " + ParentChain(text.transform, 4));
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "[Slingshot] DebugDumpTexts 异常：" + ex.Message;
            }
        }

        private static Vector2 ScreenPoint(Canvas canvas, RectTransform rect)
        {
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;
            Vector3 world = rect.TransformPoint(rect.rect.center);
            return RectTransformUtility.WorldToScreenPoint(camera, world);
        }

        private static string ParentChain(Transform transform, int depth)
        {
            StringBuilder sb = new StringBuilder(96);
            while (transform != null && depth-- > 0)
            {
                if (sb.Length > 0)
                {
                    sb.Append(" < ");
                }
                sb.Append(transform.name);
                transform = transform.parent;
            }
            return sb.ToString();
        }

        /// <summary>
        /// 脚本化验证入口（供 DevConsole `slingcomboopen` 调用）：无鼠标环境下展开「目标星系」下拉，
        /// 便于截图核对分页/滚动条/范围提示；已展开则无操作。
        /// </summary>
        /// <summary>脚本化验证入口：打开「选择目标星系」页（DevConsole `slingcomboopen`）。</summary>
        internal static string DebugOpenStarCombo()
        {
            try
            {
                if (_starPage == null)
                {
                    return "[Slingshot] 选择页尚未创建：请先打开 2715 引力弹弓窗口";
                }
                ShowStarPage();
                return "[Slingshot] 已打开星系选择页：" + DescribePage(_starPage, _starPageIndex, _stars.Count);
            }
            catch (Exception ex)
            {
                return "[Slingshot] DebugOpenStarCombo 异常：" + ex.Message;
            }
        }

        /// <summary>脚本化翻页：rows 为行偏移（忽略具体值，按"页"翻；正=下一页，9999=末页）。</summary>
        internal static string DebugScrollStarCombo(int rows)
        {
            try
            {
                if (_starPage == null)
                {
                    return "[Slingshot] 选择页尚未创建：请先打开 2715 引力弹弓窗口";
                }
                if (!_starPage.gameObject.activeSelf)
                {
                    ShowStarPage();
                }
                if (rows != 0)
                {
                    ChangeStarPage(rows > 0 ? Mathf.Max(1, rows / ListPageRows) : -Mathf.Max(1, -rows / ListPageRows));
                }
                return "[Slingshot] 星系选择页 " + DescribePage(_starPage, _starPageIndex, _stars.Count);
            }
            catch (Exception ex)
            {
                return "[Slingshot] DebugScrollStarCombo 异常：" + ex.Message;
            }
        }

        /// <summary>同上，行星选择页。</summary>
        internal static string DebugScrollPlanetCombo(int rows)
        {
            try
            {
                if (_planetDropRoot == null)
                {
                    return "[Slingshot] 行星下拉尚未创建：请先打开 2715 引力弹弓窗口";
                }
                if (!_planetDropOpen)
                {
                    TogglePlanetDropdown();
                }
                if (rows != 0 && _planets.Count > PlanetDropRows)
                {
                    int maxFirst = Mathf.Max(0, _planets.Count - PlanetDropRows);
                    _planetFirstRow = Mathf.Clamp(_planetFirstRow + rows, 0, maxFirst);
                    RefreshPlanetDropdown();
                }
                return "[Slingshot] 行星下拉 " + DescribePlanetDropdown();
            }
            catch (Exception ex)
            {
                return "[Slingshot] DebugScrollPlanetCombo 异常：" + ex.Message;
            }
        }

        private static string DescribePage(RectTransform page, int pageIndex, int count)
        {
            if (page == null)
            {
                return "null";
            }
            int pageCount = Mathf.Max(1, Mathf.CeilToInt((float)count / ListPageRows));
            int first = Mathf.Clamp(pageIndex, 0, pageCount - 1) * ListPageRows;
            int last = Mathf.Min(count, first + ListPageRows);
            return "open=" + page.gameObject.activeSelf + " page=" + (pageIndex + 1) + "/" + pageCount
                + " range=" + (count > 0 ? ((first + 1) + "-" + last + " / " + count) : "0 / 0");
        }

        private static string DescribeText(Text text)
        {
            if (text == null)
            {
                return "=null";
            }
            RectTransform rect = text.rectTransform;
            return "=(on=" + (text.gameObject.activeInHierarchy ? "1" : "0")
                + ",w=" + rect.rect.width.ToString("0")
                + ",x=" + rect.anchoredPosition.x.ToString("0")
                + ",y=" + rect.anchoredPosition.y.ToString("0")
                + ",a=" + text.color.a.ToString("0.##") + ")";
        }

        private static string ShortText(Text text)
        {
            return ShortText(text != null ? text.text : string.Empty);
        }

        private static string ShortText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            string flat = value.Replace("\r", " ").Replace("\n", " ");
            return flat.Length <= 60 ? flat : flat.Substring(0, 60) + "…";
        }

        private static void LogWarnThrottled(string where, Exception ex)
        {
            long tick = SlingshotBuildingCore.CurrentTick;
            if (tick - _lastWarnTick < LogIntervalTicks)
            {
                return;
            }
            _lastWarnTick = tick;
            Plugin.Log.LogWarning("[Slingshot] " + where + " 异常（已隔离，节流输出）：" + ex);
        }
    }
}
