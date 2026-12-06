using System;
using System.Collections.Generic;
using HarmonyLib;
using DSPMechDawn.Features.Editor;
using UnityEngine;
using DSPMechDawn.Features.RecipeTabs;

namespace DSPMechDawn.Features.ItemPicker
{
    /// <summary>
    /// 物品选择器 `UIItemPicker` 的「机械黎明」补页（用户第 3 轮 #9；0.5.0 把页签名从「MOD」改为「机械黎明」并做本地化）。
    ///
    /// 【根因（实机 + 反编译确认）】
    /// `UIItemPicker.RefreshIcons`（GameFull.cs:427144）按 `GridIndex / 1000 == currentType` 落格，
    /// 而 `currentType` 只有原版两个页（1=物品 / 2=建筑）；本 MOD 物品的 GridIndex 是 4xxx，
    /// 引擎永远不会把它们画出来 —— 与配方选择器 0.4.0 遇到的是同一类问题。
    ///
    /// 【做法】
    /// 克隆原版页签按钮，新增第 3 个页签「机械黎明」（内部页号用 9，避开其它 MOD 的 3xxx 段；
    /// 文案走 CommonAPI 本地化 key `MechDawn_ItemPickerTab`：中「机械黎明」/ 英 "Mechanical Dawn" /
    /// 法 "Aube Mécanique"，另有 de/es/ja/ko/ru），该页把 MOD 物品（6100–6197 材料 / 2701–2713 建筑）
    /// 按 (GridIndex, ID) 顺序铺满 14×8；原版两页完全不动。任何异常只降级为「没有 MOD 页」。
    /// </summary>
    internal static class ItemPickerPageUi
    {
        internal const int Cols = 14;
        internal const int Rows = 8;
        internal const int CellCount = Cols * Rows;

        /// <summary>MOD 页的内部页号（避开 3xxx 段，防止与其它 MOD 的物品撞页）。</summary>
        internal const int PageMod = 9;

        /// <summary>页签文案（本地化；缺失回退中文「机械黎明」）。</summary>
        internal static string TabLabel
        {
            get
            {
                RecipeCategoryLayout.RegisterText();
                return RecipeCategoryLayout.Translate("MechDawn_ItemPickerTab", "机械黎明");
            }
        }

        private static readonly AccessTools.FieldRef<UIItemPicker, int> RefCurrentType =
            AccessTools.FieldRefAccess<UIItemPicker, int>("currentType");

        private static readonly AccessTools.FieldRef<UIItemPicker, uint[]> RefIndexArray =
            AccessTools.FieldRefAccess<UIItemPicker, uint[]>("indexArray");

        private static readonly AccessTools.FieldRef<UIItemPicker, ItemProto[]> RefProtoArray =
            AccessTools.FieldRefAccess<UIItemPicker, ItemProto[]>("protoArray");

        private static readonly System.Reflection.MethodInfo MTypeClick =
            AccessTools.Method(typeof(UIItemPicker), "OnTypeButtonClick", new Type[] { typeof(int) });

        private static UIButton _tabMod;
        private static UIItemPicker _window;
        private static bool _warned;

        internal static bool TabInjected
        {
            get { return _tabMod != null; }
        }

        /// <summary>UI 未创建时的默认图标名（MOD 页 = 6100 物品图标）。</summary>
        internal static string GetDefaultIconName(int page)
        {
            if (page != PageMod)
            {
                return null;
            }
            try
            {
                ItemProto item = LDB.items != null ? LDB.items.Select(6100) : null;
                if (item != null && item.iconSprite != null)
                {
                    return item.iconSprite.name;
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>供编辑器快照导出：读取某页签当前的按钮（窗口未创建时返回 null）。</summary>
        internal static UIButton GetTabButton(int page)
        {
            if (_window == null)
            {
                return null;
            }
            if (page == 1)
            {
                return _window.typeButton1;
            }
            if (page == 2)
            {
                return _window.typeButton2;
            }
            if (page == PageMod)
            {
                return _tabMod;
            }
            return null;
        }

        /// <summary>v1.1 P3：配置应用后对已创建的筛选器做一次幂等重刷。</summary>
        internal static void ReapplyLayout()
        {
            try
            {
                if (_window != null && _tabMod != null)
                {
                    EditorTabs.ApplyItemPicker(_window, _tabMod);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[EditorTabs] 筛选器页签重刷失败：" + ex.Message);
            }
        }

        private static void EnsureTabs(UIItemPicker picker)
        {
            if (picker == null || _tabMod != null)
            {
                return;
            }
            UIButton template = picker.typeButton2 != null ? picker.typeButton2 : picker.typeButton1;
            if (template == null)
            {
                WarnOnce("[ItemPicker] 没有 typeButton1/typeButton2，无法克隆 MOD 页签（筛选界面只显示原版物品）。");
                return;
            }
            try
            {
                Vector3 delta = Vector3.zero;
                if (picker.typeButton1 != null && picker.typeButton2 != null)
                {
                    delta = picker.typeButton2.transform.localPosition - picker.typeButton1.transform.localPosition;
                }
                GameObject clone = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                clone.name = "MechDawnItemTabMod";
                if (picker.typeButton1 != null && picker.typeButton2 != null)
                {
                    clone.transform.localPosition = picker.typeButton2.transform.localPosition + delta;
                }
                UIButton button = clone.GetComponent<UIButton>();
                if (button == null)
                {
                    UnityEngine.Object.Destroy(clone);
                    WarnOnce("[ItemPicker] 克隆体上没有 UIButton，放弃 MOD 页签。");
                    return;
                }
                button.data = PageMod;
                button.onClick += OnTabClicked;
                UnityEngine.UI.Text text = clone.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (text != null)
                {
                    Component localizer = text.GetComponent("Localizer");
                    if (localizer != null)
                    {
                        UnityEngine.Object.Destroy(localizer);
                    }
                    text.text = TabLabel;
                }
                // 图标：用本 MOD 代表物品（6100 的第一个材料；取不到就保留克隆体原图标）
                try
                {
                    ItemProto modItem = LDB.items != null ? LDB.items.Select(6100) : null;
                    if (modItem != null && modItem.iconSprite != null && button.transitions != null
                        && button.transitions.Length > 1)
                    {
                        UnityEngine.UI.Image icon = button.transitions[1].target as UnityEngine.UI.Image;
                        if (icon != null)
                        {
                            icon.sprite = modItem.iconSprite;
                        }
                    }
                }
                catch
                {
                }
                button.highlighted = false;
                if (button.button != null)
                {
                    button.button.interactable = true;
                }
                _tabMod = button;
                _window = picker;
                // v1.1 P3：编辑器页签配置（名称/图标/可见）
                EditorTabs.ApplyItemPicker(picker, _tabMod);
                Plugin.Log.LogInfo("[ItemPicker] 已注入「" + TabLabel + "」页签（克隆 " + template.name +
                                   "）：筛选界面可看到 " + CountModItems(false) + " 件 MOD 物品");
            }
            catch (Exception ex)
            {
                WarnOnce("[ItemPicker] 注入 MOD 页签失败（已隔离）：" + ex.Message);
            }
        }

        private static void OnTabClicked(int data)
        {
            try
            {
                UIItemPicker picker = _window != null ? _window : ResolvePicker();
                if (picker == null || MTypeClick == null)
                {
                    return;
                }
                MTypeClick.Invoke(picker, new object[] { data });
            }
            catch (Exception ex)
            {
                WarnOnce("[ItemPicker] 切换 MOD 页失败：" + ex.Message);
            }
        }

        private static UIItemPicker ResolvePicker()
        {
            try
            {
                return UIRoot.instance != null && UIRoot.instance.uiGame != null
                    ? UIRoot.instance.uiGame.itemPicker
                    : null;
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ patches

        [HarmonyPatch(typeof(UIItemPicker), "RefreshIcons")]
        internal static class RefreshIconsPatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIItemPicker __instance)
            {
                try
                {
                    EnsureTabs(__instance);
                    int type = RefCurrentType(__instance);
                    if (type != PageMod)
                    {
                        return;
                    }
                    Fill(__instance);
                }
                catch (Exception ex)
                {
                    WarnOnce("[ItemPicker] RefreshIcons 补页失败（回退原版）：" + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(UIItemPicker), "OnTypeButtonClick")]
        internal static class TypeButtonClickPatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIItemPicker __instance, int __0)
            {
                try
                {
                    if (_tabMod == null)
                    {
                        return;
                    }
                    _tabMod.highlighted = __0 == PageMod;
                }
                catch
                {
                }
            }
        }

        // ------------------------------------------------------------------ fill

        private static void Fill(UIItemPicker picker)
        {
            uint[] indexArray = RefIndexArray(picker);
            ItemProto[] protoArray = RefProtoArray(picker);
            if (indexArray == null || protoArray == null)
            {
                WarnOnce("[ItemPicker] indexArray/protoArray 字段名不符，MOD 页停用。");
                return;
            }
            Array.Clear(indexArray, 0, indexArray.Length);
            Array.Clear(protoArray, 0, protoArray.Length);

            List<ItemProto> items = CollectModItems();
            IconSet iconSet = GameMain.iconSet;
            int n = Math.Min(items.Count, Math.Min(indexArray.Length, Math.Min(protoArray.Length, CellCount)));
            for (int i = 0; i < n; i++)
            {
                ItemProto item = items[i];
                indexArray[i] = ResolveIcon(item, iconSet);
                protoArray[i] = item;
            }
        }

        private static uint ResolveIcon(ItemProto item, IconSet iconSet)
        {
            try
            {
                if (iconSet != null && iconSet.itemIconIndex != null
                    && item.ID >= 0 && item.ID < iconSet.itemIconIndex.Length)
                {
                    return iconSet.itemIconIndex[item.ID];
                }
            }
            catch
            {
            }
            return 0u;
        }

        private static List<ItemProto> CollectModItems()
        {
            List<ItemProto> list = new List<ItemProto>(96);
            ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
            if (all == null)
            {
                return list;
            }
            GameHistoryData history = GameMain.history;
            for (int i = 0; i < all.Length; i++)
            {
                ItemProto item = all[i];
                if (!IsModItem(item))
                {
                    continue;
                }
                if (item.GridIndex < 1101)
                {
                    continue;
                }
                if (!UIItemPicker.showAll && history != null && !history.ItemUnlocked(item.ID))
                {
                    continue;
                }
                list.Add(item);
            }
            list.Sort(delegate (ItemProto a, ItemProto b)
            {
                if (a.GridIndex != b.GridIndex)
                {
                    return a.GridIndex.CompareTo(b.GridIndex);
                }
                return a.ID.CompareTo(b.ID);
            });
            return list;
        }

        private static int CountModItems(bool unlockedOnly)
        {
            int n = 0;
            ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
            if (all == null)
            {
                return 0;
            }
            for (int i = 0; i < all.Length; i++)
            {
                if (IsModItem(all[i]))
                {
                    n++;
                }
            }
            return n;
        }

        private static bool IsModItem(ItemProto item)
        {
            if (item == null)
            {
                return false;
            }
            int id = item.ID;
            return (id >= 6100 && id <= 6199) || (id >= 2701 && id <= 2713);
        }

        private static void WarnOnce(string message)
        {
            if (_warned)
            {
                return;
            }
            _warned = true;
            Plugin.Log.LogWarning(message);
        }
    }
}

