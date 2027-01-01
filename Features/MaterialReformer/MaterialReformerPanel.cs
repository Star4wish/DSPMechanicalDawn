using System;
using System.Collections.Generic;
using System.Globalization;
using DSPCore;
using DSPMechDawn.Features.Slingshot.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>物质重组炉（2705）新版 DSPCore 0.3.0 独立面板。</summary>
    public sealed class MaterialReformerPanel : UiWindow
    {
        internal const float PanelWidth = 600f;
        internal const float PanelHeight = 428f;
        internal const float ExpandedHeight = 598f;

        private static readonly Color CardFill = new Color(0.086f, 0.149f, 0.220f, 0.86f);
        private static readonly Color CardDarkFill = new Color(0.047f, 0.106f, 0.165f, 0.82f);
        private static readonly Color BorderSubtle = new Color(0.369f, 0.776f, 0.910f, 0.26f);
        private static readonly Color CyanFill = new Color(0.220f, 0.741f, 0.973f, 0.95f);
        private static readonly Color EmeraldFill = new Color(0.160f, 0.785f, 0.560f, 0.95f);
        private static readonly Color AmberFill = new Color(0.961f, 0.620f, 0.043f, 0.95f);
        private static readonly Color GoldText = new Color(0.992f, 0.902f, 0.541f, 1f);
        private static readonly Color SkyText = new Color(0.490f, 0.827f, 0.988f, 1f);
        private static readonly Color MutedText = new Color(0.561f, 0.702f, 0.800f, 1f);
        private static readonly Color BodyText = new Color(0.918f, 0.957f, 0.988f, 1f);

        private bool _built;
        private bool _suppressCloseNotify;
        private bool _mapExpanded;
        private int _mapPage;
        private const int MapPageSize = 16;

        private RectTransform _content;
        private RectTransform _rootRect;
        private Text _statusPillText;
        private Image _statusPillBg;
        private Image _statusDot;
        private Text _headerPowerText;

        private Image _inIcon;
        private UIButton _inTipBtn;
        private Text _inName;
        private Text _inIdText;
        private Text _inCount;
        private RectTransform _inBarFill;

        private Text _rateValue;
        private Image[] _arrows;
        private RectTransform _cycleBarFill;
        private Text _multBadge;

        private Image _outIcon;
        private UIButton _outTipBtn;
        private Text _outName;
        private Text _outIdText;
        private Text _outCount;
        private RectTransform _outBarFill;

        private Text _coreCountText;
        private RectTransform _coreBarFill;
        private Image[] _batchDots;
        private Text _batchHintText;

        private Text _prolifText;
        private Text _workPowerText;
        private Text _idlePowerText;

        private Text _mapSummaryText;
        private UiFlatButton _mapToggleBtn;
        private UiFlatButton _takeInBtn;
        private UiFlatButton _takeOutBtn;
        private GameObject _mapDrawer;
        private Text _mapBodyText;
        private Text _mapPageText;
        private UiFlatButton _mapPrevBtn;
        private UiFlatButton _mapNextBtn;

        private string _lastSig;

        internal Action UserClosed;
        internal Action TakeInputRequested;
        internal Action TakeOutputRequested;

        internal void Configure(Action userClosed, Action takeInput, Action takeOutput)
        {
            UserClosed = userClosed;
            TakeInputRequested = takeInput;
            TakeOutputRequested = takeOutput;
        }

        protected override void _OnCreate()
        {
            base._OnCreate();
            _rootRect = GetComponent<RectTransform>();
            _rootRect.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            SetTitle(UiText.T("物质重组炉", "Material Reformer"));
            StyleNativeTitle();
            AddBackdrop();
            EnsureContentRect();
            BuildContent();
            _built = true;
        }

        private void AddBackdrop()
        {
            try
            {
                if (transform.Find("mr-backdrop") != null) return;
                GameObject bgGo = new GameObject("mr-backdrop", typeof(RectTransform));
                RectTransform bg = bgGo.transform as RectTransform;
                bg.SetParent(transform, false);
                bg.anchorMin = Vector2.zero;
                bg.anchorMax = Vector2.one;
                bg.offsetMin = Vector2.zero;
                bg.offsetMax = Vector2.zero;
                bg.SetAsFirstSibling();
                Image img = bgGo.AddComponent<Image>();
                img.sprite = FeRoundedSprite.GetFillSprite();
                img.type = Image.Type.Sliced;
                img.color = new Color(0.043f, 0.075f, 0.118f, 0.968f);
                img.raycastTarget = false;

                GameObject borderGo = new GameObject("border", typeof(RectTransform));
                RectTransform br = borderGo.transform as RectTransform;
                br.SetParent(bg, false);
                br.anchorMin = Vector2.zero;
                br.anchorMax = Vector2.one;
                br.offsetMin = Vector2.zero;
                br.offsetMax = Vector2.zero;
                Image bImg = borderGo.AddComponent<Image>();
                bImg.sprite = FeRoundedSprite.GetBorderSprite();
                bImg.type = Image.Type.Sliced;
                bImg.color = new Color(0.369f, 0.776f, 0.910f, 0.42f);
                bImg.raycastTarget = false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(MaterialReformerConsts.LogTag + " 背板创建异常：" + ex.Message);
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
            catch
            {
            }
        }

        private RectTransform EnsureContentRect()
        {
            if (_content != null) return _content;
            Transform existing = transform.Find("mr-content");
            if (existing is RectTransform existingRect)
            {
                _content = existingRect;
                return _content;
            }
            GameObject go = new GameObject("mr-content", typeof(RectTransform));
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

        private void BuildContent()
        {
            float contentW = PanelWidth - 48f; // 552
            float y = 0f;

            // ---- Row 0: 状态胶囊 + 顶栏动态实时功耗 ----
            RectTransform headerRow = MakeBox(_content, "mr-header-row", 0f, y, contentW, 28f, Color.clear, false);
            RectTransform pill = MakeBox(headerRow, "mr-status-pill", 0f, 2f, 92f, 24f, new Color(0.133f, 0.773f, 0.369f, 0.20f), true);
            _statusPillBg = pill.GetComponent<Image>();
            GameObject dotGo = new GameObject("dot", typeof(RectTransform));
            RectTransform dotRect = dotGo.transform as RectTransform;
            dotRect.SetParent(pill, false);
            FeRect.NormalizeRectWithTopLeft(dotRect, 10f, 8f, pill);
            dotRect.sizeDelta = new Vector2(8f, 8f);
            _statusDot = dotGo.AddComponent<Image>();
            _statusDot.sprite = FeRoundedSprite.GetFillSprite();
            _statusDot.color = new Color(0.29f, 0.87f, 0.50f, 1f);
            _statusDot.raycastTarget = false;
            _statusPillText = MakeText(pill, "mr-status-text", UiText.T("待机", "Idle"), 13, BodyText, TextAnchor.MiddleLeft, 24f, 0f, 64f, 24f);

            _headerPowerText = MakeText(headerRow, "mr-hdr-power", "2.0 MW · 待机", 14, SkyText, TextAnchor.MiddleRight, 110f, 0f, contentW - 110f, 28f);
            y += 38f;

            // ---- Row 1: 主转化流水线（3 列：输入 176 / 速率 176 / 输出 176，gap 12）----
            float colW = 176f;
            float colGap = 12f;
            float pipeH = 144f;

            // 左卡：输入缓冲
            RectTransform inCard = MakeBox(_content, "mr-in-card", 0f, y, colW, pipeH, CardFill, true);
            MakeText(inCard, "lbl", UiText.T("输入缓冲", "Input Buffer"), 13, MutedText, TextAnchor.MiddleLeft, 12f, 8f, 80f, 20f);
            _inCount = MakeText(inCard, "cnt", "0 / 100", 13, BodyText, TextAnchor.MiddleRight, 86f, 8f, colW - 98f, 20f);
            BuildItemSlot(inCard, 12f, 36f, out _inIcon, out _inTipBtn, new Color(0.984f, 0.749f, 0.141f, 0.45f));
            _inName = MakeText(inCard, "name", UiText.T("（空）", "(empty)"), 14, BodyText, TextAnchor.MiddleLeft, 60f, 38f, colW - 70f, 22f);
            _inIdText = MakeText(inCard, "id", "—", 12, MutedText, TextAnchor.MiddleLeft, 60f, 59f, colW - 70f, 20f);
            _inBarFill = MakeBar(inCard, 12f, 90f, colW - 24f, 8f, CyanFill);
            _takeInBtn = Ui.FlatButton(inCard, 12f, 121f, UiText.T("取回输入", "Take Input"),
                () => TakeInputRequested?.Invoke(), 12, "mr-take-in-btn");
            if (_takeInBtn != null)
            {
                _takeInBtn.WithSize(colW - 24f, 26f);
                FeRect.NormalizeRectWithTopLeft(_takeInBtn.RectTrans, 12f, 108f, inCard);
                StyleBtn(_takeInBtn, new Color(1f, 1f, 1f, 0.06f), MutedText);
            }

            // 中卡：实际转化速率 + 3 箭头 + 进度
            RectTransform midCard = MakeBox(_content, "mr-mid-card", colW + colGap, y, colW, pipeH, CardDarkFill, true);
            MakeText(midCard, "lbl", UiText.T("实际转化速率", "Live Rate"), 13, MutedText, TextAnchor.MiddleCenter, 0f, 14f, colW, 20f);
            _rateValue = MakeText(midCard, "rate", "0.0 / min", 22, GoldText, TextAnchor.MiddleCenter, 4f, 40f, colW - 8f, 34f);
            _rateValue.fontStyle = FontStyle.Bold;
            _arrows = new Image[3];
            float arrStart = (colW - 60f) * 0.5f;
            for (int i = 0; i < 3; i++)
            {
                GameObject ao = new GameObject("arr-" + i, typeof(RectTransform));
                RectTransform ar = ao.transform as RectTransform;
                ar.SetParent(midCard, false);
                FeRect.NormalizeRectWithTopLeft(ar, arrStart + i * 22f, 78f, midCard);
                ar.sizeDelta = new Vector2(14f, 8f);
                Image ai = ao.AddComponent<Image>();
                ai.sprite = FeRoundedSprite.GetFillSprite();
                ai.color = SkyText;
                ai.raycastTarget = false;
                _arrows[i] = ai;
            }
            _cycleBarFill = MakeBar(midCard, 14f, 96f, colW - 28f, 7f, EmeraldFill);
            _multBadge = MakeText(midCard, "mult", "Lv.0 · 1.00× (基础 60/m)", 12, SkyText, TextAnchor.MiddleCenter, 2f, 110f, colW - 4f, 22f);

            // 右卡：输出缓冲
            RectTransform outCard = MakeBox(_content, "mr-out-card", (colW + colGap) * 2f, y, colW, pipeH, CardFill, true);
            MakeText(outCard, "lbl", UiText.T("输出缓冲", "Output Buffer"), 13, MutedText, TextAnchor.MiddleLeft, 12f, 8f, 80f, 20f);
            _outCount = MakeText(outCard, "cnt", "0 / 100", 13, BodyText, TextAnchor.MiddleRight, 86f, 8f, colW - 98f, 20f);
            BuildItemSlot(outCard, 12f, 36f, out _outIcon, out _outTipBtn, new Color(0.220f, 0.741f, 0.973f, 0.45f));
            _outName = MakeText(outCard, "name", UiText.T("（空）", "(empty)"), 14, BodyText, TextAnchor.MiddleLeft, 60f, 38f, colW - 70f, 22f);
            _outIdText = MakeText(outCard, "id", "—", 12, MutedText, TextAnchor.MiddleLeft, 60f, 59f, colW - 70f, 20f);
            _outBarFill = MakeBar(outCard, 12f, 90f, colW - 24f, 8f, EmeraldFill);
            _takeOutBtn = Ui.FlatButton(outCard, 12f, 121f, UiText.T("取回输出", "Take Output"),
                () => TakeOutputRequested?.Invoke(), 12, "mr-take-out-btn");
            if (_takeOutBtn != null)
            {
                _takeOutBtn.WithSize(colW - 24f, 26f);
                FeRect.NormalizeRectWithTopLeft(_takeOutBtn.RectTrans, 12f, 108f, outCard);
                StyleBtn(_takeOutBtn, new Color(1f, 1f, 1f, 0.06f), MutedText);
            }
            y += pipeH + 12f;

            // ---- Row 2: 双列工况条（左 314 核心槽 / 右 226 增产与动态能耗）----
            float leftW = 314f;
            float rightW = contentW - leftW - 12f; // 226
            float row2H = 86f;

            RectTransform coreCard = MakeBox(_content, "mr-core-card", 0f, y, leftW, row2H, CardFill, true);
            MakeText(coreCard, "lbl", UiText.T("◆ 黎明核心槽", "◆ Dawn Core Buffer"), 13, BodyText, TextAnchor.MiddleLeft, 14f, 10f, 170f, 20f);
            _coreCountText = MakeText(coreCard, "cnt", "0 / 10", 13, GoldText, TextAnchor.MiddleRight, 180f, 10f, leftW - 194f, 20f);
            _coreBarFill = MakeBar(coreCard, 14f, 36f, leftW - 28f, 8f, AmberFill);
            int dotCount = Math.Max(1, Math.Min(12, MaterialReformerConfig.CorePerBatch));
            _batchDots = new Image[dotCount];
            for (int i = 0; i < dotCount; i++)
            {
                GameObject dgo = new GameObject("bdot-" + i, typeof(RectTransform));
                RectTransform dr = dgo.transform as RectTransform;
                dr.SetParent(coreCard, false);
                FeRect.NormalizeRectWithTopLeft(dr, 14f + i * 14f, 55f, coreCard);
                dr.sizeDelta = new Vector2(10f, 10f);
                Image di = dgo.AddComponent<Image>();
                di.sprite = FeRoundedSprite.GetFillSprite();
                di.color = new Color(1f, 1f, 1f, 0.14f);
                di.raycastTarget = false;
                _batchDots[i] = di;
            }
            _batchHintText = MakeText(coreCard, "bhint", UiText.T("本批 0/8 · 满 8 件耗 1 核心", "Batch 0/8 · 1 core per 8"),
                12, MutedText, TextAnchor.MiddleRight, 134f, 51f, leftW - 148f, 22f);

            RectTransform teleCard = MakeBox(_content, "mr-tele-card", leftW + 12f, y, rightW, row2H, CardFill, true);
            MakeText(teleCard, "l1", UiText.T("增产加速", "Proliferator"), 13, MutedText, TextAnchor.MiddleLeft, 12f, 8f, 90f, 22f);
            _prolifText = MakeText(teleCard, "v1", "+0.0%", 13, SkyText, TextAnchor.MiddleRight, 102f, 8f, rightW - 114f, 22f);
            MakeText(teleCard, "l2", UiText.T("运行功率", "Work Power"), 13, MutedText, TextAnchor.MiddleLeft, 12f, 32f, 90f, 22f);
            _workPowerText = MakeText(teleCard, "v2", "20.0 MW", 13, SkyText, TextAnchor.MiddleRight, 102f, 32f, rightW - 114f, 22f);
            MakeText(teleCard, "l3", UiText.T("待机功率", "Idle Power"), 13, MutedText, TextAnchor.MiddleLeft, 12f, 56f, 90f, 22f);
            _idlePowerText = MakeText(teleCard, "v3", "2.0 MW", 13, MutedText, TextAnchor.MiddleRight, 102f, 56f, rightW - 114f, 22f);
            y += row2H + 12f;

            // ---- Row 3: 底部单行映射参考 + 展开按钮 ----
            RectTransform mapBar = MakeBox(_content, "mr-map-bar", 0f, y, contentW, 38f, CardDarkFill, true);
            _mapSummaryText = MakeText(mapBar, "sum", UiText.T("后继映射表加载中…", "Loading mapping table…"),
                13, BodyText, TextAnchor.MiddleLeft, 14f, 0f, contentW - 134f, 38f);
            _mapToggleBtn = Ui.FlatButton(mapBar, contentW - 112f, 19f, UiText.T("查看映射表", "View Map"),
                ToggleMapDrawer, 13, "mr-map-toggle");
            if (_mapToggleBtn != null)
            {
                _mapToggleBtn.WithSize(102f, 26f);
                FeRect.NormalizeRectWithTopLeft(_mapToggleBtn.RectTrans, contentW - 112f, 6f, mapBar);
                StyleBtn(_mapToggleBtn, new Color(0.22f, 0.74f, 0.97f, 0.18f), SkyText);
            }
            y += 46f;

            // ---- 可展开映射表抽屉 ----
            RectTransform drawer = MakeBox(_content, "mr-map-drawer", 0f, y, contentW, 160f, CardDarkFill, true);
            _mapDrawer = drawer.gameObject;
            _mapBodyText = MakeText(drawer, "body", string.Empty, 12, BodyText, TextAnchor.UpperLeft, 14f, 10f, contentW - 28f, 118f);
            _mapBodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _mapBodyText.verticalOverflow = VerticalWrapMode.Truncate;
            _mapPrevBtn = Ui.FlatButton(drawer, 14f, 142f, UiText.T("上一页", "Prev"), () => ShiftMapPage(-1), 12, "mr-map-prev");
            if (_mapPrevBtn != null)
            {
                _mapPrevBtn.WithSize(72f, 24f);
                FeRect.NormalizeRectWithTopLeft(_mapPrevBtn.RectTrans, 14f, 128f, drawer);
                StyleBtn(_mapPrevBtn, new Color(1f, 1f, 1f, 0.08f), BodyText);
            }
            _mapPageText = MakeText(drawer, "pg", "1 / 1", 12, MutedText, TextAnchor.MiddleCenter, 96f, 128f, contentW - 192f, 24f);
            _mapNextBtn = Ui.FlatButton(drawer, contentW - 86f, 142f, UiText.T("下一页", "Next"), () => ShiftMapPage(1), 12, "mr-map-next");
            if (_mapNextBtn != null)
            {
                _mapNextBtn.WithSize(72f, 24f);
                FeRect.NormalizeRectWithTopLeft(_mapNextBtn.RectTrans, contentW - 86f, 128f, drawer);
                StyleBtn(_mapNextBtn, new Color(1f, 1f, 1f, 0.08f), BodyText);
            }
            _mapDrawer.SetActive(false);
        }

        private void ToggleMapDrawer()
        {
            _mapExpanded = !_mapExpanded;
            if (_mapDrawer != null) _mapDrawer.SetActive(_mapExpanded);
            if (_rootRect != null)
            {
                _rootRect.sizeDelta = new Vector2(PanelWidth, _mapExpanded ? ExpandedHeight : PanelHeight);
            }
            if (_mapToggleBtn != null && _mapToggleBtn.LabelText != null)
            {
                _mapToggleBtn.LabelText.text = _mapExpanded
                    ? UiText.T("收起映射表", "Hide Map")
                    : UiText.T("查看映射表", "View Map");
            }
            if (_mapExpanded) RefreshMapPage();
        }

        private void ShiftMapPage(int delta)
        {
            int total = Math.Max(1, MaterialReformerMapping.PairCount);
            int maxPage = Math.Max(0, (total - 1) / MapPageSize);
            _mapPage = Math.Max(0, Math.Min(maxPage, _mapPage + delta));
            RefreshMapPage();
        }

        private void RefreshMapPage()
        {
            if (_mapBodyText == null || _mapPageText == null) return;
            try
            {
                MaterialReformerMapping.EnsureBuilt();
                List<KeyValuePair<int, int>> pairs = new List<KeyValuePair<int, int>>(MaterialReformerMapping.PairCount);
                ItemProto[] items = LDB.items != null ? LDB.items.dataArray : null;
                if (items != null)
                {
                    HashSet<int> seen = new HashSet<int>();
                    for (int i = 0; i < items.Length; i++)
                    {
                        ItemProto ip = items[i];
                        if (ip == null || ip.ID <= 0 || !seen.Add(ip.ID)) continue;
                        int next;
                        if (MaterialReformerMapping.TryGetNext(ip.ID, out next))
                        {
                            pairs.Add(new KeyValuePair<int, int>(ip.ID, next));
                        }
                    }
                }
                pairs.Sort((a, b) => a.Key.CompareTo(b.Key));
                int maxPage = Math.Max(0, (Math.Max(1, pairs.Count) - 1) / MapPageSize);
                if (_mapPage > maxPage) _mapPage = maxPage;
                int start = _mapPage * MapPageSize;
                int end = Math.Min(pairs.Count, start + MapPageSize);
                System.Text.StringBuilder sb = new System.Text.StringBuilder(256);
                for (int i = start; i < end; i++)
                {
                    if (i > start) sb.Append((i - start) % 2 == 0 ? "\n" : "    |    ");
                    sb.Append(MaterialReformerMapping.Describe(pairs[i].Key));
                }
                _mapBodyText.text = pairs.Count > 0 ? sb.ToString() : UiText.T("暂无映射数据", "No mappings");
                _mapPageText.text = string.Format("{0} / {1}  ({2})", _mapPage + 1, maxPage + 1, pairs.Count);
            }
            catch (Exception ex)
            {
                _mapBodyText.text = ex.Message;
            }
        }

        internal void Apply(ReformerState state, float powerRatio)
        {
            if (!_built || state == null) return;
            double mult = MaterialReformerLogic.GetEffectiveSpeedMultiplier(state);
            int speedLv = MaterialReformerLogic.GetSpeedTechLevel();
            int inId = FirstItemId(state.Input);
            int outId = FirstItemId(state.Output);
            double prolifAcc = MaterialReformerLogic.GetProliferatorSpeedBonus(inId > 0 ? state.GetSprayedLevel(inId) : 0);
            double rate = state.Status == ReformerStatus.Running ? (60.0 * mult) : 0.0;
            string workMw = MaterialReformerConsts.FormatPowerMWNumber(mult);
            string idleMw = (MaterialReformerConsts.IdleEnergyPerTick * 60.0 / 1000000.0).ToString("0.0", CultureInfo.InvariantCulture);

            int pPct = Mathf.RoundToInt(Mathf.Clamp01(powerRatio) * 100f);

            string sig = string.Concat((int)state.Status, "|", inId, "|", state.InputTotal, "|",
                outId, "|", state.OutputTotal, "|", state.CoreCount, "|", state.Progress, "|",
                state.LastInputId, "|", speedLv, "|", mult.ToString("0.00"), "|", pPct);

            if (sig != _lastSig)
            {
                _lastSig = sig;
                ApplyStatusBadge(state.Status);
                _headerPowerText.text = state.Status == ReformerStatus.Running
                    ? string.Format("{0} MW · {1}%", workMw, pPct)
                    : (state.Status == ReformerStatus.NoPower
                        ? string.Format(UiText.T("需 {0} MW · 0%", "Needs {0} MW · 0%"), workMw)
                        : string.Format(UiText.T("{0} MW · 待机", "{0} MW · Idle"), idleMw));

                ApplySlot(inId, state.InputTotal, MaterialReformerConfig.InputCapacity, _inIcon, _inTipBtn, _inName, _inIdText, _inCount, _inBarFill);
                ApplySlot(outId, state.OutputTotal, MaterialReformerConfig.OutputCapacity, _outIcon, _outTipBtn, _outName, _outIdText, _outCount, _outBarFill);
                UpdateTakeButton(_takeInBtn, state.InputTotal > 0, new Color(0.22f, 0.74f, 0.97f, 0.22f), SkyText);
                UpdateTakeButton(_takeOutBtn, state.OutputTotal > 0, new Color(0.16f, 0.785f, 0.56f, 0.22f), new Color(0.43f, 0.91f, 0.72f, 1f));

                _rateValue.text = rate.ToString("0.0", CultureInfo.InvariantCulture) + " / min";
                _multBadge.text = string.Format(CultureInfo.InvariantCulture, "Lv.{0} · {1:0.00}× ({2})",
                    speedLv, mult, UiText.T("基础 60/m", "base 60/m"));

                int coreCap = Math.Max(1, MaterialReformerConfig.CoreCapacity);
                _coreCountText.text = state.CoreCount + " / " + coreCap;
                SetBar(_coreBarFill, (float)state.CoreCount / coreCap);

                int perBatch = Math.Max(1, MaterialReformerConfig.CorePerBatch);
                for (int i = 0; i < _batchDots.Length; i++)
                {
                    _batchDots[i].color = i < state.Progress
                        ? new Color(0.984f, 0.749f, 0.141f, 0.95f)
                        : new Color(1f, 1f, 1f, 0.13f);
                }
                _batchHintText.text = UiText.T(
                    "本批 " + state.Progress + "/" + perBatch + " · 满 " + perBatch + " 件耗 1 核心",
                    "Batch " + state.Progress + "/" + perBatch + " · 1 core per " + perBatch);

                _prolifText.text = "+" + (prolifAcc * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";
                _workPowerText.text = workMw + " MW";
                _idlePowerText.text = idleMw + " MW";

                string lastDesc = state.LastInputId > 0
                    ? MaterialReformerMapping.Describe(state.LastInputId)
                    : UiText.T("尚无转化记录", "none yet");
                _mapSummaryText.text = UiText.T(
                    "后继映射共 " + MaterialReformerMapping.PairCount + " 对 · 最近：" + lastDesc,
                    MaterialReformerMapping.PairCount + " mappings · Last: " + lastDesc);
            }

            // 动画箭头与周期进度每帧轻量刷新
            bool running = state.Status == ReformerStatus.Running;
            float cycleP = running ? Mathf.Clamp01((float)(state.Accumulator / Math.Max(1, MaterialReformerConfig.TicksPerItem))) : 0f;
            SetBar(_cycleBarFill, cycleP);
            if (_arrows != null)
            {
                int active = running ? ((int)(cycleP * 3f) % 3) : -1;
                for (int i = 0; i < _arrows.Length; i++)
                {
                    _arrows[i].color = !running
                        ? new Color(1f, 1f, 1f, 0.18f)
                        : (i == active ? GoldText : new Color(0.369f, 0.776f, 0.910f, 0.55f));
                }
            }
        }

        private void ApplyStatusBadge(ReformerStatus st)
        {
            switch (st)
            {
                case ReformerStatus.Running:
                    SetPill(UiText.T("运行中", "Running"), new Color(0.133f, 0.773f, 0.369f, 0.22f), new Color(0.29f, 0.87f, 0.50f, 1f), new Color(0.43f, 0.91f, 0.72f, 1f));
                    break;
                case ReformerStatus.NoCore:
                    SetPill(UiText.T("缺核心", "No Core"), new Color(0.961f, 0.620f, 0.043f, 0.22f), new Color(0.984f, 0.749f, 0.141f, 1f), new Color(0.99f, 0.83f, 0.30f, 1f));
                    break;
                case ReformerStatus.OutputFull:
                    SetPill(UiText.T("输出满", "Full"), new Color(0.937f, 0.267f, 0.267f, 0.22f), new Color(0.97f, 0.44f, 0.44f, 1f), new Color(0.99f, 0.65f, 0.65f, 1f));
                    break;
                case ReformerStatus.NoPower:
                    SetPill(UiText.T("未供电", "No Power"), new Color(0.937f, 0.267f, 0.267f, 0.26f), new Color(0.94f, 0.27f, 0.27f, 1f), new Color(0.99f, 0.65f, 0.65f, 1f));
                    break;
                case ReformerStatus.NoSuccessor:
                    SetPill(UiText.T("无后继", "No Next"), new Color(0.961f, 0.620f, 0.043f, 0.22f), new Color(0.984f, 0.749f, 0.141f, 1f), new Color(0.99f, 0.83f, 0.30f, 1f));
                    break;
                default:
                    SetPill(UiText.T("待机", "Idle"), new Color(0.58f, 0.64f, 0.72f, 0.20f), new Color(0.58f, 0.64f, 0.72f, 1f), new Color(0.80f, 0.84f, 0.88f, 1f));
                    break;
            }
        }

        private void SetPill(string label, Color bg, Color dot, Color fg)
        {
            if (_statusPillText != null) { _statusPillText.text = label; _statusPillText.color = fg; }
            if (_statusPillBg != null) _statusPillBg.color = bg;
            if (_statusDot != null) _statusDot.color = dot;
        }

        private static void ApplySlot(int itemId, int total, int cap, Image icon, UIButton tipBtn,
            Text nameText, Text idText, Text countText, RectTransform bar)
        {
            ItemProto proto = itemId > 0 && LDB.items != null ? LDB.items.Select(itemId) : null;
            if (icon != null)
            {
                icon.sprite = proto != null ? proto.iconSprite : null;
                icon.enabled = proto != null && proto.iconSprite != null;
            }
            if (tipBtn != null)
            {
                tipBtn.tips.itemId = itemId;
                tipBtn.tips.itemInc = 0;
                tipBtn.tips.itemCount = total;
                tipBtn.tips.type = UIButton.ItemTipType.Item;
            }
            if (nameText != null) nameText.text = proto != null ? proto.name : UiText.T("（空）", "(empty)");
            if (idText != null) idText.text = itemId > 0 ? ("#" + itemId) : "—";
            if (countText != null) countText.text = total + " / " + Math.Max(1, cap);
            SetBar(bar, (float)total / Math.Max(1, cap));
        }

        private static int FirstItemId(Dictionary<int, int> buffer)
        {
            if (buffer == null || buffer.Count == 0) return 0;
            int first = 0;
            foreach (KeyValuePair<int, int> kv in buffer)
            {
                if (kv.Value > 0 && (first == 0 || kv.Key < first)) first = kv.Key;
            }
            return first;
        }

        internal void CloseSilently()
        {
            _suppressCloseNotify = true;
            try
            {
                _Close();
            }
            finally
            {
                _suppressCloseNotify = false;
            }
        }

        protected override void _OnClose()
        {
            base._OnClose();
            if (!_suppressCloseNotify) UserClosed?.Invoke();
        }

        private static RectTransform MakeBox(RectTransform parent, string name, float left, float top, float w, float h, Color fill, bool rounded)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.transform as RectTransform;
            rt.SetParent(parent, false);
            FeRect.NormalizeRectWithTopLeft(rt, left, top, parent);
            rt.sizeDelta = new Vector2(w, h);
            if (rounded)
            {
                Image img = go.AddComponent<Image>();
                img.sprite = FeRoundedSprite.GetFillSprite();
                img.type = Image.Type.Sliced;
                img.color = fill;
                img.raycastTarget = false;
                GameObject bo = new GameObject("bdr", typeof(RectTransform));
                RectTransform br = bo.transform as RectTransform;
                br.SetParent(rt, false);
                br.anchorMin = Vector2.zero;
                br.anchorMax = Vector2.one;
                br.offsetMin = Vector2.zero;
                br.offsetMax = Vector2.zero;
                Image bi = bo.AddComponent<Image>();
                bi.sprite = FeRoundedSprite.GetBorderSprite();
                bi.type = Image.Type.Sliced;
                bi.color = BorderSubtle;
                bi.raycastTarget = false;
            }
            return rt;
        }

        private static void BuildItemSlot(RectTransform parent, float left, float top, out Image icon, out UIButton tipBtn, Color borderCol)
        {
            GameObject go = new GameObject("slot", typeof(RectTransform));
            RectTransform rt = go.transform as RectTransform;
            rt.SetParent(parent, false);
            FeRect.NormalizeRectWithTopLeft(rt, left, top, parent);
            rt.sizeDelta = new Vector2(42f, 42f);
            Image bg = go.AddComponent<Image>();
            bg.sprite = FeRoundedSprite.GetFillSprite();
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.059f, 0.102f, 0.153f, 0.92f);
            bg.raycastTarget = true;
            GameObject bo = new GameObject("bdr", typeof(RectTransform));
            RectTransform br = bo.transform as RectTransform;
            br.SetParent(rt, false);
            br.anchorMin = Vector2.zero;
            br.anchorMax = Vector2.one;
            br.offsetMin = Vector2.zero;
            br.offsetMax = Vector2.zero;
            Image bi = bo.AddComponent<Image>();
            bi.sprite = FeRoundedSprite.GetBorderSprite();
            bi.type = Image.Type.Sliced;
            bi.color = borderCol;
            bi.raycastTarget = false;
            GameObject io = new GameObject("icon", typeof(RectTransform));
            RectTransform ir = io.transform as RectTransform;
            ir.SetParent(rt, false);
            ir.anchorMin = new Vector2(0.1f, 0.1f);
            ir.anchorMax = new Vector2(0.9f, 0.9f);
            ir.offsetMin = Vector2.zero;
            ir.offsetMax = Vector2.zero;
            icon = io.AddComponent<Image>();
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            icon.enabled = false;
            tipBtn = go.AddComponent<UIButton>();
            tipBtn.transitions = new UIButton.Transition[0];
        }

        private static RectTransform MakeBar(RectTransform parent, float left, float top, float w, float h, Color fillCol)
        {
            GameObject track = new GameObject("bar-bg", typeof(RectTransform));
            RectTransform tr = track.transform as RectTransform;
            tr.SetParent(parent, false);
            FeRect.NormalizeRectWithTopLeft(tr, left, top, parent);
            tr.sizeDelta = new Vector2(w, h);
            Image ti = track.AddComponent<Image>();
            ti.sprite = FeRoundedSprite.GetFillSprite();
            ti.type = Image.Type.Sliced;
            ti.color = new Color(1f, 1f, 1f, 0.10f);
            ti.raycastTarget = false;

            GameObject fill = new GameObject("fill", typeof(RectTransform));
            RectTransform fr = fill.transform as RectTransform;
            fr.SetParent(tr, false);
            fr.anchorMin = Vector2.zero;
            fr.anchorMax = new Vector2(0f, 1f);
            fr.offsetMin = Vector2.zero;
            fr.offsetMax = Vector2.zero;
            Image fi = fill.AddComponent<Image>();
            fi.sprite = FeRoundedSprite.GetFillSprite();
            fi.type = Image.Type.Simple;
            fi.color = fillCol;
            fi.raycastTarget = false;
            return fr;
        }

        private static void SetBar(RectTransform fill, float ratio)
        {
            if (fill == null) return;
            fill.anchorMax = new Vector2(Mathf.Clamp01(ratio), 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
        }

        private static Text MakeText(RectTransform parent, string name, string text, int size, Color color,
            TextAnchor anchor, float left, float top, float w, float h)
        {
            Text t = FeUiText.Create(parent, name, text, size, FeTextTone.Body, anchor);
            if (t == null) return null;
            FeRect.NormalizeRectWithTopLeft(t, left, top, parent);
            t.rectTransform.sizeDelta = new Vector2(w, h);
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private static void UpdateTakeButton(UiFlatButton btn, bool hasItems, Color activeFill, Color activeText)
        {
            if (btn == null) return;
            if (btn.UiButton != null && btn.UiButton.button != null) btn.UiButton.button.interactable = hasItems;
            StyleBtn(btn, hasItems ? activeFill : new Color(1f, 1f, 1f, 0.05f), hasItems ? activeText : MutedText);
        }

        private static void StyleBtn(UiFlatButton btn, Color fill, Color textColor)
        {
            if (btn == null) return;
            Image img = btn.RectTrans != null ? btn.RectTrans.GetComponent<Image>() : null;
            if (img != null)
            {
                img.sprite = FeRoundedSprite.GetFillSprite();
                img.type = Image.Type.Sliced;
                img.material = null;
                img.color = fill;
            }
            if (btn.UiButton != null) btn.UiButton.transitions = new UIButton.Transition[0];
            if (btn.LabelText != null)
            {
                btn.LabelText.color = textColor;
                btn.LabelText.alignment = TextAnchor.MiddleCenter;
            }
        }
    }
}
