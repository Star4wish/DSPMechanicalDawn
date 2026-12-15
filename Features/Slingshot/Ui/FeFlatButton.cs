// 移植自 FractionateEverything（MIT License）
//   上游文件：FractionateEverything/src/UI/Controls/MyFlatButton.cs
//   上游仓库：https://github.com/MengLeiFudge/MLJ_DSPmods （项目 MLJ_DSPmods，主 Mod 目录 FractionateEverything）
//   Copyright (c) 2025 MengLeiFudge
// 移植范围：克隆原版 UIButton 得到「扁平按钮」，底板换成运行时圆角九宫格 Sprite（FeRoundedSprite），
// 文字统一 FeUiText（material = null，不过曝）。
// 与原版的差异：
//   1) 本工程未 publicize 游戏程序集，因此只使用 UIButton 的 public 字段（button/data/tips/transitions/onClick）；
//   2) 模板自带的图标/边框子图片会被隐藏，避免（例如性能面板 CPU 按钮的）图标出现在我们的按钮上；
//   3) 关闭原版 UIButton 自带过渡表，改用 Unity Selectable 的 ColorBlock 做悬停/按下/禁用反馈，
//      否则两套过渡会互相覆盖自绘颜色。
using System;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.Slingshot.Ui
{
    /// <summary>
    /// FE 风格扁平按钮：圆角九宫格底板 + 校准色文字；悬停/按下走 Unity Selectable 的颜色过渡。
    /// </summary>
    internal sealed class FeFlatButton
    {
        internal RectTransform Rect;
        internal UIButton UI;
        internal Text Label;

        private Image _background;
        private Action _onClick;

        private static GameObject _baseObject;

        /// <summary>场景重建（返回主菜单后 UI 被销毁）时清掉缓存，下次重新从原版控件克隆。</summary>
        internal static void ResetCachedBase()
        {
            _baseObject = null;
        }

        /// <summary>从原版 UIButton 克隆一个扁平按钮。</summary>
        internal static FeFlatButton Create(RectTransform parent, string name, string label, int fontSize,
            Vector2 size, Color background, FeTextTone tone, TextAnchor alignment, Action onClick)
        {
            if (!EnsureBaseObject())
            {
                return null;
            }
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(_baseObject);
                go.name = name;
                go.SetActive(true);
                UIButton button = go.GetComponent<UIButton>();
                if (button == null)
                {
                    UnityEngine.Object.Destroy(go);
                    return null;
                }
                FeFlatButton flat = new FeFlatButton();
                flat.UI = button;
                flat.Rect = FeRect.NormalizeRectWithTopLeft(button, 0f, 0f, parent);
                if (flat.Rect == null)
                {
                    UnityEngine.Object.Destroy(go);
                    return null;
                }
                flat.Rect.sizeDelta = size;
                if (button.button != null)
                {
                    button.button.onClick.RemoveAllListeners();
                    button.button.interactable = true;
                }
                button.highlighted = false;
                button.tips.type = UIButton.ItemTipType.None;
                button.tips.topLevel = false;
                button.tips.itemId = 0;
                button.tips.tipTitle = null;
                button.tips.tipText = null;
                StripLocalizer(go);
                flat.Label = FindLabel(go);
                flat._background = flat.PrepareBackground(go, flat.Label);
                flat.ConfigureSelectable();
                if (flat.Label != null)
                {
                    flat.Label.fontSize = Mathf.Max(13, fontSize);
                    flat.Label.alignment = alignment;
                    flat.Label.horizontalOverflow = HorizontalWrapMode.Wrap;
                    flat.Label.verticalOverflow = VerticalWrapMode.Truncate;
                    flat.Label.rectTransform.anchorMin = Vector2.zero;
                    flat.Label.rectTransform.anchorMax = Vector2.one;
                    flat.Label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                    flat.Label.rectTransform.offsetMin = new Vector2(10f, 3f);
                    flat.Label.rectTransform.offsetMax = new Vector2(-10f, -3f);
                    FeUiText.Apply(flat.Label, tone);
                }
                flat.SetLabel(label);
                flat.SetBaseColor(background);
                if (onClick != null)
                {
                    flat._onClick = onClick;
                    button.onClick += flat.HandleClick;
                }
                return flat;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 创建扁平按钮失败（已隔离）：" + ex.Message);
                return null;
            }
        }

        private void HandleClick(int _)
        {
            Action callback = _onClick;
            if (callback != null)
            {
                try
                {
                    callback();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[Slingshot] 按钮回调异常（已隔离）：" + ex.Message);
                }
            }
        }

        /// <summary>设置底板颜色（圆角九宫格填充色）。文字颜色由 FeUiText 单独管理，互不覆盖。</summary>
        internal void SetBaseColor(Color color)
        {
            if (_background == null)
            {
                return;
            }
            Sprite sprite = FeRoundedSprite.GetFillSprite();
            if (sprite != null)
            {
                _background.sprite = sprite;
                _background.type = Image.Type.Sliced;
            }
            _background.color = color;
        }

        internal void SetLabel(string text)
        {
            if (Label != null)
            {
                Label.text = text ?? string.Empty;
            }
        }

        internal void SetTone(FeTextTone tone)
        {
            if (Label != null)
            {
                FeUiText.Apply(Label, tone);
            }
        }

        internal void SetInteractable(bool interactable)
        {
            if (UI != null && UI.button != null)
            {
                UI.button.interactable = interactable;
            }
        }

        internal void SetVisible(bool visible)
        {
            if (Rect != null && Rect.gameObject.activeSelf != visible)
            {
                Rect.gameObject.SetActive(visible);
            }
        }

        // ------------------------------------------------------------------ 内部

        /// <summary>
        /// 确保按钮根节点有 Image 作为底板，并隐藏模板自带的边框/图标子图片（只保留文字所在节点）。
        /// </summary>
        private Image PrepareBackground(GameObject go, Text label)
        {
            Image background = go.GetComponent<Image>();
            if (background == null)
            {
                background = go.AddComponent<Image>();
            }
            Image[] images = go.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                Image image = images[i];
                if (image == null || image == background)
                {
                    continue;
                }
                if (label != null && label.transform.IsChildOf(image.transform))
                {
                    // 文字挂在这个图片节点内部：不能隐藏，否则文字一起消失。
                    continue;
                }
                if (image.gameObject.activeSelf)
                {
                    image.gameObject.SetActive(false);
                }
            }
            background.raycastTarget = true;
            return background;
        }

        /// <summary>
        /// 关闭原版 UIButton 自带过渡表（会与自绘颜色互相覆盖），改为 Unity Selectable 颜色过渡；
        /// 并把点击目标改到我们的圆角底板 Image 上。
        /// </summary>
        private void ConfigureSelectable()
        {
            if (UI == null || _background == null)
            {
                return;
            }
            UI.transitions = new UIButton.Transition[0];
            if (UI.button == null)
            {
                return;
            }
            UI.button.targetGraphic = _background;
            ColorBlock block = UI.button.colors;
            block.normalColor = Color.white;
            block.highlightedColor = new Color(1.3f, 1.3f, 1.3f, 1f);
            block.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            block.selectedColor = Color.white;
            block.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.45f);
            block.colorMultiplier = 1f;
            block.fadeDuration = 0.08f;
            UI.button.colors = block;
        }

        private static bool EnsureBaseObject()
        {
            if (_baseObject != null)
            {
                return true;
            }
            UIButton template = FindTemplate();
            if (template == null)
            {
                return false;
            }
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(template.gameObject);
                go.name = "fe-flat-button";
                go.SetActive(false);
                UIButton button = go.GetComponent<UIButton>();
                if (button == null)
                {
                    UnityEngine.Object.Destroy(go);
                    return false;
                }
                if (button.button != null)
                {
                    button.button.onClick.RemoveAllListeners();
                }
                button.highlighted = false;
                button.tips.type = UIButton.ItemTipType.None;
                button.tips.topLevel = false;
                button.tips.tipTitle = null;
                button.tips.tipText = null;
                StripLocalizer(go);
                _baseObject = go;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 初始化扁平按钮模板失败（已隔离）：" + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 模板优先级：性能面板 CPU 按钮（FE 同源，UIGame 启动即 _Create，序列化引用一定就绪）
        /// → 装配机重置按钮 → 弹射器「应用全星球」按钮。
        /// </summary>
        private static UIButton FindTemplate()
        {
            try
            {
                UIRoot root = UIRoot.instance;
                if (root == null || root.uiGame == null)
                {
                    return null;
                }
                if (root.uiGame.statWindow != null && root.uiGame.statWindow.performancePanelUI != null
                    && root.uiGame.statWindow.performancePanelUI.cpuActiveButton != null)
                {
                    return root.uiGame.statWindow.performancePanelUI.cpuActiveButton;
                }
                if (root.uiGame.assemblerWindow != null && root.uiGame.assemblerWindow.resetButton != null)
                {
                    return root.uiGame.assemblerWindow.resetButton;
                }
                if (root.uiGame.ejectorWindow != null && root.uiGame.ejectorWindow.applyPlanetBtn != null)
                {
                    return root.uiGame.ejectorWindow.applyPlanetBtn;
                }
            }
            catch
            {
            }
            return null;
        }

        private static Text FindLabel(GameObject go)
        {
            return go.GetComponentInChildren<Text>(true);
        }

        private static void StripLocalizer(GameObject go)
        {
            try
            {
                Component[] components = go.GetComponentsInChildren<Component>(true);
                for (int i = 0; i < components.Length; i++)
                {
                    Component component = components[i];
                    if (component == null)
                    {
                        continue;
                    }
                    if (component.GetType().Name == "Localizer")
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
