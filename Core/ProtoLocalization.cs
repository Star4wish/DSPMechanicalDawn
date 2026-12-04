using System;

namespace DSPMechDawn
{
    /// <summary>
    /// 文案落地层：把 Prototype 上的「本地化键」翻译成当前语言的显示名。
    ///
    /// 【为什么必须单独做一次】
    /// `ProtoRegistry.RegisterItem/RegisterTech/RegisterRecipe` 只把 `Name/Desc` 字段写成键
    /// （如 `MechDawn_Item_45001_Name`），真正的中文显示名来自 `ItemProto.refreshTranslation()` 之类的方法
    /// （`name = Name.Translate()`，GameFull.cs:291167 / 295255）。引擎只在原版 proto 的 Preload 里调用这些方法，
    /// **对 LDBTool/CommonAPI 后注入的 proto 不会再调**，于是 UI 里直接显示键名（0.4.0 实测：物品/科技/配方名
    /// 全是 `MechDawn_*_Name`，矿名停在原版）。
    ///
    /// 【覆盖范围】
    /// - 全部 ItemProto / RecipeProto / TechProto / VeinProto：LDB 就绪后统一刷新一次。
    ///   刷新是幂等的（`Translate()` 对非键文本原样返回），因此对原版 proto 无副作用；
    /// - 与 `VanillaItemCompat`（陨铁改造）配合：该类先把新译文写进当前语言串表，本类随后统一刷新，
    ///   所以「矿簇名 / 来源文案 / 物品名」一起生效。
    ///
    /// 【时机】
    /// 由 `Injector.TryApplyPostEdits()` 在 EditProto 之后调用（每帧重试直到成功）；
    /// 另在 `Injector.OnLoadingFinished()` 再兜底一次（`.Applied` 幂等，重复调用无成本）。
    /// </summary>
    internal static class ProtoLocalization
    {
        private const string Tag = "[文案]";

        private static bool applied;

        /// <summary>看门狗：LDBTool 在 `Post loading is complete!` 之后还会 `Calling ItemProto init functions...`
        /// 重建/重预载 proto（实测会把 name 打回键），所以落地之后仍要盯一段时间，发现回退就补刷。</summary>
        private static int watchdogChecks;
        private static int stableChecks;
        private static bool seenTranslated;
        private static bool watchdogDone;
        private static float nextWatchdog;
        private const int WatchdogMaxChecks = 240;   // 0.5s 一次，最长 2 分钟
        private const int WatchdogStableNeeded = 30; // 连续 15 秒都是译文才算稳定
        private const float WatchdogInterval = 0.5f;

        /// <summary>是否已完成刷新（供 Plugin / DevConsole 查询）。</summary>
        internal static bool Applied
        {
            get { return applied; }
        }

        /// <summary>最近一次刷新的统计（诊断用）。</summary>
        internal static string Summary { get; private set; }

        internal static void Apply()
        {
            if (applied)
            {
                return;
            }
            try
            {
                if (Refresh(true))
                {
                    applied = true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 刷新失败（下一帧重试）：" + ex);
            }
        }

        /// <summary>由 Plugin.Update 每帧调用：发现名字回退成键就补刷（有次数上限，正常 1~3 次即稳定）。</summary>
        internal static void Tick()
        {
            if (watchdogDone)
            {
                return;
            }
            // 主菜单早期 LDB 还是空的/半初始化：此时探测没有意义，也不能消耗看门狗预算。
            if (!IsLdbReady())
            {
                return;
            }
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now < nextWatchdog)
            {
                return;
            }
            nextWatchdog = now + WatchdogInterval;
            watchdogChecks++;
            try
            {
                if (NeedsRefresh())
                {
                    stableChecks = 0;
                    if (Refresh(false))
                    {
                        seenTranslated = true;
                        Plugin.Log.LogWarning(Tag + " 检测到名字被重置为键（LDBTool 收尾重建），已补刷一次（第 " +
                                              watchdogChecks + " 次检查）");
                        applied = true;
                    }
                    return;
                }

                // 已能翻出译文：连续稳定一段时间后收工，避免整局都在轮询。
                if (IsProbeTranslated())
                {
                    seenTranslated = true;
                    stableChecks++;
                    if (stableChecks >= WatchdogStableNeeded)
                    {
                        watchdogDone = true;
                        Plugin.Log.LogInfo(Tag + " 名字已稳定（连续 " + stableChecks + " 次检查均为译文），看门狗收工。");
                        return;
                    }
                }
                else if (seenTranslated)
                {
                    stableChecks = 0;
                }
                if (watchdogChecks >= WatchdogMaxChecks)
                {
                    watchdogDone = true;
                    Plugin.Log.LogWarning(Tag + " 看门狗达到检查上限仍未稳定，停止轮询（当前状态：" + Summary + "）");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 看门狗补刷失败：" + ex.Message);
            }
        }

        /// <summary>LDB 是否已真正就绪（主菜单阶段 dataArray 只有 0/个位数）。</summary>
        private static bool IsLdbReady()
        {
            return LDB.items != null && LDB.items.dataArray != null && LDB.items.dataArray.Length > 100
                   && LDB.recipes != null && LDB.recipes.dataArray != null && LDB.recipes.dataArray.Length > 50;
        }

        /// <summary>抽查几个代表原型：只要 name 仍等于「MechDawn_*」键就认为需要重刷。</summary>
        private static bool NeedsRefresh()
        {
            if (LDB.items == null || LDB.items.dataArray == null || LDB.items.dataArray.Length == 0)
            {
                return false;
            }
            int[] probeItems = new int[] { 6100, 6180, 2705 };
            for (int i = 0; i < probeItems.Length; i++)
            {
                ItemProto proto = LDB.items.Select(probeItems[i]);
                if (proto == null)
                {
                    continue;
                }
                if (LooksUntranslated(proto.Name, proto.name))
                {
                    return true;
                }
            }
            TechProto tech = LDB.techs != null ? LDB.techs.Select(1905) : null;
            if (tech != null && LooksUntranslated(tech.Name, tech.name))
            {
                return true;
            }
            return false;
        }

        /// <summary>是否至少有一个代表原型已经翻出译文（用于判断「稳定」）。</summary>
        private static bool IsProbeTranslated()
        {
            ItemProto proto = LDB.items != null ? LDB.items.Select(6100) : null;
            if (proto == null)
            {
                return false;
            }
            return !LooksUntranslated(proto.Name, proto.name);
        }

        private static bool LooksUntranslated(string key, string current)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(current))
            {
                return false;
            }
            return key == current && key.StartsWith("MechDawn_", StringComparison.Ordinal);
        }

        private static bool Refresh(bool verbose)
        {
            if (LDB.items == null || LDB.items.dataArray == null || LDB.items.dataArray.Length == 0)
            {
                return false;
            }
            if (LDB.recipes == null || LDB.recipes.dataArray == null || LDB.techs == null || LDB.techs.dataArray == null)
            {
                return false;
            }
            // EditProto（CommonAPI 用新 proto 覆盖原版配方）在收尾之后才落地；
            // 若目标配方还不在 LDB 里，宁可等下一帧。
            if (LDB.recipes.Select(150) == null)
            {
                return false;
            }

            int items = RefreshItems();
            int veins = RefreshVeins();
            int recipes = RefreshRecipes();
            int techs = RefreshTechs();
            ApplyFinishes();

            Summary = string.Format("物品 {0} / 矿簇 {1} / 配方 {2} / 科技 {3}", items, veins, recipes, techs);
            if (verbose)
            {
                Plugin.Log.LogInfo(Tag + " 显示名已落地（" + Summary + "）；样例：6100=「" + SampleName(6100) +
                                   "」，1905=「" + SampleTechName(1905) + "」");

                string bad = FindUntranslated();
                if (bad != null)
                {
                    Plugin.Log.LogWarning(Tag + " 仍有未落地的原型：" + bad);
                }
            }
            return true;
        }

        /// <summary>
        /// 〔0.4.1 / 0.5.0 / 0.6.0 更新〕个别原型的"稀有资源"语义收尾（第 7 项）：
        /// 6100 段里的 1002 是地中海的单质铜（〔0.8.0〕由原版 1002 改名），0.6.0 起出生星使用独立矿脉原型「单质铜脉」（type=15），
        /// 所以这里把物品的「来源」文案同步成「单质铜脉（稀有）」，配合金色图标，让它在 UI 里一眼是稀有资源。
        /// 直接写 Name/MiningFrom 两个字段（键=文案本身），后续 RefreshTranslation 也只会把它翻成自身。
        /// </summary>
        private static void ApplyFinishes()
        {
            try
            {
                ItemProto rareCopper = LDB.items != null ? LDB.items.Select(1002) : null;
                if (rareCopper != null)
                {
                    const string from = "单质铜脉（稀有）";
                    if (rareCopper.MiningFrom != from)
                    {
                        rareCopper.MiningFrom = from;
                    }
                    if (rareCopper.miningFrom != from)
                    {
                        rareCopper.miningFrom = from;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(Tag + " 稀有资源收尾失败：" + ex.Message);
            }
        }
        private static int RefreshItems()
        {
            int n = 0;
            ItemProto[] all = LDB.items.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                ItemProto proto = all[i];
                if (proto == null)
                {
                    continue;
                }
                proto.RefreshTranslation();
                n++;
            }
            return n;
        }

        private static int RefreshVeins()
        {
            int n = 0;
            if (LDB.veins == null || LDB.veins.dataArray == null)
            {
                return 0;
            }
            VeinProto[] all = LDB.veins.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                VeinProto proto = all[i];
                if (proto == null)
                {
                    continue;
                }
                proto.RefreshTranslation();
                n++;
            }
            return n;
        }

        private static int RefreshRecipes()
        {
            int n = 0;
            RecipeProto[] all = LDB.recipes.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto proto = all[i];
                if (proto == null)
                {
                    continue;
                }
                proto.RefreshTranslation();
                n++;
            }
            return n;
        }

        private static int RefreshTechs()
        {
            int n = 0;
            TechProto[] all = LDB.techs.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                TechProto proto = all[i];
                if (proto == null)
                {
                    continue;
                }
                proto.RefreshTranslation();
                n++;
            }
            return n;
        }

        private static string SampleName(int id)
        {
            ItemProto proto = LDB.items.Select(id);
            return proto == null ? "缺" : proto.name;
        }

        private static string SampleTechName(int id)
        {
            TechProto proto = LDB.techs.Select(id);
            return proto == null ? "缺" : proto.name;
        }

        /// <summary>自检：仍有「name 等于本地化键」的原型（说明漏刷新）。</summary>
        private static string FindUntranslated()
        {
            ItemProto[] all = LDB.items.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                ItemProto proto = all[i];
                if (proto == null || string.IsNullOrEmpty(proto.Name))
                {
                    continue;
                }
                if (proto.Name == proto.name && proto.Name.StartsWith("MechDawn_", StringComparison.Ordinal))
                {
                    return "物品 " + proto.ID + "（" + proto.Name + "）";
                }
            }
            TechProto[] techs = LDB.techs.dataArray;
            for (int i = 0; i < techs.Length; i++)
            {
                TechProto proto = techs[i];
                if (proto == null || string.IsNullOrEmpty(proto.Name))
                {
                    continue;
                }
                if (proto.Name == proto.name && proto.Name.StartsWith("MechDawn_", StringComparison.Ordinal))
                {
                    return "科技 " + proto.ID + "（" + proto.Name + "）";
                }
            }
            return null;
        }
    }
}
