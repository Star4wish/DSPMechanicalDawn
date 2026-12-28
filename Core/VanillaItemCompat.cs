using System;
using System.Collections.Generic;
using System.Reflection;
using DSPCore;
using DSPMechDawn.Data;

namespace DSPMechDawn
{
    /// <summary>
    /// 原版物品「可燃冰 1011 → 陨铁」的语义补全层（v1.13）。
    ///
    /// 【为什么需要这一层】
    /// `Injector.RenameVanillaItems()` 只做了 `LocalizationModule.EditTranslation("可燃冰", ...)`，
    /// 即**只改了物品名**。以下三处仍是「可燃冰」语义，本类补齐：
    ///   ① **矿簇名**：来自 `VeinProto.Name`（独立本地化键，`VeinProto.RefreshTranslation()` 里
    ///      `name = Name.Translate()`，见 GameFull.cs:295255-295259）——与物品名不同键；
    ///   ② **物品「来源」文案**：来自 `ItemProto.MiningFrom`（独立键，值形如「可燃冰矿（珍奇）」，
    ///      `miningFrom = MiningFrom.Translate()`，见 GameFull.cs:291170 / 292255）；
    ///   ③ **燃料语义**：`HeatValue/FuelType/ReactorInc` 与 tooltip 行 `DescFields`。
    ///
    /// 【v3.0 补充】`GeneratedVanilla.Renames` 中带 `DescEn/DescCn` 的 7 个改名原版物品
    ///   （1001/1002/1004/1005/1006/1011/2308）同时覆盖物品描述：读取 `ItemProto.Description`
    ///   本地化键（如 `I铁矿`），用 `EditKey` 登记并直写 `ItemProto.description` 当前语言显示文案。
    ///   带 `SourceCn/SourceEn` 的条目（当前仅 1002 单质铜）另覆盖「来源」：把 `ItemProto.MiningFrom`
    ///   换成专用本地化键、登记译文，并直写 `ItemProto.miningFrom`（方案 v3.0 §3.5）。
    ///   专用键与「铜矿脉」等原版/矿簇共享键解耦，不影响 6180 黄铜矿或矿簇名；1011 原有来源逻辑不变。
    ///
    /// 【引擎事实（GameFull.cs 行号 = DSPMechanicalDawn\Features\Worldgen\_scratch\GameFull.cs）】
    ///   - `ItemProto.HeatValue` 是 **long**（:290724），不是 float；`FuelType` int（:290730）；
    ///     `ReactorInc` float（:290728）；`DescFields` int[]（:290766）；`MiningFrom` string（:290694）。
    ///   - **矿石惯例**（vanilla 数据实测）：1001 铁矿 / 1004 钛石 / 1012 金伯利 / 1013 分形硅 /
    ///     1014 光栅石 / 1016 单极磁石 一律 `HeatValue=0, FuelType=0, ReactorInc=0, DescFields=[0,40]`；
    ///     而可燃冰（1011）与木材（1030）是 `HeatValue>0, FuelType=1, ReactorInc≠0, DescFields=[2,3,31,0,40]`。
    ///     ⇒ 陨铁按矿石惯例对齐即可，不必改任何文案。
    ///   - **tooltip 是动态渲染的**：`ItemProto.GetPropValue`（:292243）按 `DescFields` 逐行取值，
    ///     `case 2` → `fuelTypeString`（由 `FuelType` 位掩码拼出，:291118）、`case 3` → `HeatValue`
    ///     格式化（:292274）、`case 31` → 机甲功率提升（`ReactorInc`）、`case 0` → `miningFrom`（:292255）。
    ///     ⇒ 把这三个字段清零 + `DescFields` 收敛为 `{0,40}`，tooltip 的「燃料类型/热值/机甲功率提升」
    ///     三行会自动消失，**无需改 `Description` 文案**。
    ///   - **燃料白名单是启动时预建的**：`ItemProto.InitFuelNeeds()`（:291522）用
    ///     `(fuelMaskIndex & itemProto.FuelType) != 0` 生成 `ItemProto.fuelNeeds[fuelMask]`，
    ///     全游戏**只在 :351368 调用一次**；消费方见 :28807 / :60539 / :80851 / :217236 / :217565 /
    ///     :217716 / :219670 / :518075。⇒ 只把 `FuelType` 置 0 而不重建，发电厂/机甲/燃料选择器
    ///     仍会把 1011 当燃料列出来，所以本类改完必须调用 `ItemProto.InitFuelNeeds()` 重建。
    ///   - **本地化编辑只在 `Localization.LoadLanguage` 后置里落地**（CommonAPI Localization_Patch.cs:14-25
    ///     的 `EditTranslations`）。本类运行在 post-edit 阶段（语言早已加载完），因此除 `EditTranslation`
    ///     外还必须直写 `proto.name` / `proto.miningFrom`，并（尽力）把新值写进当前语言的串表，
    ///     否则本会话内 UI 不刷新。
    ///
    /// 【键共用的三种退化情况（都会打告警，不会把物品名改坏）】
    ///   A. `MiningFrom` == `ItemProto.Name`（来源与物品名同键）→ 只保留物品名「陨铁」，来源显示「陨铁」；
    ///   B. `VeinProto.Name` == `ItemProto.Name`（矿簇与物品名同键）→ 只保留物品名，矿簇显示「陨铁」；
    ///   C. `VeinProto.Name` == `ItemProto.MiningFrom`（矿簇与来源同键）→ 只编辑一次，统一用矿簇名「陨铁矿」。
    ///
    /// 【安全性】
    ///   - 幂等：`applied` 标志；失败只告警，由 `Injector.TryApplyPostEdits()` 下一帧重试；
    ///   - 不改矿脉的产物与储量（只读 `VeinProto.MiningItem`，绝不写 `VeinData`）；
    ///   - 不改图标（ItemProto 图标由 `Core/CustomIcons.cs` 覆盖；矿簇图标是独立字段，见汇报）。
    /// </summary>
    internal static class VanillaItemCompat
    {
        private const string Tag = "[原版物品语义]";

        /// <summary>要彻底改造的原版物品：可燃冰 1011（`GeneratedVanilla.Renames` 里带 ClearFuel 的那条）。</summary>
        internal const int FireIceItemId = 1011;

        /// <summary>珍奇矿「来源」文案后缀，与原版 1012/1013/1014/1016 的 `MiningFrom` 写法一致。</summary>
        private const string RareOreSuffixCn = "（珍奇）";
        private const string RareOreSuffixEn = " (Rare)";

        /// <summary>非燃料矿石的 tooltip 行 = 来源(0) + 增产剂效果(40)，与 1001/1004/1012/1013/1014/1016 一致。</summary>
        private static readonly int[] OreDescFields = new int[] { 0, 40 };

        private static bool applied;
        private static bool sourcePostLoadHooked;
        private static bool warnedNoVein;
        private static bool warnedSharedKey;

        // Localization 的串表全是 private static，反射缓存一次。
        private static FieldInfo namesIndexerField;
        private static FieldInfo currentStringsField;
        private static bool reflectBroken;

        /// <summary>是否已完成改造（供 Plugin / DevConsole 查询）。</summary>
        internal static bool Applied
        {
            get { return applied; }
        }

        /// <summary>由 `Injector.TryApplyPostEdits()` 在 EditProto 之后调用；未就绪时静默等待下一帧。</summary>
        internal static void Apply()
        {
            if (applied)
            {
                return;
            }
            try
            {
                if (!ApplyInternal())
                {
                    return; // LDB / 矿簇尚未就绪
                }
                applied = true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 应用失败（下一帧重试）：" + ex);
            }
        }

        // ------------------------------------------------------------------ 主流程
        private static bool ApplyInternal()
        {
            RenameDef def;
            if (!GeneratedVanilla.TryFind(FireIceItemId, out def))
            {
                Plugin.Log.LogWarning(Tag + " GeneratedVanilla.Renames 里没有 " + FireIceItemId + " 的改造条目，跳过。");
                return true;
            }

            ItemProto item = LDB.items.Select(def.ItemId);
            if (item == null)
            {
                return false; // LDB 还没就绪
            }

            VeinProto vein = FindVeinByMiningItem(def.ItemId);
            if (vein == null && !warnedNoVein)
            {
                warnedNoVein = true;
                Plugin.Log.LogWarning(Tag + " LDB.veins 里找不到产物为 " + def.ItemId +
                                          " 的矿簇，矿簇名将跳过（物品侧照常改造）。");
            }

            bool chinese = IsChinese();
            string itemCn = def.Cn;
            string itemEn = def.En;
            bool hasVeinName = !string.IsNullOrEmpty(def.VeinNameCn) && !string.IsNullOrEmpty(def.VeinNameEn);

            // 改造前的值（用于日志对比）
            string fuelBefore = string.Format("HeatValue={0} FuelType={1} ReactorInc={2} DescFields=[{3}]",
                item.HeatValue, item.FuelType, item.ReactorInc, JoinInts(item.DescFields));
            string nameBefore = item.name;
            string fromKey = item.MiningFrom;
            string fromTextBefore = item.miningFrom;
            string veinKey = vein != null ? vein.Name : null;
            string veinNameBefore = vein != null ? vein.name : null;

            // ---------------------------------------------------------- 1) 燃料语义清零（对齐矿石惯例）
            bool fuelRebuilt = false;
            if (def.ClearFuel)
            {
                item.HeatValue = 0L;
                item.FuelType = 0;
                item.ReactorInc = 0f;
                item.DescFields = (int[])OreDescFields.Clone();

                // 关键：燃料白名单已按旧 FuelType 预建，必须重建，否则 UI 仍把 1011 当燃料。
                try
                {
                    ItemProto.InitFuelNeeds();
                    fuelRebuilt = true;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(Tag + " 重建 ItemProto.fuelNeeds 失败（燃料列表可能仍列出 1011）：" + ex.Message);
                }
            }

            // ---------------------------------------------------------- 2) 物品显示名（直写缓存字段）
            item.name = chinese ? itemCn : itemEn;
            EditKey(item.Name, itemEn, itemCn, chinese, "物品名");

            // ---------------------------------------------------------- 3) 规划「来源」与「矿簇名」的目标文案
            // 三种键共用退化情况见类注释；这里先把目标文案算出来，避免两次 EditTranslation 互相覆盖。
            string fromCn = null;
            string fromEn = null;
            string veinCn = null;
            string veinEn = null;
            string sharedNote = null;

            if (hasVeinName)
            {
                bool fromSharesItemName = !string.IsNullOrEmpty(fromKey) && fromKey == item.Name;
                bool veinSharesItemName = !string.IsNullOrEmpty(veinKey) && veinKey == item.Name;
                bool fromSharesVeinKey = !string.IsNullOrEmpty(fromKey) && !string.IsNullOrEmpty(veinKey) && fromKey == veinKey;

                if (fromSharesVeinKey && !fromSharesItemName && !veinSharesItemName)
                {
                    // C：矿簇名与「来源」同键 → 只编辑一次，统一用矿簇名。
                    veinCn = def.VeinNameCn;
                    veinEn = def.VeinNameEn;
                    fromCn = def.VeinNameCn;
                    fromEn = def.VeinNameEn;
                    sharedNote = "矿簇名与「来源」共用同一本地化键，已统一为矿簇名";
                }
                else
                {
                    // 正常：矿簇名用「陨铁矿」，来源用「陨铁矿（珍奇）」。
                    veinCn = def.VeinNameCn;
                    veinEn = def.VeinNameEn;
                    fromCn = def.VeinNameCn + RareOreSuffixCn;
                    fromEn = def.VeinNameEn + RareOreSuffixEn;
                    if (fromSharesItemName)
                    {
                        // A：来源与物品名同键 → 只能保留物品名。
                        fromCn = itemCn;
                        fromEn = itemEn;
                        sharedNote = "「来源」与物品名共用同一本地化键，已按物品名生效";
                    }
                    if (veinSharesItemName)
                    {
                        // B：矿簇与物品名同键 → 只能保留物品名。
                        veinCn = itemCn;
                        veinEn = itemEn;
                        sharedNote = (sharedNote == null ? string.Empty : sharedNote + "；") +
                                     "矿簇名与物品名共用同一本地化键，已按物品名生效";
                    }
                }

                if (sharedNote != null)
                {
                    WarnSharedOnce(sharedNote);
                }

                // 3a) 「来源」文案（原版 MiningFrom 为空时不要凭空造「来源」行）
                if (!string.IsNullOrEmpty(fromKey))
                {
                    if (fromKey != item.Name)
                    {
                        EditKey(fromKey, fromEn, fromCn, chinese, "物品来源");
                    }
                    item.miningFrom = chinese ? fromCn : fromEn;
                }

                // 3b) 矿簇名
                if (vein != null)
                {
                    // 情况 C 下矿簇键与「来源」键相同，上面 3a 已经编辑过一次，这里不再重复编辑。
                    bool alreadyEditedViaFromKey = !string.IsNullOrEmpty(veinKey) && veinKey == fromKey && veinKey != item.Name;
                    if (!string.IsNullOrEmpty(veinKey) && veinKey != item.Name && !alreadyEditedViaFromKey)
                    {
                        EditKey(veinKey, veinEn, veinCn, chinese, "矿簇名");
                    }
                    vein.name = chinese ? veinCn : veinEn;
                }
            }
            else if (!string.IsNullOrEmpty(fromKey))
            {
                Plugin.Log.LogInfo(Tag + " GeneratedVanilla 未提供 VeinNameCn/En，跳过矿簇与来源文案。");
            }

            // ---------------------------------------------------------- 4) 物品描述覆盖（v3.0，7 个改名原版物品）
            ApplyDescriptions(chinese);

            // ---------------------------------------------------------- 4b) 珍奇矿「来源」覆盖（v3.0 §3.5）
            // DSPCore 在本阶段之后还要 RebuildDerivedCaches → ItemProto.Preload，新专用键此刻尚未
            // 注入游戏串表，miningFrom 会被 MiningFrom.Translate() 刷成键名；因此先落一次并登记
            // PostLoad 复核，派生缓存重建完成后再落一次。
            ApplySourceOverrides(chinese, "FinalFixes");
            RegisterSourcePostLoad();

            // ---------------------------------------------------------- 5) 汇总 + 自检
            LogSummary(item, vein, def, chinese, fuelBefore, nameBefore, fromKey, fromTextBefore,
                veinKey, veinNameBefore, fuelRebuilt,
                fromCn != null, fromCn, fromEn, veinCn, veinEn);
            Verify(item, vein, def, chinese, fromKey, fromCn, fromEn, veinCn, veinEn);
            return true;
        }

        /// <summary>
        /// 〔v3.0〕覆盖 `GeneratedVanilla.Renames` 中带 `DescEn/DescCn` 的物品描述。
        /// 键取 `ItemProto.Description`（原版本地化键，如 `I铁矿`）；`ItemProto.description` 是当前语言显示字段
        /// （`RefreshTranslation()` 里 `description = Description.Translate()`，GameFull.cs:291167-291172）。
        /// 同时用 `EditKey` 登记到 DSPCore 本地化，并在当前语言串表就绪时立即写入，保证本会话生效。
        /// </summary>
        private static void ApplyDescriptions(bool chinese)
        {
            int applied = 0;
            for (int i = 0; i < GeneratedVanilla.Renames.Length; i++)
            {
                RenameDef def = GeneratedVanilla.Renames[i];
                if (string.IsNullOrEmpty(def.DescCn) || string.IsNullOrEmpty(def.DescEn))
                {
                    continue;
                }
                ItemProto item = LDB.items.Select(def.ItemId);
                if (item == null)
                {
                    Plugin.Log.LogWarning(string.Format("{0} 物品描述：找不到物品 {1}，跳过。", Tag, def.ItemId));
                    continue;
                }
                string key = item.Description;
                if (string.IsNullOrEmpty(key))
                {
                    Plugin.Log.LogWarning(string.Format("{0} 物品描述：物品 {1} 的 Description 键为空，跳过。", Tag, def.ItemId));
                    continue;
                }
                item.description = chinese ? def.DescCn : def.DescEn;
                EditKey(key, def.DescEn, def.DescCn, chinese, "物品描述");
                applied++;
            }
            Plugin.Log.LogInfo(string.Format("{0} 物品描述覆盖：{1} 项。", Tag, applied));
        }

        /// <summary>
        /// 〔v3.0 §3.5〕覆盖 `GeneratedVanilla.Renames` 中带 `SourceCn/SourceEn` 的物品「来源」文案。
        /// 用专用本地化键替换 `ItemProto.MiningFrom`（不改原版/矿脉共享键，避免影响 6180 黄铜矿与矿簇名），
        /// 经 `DspCoreLocalization.Register` 登记中英文，并直写当前语言显示的 `ItemProto.miningFrom`
        /// （tooltip「来源」行直接读该字段，GameFull.cs:292255；切语言时 `ItemProto.RefreshTranslation()`
        /// 按 `MiningFrom` 重新翻译，见 GameFull.cs:291167-291171）。
        /// 幂等：重复调用只会重写同样的键与文案；物品不存在时只告警跳过。
        /// </summary>
        private static void ApplySourceOverrides(bool chinese, string stage)
        {
            int applied = 0;
            for (int i = 0; i < GeneratedVanilla.Renames.Length; i++)
            {
                RenameDef def = GeneratedVanilla.Renames[i];
                if (string.IsNullOrEmpty(def.SourceCn) || string.IsNullOrEmpty(def.SourceEn))
                {
                    continue;
                }
                ItemProto item = LDB.items != null ? LDB.items.Select(def.ItemId) : null;
                if (item == null)
                {
                    Plugin.Log.LogWarning(string.Format("{0} 物品来源（{1}）：找不到物品 {2}，跳过。", Tag, stage, def.ItemId));
                    continue;
                }

                string keyBefore = item.MiningFrom ?? string.Empty;
                string textBefore = item.miningFrom ?? string.Empty;
                // 专用键永不复用原 MiningFrom（可能是矿簇/其它物品共享键）。
                string key = !string.IsNullOrEmpty(def.SourceKey)
                    ? def.SourceKey
                    : "MechDawn_Item_" + def.ItemId + "_MiningFrom";
                string expect = chinese ? def.SourceCn : def.SourceEn;

                try
                {
                    DspCoreLocalization.Register(key, def.SourceEn, def.SourceCn);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "{0} 物品来源（{1}）：登记键「{2}」译文失败（仍直写当前语言显示）：{3}",
                        Tag, stage, key, ex.Message));
                }

                item.MiningFrom = key;
                item.miningFrom = expect;

                bool ok = item.MiningFrom == key && item.miningFrom == expect;
                applied++;
                Plugin.Log.LogInfo(string.Format(
                    "{0} 物品来源（{1}）{2}：键「{3}」→「{4}」；显示「{5}」→「{6}」（CN「{7}」/ EN「{8}」）；[自检] {9}",
                    Tag, stage, def.ItemId,
                    string.IsNullOrEmpty(keyBefore) ? "(空)" : keyBefore, key,
                    string.IsNullOrEmpty(textBefore) ? "(空)" : textBefore, expect,
                    def.SourceCn, def.SourceEn, ok ? "PASS" : "FAIL"));
                if (!ok)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "{0} 物品来源自检失败（{1}）：物品 {2} 期望键「{3}」/ 显示「{4}」，实际键「{5}」/ 显示「{6}」。",
                        Tag, stage, def.ItemId, key, expect, item.MiningFrom, item.miningFrom));
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} 物品来源覆盖（{1}）：{2} 项。", Tag, stage, applied));
        }

        /// <summary>
        /// 登记一次 DataPostLoad 复核：DSPCore 在 DataFinalFixes 后重建派生缓存时会重新调用
        /// `ItemProto.Preload()`，此时新专用键还没注入游戏串表，`miningFrom` 会被 `Translate()`
        /// 刷成键名本身；这里在派生缓存重建完成后把显示文案再落一次。只登记一次，失败仅告警。
        /// </summary>
        private static void RegisterSourcePostLoad()
        {
            if (sourcePostLoadHooked)
            {
                return;
            }
            sourcePostLoadHooked = true;
            try
            {
                Plugin.Mod.DataPostLoad(ctx => ApplySourceOverrides(IsChinese(), "PostLoad"), o =>
                {
                    o.Priority = 100;
                    o.Purpose = "Mechanical Dawn rare-vein item source reapply";
                });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 登记 PostLoad 来源复核失败（来源显示可能被派生缓存重建刷成键名，切一次语言可恢复）：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 查找 / 工具
        /// <summary>按「产物物品 ID」找矿簇（不硬编码 EVeinType 枚举值；矿脉名只看 type，见 Worldgen/NOTES.md）。</summary>
        private static VeinProto FindVeinByMiningItem(int itemId)
        {
            try
            {
                if (LDB.veins == null || LDB.veins.dataArray == null)
                {
                    return null;
                }
                VeinProto[] arr = LDB.veins.dataArray;
                for (int i = 0; i < arr.Length; i++)
                {
                    VeinProto v = arr[i];
                    if (v != null && v.MiningItem == itemId)
                    {
                        return v;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 遍历 LDB.veins 失败：" + ex.Message);
            }
            return null;
        }

        /// <summary>当前语言是否为简体中文（决定直写显示字段用 CN 还是 EN）。</summary>
        private static bool IsChinese()
        {
            try
            {
                int count = Localization.LanguageCount;
                if (count <= 0)
                {
                    return true;
                }
                int index = Localization.CurrentLanguageIndex;
                if (index < 0 || index >= count)
                {
                    return true;
                }
                Localization.Language lang = Localization.Languages[index];
                return lang == null || lang.lcId == Localization.LCID_ZHCN;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// 改一个本地化键：① `EditTranslation` 登记（对下次加载语言/切换语言持久生效）；
        /// ② 尽力写入**当前语言的串表**，让本会话立即生效（`EditTranslations` 只在 LoadLanguage 后置跑）。
        /// </summary>
        private static void EditKey(string key, string en, string cn, bool chinese, string what)
        {
            if (string.IsNullOrEmpty(key))
            {
                Plugin.Log.LogWarning(string.Format("{0} {1}：本地化键为空，跳过。", Tag, what));
                return;
            }
            try
            {
                DspCoreLocalization.Register(key, en, cn);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(string.Format("{0} {1}：EditTranslation(「{2}」) 失败：{3}", Tag, what, key, ex.Message));
                return;
            }

            bool live = TryWriteCurrentStrings(key, chinese ? cn : en);
            Plugin.Log.LogInfo(string.Format(
                "{0} {1}：键「{2}」→ CN「{3}」/ EN「{4}」{5}",
                Tag, what, key, cn, en,
                live ? "（已写入当前语言串表，本会话立即生效）" : "（仅登记，待下次加载语言后生效）"));
        }

        /// <summary>把新文案写进 `Localization.currentStrings[namesIndexer[key]]`（反射，失败只告警一次）。</summary>
        private static bool TryWriteCurrentStrings(string key, string value)
        {
            if (reflectBroken)
            {
                return false;
            }
            try
            {
                if (namesIndexerField == null)
                {
                    namesIndexerField = typeof(Localization).GetField(
                        "namesIndexer", BindingFlags.Static | BindingFlags.NonPublic);
                }
                if (currentStringsField == null)
                {
                    currentStringsField = typeof(Localization).GetField(
                        "currentStrings", BindingFlags.Static | BindingFlags.NonPublic);
                }
                if (namesIndexerField == null || currentStringsField == null)
                {
                    reflectBroken = true;
                    Plugin.Log.LogWarning(Tag + " 反射取不到 Localization.namesIndexer / currentStrings，" +
                                               "本会话改名要等重新加载语言才可见（EditTranslation 已登记，不丢）。");
                    return false;
                }

                Dictionary<string, int> indexer = namesIndexerField.GetValue(null) as Dictionary<string, int>;
                string[] current = currentStringsField.GetValue(null) as string[];
                if (indexer == null || current == null)
                {
                    return false;
                }

                int at;
                if (!indexer.TryGetValue(key, out at))
                {
                    Plugin.Log.LogWarning(string.Format(
                        "{0} 键「{1}」不在 Localization.namesIndexer 里（拼写不符？），串表未更新。", Tag, key));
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
                reflectBroken = true;
                Plugin.Log.LogWarning(Tag + " 写当前语言串表失败：" + ex.Message);
                return false;
            }
        }

        private static void WarnSharedOnce(string note)
        {
            if (warnedSharedKey)
            {
                return;
            }
            warnedSharedKey = true;
            Plugin.Log.LogWarning(Tag + " 本地化键共用：" + note + "（无法两全，已按可用方案落地）。");
        }

        private static string JoinInts(int[] values)
        {
            if (values == null || values.Length == 0)
            {
                return string.Empty;
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }
                sb.Append(values[i]);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ 日志与自检
        private static void LogSummary(ItemProto item, VeinProto vein, RenameDef def, bool chinese,
            string fuelBefore, string nameBefore, string fromKey, string fromTextBefore,
            string veinKey, string veinNameBefore, bool fuelRebuilt,
            bool fromHandled, string fromCn, string fromEn, string veinCn, string veinEn)
        {
            Plugin.Log.LogInfo(string.Format(
                "{0} {1}「{2}」→「{3}」改造完成（语言={4}）",
                Tag, def.ItemId, nameBefore, chinese ? def.Cn : def.En, chinese ? "zh-CN" : "非 zh-CN"));

            if (def.ClearFuel)
            {
                Plugin.Log.LogInfo(string.Format(
                    "{0}   燃料语义：{1} → HeatValue={2} FuelType={3} ReactorInc={4} DescFields=[{5}]；fuelNeeds 已重建={6}",
                    Tag, fuelBefore, item.HeatValue, item.FuelType, item.ReactorInc,
                    JoinInts(item.DescFields), fuelRebuilt));
            }

            Plugin.Log.LogInfo(string.Format(
                "{0}   「来源」文案：键「{1}」（原显示「{2}」）→ {3}",
                Tag,
                string.IsNullOrEmpty(fromKey) ? "(空)" : fromKey,
                fromTextBefore,
                fromHandled ? "「" + (chinese ? fromCn : fromEn) + "」" : "跳过"));

            Plugin.Log.LogInfo(string.Format(
                "{0}   矿簇名：键「{1}」（原显示「{2}」）→ {3}",
                Tag,
                string.IsNullOrEmpty(veinKey) ? "(无矿簇)" : veinKey,
                veinNameBefore,
                veinCn == null ? "跳过" : "「" + (chinese ? veinCn : veinEn) + "」"));

            // 残留核查（Type / GridIndex / Description / StackSize 等，按矿石语义逐条给出结论）
            Plugin.Log.LogInfo(string.Format(
                "{0}   残留核查：Type={1}({2}) GridIndex={3} StackSize={4} Productive={5} Description键「{6}」IconPath「{7}」",
                Tag, (int)item.Type, ItemTypeText(item.Type), item.GridIndex, item.StackSize,
                item.Productive, item.Description, item.IconPath));
            Plugin.Log.LogInfo(string.Format(
                "{0}   图标接线：物品图标 `ItemProto._iconSprite`（CustomIcons 已覆盖）；" +
                "矿簇图标是独立字段 `VeinProto._iconSprite`（IconPath「{1}」，GameFull.cs:295243/295267）" +
                "→ 需额外接线。",
                Tag, vein != null ? vein.IconPath : "(无矿簇)"));

            // 文案残留核查：描述正文若仍出现旧名，给出可直接使用的覆盖调用（不擅自改文案）
            AuditDescription("物品描述", item.Description, item.description, def.OldKey);
            if (vein != null)
            {
                AuditDescription("矿簇描述", vein.Description, vein.description, def.OldKey);
            }
        }

        private static void AuditDescription(string what, string key, string text, string oldKey)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }
            if (!string.IsNullOrEmpty(oldKey) && !string.IsNullOrEmpty(text)
                && text.IndexOf(oldKey, StringComparison.Ordinal) >= 0)
            {
                Plugin.Log.LogWarning(string.Format(
                    "{0} 残留：{1}键「{2}」的正文仍含「{3}」→「{4}」。文案未自动覆盖（内容属文案范畴）；" +
                    "如需修改请调用 LocalizationModule.EditTranslation(\"{2}\", \"<EN 文案>\", \"<CN 文案>\", \"\")。",
                    Tag, what, key, oldKey, text));
            }
            else
            {
                Plugin.Log.LogInfo(string.Format("{0} 残留核查：{1}键「{2}」未发现旧名「{3}」。",
                    Tag, what, key, oldKey));
            }
        }

        private static void Verify(ItemProto item, VeinProto vein, RenameDef def, bool chinese,
            string fromKey, string fromCn, string fromEn, string veinCn, string veinEn)
        {
            int fails = 0;

            if (def.ClearFuel)
            {
                bool ok = item.HeatValue == 0L
                          && item.FuelType == 0
                          && item.ReactorInc == 0f
                          && item.DescFields != null
                          && item.DescFields.Length == OreDescFields.Length
                          && item.DescFields[0] == OreDescFields[0]
                          && item.DescFields[1] == OreDescFields[1];
                fails += ok ? 0 : 1;
                Plugin.Log.LogInfo(string.Format("{0}   [自检] 燃料字段归零 + DescFields=[0,40]：{1}",
                    Tag, ok ? "PASS" : "FAIL"));
            }

            string expectName = chinese ? def.Cn : def.En;
            bool nameOk = item.name == expectName;
            fails += nameOk ? 0 : 1;
            Plugin.Log.LogInfo(string.Format("{0}   [自检] 物品显示名 ==「{1}」：{2}（实际「{3}」）",
                Tag, expectName, nameOk ? "PASS" : "FAIL", item.name));

            if (!string.IsNullOrEmpty(fromKey) && fromCn != null)
            {
                string expectFrom = chinese ? fromCn : fromEn;
                bool ok = item.miningFrom == expectFrom;
                fails += ok ? 0 : 1;
                Plugin.Log.LogInfo(string.Format("{0}   [自检] 来源文案 ==「{1}」：{2}（实际「{3}」）",
                    Tag, expectFrom, ok ? "PASS" : "FAIL", item.miningFrom));
            }

            if (vein != null && veinCn != null)
            {
                string expectVein = chinese ? veinCn : veinEn;
                bool ok = vein.name == expectVein;
                fails += ok ? 0 : 1;
                Plugin.Log.LogInfo(string.Format("{0}   [自检] 矿簇名 ==「{1}」：{2}（实际「{3}」）",
                    Tag, expectVein, ok ? "PASS" : "FAIL", vein.name));
            }

            if (fails == 0)
            {
                Plugin.Log.LogInfo(Tag + "   自检结果：全部 PASS（数据结构已对齐「陨铁=矿石」语义）。");
            }
            else
            {
                Plugin.Log.LogWarning(string.Format("{0}   自检结果：{1} 项 FAIL，请按上表定位。", Tag, fails));
            }
        }

        private static string ItemTypeText(EItemType type)
        {
            switch (type)
            {
                case EItemType.Resource:
                    return "自然资源";
                case EItemType.Material:
                    return "材料";
                case EItemType.Component:
                    return "组件";
                case EItemType.Product:
                    return "产物";
                case EItemType.Logistics:
                    return "物流";
                case EItemType.Production:
                    return "生产设施";
                case EItemType.Decoration:
                    return "装饰";
                case EItemType.Matrix:
                    return "矩阵";
                default:
                    return "其他";
            }
        }
    }
}
