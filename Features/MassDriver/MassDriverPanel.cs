using System;
using DSPCore;
using DSPMechDawn.Features.Slingshot.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>质量驱动器面板每帧模型快照；控制器只读 DriverState，不在此层写业务状态。</summary>
    internal sealed class MassDriverUiModel
    {
        internal string PhaseText;
        internal FeTextTone PhaseTone;
        internal string TargetText;
        internal FeTextTone TargetTone;
        internal string CargoText;
        internal FeTextTone CargoTone;
        internal string BrakeNetText;
        internal FeTextTone BrakeNetTone;
        internal float CooldownProgress;
        internal string CooldownText;
        internal string HintText;
        internal string PowerText;
        internal FeTextTone PowerTone;
        internal string LoadButtonText;
        internal bool CanLoad;
        internal bool CanLoadNet;
        internal bool CanReturn;
    }

    /// <summary>
    /// 2706 质量驱动器的 DSPCore 0.3.0 原生重制面板。
    ///
    /// 视觉语言参考引力弹弓的紧凑目标选择窗：橙色标题、三行目标选择、金色主操作、圆角状态卡、底部供电。
    /// 实现全部走 DSPCore 0.3.0 公开通用 UI 框架：
    /// - <see cref="UiWindow"/> 管理生命周期/克隆原版底板/关闭与场景重建释放；
    /// - <see cref="GridDsl.Grid"/> + <see cref="GridDsl.Node"/> 声明固定骨架，只构建一次；
    /// - <see cref="UiComboBox"/> 选择行星/物流塔；<see cref="UiFlatButton"/> 为操作按钮；
    /// - 圆角底板/文字样式复用本 MOD 的 FeRoundedSprite/FeUiText（0.3.0 不再公开 UiRoundedSpriteFactory/UiTextStyle）；
    /// - 动态数据由控制器缓存签名后调用 <see cref="Apply"/> 直接改已有 Text，不逐帧重建节点。
    /// </summary>
    public sealed class MassDriverPanel : UiWindow
    {
        internal const float PanelWidth = 580f;
        internal const float PanelHeight = 472f;

        // 与引力弹弓主按钮同源的暗琥珀底（137,69,25）；按钮根 Image 置空 material 后按校准色原样绘制，
        // 避免叠乘高亮成荧光橙导致金色文字对比不足。
        private static readonly Color GoldButtonFill = new Color(0.537f, 0.271f, 0.098f, 0.95f);
        private static readonly Color SecondaryButtonFill = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color FieldFill = new Color(1f, 1f, 1f, 0.095f);
        private static readonly Color FieldBorder = new Color(0.55f, 0.72f, 1f, 0.16f);
        private static readonly Color CardFill = new Color(1f, 1f, 1f, 0.045f);

        private bool _built;
        private bool _syncing;
        private bool _suppressCloseNotify;
        private bool _loadEnabled = false;
        private bool _returnEnabled = true;

        private RectTransform _content;
        private Text _starValue;
        private UiComboBox _planetCombo;
        private UiComboBox _stationCombo;
        private UiFlatButton _loadButton;
        private UiFlatButton _loadNetButton;
        private UiFlatButton _returnButton;
        private Image _loadImage;
        private Image _loadNetImage;
        private Image _returnImage;
        private Text _phaseValue;
        private Text _targetValue;
        private Text _cargoValue;
        private Text _netValue;
        private Image _cooldownFill;
        private RectTransform _cooldownFillRect;
        private Text _cooldownValue;
        private Text _hintValue;
        private Text _powerValue;
        private FeTextTone _phaseTone = (FeTextTone)(-1);
        private FeTextTone _targetTone = (FeTextTone)(-1);
        private FeTextTone _cargoTone = (FeTextTone)(-1);
        private FeTextTone _netTone = (FeTextTone)(-1);
        private FeTextTone _powerTone = (FeTextTone)(-1);
        private bool _loadNetEnabled = true;

        internal Action<int> PlanetSelected;
        internal Action<int> StationSelected;
        internal Action LoadCargoRequested;
        internal Action LoadNetRequested;
        internal Action ReturnCargoRequested;
        internal Action UserClosed;

        internal void Configure(Action<int> planetSelected, Action<int> stationSelected,
            Action loadCargoRequested, Action loadNetRequested, Action returnCargoRequested, Action userClosed)
        {
            PlanetSelected = planetSelected;
            StationSelected = stationSelected;
            LoadCargoRequested = loadCargoRequested;
            LoadNetRequested = loadNetRequested;
            ReturnCargoRequested = returnCargoRequested;
            UserClosed = userClosed;
        }

        protected override void _OnCreate()
        {
            base._OnCreate();
            RectTransform root = GetComponent<RectTransform>();
            root.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            SetTitle(UiText.T("质量驱动器 · 物流调度", "Mass Driver · Logistics Dispatch"));
            StyleNativeTitle();
            AddOpaqueBackdrop();
            EnsureContentRect();
            BuildLayout();
            _built = true;
        }

        /// <summary>
        /// 原版 UiWindow 底板在明亮地表上偏透；在最底层垫一块圆角深色背板，
        /// 获得引力弹弓参考图的深色高对比质感。标题/关闭按钮仍是 UiWindow 原生节点，位于其上。
        /// </summary>
        private void AddOpaqueBackdrop()
        {
            try
            {
                Transform root = transform;
                if (root.Find("md-opaque-backdrop") != null) return;
                GameObject bgGo = new GameObject("md-opaque-backdrop", typeof(RectTransform));
                RectTransform bg = bgGo.transform as RectTransform;
                bg.SetParent(root, false);
                bg.anchorMin = Vector2.zero;
                bg.anchorMax = Vector2.one;
                bg.pivot = new Vector2(0.5f, 0.5f);
                bg.offsetMin = Vector2.zero;
                bg.offsetMax = Vector2.zero;
                bg.SetAsFirstSibling();
                Image image = bgGo.AddComponent<Image>();
                image.sprite = FeRoundedSprite.GetFillSprite();
                image.type = Image.Type.Sliced;
                image.color = new Color(0.035f, 0.042f, 0.058f, 0.965f);
                image.raycastTarget = false;
                GameObject borderGo = new GameObject("border", typeof(RectTransform));
                RectTransform border = borderGo.transform as RectTransform;
                border.SetParent(bg, false);
                border.anchorMin = Vector2.zero;
                border.anchorMax = Vector2.one;
                border.offsetMin = Vector2.zero;
                border.offsetMax = Vector2.zero;
                Image borderImage = borderGo.AddComponent<Image>();
                borderImage.sprite = FeRoundedSprite.GetBorderSprite();
                borderImage.type = Image.Type.Sliced;
                borderImage.color = new Color(0.55f, 0.72f, 1f, 0.18f);
                borderImage.raycastTarget = false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[MassDriver/UI] 深色背板创建失败（保留DSPCore原底板）：" + ex.Message);
            }
        }

        private void StyleNativeTitle()
        {
            try
            {
                Transform title = transform.Find("panel-bg/title-text");
                Text text = title != null ? title.GetComponent<Text>() : null;
                if (text != null)
                {
                    text.fontSize = 20;
                    FeUiText.Apply(text, FeTextTone.Title);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[MassDriver/UI] 标题样式应用失败（保留原版标题）：" + ex.Message);
            }
        }

        private RectTransform EnsureContentRect()
        {
            if (_content != null) return _content;
            Transform existing = transform.Find("md-content");
            if (existing is RectTransform existingRect)
            {
                _content = existingRect;
                return _content;
            }
            GameObject go = new GameObject("md-content", typeof(RectTransform));
            RectTransform rect = go.transform as RectTransform;
            rect.SetParent(transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(24f, 24f);
            rect.offsetMax = new Vector2(-24f, -48f);
            _content = rect;
            return _content;
        }

        private void BuildLayout()
        {
            // 0.3.0：窗口内容区为标题栏下、四周留 24 的外边距区域（580x414 窗口 → 532x342）；
            // 六行固定轨道 + 5 个 8px 行距正好铺满 400（580x472 窗口 → 532x400 内容区）；列 [88, Fr(1)]。
            LayoutGrid layout = GridDsl.Grid(
                rows: [GridDsl.Px(32f), GridDsl.Px(32f), GridDsl.Px(32f), GridDsl.Px(42f), GridDsl.Px(194f), GridDsl.Px(28f)],
                cols: [GridDsl.Px(88f), GridDsl.Fr(1f)],
                rowGap: 8f,
                columnGap: 12f,
                children:
                [
                    LabelNode(UiText.T("目标星系", "Target system"), "md-star-label").At(0, 0),
                    GridDsl.Node(build: (wnd, cell) =>
                    {
                        PaintRounded(cell.gameObject, FieldFill, true);
                        _starValue = CreateText(cell, UiText.T("（读取中）", "(loading)"), 15, FeTextTone.Body, TextAnchor.MiddleLeft,
                            14f, 0f, Math.Max(80f, cell.sizeDelta.x - 28f), cell.sizeDelta.y, "md-star-value", false);
                    }).At(0, 1).Name("md-star-field"),
                    LabelNode(UiText.T("目标行星", "Target planet"), "md-planet-label").At(1, 0),
                    GridDsl.Node(build: (wnd, cell) =>
                    {
                        UiComboBox combo = Ui.ComboBox(cell, 0f, 0f, 15);
                        if (combo != null)
                        {
                            combo.WithSize(cell.sizeDelta.x, cell.sizeDelta.y);
                            RectTransform cr = combo.GetComponent<RectTransform>();
                            if (cr != null) FeRect.NormalizeRectWithTopLeft(cr, 0f, 0f, cell);
                            _planetCombo = combo;
                            combo.OnSelChanged += HandlePlanetComboChanged;
                        }
                    }).At(1, 1).Name("md-planet-combo"),
                    LabelNode(UiText.T("目标物流塔", "Target station"), "md-station-label").At(2, 0),
                    GridDsl.Node(build: (wnd, cell) =>
                    {
                        UiComboBox combo = Ui.ComboBox(cell, 0f, 0f, 15);
                        if (combo != null)
                        {
                            combo.WithSize(cell.sizeDelta.x, cell.sizeDelta.y);
                            RectTransform cr = combo.GetComponent<RectTransform>();
                            if (cr != null) FeRect.NormalizeRectWithTopLeft(cr, 0f, 0f, cell);
                            _stationCombo = combo;
                            combo.OnSelChanged += HandleStationComboChanged;
                        }
                    }).At(2, 1).Name("md-station-combo"),
                    GridDsl.Node(build: BuildActions).At(3, 0).Span(1, 2).Name("md-actions"),
                    GridDsl.Node(build: BuildStatusCard).At(4, 0).Span(1, 2).Name("md-status-card"),
                    LabelNode(UiText.T("供电", "Power"), "md-power-label").At(5, 0),
                    GridDsl.TextNode("—", 15, FeUiText.Resolve(FeTextTone.Body), TextAnchor.MiddleLeft)
                        .OnBuilt(text =>
                        {
                            _powerValue = text;
                            FeUiText.Apply(text, FeTextTone.Body);
                        })
                        .At(5, 1).Name("md-power-value")
                ]);
            GridDsl.BuildLayout(this, _content, layout);
        }

        private static LayoutLeaf<Text> LabelNode(string text, string name)
        {
            return GridDsl.TextNode(text, 15, FeUiText.Resolve(FeTextTone.Muted), TextAnchor.MiddleLeft)
                .OnBuilt(label => FeUiText.Apply(label, FeTextTone.Muted))
                .Name(name);
        }

        private static Text CreateText(RectTransform parent, string text, int fontSize, FeTextTone tone,
            TextAnchor anchor, float left, float top, float width, float height, string name, bool wrap)
        {
            Text value = FeUiText.Create(parent, name, text, fontSize, tone, anchor);
            if (value == null) return null;
            FeRect.NormalizeRectWithTopLeft(value, left, top, parent);
            value.rectTransform.sizeDelta = new Vector2(width, height);
            value.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            value.verticalOverflow = VerticalWrapMode.Truncate;
            return value;
        }

        private void BuildActions(UiWindow wnd, RectTransform cell)
        {
            float width = cell.sizeDelta.x;
            float height = cell.sizeDelta.y;
            const float netWidth = 148f;
            const float returnWidth = 112f;
            const float gap = 10f;
            float loadWidth = Math.Max(1f, width - netWidth - returnWidth - gap * 2f);

            _loadButton = Ui.FlatButton(cell, 0f, height * 0.5f, string.Empty,
                () => LoadCargoRequested?.Invoke(), 16, "md-load-button");
            if (_loadButton != null)
            {
                _loadButton.WithSize(loadWidth, height);
                FeRect.NormalizeRectWithTopLeft(_loadButton.RectTrans, 0f, 0f, cell);
                _loadImage = StyleRoundedButton(_loadButton, GoldButtonFill, FeTextTone.Gold, 16, true);
            }

            _loadNetButton = Ui.FlatButton(cell, loadWidth + gap, height * 0.5f, UiText.T("装填减速网", "Load nets"),
                () => LoadNetRequested?.Invoke(), 15, "md-load-net-button");
            if (_loadNetButton != null)
            {
                _loadNetButton.WithSize(netWidth, height);
                FeRect.NormalizeRectWithTopLeft(_loadNetButton.RectTrans, loadWidth + gap, 0f, cell);
                _loadNetImage = StyleRoundedButton(_loadNetButton, SecondaryButtonFill, FeTextTone.Accent, 15, true);
            }

            _returnButton = Ui.FlatButton(cell, width - returnWidth, height * 0.5f, UiText.T("全部取回", "Return all"),
                () => ReturnCargoRequested?.Invoke(), 15, "md-return-button");
            if (_returnButton != null)
            {
                _returnButton.WithSize(returnWidth, height);
                FeRect.NormalizeRectWithTopLeft(_returnButton.RectTrans, width - returnWidth, 0f, cell);
                _returnImage = StyleRoundedButton(_returnButton, SecondaryButtonFill, FeTextTone.Muted, 15, true);
            }
        }

        private static Image StyleRoundedButton(UiFlatButton button, Color fill, FeTextTone tone, int fontSize, bool center)
        {
            if (button == null) return null;
            RectTransform rect = button.RectTrans;
            Image image = rect != null ? rect.GetComponent<Image>() : null;
            Text label = button.LabelText;
            if (image != null)
            {
                Image[] images = rect.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < images.Length; i++)
                {
                    Image child = images[i];
                    if (child == null || child == image) continue;
                    if (label != null && label.transform.IsChildOf(child.transform)) continue;
                    if (child.gameObject.activeSelf) child.gameObject.SetActive(false);
                }
                image.sprite = FeRoundedSprite.GetFillSprite();
                image.type = Image.Type.Sliced;
                image.material = null;
                image.color = fill;
                image.raycastTarget = true;
            }
            ConfigureButtonTransitions(button, image);
            if (label != null)
            {
                label.fontSize = Math.Max(15, fontSize);
                label.alignment = center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
                label.horizontalOverflow = HorizontalWrapMode.Wrap;
                label.verticalOverflow = VerticalWrapMode.Truncate;
                RectTransform lr = label.rectTransform;
                lr.anchorMin = Vector2.zero;
                lr.anchorMax = Vector2.one;
                lr.offsetMin = Vector2.zero;
                lr.offsetMax = Vector2.zero;
                FeUiText.Apply(label, tone);
            }
            return image;
        }

        /// <summary>
        /// 按钮默认由原版 UIButton 过渡表驱动；自绘金色/次级色板需要先关闭该过渡，
        /// 否则 OnEnable/悬停会把 Image.color 与文字颜色重置为模板灰。点击仍由原 UIButton.button。
        /// </summary>
        private static void ConfigureButtonTransitions(UiFlatButton button, Image background)
        {
            UIButton ui = button != null ? button.UiButton : null;
            if (ui == null) return;
            ui.transitions = new UIButton.Transition[0];
            if (ui.button == null) return;
            if (background != null) ui.button.targetGraphic = background;
            ColorBlock block = ui.button.colors;
            block.normalColor = Color.white;
            block.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            block.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            block.selectedColor = Color.white;
            block.disabledColor = Color.white;
            block.colorMultiplier = 1f;
            block.fadeDuration = 0.08f;
            ui.button.colors = block;
        }

        private void BuildStatusCard(UiWindow wnd, RectTransform cell)
        {
            PaintRounded(cell.gameObject, CardFill, true);
            string[] labels =
            [
                UiText.T("阶段", "Phase"),
                UiText.T("目标", "Target"),
                UiText.T("货物", "Cargo"),
                UiText.T("减速网", "Nets"),
                UiText.T("冷却", "CD"),
                UiText.T("提示", "Hint")
            ];
            float width = cell.sizeDelta.x;
            float height = cell.sizeDelta.y;
            for (int i = 0; i < labels.Length; i++)
            {
                float top = 9f + i * 28f;
                CreateText(cell, labels[i], 14, FeTextTone.Muted, TextAnchor.MiddleLeft,
                    14f, top, 52f, 24f, "md-status-label-" + i, false);
                if (i == 4)
                {
                    // 冷却进度条 + 右侧文本
                    float barX = 72f;
                    float barW = Math.Max(100f, width - 86f - 170f);
                    GameObject trackGo = new GameObject("md-cd-track", typeof(RectTransform));
                    RectTransform track = trackGo.transform as RectTransform;
                    track.SetParent(cell, false);
                    FeRect.NormalizeRectWithTopLeft(track, barX, top + 5f, cell);
                    track.sizeDelta = new Vector2(barW, 14f);
                    Image trackImg = trackGo.AddComponent<Image>();
                    trackImg.sprite = FeRoundedSprite.GetFillSprite();
                    trackImg.type = Image.Type.Sliced;
                    trackImg.color = new Color(1f, 1f, 1f, 0.10f);
                    trackImg.raycastTarget = false;

                    GameObject fillGo = new GameObject("md-cd-fill", typeof(RectTransform));
                    RectTransform fillRect = fillGo.transform as RectTransform;
                    fillRect.SetParent(track, false);
                    fillRect.anchorMin = Vector2.zero;
                    fillRect.anchorMax = Vector2.one;
                    fillRect.offsetMin = Vector2.zero;
                    fillRect.offsetMax = Vector2.zero;
                    Image fillImg = fillGo.AddComponent<Image>();
                    // UGUI 的 Filled 模式依赖有效 sprite；这里用实心 sprite + 锚点宽度驱动，
                    // 避免空 sprite 时 fillAmount 被忽略、进度条永远满格。
                    fillImg.sprite = FeRoundedSprite.GetFillSprite();
                    fillImg.type = Image.Type.Simple;
                    fillImg.color = new Color(0.29f, 0.72f, 0.96f, 0.92f);
                    fillImg.raycastTarget = false;
                    _cooldownFill = fillImg;
                    _cooldownFillRect = fillRect;

                    _cooldownValue = CreateText(cell, "—", 13, FeTextTone.Body, TextAnchor.MiddleRight,
                        barX + barW + 8f, top, 162f, 24f, "md-cd-text", false);
                    continue;
                }
                if (i == labels.Length - 1) continue;
                Text value = CreateText(cell, "—", 15, FeTextTone.Body, TextAnchor.MiddleLeft,
                    72f, top, Math.Max(80f, width - 86f), 24f, "md-status-value-" + i, false);
                if (i == 0) _phaseValue = value;
                else if (i == 1) _targetValue = value;
                else if (i == 2) _cargoValue = value;
                else _netValue = value;
            }
            _hintValue = CreateText(cell, "—", 14, FeTextTone.Muted, TextAnchor.UpperLeft,
                72f, 150f, Math.Max(80f, width - 86f), Math.Max(24f, height - 156f), "md-status-hint", true);
            if (_hintValue != null)
            {
                _hintValue.horizontalOverflow = HorizontalWrapMode.Wrap;
                _hintValue.verticalOverflow = VerticalWrapMode.Truncate;
            }
        }

        private static void PaintRounded(GameObject go, Color fill, bool border)
        {
            if (go == null) return;
            Image image = go.GetComponent<Image>();
            if (image == null) image = go.AddComponent<Image>();
            image.sprite = FeRoundedSprite.GetFillSprite();
            image.type = Image.Type.Sliced;
            image.color = fill;
            image.raycastTarget = false;
            if (!border) return;
            GameObject borderGo = new GameObject("rounded-border", typeof(RectTransform));
            RectTransform borderRect = borderGo.transform as RectTransform;
            borderRect.SetParent(go.transform, false);
            borderRect.anchorMin = Vector2.zero;
            borderRect.anchorMax = Vector2.one;
            borderRect.pivot = new Vector2(0.5f, 0.5f);
            borderRect.offsetMin = Vector2.zero;
            borderRect.offsetMax = Vector2.zero;
            Image borderImage = borderGo.AddComponent<Image>();
            borderImage.sprite = FeRoundedSprite.GetBorderSprite();
            borderImage.type = Image.Type.Sliced;
            borderImage.color = FieldBorder;
            borderImage.raycastTarget = false;
        }

        private void HandlePlanetComboChanged(int index)
        {
            if (_syncing) return;
            try { PlanetSelected?.Invoke(index); }
            catch (Exception ex) { Plugin.Log.LogWarning("[MassDriver/UI] 行星选择回调异常：" + ex.Message); }
        }

        private void HandleStationComboChanged(int index)
        {
            if (_syncing) return;
            try { StationSelected?.Invoke(index); }
            catch (Exception ex) { Plugin.Log.LogWarning("[MassDriver/UI] 物流塔选择回调异常：" + ex.Message); }
        }

        /// <summary>更新三行选择区。程序化 WithItems/WithIndex 期间屏蔽回调，避免写回时触发重入。</summary>
        internal void SetSelections(string starText, string[] planetLabels, int planetIndex, string[] stationLabels, int stationIndex)
        {
            if (!_built) return;
            _syncing = true;
            try
            {
                if (_starValue != null && !string.Equals(_starValue.text, starText, StringComparison.Ordinal))
                    _starValue.text = starText ?? string.Empty;
                SetComboItems(_planetCombo, planetLabels, planetIndex);
                SetComboItems(_stationCombo, stationLabels, stationIndex);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver/UI] 同步下拉列表失败（已隔离）：" + ex.Message);
            }
            finally
            {
                _syncing = false;
            }
        }

        private static void SetComboItems(UiComboBox combo, string[] labels, int selected)
        {
            if (combo == null) return;
            string[] safe = labels ?? new string[] { "—" };
            combo.WithItems(safe);
            int index = selected;
            if (index < 0 || index >= safe.Length) index = 0;
            combo.WithIndex(index);
        }

        internal void Apply(MassDriverUiModel model)
        {
            if (!_built || model == null) return;
            SetToneText(_phaseValue, model.PhaseText, model.PhaseTone, ref _phaseTone);
            SetToneText(_targetValue, model.TargetText, model.TargetTone, ref _targetTone);
            SetToneText(_cargoValue, model.CargoText, model.CargoTone, ref _cargoTone);
            SetToneText(_netValue, model.BrakeNetText, model.BrakeNetTone, ref _netTone);
            SetToneText(_powerValue, model.PowerText, model.PowerTone, ref _powerTone);
            if (_cooldownFill != null)
            {
                float p = Mathf.Clamp01(model.CooldownProgress);
                if (_cooldownFillRect != null)
                {
                    _cooldownFillRect.anchorMax = new Vector2(p, 1f);
                    _cooldownFillRect.offsetMin = Vector2.zero;
                    _cooldownFillRect.offsetMax = Vector2.zero;
                }
                _cooldownFill.color = p >= 0.999f
                    ? new Color(0.28f, 0.82f, 0.48f, 0.92f)
                    : new Color(0.29f, 0.72f, 0.96f, 0.92f);
            }
            if (_cooldownValue != null && !string.Equals(_cooldownValue.text, model.CooldownText, StringComparison.Ordinal))
                _cooldownValue.text = model.CooldownText ?? string.Empty;
            if (_hintValue != null && !string.Equals(_hintValue.text, model.HintText, StringComparison.Ordinal))
                _hintValue.text = model.HintText ?? string.Empty;
            SetButtonState(_loadButton, _loadImage, GoldButtonFill, FeTextTone.Gold, model.LoadButtonText, model.CanLoad, ref _loadEnabled);
            SetButtonState(_loadNetButton, _loadNetImage, SecondaryButtonFill, FeTextTone.Accent,
                UiText.T("装填减速网", "Load nets"), model.CanLoadNet, ref _loadNetEnabled);
            SetButtonState(_returnButton, _returnImage, SecondaryButtonFill, FeTextTone.Body,
                UiText.T("全部取回", "Return all"), model.CanReturn, ref _returnEnabled);
        }

        private static void SetToneText(Text text, string value, FeTextTone tone, ref FeTextTone currentTone)
        {
            if (text == null) return;
            string safe = value ?? string.Empty;
            if (!string.Equals(text.text, safe, StringComparison.Ordinal)) text.text = safe;
            if (currentTone != tone)
            {
                currentTone = tone;
                FeUiText.Apply(text, tone);
            }
        }

        private static void SetButtonState(UiFlatButton button, Image background, Color enabledFill, FeTextTone enabledTone,
            string label, bool enabled, ref bool currentEnabled)
        {
            if (button == null) return;
            if (button.LabelText != null && !string.Equals(button.LabelText.text, label, StringComparison.Ordinal))
                button.LabelText.text = label ?? string.Empty;
            if (currentEnabled == enabled) return;
            currentEnabled = enabled;
            if (button.UiButton != null && button.UiButton.button != null) button.UiButton.button.interactable = enabled;
            if (background != null)
            {
                background.color = enabled ? enabledFill : new Color(enabledFill.r * 0.55f, enabledFill.g * 0.55f, enabledFill.b * 0.55f, enabledFill.a * 0.55f);
            }
            if (button.LabelText != null) FeUiText.Apply(button.LabelText, enabled ? enabledTone : FeTextTone.Muted);
        }

        /// <summary>首次打开时对齐到原版弹射器窗口左上角；之后由 DSPCore UiWindow 保留用户拖动位置。</summary>
        internal void AlignToVanilla(RectTransform target)
        {
            if (target == null) return;
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                Vector3 worldTopLeft = target.TransformPoint(new Vector3(target.rect.xMin, target.rect.yMax, 0f));
                Vector3 localOffset = new Vector3(-root.rect.width * root.pivot.x, root.rect.height * (1f - root.pivot.y), 0f);
                root.position = worldTopLeft - root.TransformVector(localOffset);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[MassDriver/UI] 对齐原版窗口位置失败（保留DSPCore默认居中）：" + ex.Message);
            }
        }

        internal void CloseFromController()
        {
            _suppressCloseNotify = true;
            try { Close(); }
            finally { _suppressCloseNotify = false; }
        }

        protected override void _OnClose()
        {
            base._OnClose();
            if (_suppressCloseNotify) return;
            try { UserClosed?.Invoke(); }
            catch (Exception ex) { Plugin.Log.LogWarning("[MassDriver/UI] 关闭回调异常（已隔离）：" + ex.Message); }
        }

        /// <summary>DSPCore UiWindow 的轻量帧刷新：窗口激活时由框架转发，不依赖被隐藏的原版窗口更新。</summary>
        protected override void _OnUpdate()
        {
            base._OnUpdate();
            MassDriverWindow.OnPanelUpdate(this);
        }

        /// <summary>供 DevConsole/验收读取面板实际文本与布局；只读，不修改 UI 或状态。</summary>
        internal string Describe()
        {
            return string.Format(
                "MassDriverPanel(dspcore.UiWindow) built={0} active={1} size={2}x{3} star=\"{4}\" phase=\"{5}\" target=\"{6}\" cargo=\"{7}\" hint=\"{8}\" power=\"{9}\" load=\"{10}\"[{11}] return=\"{12}\"[{13}]",
                _built, gameObject.activeSelf, PanelWidth, PanelHeight,
                _starValue != null ? _starValue.text : "-", _phaseValue != null ? _phaseValue.text : "-",
                _targetValue != null ? _targetValue.text : "-", _cargoValue != null ? _cargoValue.text : "-",
                _hintValue != null ? _hintValue.text : "-", _powerValue != null ? _powerValue.text : "-",
                _loadButton != null && _loadButton.LabelText != null ? _loadButton.LabelText.text : "-", _loadEnabled,
                _returnButton != null && _returnButton.LabelText != null ? _returnButton.LabelText.text : "-", _returnEnabled);
        }
    }
}
