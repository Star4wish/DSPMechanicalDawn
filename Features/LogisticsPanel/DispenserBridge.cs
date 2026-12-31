using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using DSPMechDawn.Features.MassDriver;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.LogisticsPanel
{
    /// <summary>
    /// 〔0.6.0 / #6〕质量驱动器 → 原版「物流配送器」条目的桥接层。
    ///
    /// 复用原版 `UIControlPanelDispenserEntry`（配送器条目预制体）：
    ///  - 注入：`UIControlPanelWindow.DetermineFilterResults` 后置，在配送器分页把每台 2706 作为
    ///    `ControlPanelTarget(entryType=Dispenser, objId=entityId, astroId=planetId)` 追加进结果
    ///    （调用私有 `AddFilterResult(ref target, visible:true)`）；
    ///  - 显示：对「我们的条目」拦截 `OnSetTarget/_OnUpdate/isTargetDataValid/OnUnsetTarget`，
    ///    名称=「质量驱动器 #实体」、目标塔=`dispenserIdText`、**物品格（transitItemImage/Text）= 当前货物图标/数量**；
    ///  - 点击：拦截 `OnSelectButtonClick`（以及配送器条目的 view/fill 按钮），直接定位驱动器，不进入原版
    ///    dispenser inspector（2706 没有 DispenserComponent，原版路径会 NPE）；
    ///  - 数据：只读 `MassDriverQuery`，不改 MassDriver。
    /// </summary>
    internal static class DispenserBridge
    {
        private const int DriverItemId = 2706;

        private static readonly Dictionary<long, MassDriverInfo> Targets = new Dictionary<long, MassDriverInfo>();
        private static readonly List<UIControlPanelDispenserEntry> LiveEntries = new List<UIControlPanelDispenserEntry>();
        private static MethodInfo _addFilterResult;
        private static FieldInfo _resultsField;
        private static FieldInfo _resultPositionsField;
        private static FieldInfo _resultEntriesField;
        private static FieldInfo _prefabHeightsField;
        private static FieldInfo _needVisibleField;
        private static Sprite _origCourierSprite;
        private static Color _origCourierIconColor;
        private static Color _origCourierTextColor;
        private static Color _origIdTextColor;
        private static Material _origCourierMaterial;
        private static UIButton.Transition[] _origCourierTransitions;
        private static bool _origSaved;

        private static long KeyOf(int planetId, int entityId)
        {
            return ((long)planetId << 32) | (uint)entityId;
        }

        // ------------------------------------------------------------------ 注入

        /// <summary>`DetermineFilterResults` 后置：仅配送器分页注入，其它分页完全不动。</summary>
        internal static void InjectDriverEntries(UIControlPanelWindow window)
        {
            try
            {
                if (window == null || GameMain.data == null)
                {
                    return;
                }
                ControlPanelFilter filter = window.filter;
                if ((filter.typeFilter & ControlPanelFilter.EEntryFilter.Dispenser) == 0)
                {
                    return;
                }
                if (_addFilterResult == null)
                {
                    _addFilterResult = AccessTools.Method(typeof(UIControlPanelWindow), "AddFilterResult");
                    if (_addFilterResult == null)
                    {
                        Plugin.Log.LogWarning("[物流面板] 找不到 UIControlPanelWindow.AddFilterResult，质量驱动器条目未注入（原版面板不受影响）。");
                        return;
                    }
                }

                if (_resultsField == null) _resultsField = AccessTools.Field(typeof(UIControlPanelWindow), "results");
                if (_resultPositionsField == null) _resultPositionsField = AccessTools.Field(typeof(UIControlPanelWindow), "resultPositions");
                if (_resultEntriesField == null) _resultEntriesField = AccessTools.Field(typeof(UIControlPanelWindow), "resultEntries");
                if (_prefabHeightsField == null) _prefabHeightsField = AccessTools.Field(typeof(UIControlPanelWindow), "objectEntryPrefabHeights");
                if (_needVisibleField == null) _needVisibleField = AccessTools.Field(typeof(UIControlPanelWindow), "needDetermineEntryVisible");

                List<ControlPanelTarget> results = _resultsField != null ? _resultsField.GetValue(window) as List<ControlPanelTarget> : null;
                List<int> resultPositions = _resultPositionsField != null ? _resultPositionsField.GetValue(window) as List<int> : null;
                List<UIControlPanelObjectEntry> resultEntries = _resultEntriesField != null ? _resultEntriesField.GetValue(window) as List<UIControlPanelObjectEntry> : null;
                int[] prefabHeights = _prefabHeightsField != null ? _prefabHeightsField.GetValue(window) as int[] : null;

                Targets.Clear();
                LiveEntries.Clear();
                List<MassDriverInfo> drivers = MassDriverQuery.CollectAll(true);
                if (drivers.Count == 0)
                {
                    return;
                }

                int localPlanetAstroId = GameMain.localPlanet != null ? GameMain.localPlanet.astroId : 0;
                int localStarAstroId = GameMain.localStar != null ? GameMain.localStar.astroId : 0;
                int netItemId = MassDriverConsts.BrakeNetItemId;
                bool hasItemFilter = filter.hasItemFilter;
                bool hasSearch = !string.IsNullOrWhiteSpace(filter.searchFilter);
                int searchNum = 0;
                bool searchIsNum = hasSearch && int.TryParse(filter.searchFilter, out searchNum);

                // 先按所属星球 astroId 分组并执行完整筛选（星球/星系/物品/搜索）
                Dictionary<int, List<MassDriverInfo>> byAstro = new Dictionary<int, List<MassDriverInfo>>();
                List<int> astroOrder = new List<int>();
                int injected = 0;
                for (int i = 0; i < drivers.Count; i++)
                {
                    MassDriverInfo info = drivers[i];
                    if (info.EntityId <= 0 || info.PlanetId <= 0 || !IsDriverEntityValid(info.PlanetId, info.EntityId))
                    {
                        continue;
                    }
                    PlanetData planet = GameMain.data.galaxy != null ? GameMain.data.galaxy.PlanetById(info.PlanetId) : null;
                    if (planet == null)
                    {
                        continue;
                    }
                    int astroId = planet.astroId;
                    int starAstroId = planet.star != null ? planet.star.astroId : 0;

                    // 1) 星球/星系筛选（严格对齐 GameFull.cs:490174）
                    if (filter.astroFilter != -1
                        && (filter.astroFilter != 0 || (astroId != localPlanetAstroId && (localPlanetAstroId != 0 || starAstroId != localStarAstroId)))
                        && filter.astroFilter != astroId
                        && filter.astroFilter != starAstroId)
                    {
                        continue;
                    }
                    // 2) 物品筛选（匹配货舱物品或减速网 6188）
                    if (hasItemFilter)
                    {
                        bool matchCargo = info.CargoItemId > 0 && filter.ItemFilterPass(info.CargoItemId);
                        bool matchNet = netItemId > 0 && filter.ItemFilterPass(netItemId);
                        if (!matchCargo && !matchNet)
                        {
                            continue;
                        }
                    }
                    // 3) 搜索筛选（实体 ID / 自定义名 / 星球名 / 目标塔名）
                    if (hasSearch)
                    {
                        bool hit = searchIsNum && info.EntityId == searchNum;
                        if (!hit && !string.IsNullOrEmpty(info.PlanetName)
                            && info.PlanetName.IndexOf(filter.searchFilter, StringComparison.OrdinalIgnoreCase) >= 0) hit = true;
                        if (!hit && !string.IsNullOrEmpty(info.TargetStationName)
                            && info.TargetStationName.IndexOf(filter.searchFilter, StringComparison.OrdinalIgnoreCase) >= 0) hit = true;
                        if (!hit && planet.factory != null)
                        {
                            string custom = planet.factory.ReadExtraInfoOnEntity(info.EntityId);
                            if (!string.IsNullOrEmpty(custom)
                                && custom.IndexOf(filter.searchFilter, StringComparison.OrdinalIgnoreCase) >= 0) hit = true;
                        }
                        if (!hit)
                        {
                            continue;
                        }
                    }

                    List<MassDriverInfo> bucket;
                    if (!byAstro.TryGetValue(astroId, out bucket))
                    {
                        bucket = new List<MassDriverInfo>(4);
                        byAstro[astroId] = bucket;
                        astroOrder.Add(astroId);
                    }
                    bucket.Add(info);
                    Targets[KeyOf(info.PlanetId, info.EntityId)] = info;
                    injected++;
                }

                if (injected == 0)
                {
                    return;
                }

                if (results != null && resultPositions != null && resultEntries != null && prefabHeights != null)
                {
                    // 按星球分组插入到对应星球标题段末尾（无则补建星球标题段）
                    for (int a = 0; a < astroOrder.Count; a++)
                    {
                        int astroId = astroOrder[a];
                        List<MassDriverInfo> bucket = byAstro[astroId];
                        int headerIdx = -1;
                        for (int idx = 0; idx < results.Count; idx++)
                        {
                            if (results[idx].entryType == EControlPanelEntryType.None && results[idx].astroId == astroId)
                            {
                                headerIdx = idx;
                                break;
                            }
                        }
                        if (headerIdx >= 0)
                        {
                            int insertAt = headerIdx + 1;
                            while (insertAt < results.Count && results[insertAt].entryType != EControlPanelEntryType.None)
                            {
                                insertAt++;
                            }
                            for (int b = 0; b < bucket.Count; b++)
                            {
                                MassDriverInfo info = bucket[b];
                                ControlPanelTarget target = new ControlPanelTarget(
                                    EObjectType.None, info.EntityId, astroId, EControlPanelEntryType.Dispenser);
                                results.Insert(insertAt++, target);
                            }
                        }
                        else
                        {
                            ControlPanelTarget header = new ControlPanelTarget(
                                EObjectType.None, 0, astroId, EControlPanelEntryType.None);
                            results.Add(header);
                            for (int b = 0; b < bucket.Count; b++)
                            {
                                MassDriverInfo info = bucket[b];
                                ControlPanelTarget target = new ControlPanelTarget(
                                    EObjectType.None, info.EntityId, astroId, EControlPanelEntryType.Dispenser);
                                results.Add(target);
                            }
                        }
                    }

                    // 严格按原版 AddFilterResult 口径重算 resultPositions 与 resultEntries
                    resultPositions.Clear();
                    resultPositions.Add(-4);
                    resultEntries.Clear();
                    bool currentVisible = true;
                    for (int idx = 0; idx < results.Count; idx++)
                    {
                        ControlPanelTarget t = results[idx];
                        if (t.entryType == EControlPanelEntryType.None)
                        {
                            currentVisible = window.astroExpands != null && (localPlanetAstroId == t.astroId
                                ? !window.astroExpands.Contains(0)
                                : window.astroExpands.Contains(t.astroId));
                            resultPositions.Add(resultPositions[resultPositions.Count - 1] + prefabHeights[(int)t.entryType]);
                        }
                        else
                        {
                            resultPositions.Add(resultPositions[resultPositions.Count - 1] + (currentVisible ? prefabHeights[(int)t.entryType] : 0));
                        }
                        resultEntries.Add(null);
                    }
                    if (_needVisibleField != null) _needVisibleField.SetValue(window, true);
                }
                else
                {
                    // 回退：私有字段签名改变时走原有 AddFilterResult 追加（仍保留上面筛选结果）
                    for (int a = 0; a < astroOrder.Count; a++)
                    {
                        List<MassDriverInfo> bucket = byAstro[astroOrder[a]];
                        for (int b = 0; b < bucket.Count; b++)
                        {
                            MassDriverInfo info = bucket[b];
                            ControlPanelTarget target = new ControlPanelTarget(
                                EObjectType.None, info.EntityId, astroOrder[a], EControlPanelEntryType.Dispenser);
                            object[] args = new object[] { target, true };
                            _addFilterResult.Invoke(window, args);
                        }
                    }
                }
                if (LogisticsPanelFeature.Verbose)
                {
                    Plugin.Log.LogInfo("[物流面板] 配送器分页已按星球注入质量驱动器条目 " + injected + " 条（astroFilter=" + filter.astroFilter + "）。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] 注入质量驱动器条目失败（已隔离，原版列表照常）：" + ex);
            }
        }

        private static bool IsDriverEntityValid(int planetId, int entityId)
        {
            try
            {
                PlanetData planet = GameMain.data.galaxy.PlanetById(planetId);
                if (planet == null || planet.factory == null || planet.factory.entityPool == null)
                {
                    return false;
                }
                PlanetFactory factory = planet.factory;
                if (entityId <= 0 || entityId >= factory.entityCursor)
                {
                    return false;
                }
                EntityData e = factory.entityPool[entityId];
                return e.id == entityId && e.protoId == (short)DriverItemId;
            }
            catch
            {
                return false;
            }
        }

        // ------------------------------------------------------------------ 判定与取数据

        private static bool TryGetEntryInfo(UIControlPanelDispenserEntry entry, out MassDriverInfo info)
        {
            info = default(MassDriverInfo);
            if (entry == null)
            {
                return false;
            }
            ControlPanelTarget target = entry.target;
            if (target.entryType != EControlPanelEntryType.Dispenser || target.objId <= 0)
            {
                return false;
            }
            return Targets.TryGetValue(KeyOf(target.astroId, target.objId), out info) && info.EntityId > 0;
        }

        private static bool TryGetEntityInfo(int planetId, int entityId, out MassDriverInfo info)
        {
            info = default(MassDriverInfo);
            return Targets.TryGetValue(KeyOf(planetId, entityId), out info) && info.EntityId > 0;
        }

        // ------------------------------------------------------------------ 条目显示（拦截原版 dispenser 逻辑）

        /// <summary>是「质量驱动器伪条目」→ 接管显示/点击；否则返回 false 交回原版。</summary>
        internal static bool IsOurEntry(UIControlPanelDispenserEntry entry, out MassDriverInfo info)
        {
            bool ours = TryGetEntryInfo(entry, out info);
            if (ours && !LiveEntries.Contains(entry))
            {
                LiveEntries.Add(entry);
            }
            return ours;
        }

        /// <summary>`OnSetTarget` 前缀：设置原版条目需要的字段（factory/id/图标），再交给 UpdateEntry 填内容。</summary>
        internal static bool OnSetTarget(UIControlPanelDispenserEntry entry)
        {
            MassDriverInfo info;
            if (!IsOurEntry(entry, out info))
            {
                return true;
            }
            try
            {
                PlanetData planet = GameMain.data.galaxy.PlanetById(info.PlanetId);
                entry.factory = planet != null ? planet.factory : null;
                entry.dispenser = null; // 2706 没有 DispenserComponent；我们的分支不访问它
                entry.id = info.EntityId;
                UpdateEntry(entry, info);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[物流面板] OnSetTarget 显示初始化失败：" + ex.Message);
            }
            return false;
        }

        /// <summary>`OnUnsetTarget` 前缀：清空我们设置的字段并还原被改写的复用控件外观，避免条目回收给原版配送器时残留。</summary>
        internal static bool OnUnsetTarget(UIControlPanelDispenserEntry entry)
        {
            MassDriverInfo info;
            if (!IsOurEntry(entry, out info))
            {
                return true;
            }
            LiveEntries.Remove(entry);
            try
            {
                if (_origSaved)
                {
                    if (entry.courierIconImage != null)
                    {
                        entry.courierIconImage.sprite = _origCourierSprite;
                        entry.courierIconImage.color = _origCourierIconColor;
                        entry.courierIconImage.material = _origCourierMaterial;
                    }
                    if (entry.courierCountText != null) entry.courierCountText.color = _origCourierTextColor;
                    if (entry.dispenserIdText != null) entry.dispenserIdText.color = _origIdTextColor;
                }
                if (entry.courierIconButton != null)
                {
                    if (_origCourierTransitions != null)
                    {
                        entry.courierIconButton.transitions = _origCourierTransitions;
                    }
                    entry.courierIconButton.tips.itemId = 5003;
                    entry.courierIconButton.tips.itemInc = 0;
                    entry.courierIconButton.tips.itemCount = 0;
                    entry.courierIconButton.tips.type = UIButton.ItemTipType.Other;
                }
                if (entry.mechaDeliveryImage != null) entry.mechaDeliveryImage.gameObject.SetActive(true);
                if (entry.storageDeliveryImage != null) entry.storageDeliveryImage.gameObject.SetActive(true);
                entry.dispenser = null;
                entry.factory = null;
                entry.id = 0;
            }
            catch
            {
            }
            return false;
        }

        /// <summary>`_OnUpdate` 前缀：完全接管显示（原版该函数强依赖 dispenser 组件，2706 走会 NPE）。</summary>
        internal static bool OnUpdate(UIControlPanelDispenserEntry entry)
        {
            MassDriverInfo info;
            if (!IsOurEntry(entry, out info))
            {
                return true;
            }
            try
            {
                UpdateEntry(entry, info);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[物流面板] 条目刷新失败：" + ex.Message);
            }
            return false;
        }

        /// <summary>`isTargetDataValid` 后置：我们的条目恒为有效（原版判断 dispenser.id > 0）。</summary>
        internal static bool IsTargetDataValid(UIControlPanelDispenserEntry entry, bool vanillaResult)
        {
            MassDriverInfo info;
            return IsOurEntry(entry, out info) || vanillaResult;
        }

        private static void UpdateEntry(UIControlPanelDispenserEntry entry, MassDriverInfo info)
        {
            if (!_origSaved)
            {
                _origSaved = true;
                if (entry.courierIconImage != null)
                {
                    _origCourierSprite = entry.courierIconImage.sprite;
                    _origCourierIconColor = entry.courierIconImage.color;
                    _origCourierMaterial = entry.courierIconImage.material;
                }
                if (entry.courierIconButton != null)
                {
                    _origCourierTransitions = entry.courierIconButton.transitions;
                }
                if (entry.courierCountText != null) _origCourierTextColor = entry.courierCountText.color;
                if (entry.dispenserIdText != null) _origIdTextColor = entry.dispenserIdText.color;
            }
            ItemProto driverItem = LDB.items.Select(DriverItemId);
            if (entry.dispenserIcon != null)
            {
                entry.dispenserIcon.sprite = driverItem != null ? driverItem.iconSprite : null;
            }
            if (entry.dispenserIconButton != null)
            {
                entry.dispenserIconButton.tips.itemId = DriverItemId;
                entry.dispenserIconButton.tips.itemInc = 0;
                entry.dispenserIconButton.tips.itemCount = 0;
                entry.dispenserIconButton.tips.type = UIButton.ItemTipType.Other;
            }

            if (entry.dispenserNameText != null)
            {
                string custom = null;
                if (entry.factory != null)
                {
                    try { custom = entry.factory.ReadExtraInfoOnEntity(info.EntityId); } catch { }
                }
                entry.dispenserNameText.text = !string.IsNullOrEmpty(custom)
                    ? custom
                    : (UiText.T("质量驱动器 #", "Mass Driver #") + info.EntityId);
            }
            if (entry.dispenserIdText != null)
            {
                string targetName = info.TargetStationName;
                if (string.IsNullOrEmpty(targetName))
                {
                    targetName = info.TargetStationId > 0
                        ? (UiText.T("塔#", "Stn#") + info.TargetStationId)
                        : UiText.T("自动", "Auto");
                }
                string compact = targetName;
                if (info.TargetPlanetId > 0 && info.TargetPlanetId != info.PlanetId && !string.IsNullOrEmpty(info.TargetPlanetName))
                {
                    compact = targetName + " @ " + info.TargetPlanetName;
                }
                if (compact.Length > 22)
                {
                    compact = compact.Substring(0, 21) + "…";
                }
                entry.dispenserIdText.text = "→ " + compact;
                entry.dispenserIdText.color = new Color(0.76f, 0.85f, 0.96f, 0.9f);
            }

            // 显式隐藏原版配送器残留的配送模式图标，避免左上角杂乱
            if (entry.mechaDeliveryImage != null) entry.mechaDeliveryImage.gameObject.SetActive(false);
            if (entry.mechaDeliverySupply != null) entry.mechaDeliverySupply.gameObject.SetActive(false);
            if (entry.mechaDeliveryDemand != null) entry.mechaDeliveryDemand.gameObject.SetActive(false);
            if (entry.mechaDeliverySupplyDemand != null) entry.mechaDeliverySupplyDemand.gameObject.SetActive(false);
            if (entry.storageDeliveryImage != null) entry.storageDeliveryImage.gameObject.SetActive(false);
            if (entry.storageDeliverySupply != null) entry.storageDeliverySupply.gameObject.SetActive(false);
            if (entry.storageDeliveryDemand != null) entry.storageDeliveryDemand.gameObject.SetActive(false);

            if (LogisticsPanelFeature.Verbose)
            {
                Plugin.Log.LogInfo(string.Format(
                    "[物流面板][调试] 条目文本 eid={0} name='{1}'@{2} id='{3}'@{4}",
                    info.EntityId,
                    entry.dispenserNameText != null ? entry.dispenserNameText.text : "<null>",
                    entry.dispenserNameText != null
                        ? entry.dispenserNameText.rectTransform.anchoredPosition.ToString() : "-",
                    entry.dispenserIdText != null ? entry.dispenserIdText.text : "<null>",
                    entry.dispenserIdText != null
                        ? entry.dispenserIdText.rectTransform.anchoredPosition.ToString() : "-"));
            }

            // 原版配送器的「物品格」= transitItemGroup / transitItemImage / transitItemText：
            // 这里显示质量驱动器当前货物（图标 + 数量），空货舱时整组隐藏。
            bool hasCargo = info.CargoItemId > 0;
            if (entry.transitItemGroup != null)
            {
                entry.transitItemGroup.alpha = hasCargo ? 1f : 0f;
                entry.transitItemGroup.blocksRaycasts = hasCargo;
            }
            if (hasCargo)
            {
                ItemProto cargo = LDB.items.Select(info.CargoItemId);
                if (entry.transitItemImage != null)
                {
                    entry.transitItemImage.sprite = cargo != null ? cargo.iconSprite : null;
                }
                if (entry.transitItemButton != null)
                {
                    entry.transitItemButton.tips.itemId = info.CargoItemId;
                    entry.transitItemButton.tips.itemInc = 0;
                    entry.transitItemButton.tips.itemCount = info.CargoCount;
                    entry.transitItemButton.tips.type = UIButton.ItemTipType.Item;
                }
                if (entry.transitItemText != null)
                {
                    entry.transitItemText.text = info.CargoCount.ToString();
                }
            }
            if (entry.recycleAllText != null)
            {
                entry.recycleAllText.color = Color.clear;
            }
            if (entry.warningItemCanvasGroup != null)
            {
                entry.warningItemCanvasGroup.alpha = 0f;
            }
            // 〔#12〕原配送运输机位显示货物减速网（6188）填充情况
            int netItemId = MassDriverConsts.BrakeNetItemId;
            ItemProto netProto = netItemId > 0 && LDB.items != null ? LDB.items.Select(netItemId) : null;
            if (entry.courierIconImage != null && netProto != null && netProto.iconSprite != null)
            {
                entry.courierIconImage.sprite = netProto.iconSprite;
                entry.courierIconImage.color = info.BrakeNetCount <= 0 ? new Color(1f, 0.45f, 0.45f, 1f) : Color.white;
                // 原版运输机槽位带发光 UI 材质；复用为货物减速网时改用普通物品材质，避免图标发白/发光。
                entry.courierIconImage.material = entry.transitItemImage != null ? entry.transitItemImage.material : null;
            }
            if (entry.courierIconButton != null)
            {
                // 原版按钮的过渡会改写目标 Graphic 的颜色/缩放（表现为高亮发光）；置空数组不影响点击与提示。
                entry.courierIconButton.transitions = new UIButton.Transition[0];
                entry.courierIconButton.tips.itemId = netItemId > 0 ? netItemId : 5003;
                entry.courierIconButton.tips.itemInc = 0;
                entry.courierIconButton.tips.itemCount = info.BrakeNetCount;
                entry.courierIconButton.tips.type = netItemId > 0 ? UIButton.ItemTipType.Item : UIButton.ItemTipType.Other;
            }
            if (entry.courierCountText != null)
            {
                int netMax = info.BrakeNetMax > 0 ? info.BrakeNetMax : MassDriverConsts.BrakeNetBufferMax;
                entry.courierCountText.text = info.BrakeNetCount + "/" + netMax;
                entry.courierCountText.color = info.BrakeNetCount <= 0
                    ? new Color(1f, 0.42f, 0.42f, 1f)
                    : (info.BrakeNetCount >= netMax ? new Color(0.98f, 0.86f, 0.42f, 1f) : Color.white);
            }
            if (entry.powerText != null)
            {
                entry.powerText.text = string.Empty;
            }
            if (entry.maxChargePowerValue != null)
            {
                entry.maxChargePowerValue.text = string.Empty;
            }
            if (entry.powerSignImage != null)
            {
                entry.powerSignImage.color = Color.clear;
            }
            if (entry.powerCircleBg != null)
            {
                entry.powerCircleBg.color = Color.clear;
            }
            if (entry.powerCircleFg != null)
            {
                entry.powerCircleFg.color = Color.clear;
            }
            if (entry.powerRoundFg != null)
            {
                entry.powerRoundFg.color = Color.clear;
            }
            if (entry.viewToTargetButton != null && entry.viewToTargetButton.button != null)
            {
                entry.viewToTargetButton.button.interactable = true;
            }
        }

        // ------------------------------------------------------------------ 点击定位

        /// <summary>`OnSelectButtonClick` 前缀（基类方法）：我们的条目改为定位驱动器，并跳过选中/inspector。</summary>
        internal static bool OnSelectButtonClick(UIControlPanelObjectEntry entry)
        {
            UIControlPanelDispenserEntry dispenserEntry = entry as UIControlPanelDispenserEntry;
            if (dispenserEntry == null)
            {
                return true;
            }
            MassDriverInfo info;
            if (!IsOurEntry(dispenserEntry, out info))
            {
                return true;
            }
            Locate(info);
            return false;
        }

        /// <summary>配送器条目的「查看目标」/「补给」按钮：我们的条目都改为定位（不执行原版 dispenser 逻辑）。</summary>
        internal static bool OnViewToTarget(UIControlPanelDispenserEntry entry)
        {
            MassDriverInfo info;
            if (!IsOurEntry(entry, out info))
            {
                return true;
            }
            Locate(info);
            return false;
        }

        internal static void Locate(MassDriverInfo info)
        {
            try
            {
                if (GameMain.data == null || GameMain.data.mainPlayer == null)
                {
                    return;
                }
                PlanetData planet = GameMain.data.galaxy != null ? GameMain.data.galaxy.PlanetById(info.PlanetId) : null;
                if (planet == null)
                {
                    Plugin.Log.LogWarning("[物流面板] 定位失败：星球 " + info.PlanetId + " 不存在。");
                    return;
                }
                Vector3 local = info.LocalPos;
                PlanetFactory factory = planet.factory;
                if (factory != null && factory.entityPool != null
                    && info.EntityId > 0 && info.EntityId < factory.entityCursor
                    && factory.entityPool[info.EntityId].id == info.EntityId)
                {
                    local = factory.entityPool[info.EntityId].pos;
                }

                bool samePlanet = GameMain.localPlanet != null && GameMain.localPlanet.id == planet.id;
                if (samePlanet)
                {
                    // 原版配送器「查看目标」按钮同款：相机两步移动到实体位置。
                    try
                    {
                        int modelIndex = factory != null && factory.entityPool != null && info.EntityId > 0
                            && info.EntityId < factory.entityCursor ? factory.entityPool[info.EntityId].modelIndex : 0;
                        float rough = 0f;
                        if (modelIndex > 0 && SkillSystem.RoughHeightByModelIndex != null
                            && modelIndex < SkillSystem.RoughHeightByModelIndex.Length)
                        {
                            rough = SkillSystem.RoughHeightByModelIndex[modelIndex];
                        }
                        UIRoot.instance.uiGame.globemap.MoveToViewTargetTwoStep(
                            local, local.magnitude + rough * 2f - planet.realRadius);
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning("[物流面板] 相机定位失败（改用导航）：" + ex.Message);
                    }
                }

                // 〔0.8.5〕不再调用 PlayerNavigation.Navigate 自动导航：该调用会接管机甲的移动逻辑，
                // 跨星球点击后机甲卡死。只保留原版配送器同款相机定位（同星球）；跨星球只记录，不再驱动玩家。
                Plugin.Log.LogInfo(string.Format(
                    "[物流面板] 已定位质量驱动器：{0} #{1}（{2:0.0}°,{3:0.0}°） 目标={4} 货物={5}×{6} 发射={7}次（{8}）",
                    string.IsNullOrEmpty(info.PlanetName) ? ("星球#" + info.PlanetId) : info.PlanetName,
                    info.EntityId, info.Latitude, info.Longitude,
                    string.IsNullOrEmpty(info.TargetStationName) ? "自动" : info.TargetStationName,
                    info.CargoItemName, info.CargoCount, info.LaunchCount,
                    samePlanet ? "相机定位" : "跨星球仅记录（不自动导航）"));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] 定位失败（已隔离）：" + ex);
            }
        }

        // ------------------------------------------------------------------ 0.5.x 回归清理

        /// <summary>
        /// `UIControlPanelWindow._OnOpen` 前缀：0.5.x 自建分页把 `filter.typeFilter` 写成未定义位 0x80，
        /// 并随窗口 prefs 持久化；若不清掉，原版 4 个页签没有任何一个匹配，列表看起来「原版条目全没了」。
        /// 这里把 0x80 及任何非法位复位为原版默认（星际物流）。幂等，只读检查。
        /// </summary>
        internal static void SanitizeFilter(UIControlPanelWindow window)
        {
            try
            {
                if (window == null)
                {
                    return;
                }
                ControlPanelFilter filter = window.filter;
                int tf = (int)filter.typeFilter;
                int knownMask = (int)(ControlPanelFilter.EEntryFilter.InterstellarStation
                    | ControlPanelFilter.EEntryFilter.OrbitCollector
                    | ControlPanelFilter.EEntryFilter.LocalStation
                    | ControlPanelFilter.EEntryFilter.VeinCollector
                    | ControlPanelFilter.EEntryFilter.Dispenser
                    | ControlPanelFilter.EEntryFilter.Marker);
                int unknown = tf & ~knownMask;
                if (unknown != 0 || tf == 0)
                {
                    filter.typeFilter = ControlPanelFilter.EEntryFilter.InterstellarStation;
                    window.filter = filter;
                    window.needDetermineFilterResults = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[物流面板] 已清理 0.5.x 遗留的非法 ControlPanelFilter.typeFilter={0}（未知位=0x{1:X}）→ 复位为原版「星际物流」。原版分页/条目恢复正常。",
                        tf, unknown));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[物流面板] filter 清理失败（原版面板照常）：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 测试钩子

        private static int _autoFrames = -1;
        private static int _autoStage;
        private static UIGame _uiGame;

        internal static void OnGameFixedUpdate()
        {
            if (!LogisticsPanelFeature.Enabled)
            {
                return;
            }
            if (!LogisticsPanelFeature.AutoOpen && !LogisticsPanelFeature.AutoSelectDispenserTab
                && !LogisticsPanelFeature.AutoClickFirstDriver)
            {
                return;
            }
            try
            {
                if (GameMain.data == null || GameMain.data.localPlanet == null || UIRoot.instance == null)
                {
                    return;
                }
                _uiGame = UIRoot.instance.uiGame;
                if (_uiGame == null || _uiGame.controlPanelWindow == null)
                {
                    return;
                }
                if (_autoFrames < 0)
                {
                    _autoFrames = 0;
                }
                _autoFrames++;

                // 状态机：0 等开面板 -> 1 切配送器页 -> 2 切原版星际物流页 -> 3 再切配送器页 -> 4 点击第一条驱动器
                if (_autoStage == 0 && LogisticsPanelFeature.AutoOpen
                    && _autoFrames > LogisticsPanelFeature.AutoStartDelayFrames)
                {
                    _autoStage = 1;
                    _autoFrames = 0;
                    _uiGame.OpenControlPanelWindow();
                    Plugin.Log.LogInfo("[物流面板][测试] 已自动打开物流总控面板。");
                    return;
                }
                if (_autoStage == 1 && LogisticsPanelFeature.AutoSelectDispenserTab && _autoFrames > 20)
                {
                    _autoStage = 2;
                    _autoFrames = 0;
                    UIControlPanelWindow win = _uiGame.controlPanelWindow;
                    if (win != null && win.filterPanel != null && win.filterPanel.mainTypeButtons != null
                        && win.filterPanel.mainTypeButtons.Length > 3)
                    {
                        bool clicked = ClickUi(win.filterPanel.mainTypeButtons[3].gameObject);
                        if (!clicked)
                        {
                            win.filterPanel.OnMainTypeButtonClick(3);
                        }
                        Plugin.Log.LogInfo("[物流面板][测试] 已切到「物流配送器」分页（typeFilter=" + (int)win.filter.typeFilter
                            + "；注入目标=" + Targets.Count + "，活跃条目=" + LiveEntries.Count + "）。");
                    }
                    return;
                }
                if (_autoStage == 2 && _autoFrames > 120)
                {
                    _autoStage = 3;
                    _autoFrames = 0;
                    UIControlPanelWindow win = _uiGame.controlPanelWindow;
                    if (win != null && win.filterPanel != null && win.filterPanel.mainTypeButtons != null
                        && win.filterPanel.mainTypeButtons.Length > 1)
                    {
                        bool clicked = ClickUi(win.filterPanel.mainTypeButtons[1].gameObject);
                        if (!clicked)
                        {
                            win.filterPanel.OnMainTypeButtonClick(1);
                        }
                        Plugin.Log.LogInfo("[物流面板][测试] 已切回原版第 1 页（typeFilter=" + (int)win.filter.typeFilter
                            + "，原版星际物流条目应可见）。");
                    }
                    return;
                }
                if (_autoStage == 3 && _autoFrames > 120)
                {
                    _autoStage = 4;
                    _autoFrames = 0;
                    UIControlPanelWindow win = _uiGame.controlPanelWindow;
                    if (win != null && win.filterPanel != null && win.filterPanel.mainTypeButtons != null
                        && win.filterPanel.mainTypeButtons.Length > 3)
                    {
                        bool clicked = ClickUi(win.filterPanel.mainTypeButtons[3].gameObject);
                        if (!clicked)
                        {
                            win.filterPanel.OnMainTypeButtonClick(3);
                        }
                        Plugin.Log.LogInfo("[物流面板][测试] 已再次切到「物流配送器」分页（typeFilter=" + (int)win.filter.typeFilter
                            + "；注入目标=" + Targets.Count + "，活跃条目=" + LiveEntries.Count + "）。");
                    }
                    return;
                }
                if (_autoStage == 4 && LogisticsPanelFeature.AutoClickFirstDriver && _autoFrames > 120)
                {
                    _autoStage = 5;
                    _autoFrames = 0;
                    UIControlPanelDispenserEntry first = null;
                    for (int i = 0; i < LiveEntries.Count; i++)
                    {
                        if (LiveEntries[i] != null && LiveEntries[i].inUse)
                        {
                            first = LiveEntries[i];
                            break;
                        }
                    }
                    if (first != null && first.dispenserIconButton != null)
                    {
                        bool clicked = ClickUi(first.dispenserIconButton.gameObject);
                        if (!clicked)
                        {
                            MassDriverInfo info;
                            if (IsOurEntry(first, out info))
                            {
                                Locate(info);
                            }
                        }
                        Plugin.Log.LogInfo("[物流面板][测试] 已点击第一条质量驱动器（mode=" + (clicked ? "真实点击" : "直接定位") + "）。");
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[物流面板][测试] 配送器列表里没有找到质量驱动器条目（LiveEntries=" + LiveEntries.Count
                            + "，Targets=" + Targets.Count + "）。");
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板][测试] 自动流程异常：" + ex);
            }
        }

        private static bool ClickUi(GameObject go)
        {
            try
            {
                if (go == null)
                {
                    return false;
                }
                UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
                if (es == null)
                {
                    return false;
                }
                UnityEngine.EventSystems.PointerEventData ped =
                    new UnityEngine.EventSystems.PointerEventData(es);
                UnityEngine.EventSystems.ExecuteEvents.Execute(
                    go, ped, UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[物流面板][测试] 派发点击事件失败：" + ex.Message);
                return false;
            }
        }
    }
}
