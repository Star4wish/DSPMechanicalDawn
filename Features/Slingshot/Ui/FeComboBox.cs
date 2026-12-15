// 参考 FractionateEverything（MIT License）的控件实现思路
//   上游文件：FractionateEverything/src/UI/Controls/MyComboBox.cs、UI/Controls/MyFlatButton.cs
//   上游仓库：https://github.com/MengLeiFudge/MLJ_DSPmods
//   Copyright (c) 2025 MengLeiFudge
// 为什么不逐字移植 FE 的 MyComboBox：FE 克隆原版 optionWindow.resolutionComp 并直接访问
// UIComboBox 的 private 成员（ItemButtons 等），依赖「已 publicize 的游戏程序集」；本工程使用
// 未 publicize 的 GameLibs，且 0.10.35.29088 没有 resolutionComp 字段。因此这里按 FE 的**外观与
// 层级策略**自绘。
//
// 〔issue#1 修复 · 滚动〕行位置固定，只用 `_firstRow` 重映射显示哪一段（不再给内容层叠加
// anchoredPosition 偏移）；滚轮同时兼容 `Input.mouseScrollDelta` 与 `Input.GetAxis("Mouse ScrollWheel")`；
// 并提供「上页/下页 + 1-6 / 63 范围提示 + 滚动条」，不依赖滚轮也能到达全部条目。
//
// 〔issue#1b 修复 · 实机渲染〕实机发现：弹层挂在 `overlay-layer` 下的 new GameObject 子树里时，
// Image 能画出来、但 **Text 一律不渲染、弹层自身底板也不渲染**（仍在同一 Canvas）。因此把弹层视觉
// 结构改成"稳妥组合"：
//   1) 弹层容器/底板/行背景/翻页按钮背景 → 挂到 content 层末端（SetAsLastSibling，仍压在窗口控件上）；
//      底板额外用**无 sprite 的纯色 Image** 兜底（不依赖圆角 sprite 的可用性），保证不透明；
//   2) 所有**文字**（行名、范围提示、上页/下页文字）直接挂在 content 层（与窗口标签同级、同一条
//      已验证可正常渲染的路径），按弹层绝对坐标摆位；不再依赖 FeFlatButton 内部 Label。
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.Slingshot.Ui
{
    /// <summary>
    /// FE 风格下拉框（自绘）。主按钮复用 <see cref="FeFlatButton"/>；展开列表挂在窗口内容层末端，
    /// 没有 Mask，因此永远画在窗口其它控件之上；同一时间只允许一个下拉展开。
    /// </summary>
    internal sealed class FeComboBox
    {
        private const int RowHeight = 24;
        private const int MaxVisible = 6;
        private const float PopupPadding = 4f;
        private const float BarHeight = 20f;
        private const float ScrollbarWidth = 5f;
        private const float RangeWidth = 104f;
        private const float PageButtonWidth = 60f;

        private static readonly Color PopupBgColor = new Color(0.03f, 0.038f, 0.055f, 0.985f);
        private static readonly Color PopupBorderColor = new Color(0.45f, 0.68f, 0.95f, 0.42f);
        private static readonly Color RowColor = new Color(1f, 1f, 1f, 0.13f);
        private static readonly Color RowSelectedColor = new Color(0.24f, 0.55f, 0.92f, 0.62f);
        private static readonly Color MainColor = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color NavColor = new Color(0.18f, 0.34f, 0.55f, 0.90f);
        private static readonly Color TrackColor = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color ThumbColor = new Color(0.45f, 0.68f, 0.95f, 0.80f);

        private static FeComboBox _openCombo;
        private static Sprite _solidSprite;

        /// <summary>纯白 4×4 实心 sprite：无 sprite 的 uGUI Image 不会画任何东西，必须给它一个真 sprite 才能当纯色底板。</summary>
        private static Sprite GetSolidSprite()
        {
            if (_solidSprite != null)
            {
                return _solidSprite;
            }
            Texture2D texture = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "MechDawn-Solid",
            };
            Color32[] pixels = new Color32[16];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(255, 255, 255, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            _solidSprite = Sprite.Create(texture, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 100f);
            UnityEngine.Object.DontDestroyOnLoad(texture);
            UnityEngine.Object.DontDestroyOnLoad(_solidSprite);
            return _solidSprite;
        }

        /// <summary>弹层里的一个行槽（背景 Image + 独立文字，文字挂在窗口内容层）。</summary>
        private sealed class RowSlot
        {
            internal RectTransform Background;
            internal Image BackgroundImage;
            internal Button Button;
            internal Text Label;
        }

        internal RectTransform Rect;
        internal Action<int> OnChanged = null;

        private FeFlatButton _main;
        private Text _label;
        private Text _arrow;
        private RectTransform _popupParent;
        private RectTransform _popupRoot;
        private Image _backdrop;
        private Image _border;
        private readonly List<RowSlot> _rows = new List<RowSlot>();
        private readonly List<string> _items = new List<string>();

        private RectTransform _pageUpRect;
        private RectTransform _pageDownRect;
        private Text _pageUpText;
        private Text _pageDownText;
        private Text _rangeText;
        private Text _hintText;
        private Image _track;
        private Image _thumb;

        private int _index = -1;
        private int _firstRow;
        private bool _open;
        private float _width;
        private Canvas _canvas;
        private string _name = "combo";
        private bool _debugLogged;

        internal int Count
        {
            get { return _items.Count; }
        }

        internal int Index
        {
            get { return _index; }
        }

        internal bool IsOpen
        {
            get { return _open; }
        }

        /// <summary>当前可见区第一条的索引（0 基）。</summary>
        internal int FirstRow
        {
            get { return _firstRow; }
        }

        /// <summary>当前可见行数（最多 <see cref="MaxVisible"/>）。</summary>
        internal int VisibleRows
        {
            get { return Mathf.Min(_items.Count, MaxVisible); }
        }

        /// <summary>范围提示文本，如「1-6 / 63」。</summary>
        internal string RangeText
        {
            get
            {
                if (_items.Count == 0)
                {
                    return "0 / 0";
                }
                int first = Mathf.Clamp(_firstRow, 0, MaxFirstRow);
                int last = Mathf.Min(_items.Count, first + MaxVisible);
                return (first + 1) + "-" + last + " / " + _items.Count;
            }
        }

        private int MaxFirstRow
        {
            get { return Mathf.Max(0, _items.Count - MaxVisible); }
        }

        private bool Paged
        {
            get { return _items.Count > MaxVisible; }
        }

        /// <summary>在窗口内容层创建下拉框；<paramref name="overlayLayer"/> 仅作兜底父节点（实机发现其子树 Text 不渲染）。</summary>
        internal static FeComboBox Create(RectTransform parent, RectTransform overlayLayer, string name, Vector2 size)
        {
            if (parent == null)
            {
                return null;
            }
            FeComboBox combo = new FeComboBox();
            combo._popupParent = parent;
            combo._width = size.x;
            combo._name = name;
            combo._main = FeFlatButton.Create(parent, name, string.Empty, 14, size, MainColor,
                FeTextTone.Body, TextAnchor.MiddleLeft, combo.Toggle);
            if (combo._main == null)
            {
                return null;
            }
            combo.Rect = combo._main.Rect;
            combo._label = combo._main.Label;
            if (combo._label != null)
            {
                combo._label.rectTransform.offsetMax = new Vector2(-26f, -3f);
            }
            combo._arrow = FeUiText.Create(combo.Rect, name + "-arrow", "▼", 12, FeTextTone.Muted,
                TextAnchor.MiddleCenter);
            if (combo._arrow != null)
            {
                RectTransform arrowRect = combo._arrow.rectTransform;
                arrowRect.anchorMin = new Vector2(1f, 0.5f);
                arrowRect.anchorMax = new Vector2(1f, 0.5f);
                arrowRect.pivot = new Vector2(1f, 0.5f);
                arrowRect.anchoredPosition = new Vector2(-8f, 0f);
                arrowRect.sizeDelta = new Vector2(16f, 18f);
            }
            combo._canvas = parent.GetComponentInParent<Canvas>();
            combo.SetEmptyLabel();
            return combo;
        }

        /// <summary>设置列表项与当前索引（索引只做展示同步，不触发 OnChanged）。</summary>
        internal void SetItems(IList<string> items, int index)
        {
            _items.Clear();
            if (items != null)
            {
                _items.AddRange(items);
            }
            SetIndexSilent(index);
            if (_open)
            {
                if (_items.Count == 0)
                {
                    Close();
                }
                else
                {
                    _firstRow = Mathf.Clamp(_firstRow, 0, MaxFirstRow);
                    RebuildRows();
                    LayoutPopup();
                }
            }
        }

        /// <summary>静默同步选中项（用于每帧刷新时回写逻辑层已提交的目标，不回调）。</summary>
        internal void SetIndexSilent(int index)
        {
            if (_items.Count == 0)
            {
                _index = -1;
                SetEmptyLabel();
                return;
            }
            _index = Mathf.Clamp(index, 0, _items.Count - 1);
            if (_label != null)
            {
                _label.text = _items[_index];
                FeUiText.Apply(_label, FeTextTone.Body);
            }
            if (_arrow != null)
            {
                FeUiText.Apply(_arrow, FeTextTone.Accent);
            }
        }

        internal void SetVisible(bool visible)
        {
            if (Rect != null && Rect.gameObject.activeSelf != visible)
            {
                Rect.gameObject.SetActive(visible);
            }
            if (!visible)
            {
                Close();
            }
        }

        internal void SetInteractable(bool interactable)
        {
            if (_main != null)
            {
                _main.SetInteractable(interactable);
            }
        }

        /// <summary>由窗口每帧调用：滚轮翻页 + 点击空白处收起。</summary>
        internal void Tick()
        {
            if (!_open)
            {
                return;
            }
            try
            {
                if (Input.GetMouseButtonDown(0) && !PointerInside())
                {
                    Close();
                    return;
                }
                if (MaxFirstRow <= 0)
                {
                    return;
                }
                float wheel = ReadWheel();
                if (Mathf.Abs(wheel) > 0.01f)
                {
                    ScrollByRows(wheel > 0f ? -1 : 1);
                }
            }
            catch
            {
            }
        }

        internal void Close()
        {
            if (!_open)
            {
                return;
            }
            _open = false;
            SetPopupActive(false);
            if (ReferenceEquals(_openCombo, this))
            {
                _openCombo = null;
            }
        }

        // ------------------------------------------------------------------ 调试入口（DevConsole 用）

        /// <summary>
        /// 预热：在窗口构建阶段（和窗口自带标签同一批、同一时刻）就把弹层全部控件与文字创建好，
        /// 首次展开只做 SetActive/摆位。实机发现“窗口构建期创建的 Text 能渲染、之后动态创建的 Text 不渲染”，
        /// 因此所有弹层元素必须在这里一次性建完（初始隐藏）。
        /// </summary>
        internal void Prewarm()
        {
            try
            {
                if (_popupRoot != null)
                {
                    return;
                }
                if (!EnsurePopup())
                {
                    return;
                }
                EnsureRowSlot(MaxVisible - 1);
                LayoutPopup();
                SetPopupActive(false);
                Plugin.Log.LogInfo("[Slingshot] 下拉预热完成 " + _name + "：rows=" + _rows.Count
                    + " range=" + (_rangeText != null ? "ok" : "null")
                    + " pageUp=" + (_pageUpText != null ? "ok" : "null"));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 下拉预热异常（已隔离）：" + ex.Message);
            }
        }

        /// <summary>脚本化展开（供 DevConsole `slingcomboopen` 用）：无鼠标时也能截图核对分页/滚动条/范围提示。</summary>
        internal void DebugOpen()
        {
            try
            {
                if (_items.Count == 0)
                {
                    return;
                }
                if (!_open)
                {
                    Open();
                }
                Plugin.Log.LogInfo("[Slingshot] 下拉调试展开 " + _name + "：" + DebugDescribe());
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 下拉调试展开异常（已隔离）：" + ex.Message);
            }
        }

        /// <summary>
        /// 脚本化滚动：<paramref name="rows"/> 为行偏移（正 = 向下），超界自动钳到首/末页。
        /// 供 Lead 的 DevConsole `slingcomboscroll &lt;n&gt;` 免鼠标截图验证（如 6 = 下一页，9999 = 末页）。
        /// </summary>
        internal void DebugScroll(int rows)
        {
            try
            {
                if (_items.Count == 0)
                {
                    return;
                }
                if (!_open)
                {
                    Open();
                }
                ScrollByRows(rows);
                Plugin.Log.LogInfo("[Slingshot] 下拉调试滚动 " + _name + "：rows=" + rows
                    + " firstRow=" + _firstRow + " range=" + RangeText);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 下拉调试滚动异常（已隔离）：" + ex.Message);
            }
        }

        /// <summary>脚本/诊断用：下拉状态 + 每行文字可见性。</summary>
        internal string DebugDescribe()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(320);
            sb.Append("count=").Append(_items.Count).Append(" index=").Append(_index)
              .Append(" open=").Append(_open)
              .Append(" first=").Append(_firstRow)
              .Append(" visible=").Append(VisibleRows)
              .Append(" range=").Append(RangeText);
            sb.Append(" rows[");
            for (int i = 0; i < _rows.Count; i++)
            {
                RowSlot row = _rows[i];
                if (i > 0)
                {
                    sb.Append(" | ");
                }
                sb.Append(DescribeText(row != null ? row.Label : null));
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string DescribeText(Text text)
        {
            if (text == null)
            {
                return "null";
            }
            RectTransform rect = text.rectTransform;
            string content = text.text ?? string.Empty;
            if (content.Length > 12)
            {
                content = content.Substring(0, 12) + "…";
            }
            return "(\"" + content + "\",on=" + (text.gameObject.activeSelf ? 1 : 0)
                + ",w=" + rect.rect.width.ToString("0") + ",h=" + rect.rect.height.ToString("0") + ")";
        }

        // ------------------------------------------------------------------ 交互

        private void Toggle()
        {
            if (_open)
            {
                Close();
                return;
            }
            Open();
        }

        private void Open()
        {
            if (_items.Count == 0)
            {
                return;
            }
            if (_popupRoot == null)
            {
                Prewarm();
            }
            if (!EnsurePopup())
            {
                return;
            }
            // 单开互斥：展开本下拉前先收起另一个。
            if (_openCombo != null && !ReferenceEquals(_openCombo, this))
            {
                _openCombo.Close();
            }
            _openCombo = this;
            _open = true;
            // 初始定位到包含当前选中项的那一页（超出首屏时才滚动）。
            _firstRow = _index >= MaxVisible
                ? Mathf.Clamp(_index - MaxVisible + 1, 0, MaxFirstRow)
                : 0;
            SetPopupActive(true);
            // 层级：弹层容器是窗口内容层的最后一个兄弟节点（内容层没有 Mask）；
            // 注意要先提容器、再摆文字（文字层也是内容层子节点，摆位时会 SetAsLastSibling 保证压在上面）。
            if (_popupRoot != null)
            {
                _popupRoot.SetAsLastSibling();
            }
            // 先建/映射行槽位，再统一布局（行槽位与行文字都是懒创建的，必须先建后摆）。
            RebuildRows();
            LayoutPopup();
            LogRowDebugOnce();
        }

        private void OnRowClicked(int rowIndex)
        {
            int itemIndex = _firstRow + rowIndex;
            Close();
            if (itemIndex < 0 || itemIndex >= _items.Count)
            {
                return;
            }
            bool changed = itemIndex != _index;
            SetIndexSilent(itemIndex);
            if (changed && OnChanged != null)
            {
                OnChanged(itemIndex);
            }
        }

        /// <summary>按行滚动（唯一定位方式：只改 <see cref="_firstRow"/>，行槽位固定不动）。</summary>
        private void ScrollByRows(int delta)
        {
            if (MaxFirstRow <= 0 || delta == 0)
            {
                return;
            }
            int next = Mathf.Clamp(_firstRow + delta, 0, MaxFirstRow);
            if (next == _firstRow)
            {
                return;
            }
            _firstRow = next;
            RebuildRows();
            LayoutPopup();
        }

        private void PageBy(int direction)
        {
            ScrollByRows(direction * MaxVisible);
        }

        // ------------------------------------------------------------------ 构建

        private bool EnsurePopup()
        {
            if (_popupRoot != null)
            {
                return true;
            }
            try
            {
                GameObject rootGo = new GameObject("combo-popup", typeof(RectTransform));
                _popupRoot = rootGo.transform as RectTransform;
                _popupRoot.SetParent(_popupParent, false);
                _popupRoot.anchorMin = new Vector2(0f, 1f);
                _popupRoot.anchorMax = new Vector2(0f, 1f);
                _popupRoot.pivot = new Vector2(0f, 1f);
                _popupRoot.anchoredPosition = Vector2.zero;
                _popupRoot.sizeDelta = new Vector2(_width, RowHeight);

                // 底板：uGUI 里无 sprite 的 Image 不画任何东西（实机踩过），必须给一个真实 sprite。
                _backdrop = CreateImage(_popupRoot, "backdrop", PopupBgColor, true);
                _backdrop.sprite = GetSolidSprite();
                _backdrop.type = Image.Type.Simple;
                StretchAll(_backdrop.rectTransform);

                // 圆角描边（sprite 不可用时最多丢一条描边，不影响可读性）。
                _border = CreateImage(_popupRoot, "border", PopupBorderColor, false);
                StretchAll(_border.rectTransform);
                Sprite borderSprite = FeRoundedSprite.GetBorderSprite();
                if (borderSprite != null)
                {
                    _border.sprite = borderSprite;
                    _border.type = Image.Type.Sliced;
                }

                // 上/下页按钮（image 在弹层；文字挂在窗口内容层，见下方文字层）。
                CreateButton(_popupRoot, "page-up", NavColor, out _pageUpRect, out _pageUpButton);
                _pageUpButton.onClick.AddListener(() => PageBy(-1));
                CreateButton(_popupRoot, "page-down", NavColor, out _pageDownRect, out _pageDownButton);
                _pageDownButton.onClick.AddListener(() => PageBy(1));

                // 滚动条
                _track = CreateImage(_popupRoot, "scroll-track", TrackColor, false);
                _thumb = CreateImage(_track.rectTransform, "scroll-thumb", ThumbColor, false);
                RectTransform thumbRect = _thumb.rectTransform;
                thumbRect.anchorMin = new Vector2(0f, 1f);
                thumbRect.anchorMax = new Vector2(1f, 1f);
                thumbRect.pivot = new Vector2(0.5f, 1f);
                thumbRect.offsetMin = Vector2.zero;
                thumbRect.offsetMax = Vector2.zero;

                // 文字层：全部挂窗口内容层（与窗口标签同一渲染路径），按弹层绝对坐标摆位。
                _rangeText = FeUiText.Create(_popupParent, _name + "-range", string.Empty, 12,
                    FeTextTone.Muted, TextAnchor.MiddleRight);
                _hintText = FeUiText.Create(_popupParent, _name + "-hint", "滚轮翻页", 11,
                    FeTextTone.Muted, TextAnchor.MiddleRight);
                _pageUpText = FeUiText.Create(_popupParent, _name + "-page-up-text", "上页", 12,
                    FeTextTone.Accent, TextAnchor.MiddleCenter);
                _pageDownText = FeUiText.Create(_popupParent, _name + "-page-down-text", "下页", 12,
                    FeTextTone.Accent, TextAnchor.MiddleCenter);

                SetPopupActive(false);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 创建下拉弹层失败（已隔离）：" + ex.Message);
                _popupRoot = null;
                return false;
            }
        }

        private Button _pageUpButton;
        private Button _pageDownButton;

        private static Image CreateImage(RectTransform parent, string name, Color color, bool raycast)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rect = go.transform as RectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = Vector2.zero;
            Image image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private Image CreateButton(RectTransform parent, string name, Color color, out RectTransform rect,
            out Button button)
        {
            Image image = CreateImage(parent, name, color, true);
            rect = image.rectTransform;
            button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            // 关闭 Selectable 颜色过渡：否则按钮状态会改写底板颜色（实机行底变亮的原因之一）。
            button.transition = Selectable.Transition.None;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            colors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.45f);
            button.colors = colors;
            return image;
        }

        private static void StretchAll(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private void SetPopupActive(bool active)
        {
            if (_popupRoot != null && _popupRoot.gameObject.activeSelf != active)
            {
                _popupRoot.gameObject.SetActive(active);
            }
            SetTextActive(_rangeText, active);
            SetTextActive(_hintText, active);
            SetTextActive(_pageUpText, active);
            SetTextActive(_pageDownText, active);
            for (int i = 0; i < _rows.Count; i++)
            {
                SetTextActive(_rows[i].Label, active);
            }
        }

        private static void SetTextActive(Text text, bool active)
        {
            if (text != null && text.gameObject.activeSelf != active)
            {
                text.gameObject.SetActive(active);
            }
        }

        private float GetRowWidth()
        {
            float width = _width - PopupPadding * 2f;
            if (Paged)
            {
                width -= ScrollbarWidth + 4f;
            }
            return Mathf.Max(80f, width);
        }

        private void EnsureRowSlot(int index)
        {
            while (_rows.Count <= index)
            {
                int slot = _rows.Count;
                RowSlot row = new RowSlot();
                Image background = CreateImage(_popupRoot, "row" + slot, RowColor, true);
                row.Background = background.rectTransform;
                row.BackgroundImage = background;
                row.Button = background.gameObject.AddComponent<Button>();
                row.Button.targetGraphic = background;
                // 关闭颜色过渡，保留我们设置的底板色（行底 = 13% 白 / 选中 62% 蓝）。
                row.Button.transition = Selectable.Transition.None;
                int captured = slot;
                row.Button.onClick.AddListener(() => OnRowClicked(captured));
                row.Label = FeUiText.Create(_popupParent, _name + "-row" + slot + "-label", string.Empty, 14,
                    FeTextTone.Body, TextAnchor.MiddleLeft);
                if (row.Label != null)
                {
                    row.Label.horizontalOverflow = HorizontalWrapMode.Overflow;
                    row.Label.verticalOverflow = VerticalWrapMode.Truncate;
                }
                _rows.Add(row);
            }
        }

        /// <summary>按 <see cref="_firstRow"/> 重映射行内容；行槽位固定不动（单一滚动方案）。</summary>
        private void RebuildRows()
        {
            if (_popupRoot == null)
            {
                return;
            }
            int visible = Mathf.Min(_items.Count, MaxVisible);
            if (visible <= 0)
            {
                return;
            }
            _firstRow = Mathf.Clamp(_firstRow, 0, MaxFirstRow);
            EnsureRowSlot(visible - 1);
            for (int i = 0; i < _rows.Count; i++)
            {
                RowSlot row = _rows[i];
                int itemIndex = _firstRow + i;
                bool has = i < visible && itemIndex < _items.Count;
                if (row.Background != null)
                {
                    row.Background.gameObject.SetActive(has);
                }
                SetTextActive(row.Label, has && _open);
                if (!has)
                {
                    continue;
                }
                bool selected = itemIndex == _index;
                if (row.BackgroundImage != null)
                {
                    Sprite fill = FeRoundedSprite.GetFillSprite();
                    if (fill != null)
                    {
                        row.BackgroundImage.sprite = fill;
                        row.BackgroundImage.type = Image.Type.Sliced;
                    }
                    row.BackgroundImage.color = selected ? RowSelectedColor : RowColor;
                }
                if (row.Label != null)
                {
                    row.Label.text = _items[itemIndex];
                    FeUiText.Apply(row.Label, selected ? FeTextTone.Title : FeTextTone.Body);
                }
            }
        }

        private void LayoutPopup()
        {
            if (_main == null || _popupRoot == null || _popupParent == null)
            {
                return;
            }
            try
            {
                bool paged = Paged;
                int visibleRows = Mathf.Min(_items.Count, MaxVisible);
                float rowsHeight = visibleRows * RowHeight;
                float height = PopupPadding * 2f + rowsHeight + (paged ? BarHeight * 2f : 0f);
                float width = Mathf.Max(_width, 240f);
                RectTransform mainRect = _main.Rect;
                Vector3 worldBottomLeft = mainRect.TransformPoint(new Vector3(mainRect.rect.xMin, mainRect.rect.yMin, 0f));
                Vector3 worldTopLeft = mainRect.TransformPoint(new Vector3(mainRect.rect.xMin, mainRect.rect.yMax, 0f));
                Vector3 localBottomLeft = _popupParent.InverseTransformPoint(worldBottomLeft);
                Vector3 localTopLeft = _popupParent.InverseTransformPoint(worldTopLeft);
                float x = localBottomLeft.x;
                float y = localBottomLeft.y;
                // 下方空间不足时向上翻，避免弹层落到窗口外看不见。
                if (y - height < -_popupParent.rect.height + 6f)
                {
                    y = localTopLeft.y + height;
                }
                _popupRoot.anchoredPosition = new Vector2(x, y);
                _popupRoot.sizeDelta = new Vector2(width, height);

                float barTop = PopupPadding;
                float contentTop = PopupPadding + (paged ? BarHeight : 0f);
                float barBottom = contentTop + rowsHeight;
                float rowWidth = width - PopupPadding * 2f;
                if (paged)
                {
                    rowWidth -= ScrollbarWidth + 4f;
                }
                rowWidth = Mathf.Max(80f, rowWidth);

                if (_pageUpRect != null)
                {
                    _pageUpRect.gameObject.SetActive(paged);
                    _pageUpRect.anchoredPosition = new Vector2(PopupPadding, -barTop);
                    _pageUpRect.sizeDelta = new Vector2(PageButtonWidth, BarHeight - 2f);
                }
                if (_pageDownRect != null)
                {
                    _pageDownRect.gameObject.SetActive(paged);
                    _pageDownRect.anchoredPosition = new Vector2(PopupPadding, -barBottom);
                    _pageDownRect.sizeDelta = new Vector2(PageButtonWidth, BarHeight - 2f);
                }
                if (_track != null)
                {
                    _track.gameObject.SetActive(paged);
                    _track.rectTransform.anchoredPosition = new Vector2(width - PopupPadding - ScrollbarWidth - 2f, -contentTop);
                    _track.rectTransform.sizeDelta = new Vector2(ScrollbarWidth, rowsHeight);
                    UpdateThumb(rowsHeight);
                }

                // 文字层（挂在窗口内容层）：位置 = 弹层左上角 + 弹层内偏移。
                PlaceOverlayText(_rangeText, x + width - PopupPadding - RangeWidth, y - barTop,
                    RangeWidth, BarHeight - 2f, paged);
                PlaceOverlayText(_hintText, x + width - PopupPadding - RangeWidth, y - barBottom,
                    RangeWidth, BarHeight - 2f, paged);
                PlaceOverlayText(_pageUpText, x + PopupPadding, y - barTop,
                    PageButtonWidth, BarHeight - 2f, paged);
                PlaceOverlayText(_pageDownText, x + PopupPadding, y - barBottom,
                    PageButtonWidth, BarHeight - 2f, paged);

                if (_rangeText != null)
                {
                    _rangeText.text = RangeText;
                }
                if (_pageUpButton != null)
                {
                    _pageUpButton.interactable = paged && _firstRow > 0;
                }
                if (_pageDownButton != null)
                {
                    _pageDownButton.interactable = paged && _firstRow < MaxFirstRow;
                }

                for (int i = 0; i < _rows.Count; i++)
                {
                    RowSlot row = _rows[i];
                    if (row.Background == null || !row.Background.gameObject.activeSelf)
                    {
                        continue;
                    }
                    row.Background.anchoredPosition = new Vector2(PopupPadding, -(contentTop + i * RowHeight));
                    row.Background.sizeDelta = new Vector2(rowWidth, RowHeight - 2f);
                    if (row.Label != null)
                    {
                        PlaceOverlayText(row.Label, x + PopupPadding + 10f,
                            y - contentTop - i * RowHeight, rowWidth - 20f, RowHeight - 4f, true);
                    }
                }
            }
            catch
            {
            }
        }

        /// <summary>把挂在窗口内容层的文字摆到弹层绝对坐标（content 层左上角原点、y 向下为负）。</summary>
        private static void PlaceOverlayText(Text text, float left, float top, float width, float height, bool visible)
        {
            if (text == null)
            {
                return;
            }
            text.gameObject.SetActive(visible);
            if (!visible)
            {
                return;
            }
            RectTransform rect = text.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(left, top);
            rect.sizeDelta = new Vector2(width, height);
            text.transform.SetAsLastSibling();
        }

        private void UpdateThumb(float trackHeight)
        {
            if (_thumb == null || !Paged)
            {
                return;
            }
            float ratio = (float)MaxVisible / _items.Count;
            float thumbHeight = Mathf.Clamp(trackHeight * ratio, 14f, trackHeight);
            RectTransform thumbRect = _thumb.rectTransform;
            thumbRect.sizeDelta = new Vector2(0f, thumbHeight);
            float progress = MaxFirstRow > 0 ? (float)_firstRow / MaxFirstRow : 0f;
            thumbRect.anchoredPosition = new Vector2(0f, -(trackHeight - thumbHeight) * progress);
        }

        private void LogRowDebugOnce()
        {
            if (_debugLogged)
            {
                return;
            }
            _debugLogged = true;
            Plugin.Log.LogInfo("[Slingshot] 下拉渲染自检 " + _name + "： " + DebugDescribe());
        }

        // ------------------------------------------------------------------ 工具

        /// <summary>滚轮读取：同时兼容 legacy 的 mouseScrollDelta 与 InputManager 轴（取绝对值更大者）。</summary>
        private static float ReadWheel()
        {
            float delta = 0f;
            try
            {
                delta = Input.mouseScrollDelta.y;
            }
            catch
            {
            }
            try
            {
                float axis = Input.GetAxis("Mouse ScrollWheel");
                if (Mathf.Abs(axis) > Mathf.Abs(delta))
                {
                    delta = axis;
                }
            }
            catch
            {
            }
            return delta;
        }

        private void SetEmptyLabel()
        {
            if (_label != null)
            {
                _label.text = "（无可用目标）";
                FeUiText.Apply(_label, FeTextTone.Muted);
            }
            if (_arrow != null)
            {
                FeUiText.Apply(_arrow, FeTextTone.Muted);
            }
        }

        private bool PointerInside()
        {
            if (Rect == null)
            {
                return false;
            }
            Camera camera = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _canvas.worldCamera
                : null;
            Vector2 mouse = Input.mousePosition;
            if (_popupRoot != null && _popupRoot.gameObject.activeSelf
                && RectTransformUtility.RectangleContainsScreenPoint(_popupRoot, mouse, camera))
            {
                return true;
            }
            return RectTransformUtility.RectangleContainsScreenPoint(Rect, mouse, camera);
        }
    }
}
