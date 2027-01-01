using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// DSPCore.TabRuntime 会把 TabRegistry 的全局自定义页签投射到所有受支持的原版选择器。
    /// 机械黎明声明了三种用途不同的页签，本类只负责在对应界面保留该界面的页签、隐藏不属于它的按钮；
    /// 页签本体始终由 DSPCore 创建和管理（名称、图标、点击、快照归属）。
    /// </summary>
    internal static class DspCoreTabPolicy
    {
        internal const string ButtonPrefix = "dspcore-tab-";
        internal const string DspCoreHarmonyId = "org.dspmodding.dspcore";
        internal const string StockExchangeHarmonyId = "com.xcm.dsp.stockexchange";
        private static readonly string[] OwnTabs = new string[]
        {
            RecipeTabsFeature.TabIdSmelt,
            RecipeTabsFeature.TabIdChemical,
            RecipeTabsFeature.TabIdItemPicker
        };

        internal static string ButtonName(string tabId)
        {
            return ButtonPrefix + tabId;
        }

        internal static UIButton Find(Component root, string tabId)
        {
            if (root == null)
            {
                return null;
            }
            string wanted = ButtonName(tabId);
            UIButton[] buttons = root.GetComponentsInChildren<UIButton>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                UIButton button = buttons[i];
                if (button != null && button.gameObject.name == wanted)
                {
                    return button;
                }
            }
            return null;
        }

        private static bool TryGetAnchorPair(Component root, out RectTransform anchor1, out RectTransform anchor2, out Vector2 fallbackStep)
        {
            anchor1 = null;
            anchor2 = null;
            fallbackStep = new Vector2(70f, 0f);
            if (root == null) return false;

            UIReplicatorWindow rep = root as UIReplicatorWindow;
            if (rep != null)
            {
                anchor1 = rep.typeButton1 != null ? rep.typeButton1.transform as RectTransform : null;
                anchor2 = rep.typeButton2 != null ? rep.typeButton2.transform as RectTransform : null;
                return anchor2 != null;
            }
            UIRecipePicker rp = root as UIRecipePicker;
            if (rp != null)
            {
                anchor1 = rp.typeButton1 != null ? rp.typeButton1.transform as RectTransform : null;
                anchor2 = rp.typeButton2 != null ? rp.typeButton2.transform as RectTransform : null;
                return anchor2 != null;
            }
            UIItemPicker ip = root as UIItemPicker;
            if (ip != null)
            {
                anchor1 = ip.typeButton1 != null ? ip.typeButton1.transform as RectTransform : null;
                anchor2 = ip.typeButton2 != null ? ip.typeButton2.transform as RectTransform : null;
                return anchor2 != null;
            }
            UILootFilter lf = root as UILootFilter;
            if (lf != null)
            {
                anchor1 = lf.typeButton2 != null ? lf.typeButton2.transform as RectTransform : null;
                anchor2 = lf.typeButton3 != null ? lf.typeButton3.transform as RectTransform : null;
                return anchor2 != null;
            }
            UISignalPicker sp = root as UISignalPicker;
            if (sp != null)
            {
                UIButton b1 = sp.typeButton7 != null ? sp.typeButton7 : sp.typeButton1;
                UIButton b2 = sp.typeButton8 != null ? sp.typeButton8 : sp.typeButton2;
                anchor1 = b1 != null ? b1.transform as RectTransform : null;
                anchor2 = b2 != null ? b2.transform as RectTransform : null;
                return anchor2 != null;
            }
            return false;
        }

        internal static void CompactVisibleTabButtons(Component root)
        {
            RectTransform anchor1;
            RectTransform anchor2;
            Vector2 fallbackStep;
            if (!TryGetAnchorPair(root, out anchor1, out anchor2, out fallbackStep))
            {
                return;
            }
            Vector2 step = anchor1 != null ? (anchor2.anchoredPosition - anchor1.anchoredPosition) : fallbackStep;
            if (step.sqrMagnitude < 1f)
            {
                step = fallbackStep;
            }

            Transform parent = anchor2.parent;
            UIButton[] buttons = root.GetComponentsInChildren<UIButton>(true);
            List<UIButton> active = new List<UIButton>();
            for (int i = 0; i < buttons.Length; i++)
            {
                UIButton b = buttons[i];
                if (b == null || !b.gameObject.activeSelf)
                {
                    continue;
                }
                if (!b.gameObject.name.StartsWith(ButtonPrefix, StringComparison.Ordinal))
                {
                    continue;
                }
                if (b.transform.parent != parent || !(b.transform is RectTransform))
                {
                    continue;
                }
                active.Add(b);
            }
            if (active.Count == 0)
            {
                return;
            }

            active.Sort(delegate(UIButton a, UIButton b)
            {
                int cmp = a.data.CompareTo(b.data);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.gameObject.name, b.gameObject.name);
            });

            for (int k = 0; k < active.Count; k++)
            {
                RectTransform rt = (RectTransform)active[k].transform;
                rt.anchorMin = anchor2.anchorMin;
                rt.anchorMax = anchor2.anchorMax;
                rt.pivot = anchor2.pivot;
                rt.anchoredPosition = anchor2.anchoredPosition + step * (k + 1);
            }
        }

        /// <summary>只显示 visibleTabIds 指定的机械黎明 DSPCore 页签；其它 DSPCore 模组的页签不触碰。</summary>
        internal static void ShowOnly(Component root, params string[] visibleTabIds)
        {
            if (root == null)
            {
                return;
            }
            HashSet<string> keep = new HashSet<string>(StringComparer.Ordinal);
            if (visibleTabIds != null)
            {
                for (int i = 0; i < visibleTabIds.Length; i++)
                {
                    if (!string.IsNullOrEmpty(visibleTabIds[i]))
                    {
                        keep.Add(ButtonName(visibleTabIds[i]));
                    }
                }
            }
            UIButton[] buttons = root.GetComponentsInChildren<UIButton>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                UIButton button = buttons[i];
                if (button == null)
                {
                    continue;
                }
                string name = button.gameObject.name;
                bool mine = false;
                for (int k = 0; k < OwnTabs.Length; k++)
                {
                    if (name == ButtonName(OwnTabs[k]))
                    {
                        mine = true;
                        break;
                    }
                }
                if (!mine)
                {
                    continue;
                }
                bool visible = keep.Contains(name);
                if (button.gameObject.activeSelf != visible)
                {
                    button.gameObject.SetActive(visible);
                }
            }
            CompactVisibleTabButtons(root);
        }

        internal static void HideAll(Component root)
        {
            ShowOnly(root);
        }

        internal static string DumpButtons(Component root)
        {
            if (root == null)
            {
                return "(window=null)";
            }
            StringBuilder sb = new StringBuilder();
            UIButton[] buttons = root.GetComponentsInChildren<UIButton>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                UIButton b = buttons[i];
                if (b == null || !b.gameObject.name.StartsWith(ButtonPrefix, StringComparison.Ordinal))
                {
                    continue;
                }
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(b.gameObject.name).Append(":slot=").Append(b.data).Append(":active=").Append(b.gameObject.activeSelf);
            }
            return sb.Length == 0 ? "(no DSPCore tab buttons)" : sb.ToString();
        }
    }

    /// <summary>
    /// DSPCore 是 TabRegistry 唯一的 UI 投射者；这里的后置只做表面过滤。
    /// 物品选择器（筛选器）只保留「机械黎明」；机器配方选择器仅保留「熔炼」「化工」；信号/掉落过滤隐藏全部三个全局页签。
    /// </summary>
    [HarmonyPatch]
    internal static class DspCoreTabSurfacePatches
    {
        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
        [HarmonyPatch(typeof(UIItemPicker), "_OnCreate")]
        private static void ItemPickerCreated(UIItemPicker __instance)
        {
            DspCoreTabPolicy.ShowOnly(__instance, RecipeTabsFeature.TabIdItemPicker);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
        [HarmonyPatch(typeof(UIRecipePicker), "_OnCreate")]
        private static void RecipePickerCreated(UIRecipePicker __instance)
        {
            // 机器配方选择器保留「熔炼」「化工」两个 DSPCore 页签，由 DSPCore.PickerRuntime 按 currentType/filter 原生填充；
            // 物品/建筑配方页已回归原版 typeButton1/typeButton2，仅隐藏物品筛选器专用页。
            DspCoreTabPolicy.ShowOnly(__instance,
                RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
        [HarmonyPatch(typeof(UIRecipePicker), "_OnOpen")]
        private static void RecipePickerOpened(UIRecipePicker __instance)
        {
            DspCoreTabPolicy.ShowOnly(__instance,
                RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
        [HarmonyPatch(typeof(UIRecipePicker), "OnTypeButtonClick")]
        private static void RecipePickerClicked(UIRecipePicker __instance)
        {
            DspCoreTabPolicy.ShowOnly(__instance,
                RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
        [HarmonyPatch(typeof(UISignalPicker), "_OnCreate")]
        private static void SignalPickerCreated(UISignalPicker __instance)
        {
            DspCoreTabPolicy.HideAll(__instance);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
        [HarmonyPatch(typeof(UISignalTagPicker), "_OnCreate")]
        private static void SignalTagPickerCreated(UISignalTagPicker __instance)
        {
            DspCoreTabPolicy.HideAll(__instance);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
        [HarmonyPatch(typeof(UILootFilter), "_OnCreate")]
        private static void LootFilterCreated(UILootFilter __instance)
        {
            DspCoreTabPolicy.HideAll(__instance);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId, DspCoreTabPolicy.StockExchangeHarmonyId)]
        [HarmonyPatch(typeof(UILootFilter), "OnTypeButtonClick")]
        private static void LootFilterClicked(UILootFilter __instance)
        {
            // DSPCore 的 UILootFilter.Select 会按 typeButton3.activeSelf 重设所有自定义按钮显隐，需再隐藏一次。
            DspCoreTabPolicy.HideAll(__instance);
        }
    }
}
