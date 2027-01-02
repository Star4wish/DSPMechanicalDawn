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
    /// 法 "Aube Mécanique"，另有 de/es/ja/ko/ru），该页把 MOD 物品（6100–6299 材料 + 6011 化工矩阵）
    /// 按 (GridIndex, ID) 顺序铺满 14×8；原版两页完全不动。8 座 MOD 建筑已迁到原版 [建筑] 页
    /// TabSlot.Vanilla(2)，不再属于本页。任何异常只降级为「没有 MOD 页」。
    /// </summary>
    internal static class ItemPickerPageUi
    {
        internal const int Cols = 14;
        internal const int Rows = 8;
        internal const int CellCount = Cols * Rows;

        /// <summary>DSPCore 分配给机械黎明筛选器页签的运行期 TabSlot（由 TabRegistry 统一分配，不再硬编码）。</summary>
        internal static int PageMod
        {
            get
            {
                int slot = RecipeTabsFeature.ItemPickerTab.Value;
                return slot > 0 ? slot : 9;
            }
        }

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
            if (page != PageMod && page != 9)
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
            if (page == PageMod || page == 9)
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
                    DspCoreTabPolicy.ShowOnly(_window, RecipeTabsFeature.TabIdItemPicker);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[EditorTabs] 筛选器页签重刷失败：" + ex.Message);
            }
        }

        private static void EnsureTabs(UIItemPicker picker)
        {
            if (picker == null || !RecipeTabsFeature.Enabled)
            {
                return;
            }
            if (_window == picker && _tabMod != null)
            {
                DspCoreTabPolicy.ShowOnly(picker, RecipeTabsFeature.TabIdItemPicker);
                return;
            }
            try
            {
                if (!RecipeTabsFeature.TabsRegistered)
                {
                    WarnOnce("[ItemPicker] DSPCore TabRegistry 尚未注册页签。");
                    return;
                }
                // 按钮由 DSPCore.TabRuntime.AttachToItemPicker 创建（名称 dspcore-tab-<id>、标题/图标/点击均在 DSPCore）。
                UIButton button = DspCoreTabPolicy.Find(picker, RecipeTabsFeature.TabIdItemPicker);
                if (button == null)
                {
                    WarnOnce("[ItemPicker] 未找到 DSPCore 创建的页签按钮（slot=" + PageMod + "；按钮=" + DspCoreTabPolicy.DumpButtons(picker) + "）。");
                    return;
                }
                _tabMod = button;
                _window = picker;
                // DSPCore 全局页签会投射到多个窗口；筛选器只保留「机械黎明」，隐藏熔炼/化工。
                DspCoreTabPolicy.ShowOnly(picker, RecipeTabsFeature.TabIdItemPicker);
                Plugin.Log.LogInfo("[ItemPicker] 已绑定 DSPCore RegisterTab 返回 TabSlot「" + RecipeTabsFeature.TabIdItemPicker + "」=slot " + PageMod
                                   + "，筛选界面可看到 " + CountModItems(false) + " 件 MOD 物品；按钮=" + DspCoreTabPolicy.DumpButtons(picker));
            }
            catch (Exception ex)
            {
                WarnOnce("[ItemPicker] 绑定 DSPCore 页签失败（已隔离）：" + ex.Message);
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
            int placed = 0;
            for (int i = 0; i < items.Count; i++)
            {
                ItemProto item = items[i];
                if (item == null || item.GridIndex < 1101 || item.GridIndex / 1000 != PageMod) continue;
                int rem = item.GridIndex % 1000;
                int row = rem / 100 - 1;
                int col = rem % 100 - 1;
                if (row < 0 || row >= Rows || col < 0 || col >= Cols) continue;
                int slot = row * Cols + col;
                if (slot >= indexArray.Length || slot >= protoArray.Length || protoArray[slot] != null) continue;
                indexArray[slot] = ResolveIcon(item, iconSet);
                protoArray[slot] = item;
                placed++;
            }
            if (placed != items.Count)
            {
                WarnOnce("[ItemPicker] TabSlot=" + PageMod + " 落格数量不符：可显示 " + items.Count + " / 实际 " + placed + "（不压缩重排，需检查 GridIndex）。");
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
                // 只收最终归入 ItemPickerTab 槽位的物品；不再按 ID 段硬塞到连续位置。
                if (item.GridIndex < 1101 || item.GridIndex / 1000 != PageMod)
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
            // 只认材料/化工矩阵：6011 化工矩阵 + 6100..6299（81 种材料）。
            // 2705..2716 的 8 座 MOD 建筑已迁到原版 [建筑] 页 Vanilla(2)，不在这里统计。
            bool ownId = id == 6011 || (id >= 6100 && id <= 6299);
            return ownId;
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
