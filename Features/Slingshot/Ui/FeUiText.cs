// 移植自 FractionateEverything（MIT License）
//   上游文件：FractionateEverything/src/UI/Foundation/UiTextStyle.cs
//   上游仓库：https://github.com/MengLeiFudge/MLJ_DSPmods （项目名 MLJ_DSPmods，主 Mod 目录 FractionateEverything）
//   Copyright (c) 2025 MengLeiFudge
// 移植范围：语义色板 + 「material = null（无倍增 UI 材质）+ 校准色」的默认文字样式。
// 这是解决本窗口「顶栏文字发光刺眼 / 5x Bloom 过曝」的核心：原版大量 Text 使用
// widget-text-alpha-5x（_Multiplier = 5 的 HDR 材质），只要给不透明纯白就会过曝；
// 这里所有文字统一 material = null，物理上杜绝 5x Bloom。
// 已按本 MOD 需要裁剪：去掉 FE 的 VanillaGlow5x 分支与配置依赖，只保留默认模式。
using System;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.Slingshot.Ui
{
    /// <summary>UI 文字的语义色板（与 FE 的 UiTextTone 同名同色）。</summary>
    internal enum FeTextTone
    {
        /// <summary>常规正文与按钮标签。</summary>
        Body,
        /// <summary>页标题与卡片标题。</summary>
        Title,
        /// <summary>空态、次要说明或弱化标签。</summary>
        Muted,
        /// <summary>蓝色高亮与数值计数。</summary>
        Accent,
        /// <summary>正向状态提示。</summary>
        Positive,
        /// <summary>警告、缺料或异常状态。</summary>
        Warning,
        /// <summary>金色强调状态。</summary>
        Gold,
    }

    /// <summary>
    /// 统一应用 UI 文字材质与校准颜色，避免普通文本误继承 5x 发光材质后被不透明颜色打爆 Bloom。
    /// </summary>
    internal static class FeUiText
    {
        // 默认无倍增材质色板（FE 与原版面板实测值对齐，均带 alpha，不会像 Color.white 那样过曝）。
        private static readonly Color BodyColor = new Color(0xE0 / 255f, 0xE0 / 255f, 0xE0 / 255f, 0xEB / 255f);
        private static readonly Color TitleColor = new Color(0xFD / 255f, 0x96 / 255f, 0x5E / 255f, 0xF2 / 255f);
        private static readonly Color MutedColor = new Color(1f, 1f, 1f, 0.55f);
        private static readonly Color AccentColor = new Color(0x61 / 255f, 0xD8 / 255f, 1f, 0xEB / 255f);
        private static readonly Color PositiveColor = new Color(0x60 / 255f, 0xC0 / 255f, 0f, 0xEB / 255f);
        private static readonly Color WarningColor = new Color(1f, 0x5D / 255f, 0x4C / 255f, 0xEB / 255f);
        private static readonly Color GoldColor = new Color(0xE0 / 255f, 0xB0 / 255f, 0f, 0xEB / 255f);

        /// <summary>按语义返回默认材质模式下的校准色。</summary>
        internal static Color Resolve(FeTextTone tone)
        {
            switch (tone)
            {
                case FeTextTone.Title:
                    return TitleColor;
                case FeTextTone.Muted:
                    return MutedColor;
                case FeTextTone.Accent:
                    return AccentColor;
                case FeTextTone.Positive:
                    return PositiveColor;
                case FeTextTone.Warning:
                    return WarningColor;
                case FeTextTone.Gold:
                    return GoldColor;
                default:
                    return BodyColor;
            }
        }

        /// <summary>同时设置文字材质（null）、语义颜色与裁剪支持，保证材质和色板严格成对匹配。</summary>
        internal static void Apply(Text text, FeTextTone tone)
        {
            if (text == null)
            {
                return;
            }
            try
            {
                // 关键：material = null 使用 Unity 默认无倍增 UI 材质，物理杜绝 5x Bloom 过曝。
                text.material = null;
                text.color = Resolve(tone);
                text.maskable = true;
                text.supportRichText = true;
                text.raycastTarget = false;
            }
            catch
            {
            }
        }

        /// <summary>
        /// 克隆原版最稳定的无发光文本模板（`assemblerWindow.stateText`，FE 同源），并套用统一文字样式。
        /// 返回的 Text 已关闭 Raycast，可直接作为标签/状态行使用。
        /// </summary>
        internal static Text Create(Transform parent, string name, string content, int fontSize,
            FeTextTone tone, TextAnchor alignment)
        {
            Text source = Template();
            if (source == null || parent == null)
            {
                return null;
            }
            try
            {
                Text text = UnityEngine.Object.Instantiate(source, parent, false);
                if (text == null)
                {
                    return null;
                }
                text.gameObject.name = name;
                text.gameObject.SetActive(true);
                StripDecorators(text.gameObject);
                Apply(text, tone);
                text.fontSize = Mathf.Max(13, fontSize);
                text.alignment = alignment;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Truncate;
                text.text = content ?? string.Empty;
                RectTransform rect = text.rectTransform;
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 1f);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = new Vector2(200f, Mathf.Max(18f, fontSize + 8f));
                return text;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 创建 UI 文字失败（已隔离）：" + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// 原版无发光正文模板。首选 `assemblerWindow.stateText`（FE 同源），
        /// 若该 prefab 版本字段缺失则回退到弹射器窗口的 stateText/titleText，保证文字一定可创建。
        /// </summary>
        private static Text Template()
        {
            try
            {
                UIRoot root = UIRoot.instance;
                if (root == null || root.uiGame == null)
                {
                    return null;
                }
                if (root.uiGame.assemblerWindow != null && root.uiGame.assemblerWindow.stateText != null)
                {
                    return root.uiGame.assemblerWindow.stateText;
                }
                if (root.uiGame.ejectorWindow != null)
                {
                    if (root.uiGame.ejectorWindow.stateText != null)
                    {
                        return root.uiGame.ejectorWindow.stateText;
                    }
                    if (root.uiGame.ejectorWindow.titleText != null)
                    {
                        return root.uiGame.ejectorWindow.titleText;
                    }
                }
                if (root.uiGame.stationWindow != null && root.uiGame.stationWindow.nameInput != null
                    && root.uiGame.stationWindow.nameInput.textComponent != null)
                {
                    return root.uiGame.stationWindow.nameInput.textComponent;
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>去掉克隆模板自带的本地化/描边/发光装饰组件，避免语言切换或运行时刷新把文字改回去。</summary>
        private static void StripDecorators(GameObject go)
        {
            try
            {
                Component[] components = go.GetComponents<Component>();
                for (int i = 0; i < components.Length; i++)
                {
                    Component component = components[i];
                    if (component == null)
                    {
                        continue;
                    }
                    string typeName = component.GetType().Name;
                    if (typeName == "Localizer" || typeName == "Outline" || typeName == "Shadow"
                        || typeName == "UIEffectText" || typeName == "UIOutline")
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
