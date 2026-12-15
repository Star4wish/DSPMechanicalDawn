// 移植自 FractionateEverything（MIT License）
//   上游文件：FractionateEverything/src/UI/Foundation/RectTransformUtils.cs
//   上游仓库：https://github.com/MengLeiFudge/MLJ_DSPmods
//   Copyright (c) 2025 MengLeiFudge
// 移植范围：只保留本窗口用到的「左上/左中/右上/居中」四类锚点规范化方法。
// 坐标约定：以父节点左上角为原点，left 向右为正，top 向下为正（与原版窗口布局一致，且随 UI 缩放自适应）。
using UnityEngine;

namespace DSPMechDawn.Features.Slingshot.Ui
{
    /// <summary>Unity UI 矩形定位与锚点辅助方法（FE RectTransformUtils 的最小移植）。</summary>
    internal static class FeRect
    {
        /// <summary>把元素左上角放到父节点左上角 (left, top) 处。</summary>
        internal static RectTransform NormalizeRectWithTopLeft(Component component, float left, float top,
            Transform parent = null)
        {
            if (component == null || !(component.transform is RectTransform rect))
            {
                return null;
            }
            if (parent != null)
            {
                rect.SetParent(parent, false);
            }
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition3D = new Vector3(left, -top, 0f);
            return rect;
        }

        /// <summary>以左侧中点为参考点定位（top 指元素顶边距父节点顶边的距离）。</summary>
        internal static RectTransform NormalizeRectWithMidLeft(Component component, float left, float top,
            Transform parent = null, float? height = null)
        {
            RectTransform rect = NormalizeRectWithTopLeft(component, left, top, parent);
            if (rect == null)
            {
                return null;
            }
            float actualHeight = height ?? rect.sizeDelta.y;
            rect.anchoredPosition3D = new Vector3(left, -top + actualHeight * 0.5f, 0f);
            return rect;
        }

        /// <summary>把元素右上角放到父节点右上角（距右边 right、距顶边 top）处。</summary>
        internal static RectTransform NormalizeRectWithTopRight(Component component, float right, float top,
            Transform parent = null)
        {
            if (component == null || !(component.transform is RectTransform rect))
            {
                return null;
            }
            if (parent != null)
            {
                rect.SetParent(parent, false);
            }
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition3D = new Vector3(-right, -top, 0f);
            return rect;
        }

        /// <summary>把元素居中，并可选设置尺寸。</summary>
        internal static RectTransform NormalizeRectCenter(GameObject go, float width = 0f, float height = 0f)
        {
            if (go == null || !(go.transform is RectTransform rect))
            {
                return null;
            }
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            if (width > 0f && height > 0f)
            {
                rect.sizeDelta = new Vector2(width, height);
            }
            return rect;
        }
    }
}
