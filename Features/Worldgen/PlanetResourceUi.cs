using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 〔0.8.4〕星球资源统计补「单质铜」行。
    ///
    /// 背景：0.6.0 起出生星地中海有一条自定义矿脉 type=15（单质铜 1002）。原版
    /// `UIPlanetDetail.OnPlanetDataSet` 只枚举矿脉类型 1..6（普通矿）和 7..14（稀有矿），
    /// type=15 不在两个循环里，所以资源列表看不到单质铜；但 `SummarizeVeinAmountsByFilter`
    /// 本身会统计全部 veinGroups（数组下标即 type），数据是有的。
    ///
    /// 做法：在 OnPlanetDataSet 后置里把 type=15 的统计行插到普通矿 1..6 之后，
    /// 复用原版 `UIResAmountEntry` / `GetEntry()` / `RefreshDynamicProperties()`，
    /// 不新增美术、不改存档；无单质铜的星球不显示。
    /// </summary>
    internal static class PlanetResourceUi
    {
        private const int NativeCopperVeinType = 15;
        private const int NativeCopperItemId = 1002;

        private static FieldInfo _entriesField;
        private static FieldInfo _veinAmountsField;
        private static FieldInfo _veinCountsField;
        private static MethodInfo _getEntryMethod;
        private static bool _warned;

        internal static void Install(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(UIPlanetDetail), "OnPlanetDataSet");
                if (target == null)
                {
                    Plugin.Log.LogWarning("[PlanetResourceUi] 找不到 UIPlanetDetail.OnPlanetDataSet，单质铜行不可用。");
                    return;
                }
                _entriesField = AccessTools.Field(typeof(UIPlanetDetail), "entries");
                _veinAmountsField = AccessTools.Field(typeof(UIPlanetDetail), "veinAmounts");
                _veinCountsField = AccessTools.Field(typeof(UIPlanetDetail), "veinCounts");
                _getEntryMethod = AccessTools.Method(typeof(UIPlanetDetail), "GetEntry");
                if (_entriesField == null || _getEntryMethod == null)
                {
                    Plugin.Log.LogWarning("[PlanetResourceUi] UIPlanetDetail 字段/方法签名变化，单质铜行停用。");
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(
                    typeof(PlanetResourceUi).GetMethod(nameof(OnPlanetDataSetPostfix),
                        BindingFlags.Static | BindingFlags.NonPublic)));
                Plugin.Log.LogInfo("[PlanetResourceUi] 已挂载星球资源单质铜行（type=15）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 安装失败（已隔离）：" + ex);
            }
        }

        private static void OnPlanetDataSetPostfix(UIPlanetDetail __instance)
        {
            try
            {
                if (__instance == null)
                {
                    return;
                }
                PlanetData planet = __instance.planet;
                if (planet == null || planet.type == EPlanetType.Gas)
                {
                    return;
                }
                long[] amounts = _veinAmountsField != null ? _veinAmountsField.GetValue(__instance) as long[] : null;
                int[] counts = _veinCountsField != null ? _veinCountsField.GetValue(__instance) as int[] : null;
                long amount = amounts != null && amounts.Length > NativeCopperVeinType ? amounts[NativeCopperVeinType] : 0L;
                int count = counts != null && counts.Length > NativeCopperVeinType ? counts[NativeCopperVeinType] : 0;
                // 地中海出生星即使本档尚未生成 type=15 矿脉，也要显示「单质铜 0」行；
                // 其它星球仅在确实有该矿脉时显示。
                if (amount <= 0 && count <= 0 && planet.type != EPlanetType.Ocean)
                {
                    return;
                }
                List<UIResAmountEntry> entries = _entriesField.GetValue(__instance) as List<UIResAmountEntry>;
                if (entries == null || entries.Count == 0)
                {
                    return;
                }
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null && entries[i].refId == NativeCopperVeinType)
                    {
                        return;
                    }
                }

                VeinProto vein = LDB.veins != null ? LDB.veins.Select(NativeCopperVeinType) : null;
                ItemProto item = LDB.items != null ? LDB.items.Select(NativeCopperItemId) : null;
                if (item == null)
                {
                    return;
                }
                UIResAmountEntry entry = _getEntryMethod.Invoke(__instance, null) as UIResAmountEntry;
                if (entry == null)
                {
                    return;
                }
                Sprite icon = vein != null && vein.iconSprite != null ? vein.iconSprite : item.iconSprite;
                entry.SetInfo(0, item.name, icon, vein != null ? vein.description : item.description,
                    highlightLabel: true, highlightValue: false, "                ");
                entry.refId = NativeCopperVeinType;

                // 插到全部矿物行之后，并且优先插到最后一条珍奇矿（refId 7..14）之后，
                // 让单质铜和珍奇矿物同组显示；不能遇到海洋/适建等特殊行就提前停止。
                int insertAt = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    UIResAmountEntry e = entries[i];
                    if (e != null && e.refId >= 1 && e.refId <= 14)
                    {
                        insertAt = i + 1;
                    }
                }
                if (insertAt == 0)
                {
                    // 没有矿物行时退回原逻辑：插到普通矿 1..6 之后。
                    while (insertAt < entries.Count)
                    {
                        UIResAmountEntry e = entries[insertAt];
                        if (e == null || e.refId <= 0 || e.refId > 6)
                        {
                            break;
                        }
                        insertAt++;
                    }
                }
                entries.Insert(insertAt, entry);
                for (int i = 0; i < entries.Count; i++)
                {
                    entries[i].SetIndex(i);
                }
                __instance.SetResCount(entries.Count);
                // 直接给数值，避免 RefreshDynamicProperties 对 refId>7 追加「未知珍奇信号」文案或递归。
                entry.valueString = amount > 0 ? amount.ToString("#,##0") : count.ToString("#,##0");
                entry.SetObserved(true);
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Log.LogWarning("[PlanetResourceUi] 追加单质铜行失败（已隔离）：" + ex);
                }
            }
        }
    }
}
