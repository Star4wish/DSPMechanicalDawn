// 移植自 FractionateEverything（MIT License）
//   上游文件：FractionateEverything/src/UI/Foundation/Window/MyWindow.cs（InitBaseObject / Create / SetTitle / 关闭按钮）
//              FractionateEverything/src/UI/Foundation/Window/MyWindowManager.cs（窗口生命周期/更新钩子思路）
//   上游仓库：https://github.com/MengLeiFudge/MLJ_DSPmods
//   Copyright (c) 2025 MengLeiFudge
// 移植范围：只做本 MOD 需要的「克隆原版窗口底板 + 标题 + 关闭 + 自绘内容层 + 每帧刷新」。
// 与原版的差异：本工程未 publicize 游戏程序集，因此不改动 UIEjectorWindow 的任何控件，
// 只克隆 UIRoot.instance.uiGame.inserterWindow 的底板（panel-bg / shadow）作为自建窗口外观。
using System;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.Slingshot.Ui
{
    /// <summary>
    /// FE 风格自建窗口：克隆原版 inserterWindow 的底板与阴影，删掉其余子节点，再叠加自绘内容层。
    /// 生命周期：<see cref="Open"/> / <see cref="Close"/> 控制根节点 active；窗口可见时每帧回调
    /// <see cref="OnRefresh"/>（等价 FE MyWindowManager 的窗口更新钩子，但只服务本窗口）。
    /// </summary>
    internal sealed class FeWindow : MonoBehaviour
    {
        internal Action OnRefresh;
        internal Action OnCloseRequested;

        private static GameObject _baseObject;

        private RectTransform _root;
        private RectTransform _content;
        private RectTransform _overlay;
        private Text _titleText;
        private float _width;
        private float _height;
        private bool _sizeLogged;

        /// <summary>内容层（普通控件放这里，位于底板之上、Overlay 之下）。</summary>
        internal RectTransform Content
        {
            get { return _content; }
        }

        /// <summary>Overlay 层（下拉弹层放这里；它是窗口根节点最后一个子节点，且没有 Mask）。</summary>
        internal RectTransform Overlay
        {
            get { return _overlay; }
        }

        internal RectTransform Root
        {
            get { return _root; }
        }

        internal GameObject RootObject
        {
            get { return _root != null ? _root.gameObject : null; }
        }

        internal bool IsOpen
        {
            get { return _root != null && _root.gameObject.activeSelf; }
        }

        /// <summary>当前设计高度（可变：提示行换行时窗口会临时扩高，提示恢复单行时回到 320）。</summary>
        internal float DesignHeight
        {
            get { return _height; }
        }

        /// <summary>
        /// 更新设计高度：窗口根节点 / 内容层 / Overlay 层立即同步；
        /// `EnforceLayout()` 之后每帧仍会把尺寸钉在这个高度上（宽度保持 520 不变）。
        /// </summary>
        internal void SetDesignHeight(float height)
        {
            if (height <= 0f || Mathf.Abs(_height - height) < 0.5f)
            {
                return;
            }
            _height = height;
            Vector2 size = new Vector2(_width, _height);
            if (_root != null)
            {
                _root.sizeDelta = size;
            }
            if (_content != null)
            {
                _content.sizeDelta = size;
            }
            if (_overlay != null)
            {
                _overlay.sizeDelta = size;
            }
            // 向下扩高后重新贴边钳制，避免窗口底边跑出屏幕。
            ClampToParent();
        }

        /// <summary>场景重建（返回主菜单）后 UI 被销毁，清掉静态缓存，下次重新克隆。</summary>
        internal static void ResetCachedBase()
        {
            _baseObject = null;
        }

        /// <summary>
        /// 创建自建窗口。原版 inserterWindow 尚未创建（非游戏内场景）时返回 null，调用方需判空。
        /// </summary>
        internal static FeWindow Create(string name, string title, float width, float height,
            Action onCloseRequested, Action onRefresh)
        {
            if (!EnsureBaseObject())
            {
                return null;
            }
            try
            {
                // 必须挂到与原版窗口相同的父节点（UIGame 的功能窗口容器）下，否则不在 UI Canvas 里、不会渲染。
                UIRoot root = UIRoot.instance;
                Transform parent = root != null && root.uiGame != null && root.uiGame.inserterWindow != null
                    ? root.uiGame.inserterWindow.transform.parent
                    : null;
                if (parent == null)
                {
                    return null;
                }
                GameObject go = UnityEngine.Object.Instantiate(_baseObject, parent, false);
                go.name = name;
                go.SetActive(false);
                FeWindow window = go.AddComponent<FeWindow>();
                window._root = go.transform as RectTransform;
                if (window._root == null)
                {
                    UnityEngine.Object.Destroy(go);
                    return null;
                }
                window._width = width;
                window._height = height;
                window.OnCloseRequested = onCloseRequested;
                window.OnRefresh = onRefresh;
                window._root.localScale = Vector3.one;
                window._root.localRotation = Quaternion.identity;
                // prefab 可能带淡入用的 CanvasGroup；我们不走原版淡入动画，强制可见可点。
                CanvasGroup group = go.GetComponent<CanvasGroup>();
                if (group != null)
                {
                    group.alpha = 1f;
                    group.interactable = true;
                    group.blocksRaycasts = true;
                }
                window.StretchPanelBackground();
                // 强制固定锚点：若 prefab 根节点是拉伸锚点，只设 sizeDelta 无法控制窗口尺寸。
                window._root.anchorMin = new Vector2(0.5f, 0.5f);
                window._root.anchorMax = new Vector2(0.5f, 0.5f);
                window._root.pivot = new Vector2(0.5f, 0.5f);
                window._root.sizeDelta = new Vector2(width, height);
                window.EnsureVisualFallback();
                window.AddOpaqueBackdrop();
                window._content = window.CreateLayer("content-layer");
                window._overlay = window.CreateLayer("overlay-layer");
                window.BindTitle(title);
                window.BindCloseButton();
                return window;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 创建自建窗口失败（已隔离）：" + ex.Message);
                return null;
            }
        }

        internal void Open()
        {
            if (_root == null)
            {
                return;
            }
            if (!_root.gameObject.activeSelf)
            {
                _root.gameObject.SetActive(true);
            }
            // 窗口永远画在其它游戏窗口之上（同父级下最后一个兄弟节点）。
            _root.SetAsLastSibling();
        }

        internal void Close()
        {
            if (_root == null)
            {
                return;
            }
            if (_root.gameObject.activeSelf)
            {
                _root.gameObject.SetActive(false);
            }
        }

        internal void SetTitle(string title)
        {
            if (_titleText != null)
            {
                _titleText.text = title ?? string.Empty;
            }
        }

        /// <summary>
        /// 把窗口左上角对齐到原版弹射器窗口面板（windowTrans）的左上角，实现"在原 ejector window 位置打开"。
        /// 对齐后会被钳制在父容器范围内，保证 1280×720 / 2560×1600 下都不越界。
        /// <paramref name="target"/> 为空或尺寸未就绪时退化为"屏幕上中"。
        /// </summary>
        internal void AlignTo(RectTransform target)
        {
            if (_root == null)
            {
                return;
            }
            try
            {
                if (target == null || target.rect.width < 1f || target.rect.height < 1f)
                {
                    _root.anchorMin = new Vector2(0.5f, 1f);
                    _root.anchorMax = new Vector2(0.5f, 1f);
                    _root.pivot = new Vector2(0.5f, 1f);
                    _root.anchoredPosition = new Vector2(0f, -80f);
                    ClampToParent();
                    return;
                }
                Vector3 worldTopLeft = target.TransformPoint(new Vector3(target.rect.xMin, target.rect.yMax, 0f));
                _root.localScale = Vector3.one;
                _root.pivot = new Vector2(0f, 1f);
                _root.position = worldTopLeft;
                ClampToParent();
            }
            catch
            {
            }
        }

        /// <summary>把窗口钳制在父容器 rect 内（四周留 16 单位边距），避免贴边越界。</summary>
        private void ClampToParent()
        {
            RectTransform parentRect = _root != null ? _root.parent as RectTransform : null;
            if (parentRect == null)
            {
                return;
            }
            Vector3 local = parentRect.InverseTransformPoint(_root.position);
            Rect rect = parentRect.rect;
            float margin = 16f;
            float minX = rect.xMin + margin;
            float maxX = rect.xMax - margin - _width;
            float maxTop = rect.yMax - margin;
            float minTop = rect.yMin + margin + _height;
            float x = Mathf.Clamp(local.x, minX, Mathf.Max(minX, maxX));
            float y = Mathf.Clamp(local.y, Mathf.Min(maxTop, minTop), maxTop);
            _root.position = parentRect.TransformPoint(new Vector3(x, y, 0f));
        }

        private void Update()
        {
            if (!IsOpen)
            {
                return;
            }
            EnforceLayout();
            Action refresh = OnRefresh;
            if (refresh == null)
            {
                return;
            }
            try
            {
                refresh();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 窗口刷新异常（已隔离）：" + ex.Message);
            }
        }

        /// <summary>
        /// 渲染前再强制一次尺寸：若外部（父节点布局/窗口管理器）在本帧 Update 之后改了根节点尺寸，
        /// LateUpdate 仍能把窗口拉回设计尺寸，避免右侧控件被裁切。
        /// </summary>
        private void LateUpdate()
        {
            if (!IsOpen)
            {
                return;
            }
            EnforceLayout();
        }

        /// <summary>
        /// 强制窗口/内容层/Overlay 层尺寸为设计尺寸（520×320），并把底板/阴影重新拉伸铺满。
        /// 每帧执行是为了对抗外部（父节点布局/原版窗口管理器）把根节点尺寸改回 prefab 原始值：
        /// 实机曾出现 `sizeDelta` 被改回 290 宽导致右侧控件溢出。
        /// </summary>
        internal void EnforceLayout()
        {
            if (_root == null)
            {
                return;
            }
            Vector2 target = new Vector2(_width, _height);
            if (_root.anchorMin != _root.anchorMax)
            {
                _root.anchorMin = new Vector2(0.5f, 0.5f);
                _root.anchorMax = new Vector2(0.5f, 0.5f);
            }
            if (_root.sizeDelta != target)
            {
                if (!_sizeLogged)
                {
                    _sizeLogged = true;
                    Plugin.Log.LogInfo("[Slingshot] 自建窗口尺寸被外部改为 " + _root.sizeDelta.x.ToString("0")
                        + "x" + _root.sizeDelta.y.ToString("0") + "，已强制回 "
                        + target.x.ToString("0") + "x" + target.y.ToString("0"));
                }
                _root.sizeDelta = target;
            }
            if (_content != null && _content.sizeDelta != target)
            {
                _content.sizeDelta = target;
            }
            if (_overlay != null && _overlay.sizeDelta != target)
            {
                _overlay.sizeDelta = target;
            }
            ApplyStretch(_root.Find("panel-bg"));
            ApplyStretch(_root.Find("shadow"));
        }

        private void OnDestroy()
        {
            OnRefresh = null;
            OnCloseRequested = null;
        }

        // ------------------------------------------------------------------ 内部

        /// <summary>
        /// 克隆原版 inserterWindow 作为底板模板：保留 panel-bg / shadow，删掉其它子节点，
        /// 并移除 UIInserterWindow 组件（否则它会在我们窗口上执行自己的窗口逻辑）。
        /// FE 用 <c>Destroy</c>（延迟到帧末）；这里用 <c>DestroyImmediate</c>，因为紧接着就要
        /// Instantiate 这个模板，延迟销毁会让克隆体把待删子节点也一起复制出来。
        /// </summary>
        private static bool EnsureBaseObject()
        {
            if (_baseObject != null)
            {
                return true;
            }
            try
            {
                UIRoot root = UIRoot.instance;
                if (root == null || root.uiGame == null || root.uiGame.inserterWindow == null)
                {
                    return false;
                }
                GameObject source = root.uiGame.inserterWindow.gameObject;
                GameObject go = UnityEngine.Object.Instantiate(source);
                go.name = "mechdawn-window";
                go.SetActive(false);
                UIInserterWindow inserter = go.GetComponent<UIInserterWindow>();
                if (inserter != null)
                {
                    UnityEngine.Object.DestroyImmediate(inserter);
                }
                for (int i = go.transform.childCount - 1; i >= 0; i--)
                {
                    Transform child = go.transform.GetChild(i);
                    if (child == null)
                    {
                        continue;
                    }
                    if (child.name == "panel-bg" || child.name == "shadow")
                    {
                        continue;
                    }
                    child.SetParent(null, false);
                    UnityEngine.Object.Destroy(child.gameObject);
                }
                _baseObject = go;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 克隆原版窗口底板失败（已隔离）：" + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 强制加一层**不透明**圆角底板（+1px 描边）作为窗口最底层背景。
        /// 实机反馈克隆来的原版底板偏透明（能看到草地），这里不依赖 prefab 材质：
        /// 自己铺一层 alpha≈0.965 的深色底，原版半透明底板叠在上面仍是不透明观感。
        /// </summary>
        private void AddOpaqueBackdrop()
        {
            try
            {
                if (_root == null || _root.Find("opaque-backdrop") != null)
                {
                    return;
                }
                GameObject bgGo = new GameObject("opaque-backdrop", typeof(RectTransform));
                RectTransform bg = bgGo.transform as RectTransform;
                bg.SetParent(_root, false);
                bg.anchorMin = Vector2.zero;
                bg.anchorMax = Vector2.one;
                bg.offsetMin = Vector2.zero;
                bg.offsetMax = Vector2.zero;
                bg.SetAsFirstSibling();
                Image image = bgGo.AddComponent<Image>();
                image.sprite = FeRoundedSprite.GetFillSprite();
                image.type = Image.Type.Sliced;
                image.color = new Color(0.035f, 0.042f, 0.058f, 0.965f);
                image.raycastTarget = false;

                GameObject borderGo = new GameObject("border", typeof(RectTransform));
                RectTransform borderRect = borderGo.transform as RectTransform;
                borderRect.SetParent(bg, false);
                borderRect.anchorMin = Vector2.zero;
                borderRect.anchorMax = Vector2.one;
                borderRect.offsetMin = Vector2.zero;
                borderRect.offsetMax = Vector2.zero;
                Image border = borderGo.AddComponent<Image>();
                border.sprite = FeRoundedSprite.GetBorderSprite();
                border.type = Image.Type.Sliced;
                border.color = new Color(0.42f, 0.66f, 0.95f, 0.32f);
                border.raycastTarget = false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 添加不透明底板失败（已隔离）：" + ex.Message);
            }
        }

        /// <summary>确保底板/阴影随窗口尺寸拉伸（不同 prefab 版本可能是固定尺寸）。</summary>
        private void StretchPanelBackground()
        {
            ApplyStretch(_root.Find("panel-bg"));
            ApplyStretch(_root.Find("shadow"));
        }

        /// <summary>
        /// 兜底外观：若原版 prefab 里没有 panel-bg（节点名与 FE 版本不同，剥离后会成空白窗口），
        /// 自绘一块圆角深色底板 + 描边，保证窗口一定可见。
        /// </summary>
        private void EnsureVisualFallback()
        {
            try
            {
                if (_root.Find("panel-bg") != null)
                {
                    return;
                }
                GameObject bgGo = new GameObject("panel-bg", typeof(RectTransform));
                RectTransform bg = bgGo.transform as RectTransform;
                bg.SetParent(_root, false);
                bg.anchorMin = Vector2.zero;
                bg.anchorMax = Vector2.one;
                bg.offsetMin = Vector2.zero;
                bg.offsetMax = Vector2.zero;
                bg.SetAsFirstSibling();
                Image image = bgGo.AddComponent<Image>();
                image.sprite = FeRoundedSprite.GetFillSprite();
                image.type = Image.Type.Sliced;
                image.color = new Color(0.055f, 0.065f, 0.09f, 0.98f);
                image.raycastTarget = false;

                GameObject borderGo = new GameObject("border", typeof(RectTransform));
                RectTransform borderRect = borderGo.transform as RectTransform;
                borderRect.SetParent(bg, false);
                borderRect.anchorMin = Vector2.zero;
                borderRect.anchorMax = Vector2.one;
                borderRect.offsetMin = Vector2.zero;
                borderRect.offsetMax = Vector2.zero;
                Image border = borderGo.AddComponent<Image>();
                border.sprite = FeRoundedSprite.GetBorderSprite();
                border.type = Image.Type.Sliced;
                border.color = new Color(0.5f, 0.7f, 1f, 0.22f);
                border.raycastTarget = false;
                Plugin.Log.LogInfo("[Slingshot] 原版窗口底板节点名不匹配，已自绘圆角底板作为兜底");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 自绘窗口底板失败（已隔离）：" + ex.Message);
            }
        }

        private static void ApplyStretch(Transform target)
        {
            if (target == null || !(target is RectTransform rect))
            {
                return;
            }
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        /// <summary>创建一个与窗口同尺寸、左上角为原点的定位层（子控件层 / 下拉 Overlay 层）。</summary>
        private RectTransform CreateLayer(string name)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rect = go.transform as RectTransform;
            rect.SetParent(_root, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(_width, _height);
            return rect;
        }

        private void BindTitle(string title)
        {
            try
            {
                Transform panel = _root.Find("panel-bg");
                Transform titleTrans = panel != null ? panel.Find("title-text") : null;
                if (titleTrans != null)
                {
                    _titleText = titleTrans.GetComponent<Text>();
                }
                if (_titleText != null)
                {
                    StripLocalizer(titleTrans.gameObject);
                    _titleText.text = title ?? string.Empty;
                    // 顶栏文字是用户反馈"发光刺眼"的位置：统一 material = null + 校准色。
                    FeUiText.Apply(_titleText, FeTextTone.Title);
                    _titleText.alignment = TextAnchor.MiddleLeft;
                    _titleText.horizontalOverflow = HorizontalWrapMode.Overflow;
                    _titleText.verticalOverflow = VerticalWrapMode.Truncate;
                    return;
                }
            }
            catch
            {
            }
            // 兜底：原版 prefab 没有 title-text 节点时自绘标题，保证窗口有可见标题。
            _titleText = FeUiText.Create(_root, "window-title", title, 16, FeTextTone.Title, TextAnchor.MiddleLeft);
            if (_titleText != null)
            {
                _titleText.rectTransform.anchoredPosition = new Vector2(18f, -6f);
                _titleText.rectTransform.sizeDelta = new Vector2(_width - 80f, 28f);
            }
        }

        private void BindCloseButton()
        {
            try
            {
                Transform panel = _root.Find("panel-bg");
                Button button = panel != null ? panel.GetComponentInChildren<Button>(true) : null;
                if (button != null)
                {
                    button.onClick.RemoveAllListeners();
                    button.onClick.AddListener(HandleCloseClicked);
                    return;
                }
            }
            catch
            {
            }
            // 兜底：原版 prefab 没有可用的关闭按钮时，自己在右上角补一个「✕」。
            try
            {
                FeFlatButton close = FeFlatButton.Create(_overlay, "window-close-button", "✕", 16,
                    new Vector2(26f, 26f), new Color(0.35f, 0.12f, 0.10f, 0.85f), FeTextTone.Warning,
                    TextAnchor.MiddleCenter, HandleCloseClicked);
                if (close != null)
                {
                    RectTransform rect = FeRect.NormalizeRectWithTopRight(close.UI, 10f, 8f, _overlay);
                    if (rect != null)
                    {
                        rect.sizeDelta = new Vector2(26f, 26f);
                    }
                }
            }
            catch
            {
            }
        }

        private void HandleCloseClicked()
        {
            Action callback = OnCloseRequested;
            if (callback != null)
            {
                try
                {
                    callback();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[Slingshot] 关闭窗口回调异常（已隔离）：" + ex.Message);
                }
            }
        }

        private static void StripLocalizer(GameObject go)
        {
            try
            {
                Component[] components = go.GetComponents<Component>();
                for (int i = 0; i < components.Length; i++)
                {
                    Component component = components[i];
                    if (component != null && component.GetType().Name == "Localizer")
                    {
                        UnityEngine.Object.Destroy(component);
                    }
                }
            }
            catch
            {
            }
        }
    }
}
