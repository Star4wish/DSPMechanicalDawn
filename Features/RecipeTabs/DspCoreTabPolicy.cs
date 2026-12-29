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
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]
        [HarmonyPatch(typeof(UIItemPicker), "_OnCreate")]
        private static void ItemPickerCreated(UIItemPicker __instance)
        {
            DspCoreTabPolicy.ShowOnly(__instance, RecipeTabsFeature.TabIdItemPicker);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]
        [HarmonyPatch(typeof(UIRecipePicker), "_OnCreate")]
        private static void RecipePickerCreated(UIRecipePicker __instance)
        {
            // 机器配方选择器保留「熔炼」「化工」两个 DSPCore 页签，由 DSPCore.PickerRuntime 按 currentType/filter 原生填充；
            // 物品/建筑配方页已回归原版 typeButton1/typeButton2，仅隐藏物品筛选器专用页。
            DspCoreTabPolicy.ShowOnly(__instance,
                RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]
        [HarmonyPatch(typeof(UIRecipePicker), "_OnOpen")]
        private static void RecipePickerOpened(UIRecipePicker __instance)
        {
            DspCoreTabPolicy.ShowOnly(__instance,
                RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]
        [HarmonyPatch(typeof(UIRecipePicker), "OnTypeButtonClick")]
        private static void RecipePickerClicked(UIRecipePicker __instance)
        {
            DspCoreTabPolicy.ShowOnly(__instance,
                RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]
        [HarmonyPatch(typeof(UISignalPicker), "_OnCreate")]
        private static void SignalPickerCreated(UISignalPicker __instance)
        {
            DspCoreTabPolicy.HideAll(__instance);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]
        [HarmonyPatch(typeof(UISignalTagPicker), "_OnCreate")]
        private static void SignalTagPickerCreated(UISignalTagPicker __instance)
        {
            DspCoreTabPolicy.HideAll(__instance);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]
        [HarmonyPatch(typeof(UILootFilter), "_OnCreate")]
        private static void LootFilterCreated(UILootFilter __instance)
        {
            DspCoreTabPolicy.HideAll(__instance);
        }

        [HarmonyPostfix]
        [HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]
        [HarmonyPatch(typeof(UILootFilter), "OnTypeButtonClick")]
        private static void LootFilterClicked(UILootFilter __instance)
        {
            // DSPCore 的 UILootFilter.Select 会按 typeButton3.activeSelf 重设所有自定义按钮显隐，需再隐藏一次。
            DspCoreTabPolicy.HideAll(__instance);
        }
    }
}
