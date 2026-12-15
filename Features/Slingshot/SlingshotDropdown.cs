using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕目标选择用的轻量下拉菜单（自 2706 质量驱动程序的下拉实现移植，日志前缀已独立）。
    ///
    /// 为什么不用原版 `UIComboBox`：它是靠预制体上的 9 个 SerializeField 引用驱动的 MonoBehaviour，
    /// 运行时没有可安全克隆的实例（预制体在 UI 资源包里、字段引用无法逐一手工补全），克隆一个半成品
    /// 会得到点不开的空框。这里改为**自绘**：主按钮 = 原版 `UIButton` 克隆（视觉/音效与原版一致），
    /// 弹出列表 = 纯 `Image` 底板 + 若干 `UIButton` 克隆，行为全部由本类控制。
    ///
    /// 特性：点击主按钮开合；点列表项选中并回调；点空白处自动收起；滚轮滚动（超过 maxVisible 条时）；
    /// 全部 rect 以「左上角」为锚点，跟随窗口缩放（260% UI 缩放下同样对齐）。
    /// </summary>
    internal sealed class SlingshotDropdown
    {
        private const int RowHeight = 26;
        private const int RowGap = 2;
        private const int MaxVisible = 9;
        private const int PopupPadding = 4;

        private RectTransform _root;
        private RectTransform _windowTrans;
        private UIButton _button;
        private Text _buttonText;
        private RectTransform _popup;
        private RectTransform _content;
        private Image _popupBg;
        private readonly List<UIButton> _itemButtons = new List<UIButton>();
        private readonly List<string> _labels = new List<string>();

        private int _index = -1;
        private bool _open;
        private float _scrollY;
        private Canvas _canvas;
        private Vector2 _lastAlignedPos = new Vector2(float.NaN, float.NaN);

        internal Action<int> OnChanged = null;

        /// <summary>〔0.6.0 · #2〕点击循环模式：不弹列表，点一下切到下一项（用于「第二行点击循环本星系星球」）。</summary>
        internal bool CycleOnly = false;

        /// <summary>〔0.6.0 · #2〕锁定：按钮不可点击、不弹列表（用于「第一行锁定本星系名」）。</summary>
        internal bool Locked
        {
            get { return _locked; }
            set
            {
                _locked = value;
                if (_button != null && _button.button != null)
                {
                    _button.button.interactable = !value;
                }
                if (value)
                {
                    Close();
                }
            }
        }

        private bool _locked;

        internal int Count
        {
            get { return _labels.Count; }
        }

        internal int Index
        {
            get { return _index; }
            set
            {
                if (value < -1 || value >= _labels.Count)
                {
                    value = -1;
                }
                if (_index == value)
                {
                    return;
                }
                _index = value;
                if (_buttonText != null)
                {
                    _buttonText.text = LabelOf(_index) + "  ▼";
                }
                if (OnChanged != null)
                {
                    try
                    {
                        OnChanged(_index);
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning("[Slingshot] 下拉回调异常（已隔离）：" + ex.Message);
                    }
                }
            }
        }

        internal GameObject RootObject
        {
            get { return _root != null ? _root.gameObject : null; }
        }

        /// <summary>根节点（白名单判定用；本 MOD UI 的文本不能被原版控件隐藏逻辑误伤）。</summary>
        internal Transform RootTransform
        {
            get { return _root; }
        }

        /// <summary>弹出列表节点（挂在锚点父级下，不在 Root 子树里；白名单判定需要单独暴露）。</summary>
        internal Transform PopupTransform
        {
            get { return _popup != null ? _popup : null; }
        }

        private string LabelOf(int index)
        {
            if (index < 0 || index >= _labels.Count)
            {
                return "—";
            }
            return _labels[index];
        }

        internal void SetVisible(bool visible)
        {
            if (_root != null && _root.gameObject.activeSelf != visible)
            {
                _root.gameObject.SetActive(visible);
                if (!visible)
                {
                    Close();
                }
            }
        }

        internal void SetLabels(List<string> labels, int select)
        {
            _labels.Clear();
            if (labels != null)
            {
                _labels.AddRange(labels);
            }
            RebuildItems();
            _index = -1;
            Index = select;
            if (_index == -1 && _buttonText != null)
            {
                _buttonText.text = LabelOf(-1) + "  ▼";
            }
        }

        internal void Close()
        {
            _open = false;
            _scrollY = 0f;
            if (_popup != null)
            {
                _popup.gameObject.SetActive(false);
            }
        }

        // ------------------------------------------------------------------ 创建

        internal static SlingshotDropdown Create(RectTransform windowTrans, string name, UIButton template,
            Vector2 size)
        {
            if (windowTrans == null || template == null)
            {
                return null;
            }
            try
            {
                SlingshotDropdown d = new SlingshotDropdown();
                d._windowTrans = windowTrans;
                Canvas canvas = windowTrans.GetComponentInParent<Canvas>();
                d._canvas = canvas;

                GameObject rootGo = new GameObject(name);
                RectTransform root = rootGo.AddComponent<RectTransform>();
                root.SetParent(windowTrans, false);
                root.anchorMin = new Vector2(0f, 1f);
                root.anchorMax = new Vector2(0f, 1f);
                root.pivot = new Vector2(0f, 1f);
                root.sizeDelta = size;
                d._root = root;

                // 主按钮：克隆原版 UIButton（保留悬停/按下/音效），并去掉本地化组件
                GameObject btnGo = UnityEngine.Object.Instantiate(template.gameObject, root);
                btnGo.name = "Button";
                RectTransform btnRt = btnGo.transform as RectTransform;
                if (btnRt != null)
                {
                    btnRt.anchorMin = new Vector2(0f, 1f);
                    btnRt.anchorMax = new Vector2(1f, 1f);
                    btnRt.pivot = new Vector2(0f, 1f);
                    btnRt.offsetMin = new Vector2(0f, -size.y);
                    btnRt.offsetMax = Vector2.zero;
                }
                UIButton btn = btnGo.GetComponent<UIButton>();
                if (btn == null)
                {
                    UnityEngine.Object.Destroy(rootGo);
                    return null;
                }
                // 保证按钮有可见底板：原版模板可能只有文字/透明图，克隆后在亮背景上会「看不见按钮」
                UnityEngine.UI.Image btnBg = btnGo.GetComponent<UnityEngine.UI.Image>();
                if (btnBg != null)
                {
                    btnBg.color = new Color(0.10f, 0.15f, 0.20f, 0.96f);
                }
                if (btn.button != null)
                {
                    btn.button.interactable = true;
                }
                btn.highlighted = false;
                RemoveLocalizer(btnGo);
                d._button = btn;
                d._buttonText = btnGo.GetComponentInChildren<Text>(true);
                if (d._buttonText != null)
                {
                    d._buttonText.alignment = TextAnchor.MiddleLeft;
                    d._buttonText.horizontalOverflow = HorizontalWrapMode.Wrap;
                    d._buttonText.verticalOverflow = VerticalWrapMode.Truncate;
                    d._buttonText.text = "—  ▼";
                    d._buttonText.color = new Color(0.93f, 0.96f, 1f, 1f);
                }
                btn.onClick += d.OnButtonClick;

                // 弹出列表：底板 + 内容容器（内容可滚动）
                GameObject popGo = new GameObject("Popup");
                RectTransform pop = popGo.AddComponent<RectTransform>();
                pop.SetParent(windowTrans, false);
                pop.anchorMin = new Vector2(0f, 1f);
                pop.anchorMax = new Vector2(0f, 1f);
                pop.pivot = new Vector2(0f, 1f);
                pop.sizeDelta = new Vector2(size.x, RowHeight + 2 * PopupPadding);
                Image bg = popGo.AddComponent<Image>();
                bg.color = new Color(0.055f, 0.075f, 0.10f, 0.98f);
                bg.raycastTarget = true;
                d._popupBg = bg;
                d._popup = pop;

                GameObject contentGo = new GameObject("Content");
                RectTransform content = contentGo.AddComponent<RectTransform>();
                content.SetParent(pop, false);
                content.anchorMin = new Vector2(0f, 1f);
                content.anchorMax = new Vector2(1f, 1f);
                content.pivot = new Vector2(0f, 1f);
                content.offsetMin = new Vector2(PopupPadding, PopupPadding);
                content.offsetMax = new Vector2(-PopupPadding, -PopupPadding);
                d._content = content;

                popGo.SetActive(false);
                return d;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 创建下拉框失败（已隔离）：" + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// 〔0.5.0 · #10 最终修法〕把三个下拉**堆叠在同一个已验证可见的父级空间**里。
        ///
        /// 实测结论：挂到各自原版控件的父级时，只有 `orbitPicker` 那层是露在窗口底板之上的；
        /// `autoOrbitSwitch` / `applyPlanetBtn` 的父级会被窗口底板/遮罩挡住（截图里只看到 1 个下拉）。
        /// 所以统一以 `orbitPicker` 为锚：复制它的父级、anchor、pivot，然后按 <paramref name="row"/>
        /// 自上而下偏移（0 = 星系, 1 = 星球, 2 = 物流塔），保证三者同层可见、左对齐、间距一致。
        /// </summary>
        internal void AlignStackedTo(RectTransform anchorWidget, int row, float heightOverride = 30f, float rowStep = 36f)
        {
            if (_root == null || anchorWidget == null)
            {
                return;
            }
            try
            {
                Transform parent = anchorWidget.parent;
                if (parent == null)
                {
                    return;
                }
                _root.SetParent(parent, false);
                _root.anchorMin = anchorWidget.anchorMin;
                _root.anchorMax = anchorWidget.anchorMax;
                _root.pivot = anchorWidget.pivot;
                float w = Mathf.Max(170f, anchorWidget.sizeDelta.x > 0f ? anchorWidget.sizeDelta.x : anchorWidget.rect.width);
                Vector2 basePos = anchorWidget.anchoredPosition;
                Vector2 pos = new Vector2(basePos.x, basePos.y - row * rowStep);
                _root.anchoredPosition = pos;
                _root.sizeDelta = new Vector2(w, heightOverride);
                _root.SetAsLastSibling();
                if (_popup != null)
                {
                    _popup.SetParent(parent, false);
                    _popup.anchorMin = anchorWidget.anchorMin;
                    _popup.anchorMax = anchorWidget.anchorMax;
                    _popup.pivot = anchorWidget.pivot;
                    _popup.anchoredPosition = new Vector2(pos.x, pos.y - heightOverride - 2f);
                    _popup.sizeDelta = new Vector2(w, _popup.sizeDelta.y);
                    _popup.SetAsLastSibling();
                }
                // 只在位置变化时打日志（每帧调用也不会刷屏）
                if (_lastAlignedPos.x != pos.x || _lastAlignedPos.y != pos.y || float.IsNaN(_lastAlignedPos.x))
                {
                    _lastAlignedPos = pos;
                    Plugin.Log.LogInfo("[Slingshot] 下拉堆叠：" + _root.name + " row=" + row
                        + " parent=" + parent.name
                        + " anchor=" + anchorWidget.anchorMin.x + "," + anchorWidget.anchorMin.y
                        + " pivot=" + anchorWidget.pivot.x + "," + anchorWidget.pivot.y
                        + " pos=" + pos.x.ToString("0") + "," + pos.y.ToString("0")
                        + " size=" + w.ToString("0") + "x" + heightOverride.ToString("0"));
                }            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 下拉堆叠对齐失败（已隔离）：" + ex.Message);
            }
        }

        /// <summary>
        /// 把下拉框整体对齐到某个原版控件（隐藏后）的位置。
        ///
        /// 〔0.5.0 修〕**不再自己换算坐标**：早期版本用 `InverseTransformPoint` + anchor(0,1) 手工换算，
        /// 在窗口 pivot 非 (0,1) 的情况下会整体偏移（实测飘到窗口外）。现在改成最稳的做法——
        /// 把下拉根节点挂到**与该原版控件相同的父级**，并原样复制它的 anchorMin/anchorMax/pivot/
        /// anchoredPosition/sizeDelta。同一坐标空间 + 同一锚点，必然重合（含 260% UI 缩放）。
        /// </summary>
        internal void AlignTo(RectTransform widget, float heightOverride = 30f)
        {
            if (_root == null || widget == null)
            {
                return;
            }
            try
            {
                Transform parent = widget.parent;
                if (parent == null)
                {
                    return;
                }
                _root.SetParent(parent, false);
                _root.anchorMin = widget.anchorMin;
                _root.anchorMax = widget.anchorMax;
                _root.pivot = widget.pivot;
                _root.anchoredPosition = widget.anchoredPosition;
                float w = Mathf.Max(160f, widget.sizeDelta.x > 0f ? widget.sizeDelta.x : widget.rect.width);
                _root.sizeDelta = new Vector2(w, heightOverride);
                // 提到最前：窗口底板（若有）是更早的兄弟节点，不置顶会被盖住
                _root.SetAsLastSibling();
                if (_popup != null)
                {
                    _popup.SetParent(parent, false);
                    _popup.anchorMin = widget.anchorMin;
                    _popup.anchorMax = widget.anchorMax;
                    _popup.pivot = widget.pivot;
                    _popup.anchoredPosition = new Vector2(widget.anchoredPosition.x, widget.anchoredPosition.y - heightOverride - 2f);
                    _popup.sizeDelta = new Vector2(w, _popup.sizeDelta.y);
                    _popup.SetAsLastSibling();
                }
                Plugin.Log.LogInfo("[Slingshot] 下拉对齐：" + _root.name
                    + " parent=" + parent.name
                    + " anchor=" + widget.anchorMin.x + "," + widget.anchorMin.y
                    + " pivot=" + widget.pivot.x + "," + widget.pivot.y
                    + " pos=" + widget.anchoredPosition.x.ToString("0") + "," + widget.anchoredPosition.y.ToString("0")
                    + " size=" + w.ToString("0") + "x" + heightOverride.ToString("0"));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 下拉框对齐失败（已隔离）：" + ex.Message);
            }
        }

        private static void RemoveLocalizer(GameObject go)
        {
            Component[] comps = go.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                Component c = comps[i];
                if (c == null)
                {
                    continue;
                }
                if (c.GetType().Name == "Localizer")
                {
                    UnityEngine.Object.Destroy(c);
                }
            }
        }

        private void RebuildItems()
        {
            if (_content == null)
            {
                return;
            }
            int need = _labels.Count;
            while (_itemButtons.Count < need)
            {
                GameObject go = UnityEngine.Object.Instantiate(_button.gameObject, _content);
                go.name = "Item" + _itemButtons.Count;
                RemoveLocalizer(go);
                UIButton b = go.GetComponent<UIButton>();
                if (b == null)
                {
                    UnityEngine.Object.Destroy(go);
                    break;
                }
                if (b.button != null)
                {
                    b.button.interactable = true;
                }
                b.highlighted = false;
                b.data = _itemButtons.Count;
                b.onClick += OnItemClick;
                RectTransform rt = go.transform as RectTransform;
                if (rt != null)
                {
                    rt.anchorMin = new Vector2(0f, 1f);
                    rt.anchorMax = new Vector2(1f, 1f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.offsetMin = new Vector2(0f, 0f);
                    rt.offsetMax = new Vector2(0f, 0f);
                }
                Text t = go.GetComponentInChildren<Text>(true);
                if (t != null)
                {
                    t.alignment = TextAnchor.MiddleLeft;
                    t.horizontalOverflow = HorizontalWrapMode.Wrap;
                    t.verticalOverflow = VerticalWrapMode.Truncate;
                    t.color = new Color(0.9f, 0.94f, 1f, 1f);
                }
                _itemButtons.Add(b);
            }
            for (int i = 0; i < _itemButtons.Count; i++)
            {
                bool active = i < need;
                if (_itemButtons[i] != null && _itemButtons[i].gameObject.activeSelf != active)
                {
                    _itemButtons[i].gameObject.SetActive(active);
                }
                if (!active)
                {
                    continue;
                }
                RectTransform rt = _itemButtons[i].transform as RectTransform;
                if (rt != null)
                {
                    rt.anchoredPosition = new Vector2(0f, -(i * RowHeight));
                    rt.sizeDelta = new Vector2(rt.sizeDelta.x, RowHeight - RowGap);
                }
                Text t = _itemButtons[i].GetComponentInChildren<Text>(true);
                if (t != null)
                {
                    t.text = _labels[i];
                }
            }
        }

        // ------------------------------------------------------------------ 交互

        private void OnButtonClick(int _)
        {
            if (_locked)
            {
                return;
            }
            // 点击循环：不弹列表，直接切下一项（第 0 项是「自动选择」，循环包含它）
            if (CycleOnly && _labels.Count > 0)
            {
                int next = _index + 1;
                if (next >= _labels.Count)
                {
                    next = 0;
                }
                Index = next;
                return;
            }
            _open = !_open;
            if (_popup != null)
            {
                _popup.gameObject.SetActive(_open);
            }
            if (_open)
            {
                _scrollY = 0f;
                LayoutPopup();
                if (_windowTrans != null)
                {
                    _root.SetAsLastSibling();
                    _popup.SetAsLastSibling();
                }
            }
        }

        private void OnItemClick(int index)
        {
            Close();
            Index = index;
        }

        private void LayoutPopup()
        {
            if (_popup == null || _content == null || _root == null)
            {
                return;
            }
            int rows = Mathf.Min(_labels.Count, MaxVisible);
            int totalH = Mathf.Max(1, rows) * RowHeight + 2 * PopupPadding;
            Vector2 rootPos = _root.anchoredPosition;
            float rootH = _root.sizeDelta.y;
            // 弹层与根节点同父级、同锚点：直接在 y 上减去根高度即可
            float popY = rootPos.y - rootH - 2f;
            _popup.anchoredPosition = new Vector2(rootPos.x, popY);
            _popup.sizeDelta = new Vector2(_root.sizeDelta.x, totalH);
            _content.sizeDelta = new Vector2(_content.sizeDelta.x, _labels.Count * RowHeight);
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, _scrollY);
            // 位置兜底：窗口下方空间不够时向上翻（窗口高度用根节点父级推断，拿不到就不翻）
            RectTransform parentRt = _root.parent as RectTransform;
            if (parentRt != null)
            {
                float limit = parentRt.rect.height;
                if (popY - totalH < -limit + 8f)
                {
                    _popup.anchoredPosition = new Vector2(rootPos.x, Mathf.Max(-limit + totalH + 8f, rootPos.y - rootH));
                }
            }
        }

        /// <summary>由窗口 _OnUpdate 每帧调用：滚轮滚动 + 点空白处收起。</summary>
        internal void Tick()
        {
            if (!_open)
            {
                return;
            }
            if (_labels.Count > MaxVisible)
            {
                float wheel = UnityEngine.Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f)
                {
                    float maxScroll = (_labels.Count - MaxVisible) * RowHeight;
                    _scrollY = Mathf.Clamp(_scrollY + wheel * RowHeight, 0f, maxScroll);
                    if (_content != null)
                    {
                        _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, _scrollY);
                    }
                }
            }
            if (UnityEngine.Input.GetMouseButtonDown(0) && !PointerInside())
            {
                Close();
            }
        }

        private bool PointerInside()
        {
            Camera cam = (_canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay) ? _canvas.worldCamera : null;
            Vector2 mouse = UnityEngine.Input.mousePosition;
            if (_popup != null && _popup.gameObject.activeSelf
                && RectTransformUtility.RectangleContainsScreenPoint(_popup, mouse, cam))
            {
                return true;
            }
            if (_root != null && RectTransformUtility.RectangleContainsScreenPoint(_root, mouse, cam))
            {
                return true;
            }
            return false;
        }
    }
}

