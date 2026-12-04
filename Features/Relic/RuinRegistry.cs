using System;
using System.Collections.Generic;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// §19.4.1 遗迹模板（设计文档原文的字段定义）+ 注册表。
    /// 一个模板 = 一种「白送的机器」：哪些星球会刷、刷几台、每存档是否只刷一次、用哪个存档标志位。
    /// </summary>
    internal sealed class RuinTemplate
    {
        /// <summary>物品/实体 protoId。</summary>
        public int ProtoId;

        /// <summary>日志用名字。</summary>
        public string Label;

        /// <summary>实体模型索引；0 = 交给 AddEntityDataWithComponents 用 ItemProto.ModelIndex 自动填。</summary>
        public int ModelIndex;

        /// <summary>主题关键词（不区分大小写，匹配 ThemeProto 的 sid/SID/Name/DisplayName/MaterialPath）。空 = 不按关键词判。</summary>
        public string[] ThemeKeywords;

        /// <summary>允许的星球类型（为空数组 = 不按类型判）。</summary>
        public EPlanetType[] PlanetTypes;

        /// <summary>允许的轨位（0 基，-1 = 不限）。</summary>
        public int OrbitIndex = -1;

        /// <summary>一次注入几台。</summary>
        public int Count = 1;

        /// <summary>每存档只注入一次（靠 FlagKey）。</summary>
        public bool OncePerSave = true;

        /// <summary>存档标志位键；空 = 自动 "ruin_" + ProtoId。</summary>
        public string FlagKey;

        /// <summary>是否依赖 DSP-MolecularHub（缺前置时关闭该模板）。</summary>
        public bool RequiresMolecularHub;

        /// <summary>是否限定母星系（家园星系）。</summary>
        public bool BirthGalaxyOnly = true;

        /// <summary>旧档是否执行「遗迹北迁」（普通遗迹 true；玩家可自建的通用仓库等模板应 false，避免误删玩家建筑）。</summary>
        public bool MigrateOldToPole = true;

        /// <summary>星球上已存在同 ID 建筑时是否补写标志位并跳过（通用建筑模板应 false）。</summary>
        public bool AssumeEntityPresent = true;

        /// <summary>锚点建筑 protoId（&gt;0 时优先在该建筑附近 8 m 选点；找不到则退回极点/出生点）。</summary>
        public int AnchorProtoId;

        /// <summary>注入时写入仓储的物品 ID（0 = 不写）。</summary>
        public int StorageItemId;

        /// <summary>写入仓储的数量。</summary>
        public int StorageItemCount;

        internal string GetFlagKey()
        {
            if (!string.IsNullOrEmpty(FlagKey))
            {
                return FlagKey;
            }
            return "ruin_" + ProtoId.ToString();
        }
    }

    /// <summary>
    /// §19.4.1 遗迹注册表：目前两条（2713 元素熔炉 / 6007 分子装配枢纽）。
    /// 主题匹配刻意**不硬编码 theme id**——Worldgen 特性会按关键词重排主题，
    /// 硬编码 id 会遇到「魔改宇宙换了主题 id 就不刷」的问题（见 Features/Worldgen/BirthGalaxy.cs）。
    /// </summary>
    internal static class RuinRegistry
    {
        internal const int ItemElementFurnace = 2713;
        internal const int ItemMolecularHub = 6007;
        internal const int ModelMolecularHub = 666;

        // 极寒冻土关键词（§19.11 / §22.1）
        internal static readonly string[] IceKeywords =
        {
            "极寒", "冻土", "冰原", "雪", "ice field", "gelisol", "frozen", "ice"
        };

        // 飓风石林关键词（§19.1）
        internal static readonly string[] HurricaneKeywords =
        {
            "飓风", "石林", "hurricane", "stone forest"
        };

        /// <summary>注册表本体（§19.4.1 的 RuinRegistry.All）。</summary>
        internal static readonly List<RuinTemplate> All = new List<RuinTemplate>
        {
            new RuinTemplate
            {
                ProtoId = ItemElementFurnace,
                Label = "2713 元素熔炉遗迹",
                ModelIndex = 0,
                ThemeKeywords = HurricaneKeywords,
                PlanetTypes = new EPlanetType[] { EPlanetType.Desert, EPlanetType.Vocano },
                Count = 1,
                OncePerSave = true,
                FlagKey = "ruin_2713",
                RequiresMolecularHub = false,
                BirthGalaxyOnly = true,
                OrbitIndex = 5,
            },
            new RuinTemplate
            {
                ProtoId = ItemMolecularHub,
                Label = "6007 分子装配枢纽遗迹",
                ModelIndex = ModelMolecularHub,
                ThemeKeywords = IceKeywords,
                PlanetTypes = new EPlanetType[] { EPlanetType.Ice },
                Count = 1,
                OncePerSave = true,
                FlagKey = "ruin_6007",
                RequiresMolecularHub = true,
                BirthGalaxyOnly = true,
                OrbitIndex = 4,
            },
            new RuinTemplate
            {
                ProtoId = 2101,
                Label = "小仓库遗迹（黎明之种×100）",
                ModelIndex = 0,
                ThemeKeywords = IceKeywords,
                PlanetTypes = new EPlanetType[] { EPlanetType.Ice },
                Count = 1,
                OncePerSave = true,
                FlagKey = "ruin_2101_dawnseed",
                RequiresMolecularHub = false,
                BirthGalaxyOnly = true,
                OrbitIndex = 4,
                AnchorProtoId = 2705,
                StorageItemId = 6190,
                StorageItemCount = 100,
                MigrateOldToPole = false,
                AssumeEntityPresent = false,
            },
        };

        /// <summary>把配置里的轨位应用到模板（-1 = 不限）。</summary>
        internal static void ApplyConfig(int furnaceOrbitIndex, int hubOrbitIndex)
        {
            for (int i = 0; i < All.Count; i++)
            {
                RuinTemplate t = All[i];
                if (t.ProtoId == ItemElementFurnace)
                {
                    t.OrbitIndex = furnaceOrbitIndex;
                }
                else if (t.ProtoId == ItemMolecularHub)
                {
                    t.OrbitIndex = hubOrbitIndex;
                }
            }
        }

        /// <summary>
        /// 判定星球主题是否匹配模板：
        /// ① 轨位（配置为 -1 时跳过）
        /// ② 星球类型（模板 PlanetTypes 非空时）
        /// ③ 主题关键词（模板 ThemeKeywords 非空时，匹配主题的 sid/SID/Name/DisplayName/MaterialPath）
        /// </summary>
        internal static bool MatchesTheme(PlanetData planet, RuinTemplate template)
        {
            if (planet == null || template == null)
            {
                return false;
            }

            bool orbitMatched = template.OrbitIndex >= 0;
            if (orbitMatched && planet.orbitIndex != template.OrbitIndex)
            {
                return false;
            }

            if (template.PlanetTypes != null && template.PlanetTypes.Length > 0)
            {
                bool typeOk = false;
                for (int i = 0; i < template.PlanetTypes.Length; i++)
                {
                    if (template.PlanetTypes[i] == planet.type)
                    {
                        typeOk = true;
                        break;
                    }
                }
                if (!typeOk)
                {
                    return false;
                }
            }

            // 轨位命中即视为匹配：我们的固定开局星系（§6.3）第 5/6 轨用的是原版荒漠/冰原主题，
            // 主题名字里没有「飓风石林」这类设计文档里的叫法，靠关键词永远匹配不到。
            if (orbitMatched)
            {
                return true;
            }

            if (template.ThemeKeywords == null || template.ThemeKeywords.Length == 0)
            {
                return true;
            }

            ThemeProto theme = null;
            try
            {
                if (LDB.themes != null)
                {
                    theme = LDB.themes.Select(planet.theme);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 取主题失败（按不匹配处理）：" + ex.Message);
                return false;
            }
            if (theme == null)
            {
                return false;
            }

            // 主题文字拼成一个待匹配串；离线下拿不到 ThemeProto 资产里的 SID 字符串，所以四种来源都拼上。
            string haystack = string.Concat(
                theme.sid, "\u0001", theme.SID, "\u0001", theme.Name, "\u0001",
                theme.DisplayName, "\u0001", theme.MaterialPath);
            if (string.IsNullOrEmpty(haystack))
            {
                return false;
            }

            for (int i = 0; i < template.ThemeKeywords.Length; i++)
            {
                string kw = template.ThemeKeywords[i];
                if (!string.IsNullOrEmpty(kw) && haystack.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>诊断用：模板一行描述。</summary>
        internal static string Describe(RuinTemplate t)
        {
            return string.Format(
                "{0}(proto={1}, count={2}, orbit={3}, flag={4}, hub={5})",
                t.Label, t.ProtoId, t.Count, t.OrbitIndex, t.GetFlagKey(), t.RequiresMolecularHub);
        }
    }
}
