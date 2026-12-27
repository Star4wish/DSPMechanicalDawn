using System;
using UnityEngine;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 合成器页签内的「上一页 / 下一页 + 页码」控件（0.5.0 §A：单页 112 格容量允许页签内分页）。
    ///
    /// 做法：克隆原版页签按钮两次放在 4 个页签右侧（第 5/6 个位置，等距），文案 ◀ / ▶，
    /// 再放一个纯 Text 显示「第 X/Y 页 · N 条」；单页时三个控件全部隐藏，保持原版外观。
    /// 不新增美术资源；点击走 <see cref="RecipeTabUi.SelectSubPage"/> 同一条刷新路径。
    /// </summary>
    internal static class RecipeTabPageBar
    {
        private static UIReplicatorWindow _win;
        private static UIButton _prev;
        private static UIButton _next;
        private static GameObject _labelGo;
        private static UnityEngine.UI.Text _label;
        private static bool _warned;

        internal static void Update(UIReplicatorWindow win, int page, int subPage, int totalPages, int totalRecipes)
        {
            try
            {
                EnsureBuilt(win);
                bool show = totalPages > 1 && _prev != null && _next != null;
                if (_prev != null)
                {
                    _prev.gameObject.SetActive(show);
                }
                if (_next != null)
                {
                    _next.gameObject.SetActive(show);
                }
                if (_labelGo != null)
                {
                    _labelGo.SetActive(show);
                }
                if (!show)
                {
                    return;
                }
                if (_prev.button != null)
                {
                    _prev.button.interactable = subPage > 1;
                }
                if (_next.button != null)
                {
                    _next.button.interactable = subPage < totalPages;
                }
                if (_label != null)
                {
                    _label.text = RecipeCategoryLayout.PageText(subPage, totalPages, totalRecipes);
                }
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Log.LogDebug("[RecipeTabs] 翻页控件更新失败（已隔离）：" + ex.Message);
                }
            }
        }

        private static void EnsureBuilt(UIReplicatorWindow win)
        {
            if (win == null || win.typeButton2 == null || win.typeButton1 == null)
            {
                return;
            }
            if (_prev != null && _win == win)
            {
                return;
            }
            _win = win;
            Vector3 delta = win.typeButton2.transform.localPosition - win.typeButton1.transform.localPosition;
            // DSPCore.TabRuntime 在 typeButton2 右侧的 step*offset 位置创建自定义页签。
            // 页内翻页控件必须排在本窗口所有 DSPCore 页签之后，不能写死偏移与原生页签重叠。
            Vector3 rightMost = win.typeButton2.transform.localPosition;
            UIButton[] buttons = win.GetComponentsInChildren<UIButton>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                UIButton b = buttons[i];
                if (b != null && b.gameObject.activeSelf && b.gameObject.name.StartsWith(DspCoreTabPolicy.ButtonPrefix, StringComparison.Ordinal))
                {
                    Vector3 p = b.transform.localPosition;
                    if (p.x > rightMost.x) rightMost = p;
                }
            }
            _prev = CreateArrow(win, "MechDawnTabPrev", "◀", rightMost + delta, -1);
            _next = CreateArrow(win, "MechDawnTabNext", "▶", rightMost + delta * 2f, 1);
            CreateLabel(win, rightMost + delta * 3f);
        }

        private static UIButton CreateArrow(UIReplicatorWindow win, string name, string text,
            Vector3 position, int direction)
        {
            GameObject clone = UnityEngine.Object.Instantiate(win.typeButton2.gameObject, win.typeButton2.transform.parent);
            clone.name = name;
            clone.transform.localPosition = position;
            UIButton button = clone.GetComponent<UIButton>();
            if (button == null)
            {
                UnityEngine.Object.Destroy(clone);
                return null;
            }
            button.data = 0;
            HideIcon(button);
            RecipeTabUi.SetTabText(button, text);
            button.onClick += delegate(int _)
            {
                try
                {
                    UIReplicatorWindow w = _win;
                    if (w == null)
                    {
                        return;
                    }
                    int page = RecipeTabUi.GetCurrentType(w);
                    if (page < RecipeTabUi.PageItems || page > RecipeTabUi.PageChemical)
                    {
                        return;
                    }
                    RecipeTabUi.SelectSubPage(RecipeTabUi.GetSubPage(page) + direction);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogDebug("[RecipeTabs] 翻页点击失败：" + ex.Message);
                }
            };
            button.highlighted = false;
            if (button.button != null)
            {
                button.button.interactable = true;
            }
            return button;
        }

        private static void HideIcon(UIButton button)
        {
            try
            {
                if (button.transitions != null && button.transitions.Length > 1 && button.transitions[1].target != null)
                {
                    button.transitions[1].target.gameObject.SetActive(false);
                }
            }
            catch
            {
            }
        }

        private static void CreateLabel(UIReplicatorWindow win, Vector3 position)
        {
            try
            {
                GameObject go = new GameObject("MechDawnTabPageLabel", typeof(RectTransform));
                RectTransform rect = (RectTransform)go.transform;
                rect.SetParent(win.typeButton2.transform.parent, false);
                rect.localPosition = position;
                rect.sizeDelta = new Vector2(150f, 34f);
                UnityEngine.UI.Text text = go.AddComponent<UnityEngine.UI.Text>();
                text.font = FindFont(win);
                text.fontSize = 14;
                text.alignment = TextAnchor.MiddleCenter;
                text.color = new Color(0.86f, 0.9f, 0.98f, 1f);
                text.raycastTarget = false;
                text.horizontalOverflow = HorizontalWrapMode.Overflow;
                text.verticalOverflow = VerticalWrapMode.Overflow;
                text.text = string.Empty;
                _labelGo = go;
                _label = text;
                go.SetActive(false);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[RecipeTabs] 页码文本创建失败（不影响翻页）：" + ex.Message);
            }
        }

        private static Font FindFont(UIReplicatorWindow win)
        {
            try
            {
                UnityEngine.UI.Text text = win.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (text != null && text.font != null)
                {
                    return text.font;
                }
            }
            catch
            {
            }
            return null;
        }

        internal static void Reset()
        {
            _win = null;
            _prev = null;
            _next = null;
            _labelGo = null;
            _label = null;
        }
    }
}
