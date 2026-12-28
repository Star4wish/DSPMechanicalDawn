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

        // ---- 稀有矿（§6.2：EVeinType>=Fireice 或 RareVeinProducts）----
        internal int RemovedCells;
        internal int RemovedGroups;
        internal long RemovedAmount;
        internal int KeptCells;
        internal int KeptGroups;

        /// <summary>被移除的稀有矿按产物 item 聚合的储量（日志用）。</summary>
        internal readonly Dictionary<int, long> RemovedByProduct = new Dictionary<int, long>();

        // ---- 禁产矿（v3.0 §1.2：按行星 id 禁产表 + 出生恒星系钛兜底）----
        internal int BannedCells;
        internal int BannedGroups;
        internal long BannedAmount;

        /// <summary>其中由「行星 id 禁产表」移除的细胞/储量。</summary>
        internal int TableBannedCells;
        internal long TableBannedAmount;

        /// <summary>其中由「出生恒星系兜底删钛 1004」移除的细胞/储量（不在 id 表内的母星系行星）。</summary>
        internal int FallbackTitaniumCells;
        internal long FallbackTitaniumAmount;

        /// <summary>被移除的禁产矿按产物 item 聚合的储量（日志用）。</summary>
        internal readonly Dictionary<int, long> BannedByProduct = new Dictionary<int, long>();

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
            BannedCells = other.BannedCells;
            BannedGroups = other.BannedGroups;
            BannedAmount = other.BannedAmount;
            TableBannedCells = other.TableBannedCells;
            TableBannedAmount = other.TableBannedAmount;
            FallbackTitaniumCells = other.FallbackTitaniumCells;
            FallbackTitaniumAmount = other.FallbackTitaniumAmount;
            BannedByProduct.Clear();
            foreach (KeyValuePair<int, long> pair in other.BannedByProduct)
            {
                BannedByProduct[pair.Key] = pair.Value;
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
    /// 稀有矿定义（设计原话：陨铁 1011 / 金伯利 1012 / 分形硅 1013 / 光栅石 1014 / 单极磁石 1016 / 单质铜 1002）：
    ///  * EVeinType >= Fireice(8) 即原版 7 种珍奇矿脉（可燃冰/金伯利/分形硅/光栅石/刺笋/…/单极磁石）；
    ///  * 另按「产物 item」兜底（默认 1011,1012,1013,1014,1016,1002）：本 MOD 的单质铜借 Copper(2) 外观 +
    ///    productId=1002，只靠类型判定抓不到；该列表同时覆盖 MOD 对原版矿种的改名。
    ///  * **普通矿 Iron(1)..Oil(7) 默认保留**——§1.2 只通过独立的禁产表/母星系钛兜底显式删除 1003/1004/1006。
    ///
    /// 过滤实现：在 PlanetData.SummarizeVeinGroups 之前重写 PlanetRawData.veinPool（两阶段提交），
    /// 聚合表 / PlanetFactory / 矿机 / 存档全部自动继承（与 §6.5 出生星注入同一机制，见 NOTES §2/§4.1）。
    /// v3.0 §1.2 追加：除稀有矿过滤外，按 PlanetBanTable（行星 id → 禁产产物）与出生恒星系钛兜底
    /// （IsInBirthStarSystem）删除普通矿中的 1003/1004/1006；外星系普通矿不动。详见 NOTES §14。
    /// 注意：本类只提供规则与执行原语；是否执行 §1.2 由调用方 `WorldgenFeature.BanTableActive` 决定
    /// （新宇宙 / 带 FlagBanTable 位的 v0.16 存档才执行，0.15.0 旧 MOD 档不追溯）。
    /// </summary>
    internal static class RareVeinPolicy
    {
        // ================= v3.0 §1.2 固定出生星系删矿表（按行星 id）=================
        // 产物 item id（与 PlanetModelingManager.veinProducts 一致；见 NOTES §2 表）：
        //   1003=硅石（Silicium 矿脉）、1004=钛石（Titanium 矿脉）、1006=煤（Coal 矿脉）。
        // 101 熔岩 / 106 飓风石林：只删钛、保留硅；104 月球：删硅+钛+煤；105 极寒冻土：删硅+钛。
        internal const int ItemSiliconOre = 1003;
        internal const int ItemTitaniumOre = 1004;
        internal const int ItemCoalOre = 1006;

        private static readonly Dictionary<int, int[]> PlanetBanTable = new Dictionary<int, int[]>
        {
            { 101, new int[] { ItemTitaniumOre } },
            { 104, new int[] { ItemSiliconOre, ItemTitaniumOre, ItemCoalOre } },
            { 105, new int[] { ItemSiliconOre, ItemTitaniumOre } },
            { 106, new int[] { ItemTitaniumOre } },
        };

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

        // ================= §1.2 删矿规则查询 =================

        /// <summary>按行星 id 取禁产产物表（101/104/105/106）；没有规则返回 null。</summary>
        internal static int[] GetPlanetBannedProducts(int planetId)
        {
            int[] banned;
            return PlanetBanTable.TryGetValue(planetId, out banned) ? banned : null;
        }

        /// <summary>
        /// 星球是否属于「出生星所在的恒星系」（母星系）：以出生星所属 StarData 判断，
        /// 卫星/气态巨星/非常规行星都按 planet.star 归属，不做 id/轨道假设。
        /// 兜底顺序：galaxy.birthStarId → birthPlanetId/100（planet.id = star.id*100 + index + 1）→ star.index==0。
        /// </summary>
        internal static bool IsInBirthStarSystem(PlanetData planet)
        {
            if (planet == null)
            {
                return false;
            }
            GalaxyData galaxy = planet.galaxy;
            StarData star = planet.star;
            if (galaxy != null && galaxy.birthStarId > 0 && star != null)
            {
                return star.id == galaxy.birthStarId;
            }
            if (galaxy != null && galaxy.birthPlanetId > 0)
            {
                return planet.id / 100 == galaxy.birthPlanetId / 100;
            }
            return star != null && star.index == 0;
        }

        /// <summary>某产物在该星球是否属于禁产（按 id 表 ∪ 出生恒星系钛兜底）。</summary>
        internal static bool IsProductBanned(PlanetData planet, int productId)
        {
            if (planet == null)
            {
                return false;
            }
            int[] tableBans = GetPlanetBannedProducts(planet.id);
            if (ContainsProduct(tableBans, productId))
            {
                return true;
            }
            return productId == ItemTitaniumOre && IsInBirthStarSystem(planet);
        }

        /// <summary>该星球生效的禁产产物集合（去重、便于日志/自检）。</summary>
        internal static List<int> EffectiveBanList(PlanetData planet)
        {
            List<int> result = new List<int>(4);
            if (planet == null)
            {
                return result;
            }
            int[] tableBans = GetPlanetBannedProducts(planet.id);
            if (tableBans != null)
            {
                for (int i = 0; i < tableBans.Length; i++)
                {
                    if (!result.Contains(tableBans[i]))
                    {
                        result.Add(tableBans[i]);
                    }
                }
            }
            if (IsInBirthStarSystem(planet) && !result.Contains(ItemTitaniumOre))
            {
                result.Add(ItemTitaniumOre);
            }
            result.Sort();
            return result;
        }

        /// <summary>安装日志用：完整的删矿表/兜底范围描述。</summary>
        internal static string DescribeBanTable()
        {
            StringBuilder sb = new StringBuilder();
            int[] ids = new int[] { 101, 104, 105, 106 };
            for (int i = 0; i < ids.Length; i++)
            {
                int[] bans = GetPlanetBannedProducts(ids[i]);
                if (bans == null || bans.Length == 0)
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append("；");
                }
                sb.Append("行星").Append(ids[i]).Append(" 禁{").Append(JoinIntArray(bans)).Append('}');
            }
            if (sb.Length > 0)
            {
                sb.Append("；");
            }
            sb.Append("出生恒星系（galaxy.birthStarId 所属星系，含卫星/非常规行星）全部行星兜底禁{")
              .Append(ItemTitaniumOre).Append("}（外星系普通矿脉不动）");
            return sb.ToString();
        }

        /// <summary>日志用：某星球生效的禁产来源描述。</summary>
        internal static string DescribeEffectiveBans(PlanetData planet)
        {
            if (planet == null)
            {
                return "无";
            }
            StringBuilder sb = new StringBuilder();
            int[] tableBans = GetPlanetBannedProducts(planet.id);
            if (tableBans != null && tableBans.Length > 0)
            {
                sb.Append("id表{").Append(JoinIntArray(tableBans)).Append('}');
            }
            if (IsInBirthStarSystem(planet))
            {
                if (sb.Length > 0)
                {
                    sb.Append('+');
                }
                sb.Append("母星系钛兜底{").Append(ItemTitaniumOre).Append('}');
            }
            return sb.Length == 0 ? "无" : sb.ToString();
        }

        private static bool ContainsProduct(int[] products, int productId)
        {
            if (products == null)
            {
                return false;
            }
            for (int i = 0; i < products.Length; i++)
            {
                if (products[i] == productId)
                {
                    return true;
                }
            }
            return false;
        }

        // ================= raw 池过滤（生成阶段）=================

        /// <summary>
        /// 按规则丢弃 PlanetRawData.veinPool 里不该存在的矿脉，保留其余矿脉，并把 groupIndex 重排成 1..N 连续。
        /// 规则（同一次遍历、两阶段提交）：
        ///  * <paramref name="removeRare"/>：§6.2 稀有矿过滤（非地中海星球删 EVeinType>=Fireice / RareVeinProducts）；
        ///  * <paramref name="planetBans"/>：§1.2 按行星 id 的禁产产物表（普通矿 1003/1004/1006 等）；
        ///  * <paramref name="removeHomeTitanium"/>：§1.2 出生恒星系兜底删钛 1004（外星系传 false，普通矿原样保留）。
        /// 两阶段提交：先在内存里算好 kept 列表，全部成功后才改 raw（任何异常都不会出现「删了没补」的死档）。
        /// 幂等：同一份 raw 再跑一次时 RemovedCells == 0 且 BannedCells == 0，直接返回、不改动。
        /// </summary>
        internal static RareFilterStat FilterRaw(PlanetRawData raw, bool removeRare, int[] planetBans, bool removeHomeTitanium)
        {
            RareFilterStat stat = new RareFilterStat();
            if (raw == null || raw.veinPool == null)
            {
                return stat;
            }
            bool anyRule = removeRare || removeHomeTitanium || (planetBans != null && planetBans.Length > 0);
            if (!anyRule)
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
            HashSet<int> bannedGroupIds = new HashSet<int>();

            for (int i = 1; i < cursor; i++)
            {
                VeinData vein = pool[i];
                if (vein.id != i)
                {
                    continue; // 空槽（索引 0 / 已回收）不参与统计
                }
                stat.OriginalCells++;
                bool removeAsRare = removeRare && IsRareVein(vein);
                bool removeAsTableBan = !removeAsRare && ContainsProduct(planetBans, vein.productId);
                bool removeAsHomeTitanium = !removeAsRare && !removeAsTableBan
                    && removeHomeTitanium && vein.productId == ItemTitaniumOre;
                if (removeAsRare)
                {
                    stat.RemovedCells++;
                    stat.RemovedAmount += vein.amount;
                    removedGroupIds.Add(vein.groupIndex);
                    long previous;
                    stat.RemovedByProduct.TryGetValue(vein.productId, out previous);
                    stat.RemovedByProduct[vein.productId] = previous + vein.amount;
                    continue;
                }
                if (removeAsTableBan || removeAsHomeTitanium)
                {
                    stat.BannedCells++;
                    stat.BannedAmount += vein.amount;
                    bannedGroupIds.Add(vein.groupIndex);
                    if (removeAsTableBan)
                    {
                        stat.TableBannedCells++;
                        stat.TableBannedAmount += vein.amount;
                    }
                    else
                    {
                        stat.FallbackTitaniumCells++;
                        stat.FallbackTitaniumAmount += vein.amount;
                    }
                    long previousBanned;
                    stat.BannedByProduct.TryGetValue(vein.productId, out previousBanned);
                    stat.BannedByProduct[vein.productId] = previousBanned + vein.amount;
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
            stat.BannedGroups = bannedGroupIds.Count;
            stat.KeptCells = kept.Count;
            stat.KeptGroups = groupMap.Count;
            if (stat.RemovedCells == 0 && stat.BannedCells == 0)
            {
                return stat; // 没有可移除矿脉 → 不动 raw（幂等，允许反复调用）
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

        /// <summary>
        /// 只读统计 PlanetFactory.veinPool 里仍残留的禁产矿（§1.2 id 表 + 母星系钛兜底），供工厂加载诊断。
        /// 不修改任何数据；detail 为按产物聚合的「产物X = 储量（N 组 / M 细胞）」。
        /// </summary>
        internal static void CountFactoryBannedVeins(VeinData[] pool, int cursor, int[] planetBans,
            bool removeHomeTitanium, out int bannedGroups, out int bannedCells, out long bannedAmount, out string detail)
        {
            bannedGroups = 0;
            bannedCells = 0;
            bannedAmount = 0L;
            detail = "";
            if (pool == null)
            {
                return;
            }
            if ((planetBans == null || planetBans.Length == 0) && !removeHomeTitanium)
            {
                return;
            }
            if (cursor > pool.Length)
            {
                cursor = pool.Length;
            }
            HashSet<int> groupIds = new HashSet<int>();
            SortedDictionary<int, long> amountByProduct = new SortedDictionary<int, long>();
            SortedDictionary<int, int> cellsByProduct = new SortedDictionary<int, int>();
            for (int i = 1; i < cursor; i++)
            {
                VeinData vein = pool[i];
                if (vein.id != i)
                {
                    continue;
                }
                int productId = vein.productId;
                bool banned = ContainsProduct(planetBans, productId)
                    || (removeHomeTitanium && productId == ItemTitaniumOre);
                if (!banned)
                {
                    continue;
                }
                bannedCells++;
                bannedAmount += vein.amount;
                groupIds.Add(vein.groupIndex);
                long previousAmount;
                amountByProduct.TryGetValue(productId, out previousAmount);
                amountByProduct[productId] = previousAmount + vein.amount;
                int previousCells;
                cellsByProduct.TryGetValue(productId, out previousCells);
                cellsByProduct[productId] = previousCells + 1;
            }
            bannedGroups = groupIds.Count;
            if (amountByProduct.Count > 0)
            {
                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<int, long> pair in amountByProduct)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append(" | ");
                    }
                    int cells;
                    cellsByProduct.TryGetValue(pair.Key, out cells);
                    sb.Append("产物").Append(pair.Key).Append(" = ").Append(pair.Value.ToString("N0"))
                      .Append("（").Append(cells).Append(" 细胞）");
                }
                detail = sb.ToString();
            }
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
            return DescribeProductAmounts(stat.RemovedByProduct);
        }

        internal static string DescribeBannedProducts(RareFilterStat stat)
        {
            if (stat == null || stat.BannedByProduct.Count == 0)
            {
                return "";
            }
            return DescribeProductAmounts(stat.BannedByProduct);
        }

        private static string DescribeProductAmounts(Dictionary<int, long> byProduct)
        {
            if (byProduct == null || byProduct.Count == 0)
            {
                return "";
            }
            List<int> keys = new List<int>(byProduct.Keys);
            keys.Sort();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                int key = keys[i];
                if (sb.Length > 0)
                {
                    sb.Append(" | ");
                }
                sb.Append("产物").Append(key).Append(" = ").Append(byProduct[key].ToString("N0"));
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

        private static string JoinIntArray(int[] values)
        {
            if (values == null || values.Length == 0)
            {
                return "";
            }
            StringBuilder sb = new StringBuilder();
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
    }
}
