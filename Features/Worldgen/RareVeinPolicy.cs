using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 一次「稀有矿过滤」的统计结果（按星球 id 记录，工厂加载时打印给 Lead 核对）。
    /// 生成阶段同一星球可能被重算多次（扫描副本 + 真实星球），统计取最近一次的值并累计运行次数。
    /// </summary>
    internal sealed class RareFilterStat
    {
        /// <summary>本星球上执行过滤的次数（>1 属正常：扫描线程一次、计算线程一次）。</summary>
        internal int RunCount;

        /// <summary>过滤前有效矿脉细胞数（id == 下标 的格子）。</summary>
        internal int OriginalCells;

        internal int RemovedCells;
        internal int RemovedGroups;
        internal long RemovedAmount;
        internal int KeptCells;
        internal int KeptGroups;

        /// <summary>被移除的稀有矿按产物 item 聚合的储量（日志用）。</summary>
        internal readonly Dictionary<int, long> RemovedByProduct = new Dictionary<int, long>();

        /// <summary>合并一次新的过滤结果：数值取最新（同 seed 结果确定，重复运行结果一致）。</summary>
        internal void Merge(RareFilterStat other)
        {
            if (other == null)
            {
                return;
            }
            RunCount++;
            OriginalCells = other.OriginalCells;
            RemovedCells = other.RemovedCells;
            RemovedGroups = other.RemovedGroups;
            RemovedAmount = other.RemovedAmount;
            KeptCells = other.KeptCells;
            KeptGroups = other.KeptGroups;
            RemovedByProduct.Clear();
            foreach (KeyValuePair<int, long> pair in other.RemovedByProduct)
            {
                RemovedByProduct[pair.Key] = pair.Value;
            }
        }
    }

    /// <summary>
    /// 「地中海类型」判定 + 稀有矿脉判定（设计 §6.2 / §6.3 / §15.1 / §22.8 ⑦；E.1 v1.8⑤、v1.11①）。
    ///
    /// 判定依据（引擎真值，行号见 NOTES.md 与 _scratch/GameFull.cs）：
    ///  * PlanetData.theme 是主题 id，主题表 LDB.themes（ThemeProto）在会话内恒定：
    ///      - ThemeProto.Distribute == EThemeDistribute.Birth：引擎里「出生主题」全库唯一，
    ///        原版地中海（主题 id=1、PlanetType=Ocean）就是 Birth 分布，CreateGalaxy 末尾靠它扫 birthPlanetId；
    ///      - ThemeProto.PlanetType == EPlanetType.Ocean：「地中海类型」在引擎侧就是 Ocean 星球；
    ///      - DisplayName / Name / SID 含「地中海 / mediterranean」。
    ///    三条依据可分别开关，另有 Worldgen.MediterraneanThemes 显式指定主题 id（最高优先级，兼容正式版改名）。
    ///
    /// 稀有矿定义（设计原话：陨铁 1011 / 金伯利 1012 / 分形硅 1013 / 光栅石 1014 / 单极磁石 1016 / 天然铜 6180）：
    ///  * EVeinType >= Fireice(8) 即原版 7 种珍奇矿脉（可燃冰/金伯利/分形硅/光栅石/刺笋/…/单极磁石）；
    ///  * 另按「产物 item」兜底（默认 1011,1012,1013,1014,1016,6180）：本 MOD 的天然铜借 Copper(2) 外观 +
    ///    productId=6180，只靠类型判定抓不到；该列表同时覆盖 MOD 对原版矿种的改名。
    ///  * **普通矿 Iron(1)..Oil(7) 永不删除**——设计只要求删稀有矿，其他星球必须保留普通矿供开采。
    ///
    /// 过滤实现：在 PlanetData.SummarizeVeinGroups 之前重写 PlanetRawData.veinPool（两阶段提交），
    /// 聚合表 / PlanetFactory / 矿机 / 存档全部自动继承（与 §6.5 出生星注入同一机制，见 NOTES §2/§4.1）。
    /// </summary>
    internal static class RareVeinPolicy
    {
        /// <summary>地中海判定结果（Is + 依据，依据会打进日志，便于实机核对为何算/不算地中海）。</summary>
        internal struct MedVerdict
        {
            internal bool Is;
            internal string Reason;
        }

        // ---- 配置（由 WorldgenFeature.Install 写入）----
        internal static bool Enabled;
        private static int _rareMinType = (int)EVeinType.Fireice;
        private static bool _byDistribute = true;
        private static bool _byPlanetType = true;
        private static readonly List<int> _medThemeIds = new List<int>();
        private static readonly List<int> _rareProductIds = new List<int>();
        private static readonly List<string> _medKeywords = new List<string>();

        /// <summary>主题 id → 判定结果缓存（LDB.themes 在会话内不变，且工厂/扫描线程会反复问）。</summary>
        private static readonly Dictionary<int, MedVerdict> _themeVerdicts = new Dictionary<int, MedVerdict>();
        private static readonly object _lock = new object();

        internal static void Configure(bool enabled, int rareMinType, bool byDistribute, bool byPlanetType,
            string medThemeIds, string rareProductIds, string medNameKeywords)
        {
            Enabled = enabled;
            // 下限只允许落在 1..Mag，越界时回退 Fireice（8）
            if (rareMinType < (int)EVeinType.Iron || rareMinType > (int)EVeinType.Mag)
            {
                rareMinType = (int)EVeinType.Fireice;
            }
            _rareMinType = rareMinType;
            _byDistribute = byDistribute;
            _byPlanetType = byPlanetType;
            ParseIntList(medThemeIds, _medThemeIds);
            ParseIntList(rareProductIds, _rareProductIds);
            ParseStringList(medNameKeywords, _medKeywords);
            lock (_lock)
            {
                _themeVerdicts.Clear();
            }
        }

        /// <summary>配置摘要（安装日志用）。</summary>
        internal static string DescribeConfig()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("启用=").Append(Enabled ? "是" : "否");
            sb.Append("；稀有矿判定=EVeinType>=").Append(_rareMinType)
              .Append("（").Append(((EVeinType)_rareMinType).ToString()).Append("）或产物∈{")
              .Append(JoinInts(_rareProductIds)).Append('}');
            sb.Append("；地中海判定=");
            List<string> rules = new List<string>();
            if (_medThemeIds.Count > 0)
            {
                rules.Add("配置 id {" + JoinInts(_medThemeIds) + "}");
            }
            if (_byDistribute)
            {
                rules.Add("主题分布=Birth");
            }
            if (_byPlanetType)
            {
                rules.Add("星球类型=Ocean");
            }
            if (_medKeywords.Count > 0)
            {
                rules.Add("主题名关键词 {" + string.Join("、", _medKeywords.ToArray()) + "}");
            }
            sb.Append(rules.Count == 0 ? "（无，全部判否）" : string.Join(" | ", rules.ToArray()));
            return sb.ToString();
        }

        // ================= 判定 =================

        /// <summary>判定星球是否「地中海类型」（带缓存与依据）。</summary>
        internal static MedVerdict Evaluate(PlanetData planet)
        {
            MedVerdict verdict = new MedVerdict();
            if (planet == null)
            {
                verdict.Reason = "星球为 null";
                return verdict;
            }
            if (!Enabled)
            {
                verdict.Reason = "Worldgen.OnlyMediterraneanRareVeins=false";
                return verdict;
            }
            if (planet.type == EPlanetType.Gas)
            {
                // 气态巨星不生成矿脉，没有稀有矿问题；判否并给出依据，避免日志里出现「错误地中海」。
                verdict.Reason = "气态巨星（引擎不生成矿脉）";
                return verdict;
            }
            int themeId = planet.theme;
            if (themeId <= 0)
            {
                verdict.Reason = "主题 id 无效";
                return verdict;
            }
            lock (_lock)
            {
                MedVerdict cached;
                if (_themeVerdicts.TryGetValue(themeId, out cached))
                {
                    return cached;
                }
            }
            verdict = EvaluateTheme(themeId);
            lock (_lock)
            {
                _themeVerdicts[themeId] = verdict;
            }
            return verdict;
        }

        private static MedVerdict EvaluateTheme(int themeId)
        {
            MedVerdict verdict = new MedVerdict();
            ThemeProto theme = TrySelectTheme(themeId);
            string themeName = theme == null ? "?" : (theme.DisplayName ?? "?");

            if (_medThemeIds.Contains(themeId))
            {
                verdict.Is = true;
                verdict.Reason = string.Format("配置指定（Worldgen.MediterraneanThemes 含 {0}）", themeId);
                return verdict;
            }
            if (theme == null)
            {
                verdict.Reason = string.Format("主题 {0} 在 LDB.themes 里不存在", themeId);
                return verdict;
            }
            if (_byDistribute && theme.Distribute == EThemeDistribute.Birth)
            {
                verdict.Is = true;
                verdict.Reason = string.Format("主题{0}({1}) 分布=Birth（引擎唯一出生主题）", themeId, themeName);
                return verdict;
            }
            if (_byPlanetType && theme.PlanetType == EPlanetType.Ocean)
            {
                verdict.Is = true;
                verdict.Reason = string.Format("主题{0}({1}) 星球类型=Ocean（地中海类型）", themeId, themeName);
                return verdict;
            }
            string hit = MatchKeyword(theme);
            if (hit != null)
            {
                verdict.Is = true;
                verdict.Reason = string.Format("主题{0}({1}) 名称含关键词「{2}」", themeId, themeName, hit);
                return verdict;
            }
            verdict.Reason = string.Format("主题{0}({1}/{2}) 非地中海：分布={3}，名称未命中关键词",
                themeId, themeName, theme.PlanetType, theme.Distribute);
            return verdict;
        }

        /// <summary>单个细胞是否稀有矿（类型下限 ∪ 产物集合；普通矿 1..7 恒为 false）。</summary>
        internal static bool IsRareVein(VeinData vein)
        {
            if (vein.type != EVeinType.None && (int)vein.type >= _rareMinType)
            {
                return true;
            }
            return vein.productId != 0 && _rareProductIds.Contains(vein.productId);
        }

        // ================= raw 池过滤（生成阶段）=================

        /// <summary>
        /// 把 PlanetRawData.veinPool 里的稀有矿脉全部丢掉，普通矿保留，并把 groupIndex 重排成 1..N 连续。
        /// 两阶段提交：先在内存里算好 kept 列表，全部成功后才改 raw（任何异常都不会出现「删了没补」的死档）。
        /// 幂等：同一份 raw 再跑一次时 RemovedCells == 0，直接返回、不改动。
        /// </summary>
        internal static RareFilterStat FilterRaw(PlanetRawData raw)
        {
            RareFilterStat stat = new RareFilterStat();
            if (raw == null || raw.veinPool == null)
            {
                return stat;
            }
            VeinData[] pool = raw.veinPool;
            int cursor = raw.veinCursor;
            if (cursor > pool.Length)
            {
                cursor = pool.Length;
            }
            if (cursor <= 1)
            {
                return stat;
            }

            List<VeinData> kept = new List<VeinData>(cursor);
            Dictionary<int, int> groupMap = new Dictionary<int, int>(64);
            HashSet<int> removedGroupIds = new HashSet<int>();

            for (int i = 1; i < cursor; i++)
            {
                VeinData vein = pool[i];
                if (vein.id != i)
                {
                    continue; // 空槽（索引 0 / 已回收）不参与统计
                }
                stat.OriginalCells++;
                if (IsRareVein(vein))
                {
                    stat.RemovedCells++;
                    stat.RemovedAmount += vein.amount;
                    removedGroupIds.Add(vein.groupIndex);
                    long previous;
                    stat.RemovedByProduct.TryGetValue(vein.productId, out previous);
                    stat.RemovedByProduct[vein.productId] = previous + vein.amount;
                    continue;
                }

                int newGroup;
                if (!groupMap.TryGetValue(vein.groupIndex, out newGroup))
                {
                    newGroup = groupMap.Count + 1;
                    groupMap[vein.groupIndex] = newGroup;
                }
                vein.groupIndex = (short)newGroup;
                // 重新入池前清掉运行期字段：id 由 AddVeinData 重写，其余在生成阶段本就是 0，
                // 这里只是防止「工厂已存在时再生成」把旧句柄带进新 raw。
                vein.id = 0;
                vein.hashAddress = 0;
                vein.combatStatId = 0;
                vein.minerCount = 0;
                vein.minerId0 = 0;
                vein.minerId1 = 0;
                vein.minerId2 = 0;
                vein.minerId3 = 0;
                vein.modelId = 0;
                vein.colliderId = 0;
                vein.minerBaseModelId = 0;
                vein.minerCircleModelId0 = 0;
                vein.minerCircleModelId1 = 0;
                vein.minerCircleModelId2 = 0;
                vein.minerCircleModelId3 = 0;
                kept.Add(vein);
            }

            stat.RemovedGroups = removedGroupIds.Count;
            stat.KeptCells = kept.Count;
            stat.KeptGroups = groupMap.Count;
            if (stat.RemovedCells == 0)
            {
                return stat; // 没有稀有矿 → 不动 raw（幂等，允许反复调用）
            }

            // ---- 提交 ----
            raw.veinCursor = 1;
            for (int i = 0; i < kept.Count; i++)
            {
                raw.AddVeinData(kept[i]);
            }
            return stat;
        }

        // ================= 工厂侧统计（只读，用于诊断日志）=================

        /// <summary>统计 PlanetFactory.veinPool 里稀有/普通矿的组数与细胞数（不修改任何数据）。</summary>
        internal static void CountFactoryVeins(VeinData[] pool, int cursor, out int rareGroups, out int rareCells,
            out long rareAmount, out int normalGroups, out int normalCells)
        {
            rareGroups = 0;
            rareCells = 0;
            rareAmount = 0L;
            normalGroups = 0;
            normalCells = 0;
            if (pool == null)
            {
                return;
            }
            if (cursor > pool.Length)
            {
                cursor = pool.Length;
            }
            HashSet<int> rareGroupIds = new HashSet<int>();
            HashSet<int> normalGroupIds = new HashSet<int>();
            for (int i = 1; i < cursor; i++)
            {
                VeinData vein = pool[i];
                if (vein.id != i)
                {
                    continue;
                }
                if (IsRareVein(vein))
                {
                    rareCells++;
                    rareAmount += vein.amount;
                    rareGroupIds.Add(vein.groupIndex);
                }
                else
                {
                    normalCells++;
                    normalGroupIds.Add(vein.groupIndex);
                }
            }
            rareGroups = rareGroupIds.Count;
            normalGroups = normalGroupIds.Count;
        }

        // ================= 描述辅助 =================

        internal static string DescribePlanet(PlanetData planet)
        {
            if (planet == null)
            {
                return "planet=null";
            }
            ThemeProto theme = TrySelectTheme(planet.theme);
            string themeText = theme == null
                ? string.Format("{0}(?)", planet.theme)
                : string.Format("{0}({1}/{2})", planet.theme, theme.DisplayName, theme.PlanetType);
            return string.Format("theme={0} 类型={1}", themeText, planet.type);
        }

        internal static string DescribeRemovedProducts(RareFilterStat stat)
        {
            if (stat == null || stat.RemovedByProduct.Count == 0)
            {
                return "";
            }
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<int, long> pair in stat.RemovedByProduct)
            {
                if (sb.Length > 0)
                {
                    sb.Append(" | ");
                }
                sb.Append("产物").Append(pair.Key).Append(" = ").Append(pair.Value.ToString("N0"));
            }
            return sb.ToString();
        }

        private static ThemeProto TrySelectTheme(int themeId)
        {
            try
            {
                if (LDB.themes == null)
                {
                    return null;
                }
                return LDB.themes.Select(themeId);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Worldgen] 查询主题 " + themeId + " 失败：" + ex.Message);
                return null;
            }
        }

        private static string MatchKeyword(ThemeProto theme)
        {
            if (theme == null || _medKeywords.Count == 0)
            {
                return null;
            }
            string displayName = theme.DisplayName ?? "";
            string name = theme.Name ?? "";
            string sid = theme.SID ?? "";
            for (int i = 0; i < _medKeywords.Count; i++)
            {
                string keyword = _medKeywords[i];
                if (displayName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0
                    || sid.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return keyword;
                }
            }
            return null;
        }

        private static void ParseIntList(string text, List<int> target)
        {
            target.Clear();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            string[] parts = text.Split(new char[] { ',', ';', ' ', '|', '、' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                int value;
                if (int.TryParse(parts[i].Trim(), out value) && value > 0 && !target.Contains(value))
                {
                    target.Add(value);
                }
            }
        }

        private static void ParseStringList(string text, List<string> target)
        {
            target.Clear();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            string[] parts = text.Split(new char[] { ',', ';', '|', '、' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string value = parts[i].Trim();
                if (value.Length > 0 && !target.Contains(value))
                {
                    target.Add(value);
                }
            }
        }

        private static string JoinInts(List<int> values)
        {
            if (values == null || values.Count == 0)
            {
                return "";
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }
                sb.Append(values[i]);
            }
            return sb.ToString();
        }
    }
}
