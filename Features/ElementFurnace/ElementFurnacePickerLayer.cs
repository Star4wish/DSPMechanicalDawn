using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 规格 §1.4 的「两层白名单」第二层：2713 的配方选择器在显示 Type=20 专属配方之外，
    /// 还要能看到「全部已解锁的 Smelt 配方」（玻璃/钢材等原版冶炼配方）。
    ///
    /// 实现方式（最小侵入）：
    /// - 原版 `UIRecipePicker.RefreshIcons()` 的过滤是 `(filter != None && filter != proto.Type) ⇒ 跳过`，
    ///   所以 filter=20 时只会显示 Type=20 的条目；
    /// - 我们用 postfix 在**同一页的空槽**里补入 Type=Smelt 且已解锁的配方
    ///   （不覆盖任何已有槽位 ⇒ 专属配方永远优先占住自己的格子）；
    /// - postfix 在 `RefreshIcons` 返回后、`_OnOpen` 里的 `SetBufferData()` 之前执行，
    ///   所以补进去的图标会被正常上传到 GPU 缓冲，鼠标点击/悬浮都走原版逻辑。
    ///
    /// 只对 2713 生效：`filter == 20` 这个条件只有 2713 会命中（普通电弧熔炉 filter=Smelt，装配器 filter=Assemble）。
    /// 任何异常都被 try/catch 吞掉，最坏情况只是「不显示 Smelt 层」，不影响 Type=20 的 MVP 行为。
    /// </summary>
    internal static class ElementFurnacePickerLayer
    {
        private static readonly FieldInfo FilterField = AccessTools.Field(typeof(UIRecipePicker), "filter");
        private static readonly FieldInfo CurrentTypeField = AccessTools.Field(typeof(UIRecipePicker), "currentType");
        private static readonly FieldInfo IndexArrayField = AccessTools.Field(typeof(UIRecipePicker), "indexArray");
        private static readonly FieldInfo ProtoArrayField = AccessTools.Field(typeof(UIRecipePicker), "protoArray");

        private static bool _warnedMissingFields;
        private static bool _warnedMissingIcon;
        private static bool _loggedInjected;

        internal static void InjectSmeltRecipes(UIRecipePicker picker)
        {
            if (picker == null || !ElementFurnaceConfig.Enabled)
            {
                return;
            }
            if (FilterField == null || CurrentTypeField == null || IndexArrayField == null || ProtoArrayField == null)
            {
                if (!_warnedMissingFields)
                {
                    _warnedMissingFields = true;
                    Plugin.Log.LogWarning("[元素熔炉] UIRecipePicker 的私有字段名与预期不符（游戏版本变更？），Smelt 层跳过。");
                }
                return;
            }

            object filterValue = FilterField.GetValue(picker);
            if (!(filterValue is ERecipeType) || (byte)(ERecipeType)filterValue != ElementFurnaceConsts.CustomRecipeType)
            {
                return; // 不是 2713 的选择器（普通熔炉/装配器/物品选择器），完全不动。
            }

            // 确认是 2713 的选择器后，做一次星球级只读观测（每星球一次；与「是否补 Smelt 层」开关无关）。
            if (GameMain.data != null && GameMain.data.localPlanet != null)
            {
                ElementFurnacePlanetWide.NotifyFurnaceWindowOpened(GameMain.data.localPlanet.id);
            }

            if (!ElementFurnaceConfig.ShowSmeltRecipes)
            {
                return;
            }

            int currentType = 1;
            object pageValue = CurrentTypeField.GetValue(picker);
            if (pageValue is int)
            {
                currentType = (int)pageValue;
            }
            if (currentType <= 0)
            {
                currentType = 1;
            }

            uint[] indexArray = IndexArrayField.GetValue(picker) as uint[];
            RecipeProto[] protoArray = ProtoArrayField.GetValue(picker) as RecipeProto[];
            if (indexArray == null || protoArray == null)
            {
                return;
            }

            GameHistoryData history = GameMain.history;
            IconSet iconSet = GameMain.iconSet;
            if (history == null || iconSet == null || iconSet.recipeIconIndex == null)
            {
                return;
            }
            uint[] icons = iconSet.recipeIconIndex;
            if (LDB.recipes == null || LDB.recipes.dataArray == null)
            {
                return;
            }

            int injected = 0;
            RecipeProto[] dataArray = LDB.recipes.dataArray;
            for (int i = 0; i < dataArray.Length; i++)
            {
                RecipeProto proto = dataArray[i];
                if (proto == null || (byte)proto.Type != ElementFurnaceConsts.SmeltRecipeType)
                {
                    continue;
                }
                int gridIndex = proto.GridIndex;
                if (gridIndex < 1101 || !history.RecipeUnlocked(proto.ID))
                {
                    continue;
                }
                int page = gridIndex / 1000;
                if (page != currentType)
                {
                    continue;
                }
                int row = (gridIndex - page * 1000) / 100 - 1;
                int col = gridIndex % 100 - 1;
                if (row < 0 || col < 0 || row >= 8 || col >= 14)
                {
                    continue;
                }
                int slot = row * 14 + col;
                if (slot < 0 || slot >= protoArray.Length || slot >= indexArray.Length)
                {
                    continue;
                }
                if (protoArray[slot] != null)
                {
                    continue; // 不覆盖已填槽位（专属 Type=20 优先）
                }
                if (proto.ID < 0 || proto.ID >= icons.Length)
                {
                    if (!_warnedMissingIcon)
                    {
                        _warnedMissingIcon = true;
                        Plugin.Log.LogWarning(string.Format(
                            "[元素熔炉] 配方 {0} 的图标索引越界（recipeIconIndex.Length={1}），Smelt 层只显示有图标的配方。",
                            proto.ID, icons.Length));
                    }
                    continue;
                }
                indexArray[slot] = icons[proto.ID];
                protoArray[slot] = proto;
                injected++;
            }

            if (injected > 0 && !_loggedInjected)
            {
                _loggedInjected = true;
                Plugin.Log.LogInfo(string.Format(
                    "[元素熔炉] 2713 配方选择器第 {0} 页补入 {1} 条 Smelt 配方（规格 §1.4 两层白名单的冶炼层）。",
                    currentType, injected));
            }
        }

        [HarmonyPatch(typeof(UIRecipePicker), "RefreshIcons")]
        internal static class RefreshIconsPatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIRecipePicker __instance)
            {
                try
                {
                    InjectSmeltRecipes(__instance);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError("[元素熔炉] RefreshIcons 补 Smelt 层异常（已隔离）：" + e);
                }
            }
        }
    }
}
