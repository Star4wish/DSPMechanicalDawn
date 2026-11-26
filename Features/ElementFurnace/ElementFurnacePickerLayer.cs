using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 规格 §10.4 的两层白名单 + §10.6 的两页 UI。
    ///
    /// v1.11-2713 重写（2026-11-10）——把「页①Smelt 层」做成**纯原版行为**，把「页②14 条专属」做成后置补位：
    ///
    /// 1. 打开 2713 的配方选择器时（`UIRecipePicker.Popup(..., ERecipeType)` 的 filter 恰好等于 20，
    ///    这是 2713 的 prefabDesc.assemblerRecipeType，只有本机器命中），前缀把 filter **改写为 Smelt**
    ///    再交给原版打开 ⇒ 第 1 页由原版按 `filter == proto.Type` 原生填充全部已解锁 Smelt 配方。
    ///    **这条链路（= 遗迹在白糖之前能开工的唯一前提，§10.4）不再依赖本层的任何反射私有字段。**
    /// 2. 14 条专属（Type=20）由数据层把 GridIndex 放到 2xxx（页②，见 IMPLEMENTATION-20261110.md 的
    ///    「需要 Lead 改的数据」），本层在 `RefreshIcons` 后置把第 2 页的空槽补上，
    ///    所以「切到第 2 页 → 只有 14 条专属」；切页会经 `OnTypeButtonClick(int)` 重新 `RefreshIcons`，
    ///    本层用该前缀捕获页号，不读 `currentType` 字段名。
    /// 3. 兼容兜底：若数据层还没把专属挪到 2xxx（当前 14 条仍在 1xxx），第 1 页会「空槽补专属」，
    ///    避免专属配方彻底消失；日志会明确提示需要改数据。
    ///
    /// 反射加固（审计报告 §3 P0-3 第 4 条）：
    /// - `indexArray` / `protoArray` 按**字段类型**（uint[] / RecipeProto[]）查找，字段改名不再失效；
    /// - `filter` 只用于诊断（页号/过滤器值由补丁实参捕获），`currentType` 只作为页号的兜底；
    /// - 图标按 `iconSet.recipeIconIndex[配方ID]` 取；46xxx 配方 ID 越界时退回「产物物品图标」，
    ///   再不行才跳过 —— 原版这里会直接 IndexOutOfRangeException（毁掉整个选配器）。
    /// - 任何一环缺失/异常都只降级（不补页② 或不补 Smelt 层），绝不影响选择器打开与游戏主循环。
    /// </summary>
    internal static class ElementFurnacePickerLayer
    {
        private static readonly FieldInfo IndexArrayField = ResolveField("indexArray", typeof(uint[]));
        private static readonly FieldInfo ProtoArrayField = ResolveField("protoArray", typeof(RecipeProto[]));
        private static readonly FieldInfo CurrentTypeField = ResolveField("currentType", typeof(int));
        private static readonly FieldInfo FilterField = ResolveField("filter", typeof(ERecipeType));

        private static bool _furnacePickerActive;
        private static bool _smeltFilterRewritten;
        private static int _currentPage;
        private static bool _warnedMissingFields;
        private static bool _warnedMissingIcon;
        private static bool _loggedFilter;
        private static bool _loggedPage1;
        private static bool _loggedPage2;

        /// <summary>字段解析：先按名字找（快），名字不符时按**字段类型**做唯一匹配（抗改名）。</summary>
        private static FieldInfo ResolveField(string expectedName, Type expectedType)
        {
            try
            {
                FieldInfo byName = AccessTools.Field(typeof(UIRecipePicker), expectedName);
                if (byName != null && byName.FieldType == expectedType)
                {
                    return byName;
                }
                FieldInfo[] all = typeof(UIRecipePicker).GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                FieldInfo unique = null;
                int matches = 0;
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].FieldType == expectedType)
                    {
                        unique = all[i];
                        matches++;
                    }
                }
                if (matches == 1)
                {
                    return unique;
                }
                return byName;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>2713 的选择器正在打开（供选择器 UI 层判断是否需要保留「页①Smelt / 页②专属」两页语义）。〔0.4.0〕</summary>
        internal static bool FurnacePickerActive
        {
            get { return _furnacePickerActive; }
        }

        /// <summary>当前页号（1/2；0=未捕获），供 UI 层协调分页。〔0.4.0〕</summary>
        internal static int CurrentPage
        {
            get { return _currentPage; }
        }

        // ---------------------------------------------------------------- 补丁入口

        /// <summary>2713 的选择器正在打开。<paramref name="smeltRewritten"/> = filter 已被改写成 Smelt。</summary>
        internal static void OnFurnacePickerOpening(bool smeltRewritten)
        {
            _furnacePickerActive = true;
            _smeltFilterRewritten = smeltRewritten;
            _currentPage = 0;
        }

        /// <summary>其它机器/其它用途的选择器正在打开：清干净状态，本层完全不介入。</summary>
        internal static void OnOtherPickerOpening()
        {
            _furnacePickerActive = false;
            _smeltFilterRewritten = false;
            _currentPage = 0;
        }

        /// <summary>`UIRecipePicker.OnTypeButtonClick(int type)` 前缀：捕获当前页号（1/2）。</summary>
        internal static void OnPageChanged(int type)
        {
            if (!_furnacePickerActive)
            {
                return;
            }
            if (type == 1 || type == 2)
            {
                _currentPage = type;
            }
        }

        /// <summary>`UIRecipePicker.RefreshIcons` 后置：只处理 2713 的选择器。</summary>
        internal static void AfterRefreshIcons(UIRecipePicker picker)
        {
            if (picker == null || !_furnacePickerActive || !ElementFurnaceConfig.Enabled)
            {
                return;
            }

            // 星球级只读观测（每星球一次；与「是否补专属页」无关，语义未改动）。
            NotifyPlanetWide();

            // 一次性诊断：按字段类型读原版 picker 的 filter（字段改名也能读到），
            // 证明页①确实是「原版等值过滤」在跑，而不是被我们的补丁伪造出来的。
            if (!_loggedFilter && FilterField != null)
            {
                _loggedFilter = true;
                object filterValue = null;
                try
                {
                    filterValue = FilterField.GetValue(picker);
                }
                catch
                {
                    // 读不到就算了（诊断代码，不影响补页）。
                }
                if (filterValue is ERecipeType)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[元素熔炉] 2713 配方选择器实测 filter={0}（{1}）——页①由原版按 proto.Type 等值过滤原生填充。",
                        (byte)(ERecipeType)filterValue,
                        _smeltFilterRewritten ? "由 20 改写成 Smelt" : "ShowSmeltRecipes=false，仅专属层"));
                }
            }

            if (!_smeltFilterRewritten)
            {
                // ShowSmeltRecipes=false 时保持 filter=20：原版原生显示 Type=20 专属（数据层已放在 2xxx），不需要补页。
                return;
            }

            RecipeProto[] protoArray = ProtoArrayField == null ? null : ProtoArrayField.GetValue(picker) as RecipeProto[];
            uint[] indexArray = IndexArrayField == null ? null : IndexArrayField.GetValue(picker) as uint[];
            if (protoArray == null || indexArray == null)
            {
                if (!_warnedMissingFields)
                {
                    _warnedMissingFields = true;
                    Plugin.Log.LogWarning("[元素熔炉] UIRecipePicker 的 indexArray/protoArray 找不到（游戏版本变更？），" +
                        "页②专属层跳过；页①Smelt 层不受影响（走原版 filter=Smelt）。");
                }
                return;
            }

            GameHistoryData history = GameMain.history;
            IconSet iconSet = GameMain.iconSet;
            if (history == null || iconSet == null || LDB.recipes == null || LDB.recipes.dataArray == null)
            {
                return;
            }
            RecipeProto[] dataArray = LDB.recipes.dataArray;

            int page = ResolvePage(picker);
            if (page <= 0)
            {
                return;
            }

            // 〔0.4.0〕数据层把所有 MOD 配方移出原版 1/2 页（Type=1/20 → GridIndex 3xxx），
            // 原版引擎不再按 GridIndex 往这两页填 MOD 配方；因此两页都改为本层「按类型收集 + 填空槽」：
            //   页① = 全部 Type=Smelt 的已解锁配方（含原版 6 条与本 MOD 冶炼配方）
            //   页② = 14 条 Type=20 元素熔炉专属（1976 解锁后可见）
            // 排序按 (GridIndex, ID) 稳定，填格只找空槽、不覆盖原版已填内容（原版 Smelt 6 条仍在 1xxx 页①原槽）。
            if (page == 1)
            {
                int filled = FillPageByType(dataArray, 1, ElementFurnaceConsts.SmeltRecipeType,
                    protoArray, indexArray, iconSet, history);
                if (!_loggedPage1)
                {
                    _loggedPage1 = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[元素熔炉] 2713 选择器页①（Smelt 层）：补入 {0} 条（原版已填的配方保留原槽；遗迹开局即可选用）。", filled));
                }
                return;
            }

            if (page == ElementFurnaceConsts.ExclusiveRecipePage)
            {
                int injected = FillPageByType(dataArray, page, ElementFurnaceConsts.CustomRecipeType,
                    protoArray, indexArray, iconSet, history);
                if (!_loggedPage2 && injected > 0)
                {
                    _loggedPage2 = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[元素熔炉] 2713 配方选择器第 2 页补入 {0} 条 Type={1} 专属配方（页②只剩专属层，设计 §8.1）。",
                        injected, ElementFurnaceConsts.CustomRecipeType));
                }
            }
        }

        /// <summary>
        /// 〔0.4.0〕把指定 Type 的已解锁配方填进当前页的空槽（按 GridIndex/ID 排序、去重、不覆盖已有格）。
        /// 用于数据层把 MOD 配方统一挪到 3xxx/4xxx 之后的两页填充。
        /// </summary>
        private static int FillPageByType(RecipeProto[] dataArray, int page, byte recipeType,
            RecipeProto[] protoArray, uint[] indexArray, IconSet iconSet, GameHistoryData history)
        {
            try
            {
                List<RecipeProto> candidates = new List<RecipeProto>(128);
                HashSet<int> alreadyOnPage = new HashSet<int>();
                for (int i = 0; i < protoArray.Length; i++)
                {
                    if (protoArray[i] != null)
                    {
                        alreadyOnPage.Add(protoArray[i].ID);
                    }
                }
                for (int i = 0; i < dataArray.Length; i++)
                {
                    RecipeProto proto = dataArray[i];
                    if (proto == null || (byte)proto.Type != recipeType)
                    {
                        continue;
                    }
                    if (proto.GridIndex < 1101 || !history.RecipeUnlocked(proto.ID))
                    {
                        continue;
                    }
                    if (alreadyOnPage.Contains(proto.ID))
                    {
                        continue;
                    }
                    candidates.Add(proto);
                }
                candidates.Sort(delegate (RecipeProto a, RecipeProto b)
                {
                    int c = a.GridIndex.CompareTo(b.GridIndex);
                    return c != 0 ? c : a.ID.CompareTo(b.ID);
                });

                int filled = 0;
                int slot = 0;
                for (int i = 0; i < candidates.Count; i++)
                {
                    while (slot < protoArray.Length && protoArray[slot] != null)
                    {
                        slot++;
                    }
                    if (slot >= protoArray.Length || slot >= indexArray.Length)
                    {
                        Plugin.Log.LogWarning(string.Format(
                            "[元素熔炉] 页{0} 单页 112 格已满：Type={1} 配方还有 {2} 条未能显示（需要翻页）。",
                            page, recipeType, candidates.Count - i));
                        break;
                    }
                    RecipeProto proto = candidates[i];
                    indexArray[slot] = ResolveIcon(proto, iconSet);
                    protoArray[slot] = proto;
                    slot++;
                    filled++;
                }
                return filled;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[元素熔炉] 填页失败（已隔离，保留原版内容）：" + e.Message);
                return 0;
            }
        }

        // ---------------------------------------------------------------- 内部实现

        private static void NotifyPlanetWide()
        {
            try
            {
                if (!ElementFurnaceConfig.PlanetWideDiagnostics)
                {
                    return;
                }
                if (GameMain.data != null && GameMain.data.localPlanet != null)
                {
                    ElementFurnacePlanetWide.NotifyFurnaceWindowOpened(GameMain.data.localPlanet.id);
                }
            }
            catch
            {
                // 只读观测失败不影响任何玩法逻辑。
            }
        }

        /// <summary>页号：优先用 OnTypeButtonClick 实参捕获的值，其次读 currentType 字段（兜底，可能被改名）。</summary>
        private static int ResolvePage(UIRecipePicker picker)
        {
            if (_currentPage == 1 || _currentPage == 2)
            {
                return _currentPage;
            }
            if (CurrentTypeField != null)
            {
                object value = CurrentTypeField.GetValue(picker);
                if (value is int)
                {
                    int page = (int)value;
                    if (page == 1 || page == 2)
                    {
                        return page;
                    }
                }
            }
            return 0;
        }

        /// <summary>
        /// 图标三级兜底：
        /// 1. `iconSet.recipeIconIndex[配方ID]`（原版做法；46xxx 配方 ID 在 uint[12000] 里越界，越界就退②）；
        /// 2. 产物物品图标 `iconSet.itemIconIndex[Results[0]]`（冶炼类配方的配方图标本来就等于产物图标）；
        /// 3. 0（空图标——仍然可悬停/可点击，不会崩）。
        /// </summary>
        private static uint ResolveIcon(RecipeProto proto, IconSet iconSet)
        {
            try
            {
                uint[] recipeIcons = iconSet.recipeIconIndex;
                if (recipeIcons != null && proto.ID >= 0 && proto.ID < recipeIcons.Length && recipeIcons[proto.ID] != 0u)
                {
                    return recipeIcons[proto.ID];
                }
                int[] results = proto.Results;
                if (results != null && results.Length > 0)
                {
                    uint[] itemIcons = iconSet.itemIconIndex;
                    int itemId = results[0];
                    if (itemIcons != null && itemId >= 0 && itemId < itemIcons.Length && itemIcons[itemId] != 0u)
                    {
                        if (!_warnedMissingIcon)
                        {
                            _warnedMissingIcon = true;
                            Plugin.Log.LogWarning(string.Format(
                                "[元素熔炉] 配方 {0} 的 recipeIconIndex 越界（长度 {1}），已退回产物 {2} 的物品图标。",
                                proto.ID, recipeIcons == null ? 0 : recipeIcons.Length, itemId));
                        }
                        return itemIcons[itemId];
                    }
                }
                if (!_warnedMissingIcon)
                {
                    _warnedMissingIcon = true;
                    Plugin.Log.LogWarning("[元素熔炉] 专属配方图标全部兜底失败，使用空图标（不影响悬停/点击/生产）。");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug("[元素熔炉] 解析配方图标异常（已隔离）：" + e.Message);
            }
            return 0u;
        }

        // ---------------------------------------------------------------- Harmony 补丁

        /// <summary>
        /// 页签切换：`OnTypeButtonClick(int type)` 里先 `currentType = type` 再 `RefreshIcons()`，
        /// 所以在前缀里捕获实参，`RefreshIcons` 后置补丁就能拿到正确页号（不读 currentType 字段名）。
        /// </summary>
        [HarmonyPatch(typeof(UIRecipePicker), "OnTypeButtonClick")]
        internal static class TypeButtonClickPatch
        {
            [HarmonyPrefix]
            private static void Prefix(int type)
            {
                try
                {
                    OnPageChanged(type);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogDebug("[元素熔炉] OnTypeButtonClick 前缀异常（已隔离）：" + e.Message);
                }
            }
        }

        /// <summary>`RefreshIcons` 后置：补页②专属（第 1 页由原版按 Smelt 过滤器原生填充）。</summary>
        [HarmonyPatch(typeof(UIRecipePicker), "RefreshIcons")]
        internal static class RefreshIconsPatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIRecipePicker __instance)
            {
                try
                {
                    AfterRefreshIcons(__instance);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError("[元素熔炉] RefreshIcons 后置补专属层异常（已隔离）：" + e);
                }
            }
        }

        /// <summary>
        /// 双参 `Popup`（filter = None，见原版 L434950）会把状态清干净：本层完全不介入。
        /// 放在这里而不是 ElementFurnacePatches，便于「状态归属」集中管理。
        /// </summary>
        [HarmonyPatch(typeof(UIRecipePicker), "Popup", new Type[] { typeof(UnityEngine.Vector2), typeof(Action<RecipeProto>) })]
        internal static class PopupWithoutFilterPatch
        {
            [HarmonyPrefix]
            private static void Prefix()
            {
                try
                {
                    OnOtherPickerOpening();
                }
                catch
                {
                    // 状态清理失败不影响原版行为。
                }
            }
        }
    }
}
