using System;
using System.Collections.Generic;
using DSPMechDawn.Data;
using DSPMechDawn.Features.RecipeTabs;
using UnityEngine;

namespace DSPMechDawn.Features.Editor
{
    /// <summary>
    /// 页签布局解析 + 应用到三套 UI（合成器 / 物品筛选器 / 机器配方选择器）。
    /// 优先级：editor-config.json 的 tabs &gt; GeneratedUiLayout 默认值 &gt; UI 原有默认。
    /// </summary>
    internal static class EditorTabs
    {
        private static EditorTabsDto _override;

        internal static void SetOverride(EditorTabsDto tabs)
        {
            _override = tabs;
        }

        /// <summary>配置应用后调用：UI 若已创建（可能早于配置应用），做一次幂等重刷。</summary>
        internal static void ReapplyToUi()
        {
            RecipeTabUi.ReapplyLayout();
            DSPMechDawn.Features.ItemPicker.ItemPickerPageUi.ReapplyLayout();
            DSPMechDawn.Features.RecipePicker.RecipePickerPageUi.ReapplyLayout();
        }

        internal static UiTabDef[] ReplicatorTabs
        {
            get
            {
                if (_override != null && _override.replicator != null && _override.replicator.Length > 0)
                {
                    return Convert(_override.replicator);
                }
                return GeneratedUiLayout.ReplicatorTabs;
            }
        }

        internal static UiTabDef[] ItemPickerTabs
        {
            get
            {
                if (_override != null && _override.itemPicker != null && _override.itemPicker.Length > 0)
                {
                    return Convert(_override.itemPicker);
                }
                return GeneratedUiLayout.ItemPickerTabs;
            }
        }

        internal static UiTabDef[] MachineTabs(string key)
        {
            if (_override != null && _override.machinePickers != null && !string.IsNullOrEmpty(key))
            {
                for (int i = 0; i < _override.machinePickers.Length; i++)
                {
                    EditorMachineTabDto m = _override.machinePickers[i];
                    if (m != null && string.Equals(m.key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        return Convert(m.tabs);
                    }
                }
            }
            if (GeneratedUiLayout.MachineTabs != null)
            {
                for (int i = 0; i < GeneratedUiLayout.MachineTabs.Length; i++)
                {
                    UiMachineTabDef m = GeneratedUiLayout.MachineTabs[i];
                    if (string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        return m.Tabs;
                    }
                }
            }
            return null;
        }

        private static UiTabDef[] Convert(EditorTabDto[] src)
        {
            if (src == null)
            {
                return null;
            }
            UiTabDef[] dst = new UiTabDef[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                EditorTabDto t = src[i];
                dst[i] = new UiTabDef
                {
                    Name = t != null ? t.name : null,
                    Icon = t != null ? t.icon : null,
                    PageIndex = t != null ? t.pageIndex : 0,
                    Visible = t == null || t.visible != 0 ? 1 : 0,
                };
            }
            return dst;
        }

        // ------------------------------------------------------------ apply
        internal static void ApplyReplicator(UIReplicatorWindow win, UIButton smelt, UIButton chemical)
        {
            try
            {
                if (win == null)
                {
                    return;
                }
                Dictionary<int, UIButton> byPage = new Dictionary<int, UIButton>();
                if (win.typeButton1 != null) byPage[1] = win.typeButton1;
                if (win.typeButton2 != null) byPage[2] = win.typeButton2;
                if (smelt != null) byPage[3] = smelt;
                if (chemical != null) byPage[4] = chemical;
                Apply(byPage, ReplicatorTabs, "[EditorTabs] 合成器");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[EditorTabs] 合成器页签应用失败（已隔离）：" + ex.Message);
            }
        }

        internal static void ApplyItemPicker(UIItemPicker picker, UIButton modTab)
        {
            try
            {
                if (picker == null)
                {
                    return;
                }
                Dictionary<int, UIButton> byPage = new Dictionary<int, UIButton>();
                if (picker.typeButton1 != null) byPage[1] = picker.typeButton1;
                if (picker.typeButton2 != null) byPage[2] = picker.typeButton2;
                if (modTab != null) byPage[9] = modTab;
                UiTabDef[] tabs = ItemPickerTabs;
                Apply(byPage, tabs, "[EditorTabs] 筛选器");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[EditorTabs] 筛选器页签应用失败（已隔离）：" + ex.Message);
            }
        }

        internal static void ApplyMachinePicker(List<UIButton> buttons, string key)
        {
            try
            {
                if (buttons == null || buttons.Count == 0)
                {
                    return;
                }
                UiTabDef[] tabs = MachineTabs(key);
                if (tabs == null || tabs.Length == 0)
                {
                    return;
                }
                Dictionary<int, UIButton> byPage = new Dictionary<int, UIButton>();
                for (int i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i] != null)
                    {
                        byPage[i + 1] = buttons[i];
                    }
                }
                Apply(byPage, tabs, "[EditorTabs] 机器选择器(" + key + ")");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[EditorTabs] 机器选择器页签应用失败（已隔离）：" + ex.Message);
            }
        }

        private static void Apply(Dictionary<int, UIButton> byPage, UiTabDef[] tabs, string tag)
        {
            if (tabs == null || tabs.Length == 0)
            {
                return;
            }
            int applied = 0;
            HashSet<int> referenced = new HashSet<int>();
            for (int i = 0; i < tabs.Length; i++)
            {
                UiTabDef t = tabs[i];
                if (t.PageIndex <= 0)
                {
                    t.PageIndex = i + 1;
                }
                UIButton button;
                if (!byPage.TryGetValue(t.PageIndex, out button) || button == null)
                {
                    Plugin.Log.LogWarning(tag + "：配置的页签 page=" + t.PageIndex + " 没有对应按钮，跳过。");
                    continue;
                }
                referenced.Add(t.PageIndex);
                if (!string.IsNullOrEmpty(t.Name))
                {
                    RecipeTabUi.SetTabText(button, t.Name);
                }
                Sprite icon = ResolveSprite(t.Icon);
                if (icon != null)
                {
                    RecipeTabUi.SetTabIcon(button, icon);
                }
                bool visible = t.Visible != 0;
                button.gameObject.SetActive(visible);
                if (button.button != null)
                {
                    button.button.interactable = visible;
                }
                applied++;
            }
            // 配置里未列出的既有页签隐藏（实现「数量」收缩）
            foreach (KeyValuePair<int, UIButton> kv in byPage)
            {
                if (!referenced.Contains(kv.Key) && kv.Value != null)
                {
                    kv.Value.gameObject.SetActive(false);
                }
            }
            Plugin.Log.LogInfo(tag + "：已应用 " + applied + " 个页签（配置项 " + tabs.Length + "）");
        }

        /// <summary>图标解析：数字=物品 ID；"Icons/..."=原版 Resources；其它=MOD Resources/icons/&lt;key&gt;.png。</summary>
        internal static Sprite ResolveSprite(string icon)
        {
            if (string.IsNullOrWhiteSpace(icon))
            {
                return null;
            }
            string key = icon.Trim();
            int itemId;
            if (int.TryParse(key, out itemId))
            {
                ItemProto item = LDB.items != null ? LDB.items.Select(itemId) : null;
                return item != null ? item.iconSprite : null;
            }
            if (key.StartsWith("Icons/", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    return Resources.Load<Sprite>(key);
                }
                catch
                {
                    return null;
                }
            }
            Sprite custom = CustomIcons.LoadCustomSprite(key);
            if (custom != null)
            {
                return custom;
            }
            try
            {
                return Resources.Load<Sprite>("Icons/" + key);
            }
            catch
            {
                return null;
            }
        }
    }
}
