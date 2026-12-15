using System;
using System.Collections.Generic;
using System.Reflection;
using CommonAPI.Systems.ModLocalization;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 矿脉显示名本地化（用户第 3 轮反馈第 16 项：「依旧显示 铜矿脉/铁矿脉」）。
    ///
    /// 【为什么只改 Worldgen 就能生效】
    /// 矿簇悬浮文字来自 `VeinProto.name`（`VeinProto.RefreshTranslation()` 里 `name = Name.Translate()`，
    /// 见 `GameFull.cs:295255-295259`；`UIVeinDetailNode` 用 `LDB.veins.Select(type).name` 显示，
    /// `GameFull.cs:367942-367966`）。`Name` 是**独立的本地化键**，与物品名 `ItemProto.Name` 不同键，
    /// 所以 `Data/GeneratedVanilla.cs` 只改了物品名（铁矿→磁铁矿…），矿簇名仍停在「铁矿脉 / 铜矿脉」。
    ///
    /// 本类在运行时把矿脉键的译文改写成设计口径的新矿名（含中英），三步：
    ///   ① `LocalizationModule.EditTranslation(键, en, cn, "")` —— 登记到 CommonAPI 的译文表，
    ///      CommonAPI 的 `Localization_Patch` 会在每次 `LoadLanguage` 后重新落地（后续切语言也生效）；
    ///   ② 反射直写 `Localization.currentStrings[namesIndexer[键]]` —— 让**本会话当前语言**立即生效；
    ///   ③ `vein.name = 目标文案` —— 兜底（有些 UI 直接读缓存字段）。
    /// 另加 `VeinProto.RefreshTranslation` Postfix：任何一次刷新后都保持新名，
    /// 以及 `Localization.CurrentLanguageIndex` setter Postfix：切语言时立刻按新语言重刷（中英双语）。
    ///
    /// 【映射口径】以 `Data/GeneratedVanilla.cs`（原版物品改名）+ 设计文档 §4.2 为准：
    ///   铁矿→磁铁矿 / 铜矿→黄铜矿 / 钛石→钛铁矿 / 石矿→石灰岩 / 煤矿→烟煤（数据层已改物品名），
    ///   硅石 1003 保持「硅石」（设计 §3.3：石灰岩选硅 → 硅石 → 石英砂）。
    ///   因此矿脉名 = 物品名 + 「矿脉」后缀；英文同源。
    ///   可燃冰 1011 → 陨铁 的矿簇名已由 `Core/VanillaItemCompat.cs` 处理（陨铁矿），本类**不碰**，避免两处互相覆盖。
    ///
    /// 【不改什么】不改 `VeinProto.MiningItem`（矿脉产物由 `VeinData.productId` 决定，见 #3 验证），
    /// 不改图标、不改储量、不写存档。
    /// </summary>
    internal static class VeinNaming
    {
        private const string Tag = "[Worldgen][矿脉改名]";

        /// <summary>一条「原版矿脉类型 → 新矿名」映射。</summary>
        private sealed class VeinNameRule
        {
            internal EVeinType Type;
            internal string Cn;
            internal string En;

            /// <summary>
            /// 〔issue#3〕可选的矿脉描述（tooltip 正文）。为 null 时不动 `VeinProto.description`（保持原版）。
            /// 新增原型（单质铜脉）如果照抄 Copper 的描述，tooltip 会继续写「黄铜矿脉」，属注册不完整。
            /// </summary>
            internal string DescCn;
            internal string DescEn;

            internal VeinNameRule(EVeinType type, string cn, string en)
            {
                Type = type;
                Cn = cn;
                En = en;
            }

            internal VeinNameRule(EVeinType type, string cn, string en, string descCn, string descEn)
                : this(type, cn, en)
            {
                DescCn = descCn;
                DescEn = descEn;
            }
        }

        /// <summary>
        /// 映射表（键 = EVeinType；名称以 `Data/GeneratedVanilla.cs` 的物品名为准）。
        /// 未列出的矿脉（金伯利/分形硅/光栅石/刺笋/单极磁石/原油）物品名未改，保持原版矿脉名。
        /// 可燃冰 1011（陨铁）由 VanillaItemCompat 负责，这里刻意不列。
        /// </summary>
        private static readonly VeinNameRule[] Rules =
        {
            new VeinNameRule(EVeinType.Iron,     "磁铁矿脉", "Magnetite Veins"),
            new VeinNameRule(EVeinType.Copper,   "黄铜矿脉", "Chalcopyrite Veins"),
            new VeinNameRule(EVeinType.Silicium, "硅石矿脉", "Silica Veins"),
            new VeinNameRule(EVeinType.Titanium, "钛铁矿脉", "Ilmenite Veins"),
            new VeinNameRule(EVeinType.Stone,    "石灰岩脉", "Limestone Veins"),
            new VeinNameRule(EVeinType.Coal,     "烟煤矿脉", "Bituminous Coal Veins"),
            // 新增独立矿脉原型「单质铜脉」（type=15，非原版枚举值，见 NativeCopperVein.cs）。
            // 出生星地中海铜矿用它，避免与黄铜矿（Copper 类型，月球等普通矿星）共用显示名。
            // 〔issue#3〕描述也必须是单质铜脉自己的（照抄 Copper 会让 tooltip 正文继续说「黄铜矿脉」）。
            new VeinNameRule((EVeinType)NativeCopperVein.TypeId, NativeCopperVein.NameCn, NativeCopperVein.NameEn,
                NativeCopperVein.DescCn, NativeCopperVein.DescEn),
        };

        // ---- 配置 ----
        private static bool _enabled = true;
        private static bool _verbose = true;

        // ---- 反射缓存（Localization 的私有串表）----
        private static FieldInfo _namesIndexerField;
        private static FieldInfo _currentStringsField;
        private static bool _reflectBroken;
        // 已登记过译文的键（避免每次 Apply/Refresh 都重复 EditTranslation + 刷日志）
        private static readonly HashSet<string> _registeredKeys = new HashSet<string>();
        private static readonly HashSet<string> _notInTableKeys = new HashSet<string>();

        // ---- 幂等/统计 ----
        private static bool _appliedOnce;
        private static int _appliedCount;
        private static bool _patched;
        private static bool _warnedFireIce;

        /// <summary>映射表描述（日志/验收用）。</summary>
        internal static string DescribeMapping()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < Rules.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append("；");
                }
                // 枚举里未定义的取值（如新增的 15）用数值打印，避免 ToString 落到无意义的枚举名。
                int tid = (int)Rules[i].Type;
                string typeText = Enum.IsDefined(typeof(EVeinType), Rules[i].Type) && tid < 20 && tid != (int)EVeinType.Max
                    ? Rules[i].Type.ToString()
                    : ("type" + tid);
                sb.Append(typeText).Append("→").Append(Rules[i].Cn).Append(" / ").Append(Rules[i].En);
            }
            return sb.ToString();
        }

        internal static bool Enabled
        {
            get { return _enabled; }
        }

        /// <summary>由 WorldgenFeature.Install 调用（配置项）。</summary>
        internal static void Configure(bool enabled, bool verbose)
        {
            _enabled = enabled;
            _verbose = verbose;
        }

        /// <summary>由 WorldgenFeature.Install 调用：挂刷新/切语言补丁（真正的改名在 Apply 里做）。</summary>
        internal static void InstallPatches(Harmony harmony)
        {
            if (_patched || !_enabled || harmony == null)
            {
                return;
            }
            // ① 任何一次 VeinProto 刷新后都保持新名（ProtoLocalization.RefreshVeins 会逐个调用）。
            try
            {
                MethodInfo refresh = AccessTools.Method(typeof(VeinProto), "RefreshTranslation", new Type[0]);
                if (refresh != null)
                {
                    harmony.Patch(refresh, postfix: new HarmonyMethod(
                        typeof(VeinNaming).GetMethod(nameof(VeinProtoRefreshPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo(Tag + " 补丁已装：VeinProto.RefreshTranslation Postfix（矿簇名保持新矿名）。");
                }
                else
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 VeinProto.RefreshTranslation，改名只能靠一次性 Apply。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 安装 RefreshTranslation 补丁失败（一次性 Apply 仍可用）：" + ex.Message);
            }

            // ② 切换语言时按新语言重刷（中英双语）。
            try
            {
                MethodInfo setter = AccessTools.PropertySetter(typeof(Localization), "CurrentLanguageIndex");
                if (setter != null)
                {
                    harmony.Patch(setter, postfix: new HarmonyMethod(
                        typeof(VeinNaming).GetMethod(nameof(LanguageChangedPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo(Tag + " 补丁已装：Localization.CurrentLanguageIndex setter Postfix（切语言重刷矿名）。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 安装语言切换补丁失败（切语言后矿名可能要等重新加载语言）：" + ex.Message);
            }

            _patched = true;
        }

        private static void VeinProtoRefreshPostfix(VeinProto __instance)
        {
            try
            {
                if (!_enabled || __instance == null)
                {
                    return;
                }
                // 本地化已就绪时顺带登记译文（语言切换后仍生效）；否则只改缓存字段。
                ApplyOne(__instance, LocalizationReady());
            }
            catch
            {
                // 刷新期的异常绝不能影响游戏（否则矿脉 UI 会整片不刷新）。
            }
        }

        /// <summary>本地化是否已加载（未加载时 EditTranslation 可能刷警告，先只改名不登记）。</summary>
        private static bool LocalizationReady()
        {
            try
            {
                return Localization.Loaded;
            }
            catch
            {
                return false;
            }
        }

        private static void LanguageChangedPostfix()
        {
            try
            {
                _appliedOnce = false;
                Apply();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 切语言后重刷矿名失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 应用改名（幂等，可重复调用）。返回本次成功写入的矿脉数。
        /// 由 `VeinDiag.Dump`（`veins` 命令）与语言切换补丁触发；正常流程下 `RefreshTranslation` 补丁也会逐条落地。
        /// </summary>
        internal static int Apply()
        {
            int n = 0;
            if (!_enabled || LDB.veins == null || LDB.veins.dataArray == null)
            {
                return 0;
            }
            try
            {
                VeinProto[] all = LDB.veins.dataArray;
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] == null)
                    {
                        continue;
                    }
                    if (ApplyOne(all[i], true))
                    {
                        n++;
                    }
                }
                _appliedCount = n;
                if (!_appliedOnce)
                {
                    _appliedOnce = true;
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 已应用：{1} 条矿脉改名为设计口径（{2}）", Tag, n, DescribeMapping()));
                }
                else if (_verbose)
                {
                    Plugin.Log.LogInfo(string.Format("{0} 重新应用：{1} 条", Tag, n));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 应用失败（矿脉名保持原版）：" + ex.Message);
            }
            return n;
        }

        /// <summary>对单个 VeinProto 应用映射；<paramref name="registerTranslation"/> = 是否登记本地化译文。</summary>
        private static bool ApplyOne(VeinProto vein, bool registerTranslation)
        {
            VeinNameRule rule = FindRule(vein);
            if (rule == null)
            {
                return false;
            }
            bool chinese = IsChinese();
            string text = chinese ? rule.Cn : rule.En;
            // 〔issue#3〕描述直写（`VeinProto.description` 是普通属性；RefreshTranslation 会用
            // `Description.Translate()` 覆盖，所以这里在每次 Apply/Refresh 后重新落地，中英切换同步）。
            if (!string.IsNullOrEmpty(rule.DescCn) && !string.IsNullOrEmpty(rule.DescEn))
            {
                string description = chinese ? rule.DescCn : rule.DescEn;
                if (vein.description != description)
                {
                    try
                    {
                        vein.description = description;
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning(Tag + " 写入矿脉描述失败（不影响矿名）：" + ex.Message);
                    }
                }
            }
            string key = vein.Name;
            if (registerTranslation && LocalizationReady() && !string.IsNullOrEmpty(key)
                && !_registeredKeys.Contains(key) && !_notInTableKeys.Contains(key))
            {
                EditTranslation(key, rule.Cn, rule.En, vein);
            }
            // 直写缓存字段：UI（UIVeinDetailNode / 矿机信息）读的是 name。
            if (vein.name != text)
            {
                vein.name = text;
            }
            return true;
        }

        private static VeinNameRule FindRule(VeinProto vein)
        {
            if (vein == null)
            {
                return null;
            }
            for (int i = 0; i < Rules.Length; i++)
            {
                if ((int)Rules[i].Type == vein.ID)
                {
                    return Rules[i];
                }
            }
            return null;
        }

        private static void EditTranslation(string key, string cn, string en, VeinProto vein)
        {
            // 新键（如「单质铜脉」）本来就不在游戏本地化表里：EditTranslation 对它是空操作、
            // 而且会反复刷「不在 namesIndexer」告警。这类键只靠 `vein.name` 直写（中英由 IsChinese() 选），
            // 不再登记译文（避免日志噪音）；已有键照常登记，切换语言后仍生效。
            if (!LocalizationHasKey(key))
            {
                _notInTableKeys.Add(key);
                if (_verbose)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 键「{1}」不在游戏本地化表（新增键），改名走 name 直写：CN「{2}」/ EN「{3}」",
                        Tag, key, cn, en));
                }
                return;
            }
            try
            {
                LocalizationModule.EditTranslation(key, en, cn, string.Empty);
            }
            catch (Exception ex)
            {
                _registeredKeys.Add(key);
                Plugin.Log.LogWarning(string.Format("{0} 登记译文失败（键「{1}」）：{2}", Tag, key, ex.Message));
                return;
            }
            _registeredKeys.Add(key);
            bool live = TryWriteCurrentStrings(key, IsChinese() ? cn : en);
            if (_verbose)
            {
                Plugin.Log.LogInfo(string.Format(
                    "{0} 键「{1}」→ CN「{2}」/ EN「{3}」{4}（vein#{5} 产物={6}）",
                    Tag, key, cn, en,
                    live ? "；已写入当前语言串表（本会话立即生效）" : "；仅登记，需重新加载语言后生效",
                    vein == null ? -1 : vein.ID, vein == null ? -1 : vein.MiningItem));
            }
            if (!_warnedFireIce && vein != null && vein.MiningItem == 1011)
            {
                _warnedFireIce = true;
                Plugin.Log.LogInfo(Tag + " 提示：可燃冰 1011（陨铁）的矿簇名由 Core/VanillaItemCompat 负责，本类未覆盖。");
            }
        }

        /// <summary>键是否存在于游戏的本地化索引表（新键会返回 false，此时不登记 EditTranslation）。</summary>
        private static bool LocalizationHasKey(string key)
        {
            if (_notInTableKeys.Contains(key))
            {
                return false;
            }
            if (_reflectBroken)
            {
                return true; // 反射不可用时按「存在」处理，保持旧行为（尽力登记）
            }
            try
            {
                if (_namesIndexerField == null)
                {
                    _namesIndexerField = typeof(Localization).GetField("namesIndexer", BindingFlags.Static | BindingFlags.NonPublic);
                }
                if (_namesIndexerField == null)
                {
                    return true;
                }
                Dictionary<string, int> indexer = _namesIndexerField.GetValue(null) as Dictionary<string, int>;
                return indexer != null && indexer.ContainsKey(key);
            }
            catch
            {
                return true;
            }
        }

        /// <summary>把译文写进 `Localization.currentStrings[namesIndexer[key]]`（反射，失败只警告一次）。</summary>
        private static bool TryWriteCurrentStrings(string key, string value)
        {
            if (_reflectBroken)
            {
                return false;
            }
            try
            {
                if (_namesIndexerField == null)
                {
                    _namesIndexerField = typeof(Localization).GetField(
                        "namesIndexer", BindingFlags.Static | BindingFlags.NonPublic);
                }
                if (_currentStringsField == null)
                {
                    _currentStringsField = typeof(Localization).GetField(
                        "currentStrings", BindingFlags.Static | BindingFlags.NonPublic);
                }
                if (_namesIndexerField == null || _currentStringsField == null)
                {
                    _reflectBroken = true;
                    Plugin.Log.LogWarning(Tag + " 反射取不到 Localization.namesIndexer/currentStrings，改名要重新加载语言后才可见。");
                    return false;
                }
                Dictionary<string, int> indexer = _namesIndexerField.GetValue(null) as Dictionary<string, int>;
                string[] current = _currentStringsField.GetValue(null) as string[];
                if (indexer == null || current == null)
                {
                    return false;
                }
                int at;
                if (!indexer.TryGetValue(key, out at))
                {
                    Plugin.Log.LogWarning(string.Format("{0} 键「{1}」不在 namesIndexer 里（拼写不符？）", Tag, key));
                    return false;
                }
                if (at < 0 || at >= current.Length)
                {
                    return false;
                }
                current[at] = value;
                return true;
            }
            catch (Exception ex)
            {
                _reflectBroken = true;
                Plugin.Log.LogWarning(Tag + " 写当前语言串表失败：" + ex.Message);
                return false;
            }
        }

        internal static bool IsChinese()
        {
            try
            {
                return Localization.CurrentLanguageLCID == Localization.LCID_ZHCN;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>诊断：当前所有矿脉的 (ID / 键 / 当前名 / 产物 / 映射目标)，供 `veins` 输出。</summary>
        internal static void DumpNames(System.Text.StringBuilder output)
        {
            if (output == null)
            {
                return;
            }
            output.AppendLine(string.Format(
                "  [矿脉名自检] 语言={0}（LCID={1}）改名={2} 已应用={3} 条",
                IsChinese() ? "中文" : "非中文", Localization.CurrentLanguageLCID,
                _enabled ? "开" : "关", _appliedCount));
            output.AppendLine("    映射表：" + DescribeMapping());
            if (LDB.veins == null || LDB.veins.dataArray == null)
            {
                output.AppendLine("    LDB.veins 未就绪");
                return;
            }
            VeinProto[] all = LDB.veins.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                VeinProto v = all[i];
                if (v == null)
                {
                    continue;
                }
                VeinNameRule rule = FindRule(v);
                output.AppendLine(string.Format(
                    "    vein#{0} 键「{1}」当前名「{2}」产物={3}{4}",
                    v.ID, v.Name, v.name, v.MiningItem,
                    rule == null ? "" : string.Format(" → 目标「{0}」/「{1}」", rule.Cn, rule.En)));
            }
        }
    }
}
