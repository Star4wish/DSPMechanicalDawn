using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 〔#8〕无生命原版星球主题扩展更多液态海洋（仅新宇宙生效，绝不动旧档地形）：
    ///   - 17 黑石盐滩（无生命）→ 1007 原油海洋
    ///   - 10 冰原冻土（无生命）→ 6201 卤水海洋
    ///   - 12 戈壁（无生命）    → 6209 石脑油海洋
    ///   - 7  灰烬冻土（无生命）→ 6109 苯海洋
    ///   - 13 火山灰（原版硫酸海）保持不变，硫酸海洋仅保留在火山灰主题。
    /// 同步将 { 1007, 6201, 6209, 6109 } 追加到原版抽水机 2306 的 waterTypes。
    /// </summary>
    internal static class OceanThemesFeature
    {
        private const string Tag = "[OceanThemes]";
        internal const int ItemWater = 1000;
        internal const int ItemSulfuricAcid = 1116;
        internal const int ItemCrudeOil = 1007;
        internal const int ItemBrine = 6201;
        internal const int ItemNaphtha = 6209;
        internal const int ItemBenzene = 6109;
        internal const int ItemLava = 6212;
        private const int WaterPumpItemId = 2306;

        internal static readonly int[] AllOceanWaterTypes = new int[]
        {
            ItemWater, ItemSulfuricAcid, ItemCrudeOil, ItemBrine, ItemNaphtha, ItemBenzene, ItemLava
        };

        private struct OceanThemeSpec
        {
            internal int ThemeId;
            internal string Label;
            internal int WaterItemId;
            internal float WaterHeight;
            internal Color TintColor;
            internal int OceanMatRefTheme;
        }

        private static readonly OceanThemeSpec[] Specs = new OceanThemeSpec[]
        {
            new OceanThemeSpec { ThemeId = 17, Label = "黑石盐滩→原油海", WaterItemId = ItemCrudeOil, WaterHeight = 0.0f,  TintColor = new Color(0.06f, 0.05f, 0.04f, 1f), OceanMatRefTheme = 8 },
            new OceanThemeSpec { ThemeId = 10, Label = "冰原冻土→卤水海", WaterItemId = ItemBrine,    WaterHeight = -0.3f, TintColor = new Color(0.55f, 0.78f, 0.80f, 1f), OceanMatRefTheme = 1 },
            new OceanThemeSpec { ThemeId = 12, Label = "戈壁→石脑油海",   WaterItemId = ItemNaphtha,  WaterHeight = -0.2f, TintColor = new Color(0.72f, 0.56f, 0.24f, 1f), OceanMatRefTheme = 13 },
            new OceanThemeSpec { ThemeId = 7,  Label = "灰烬冻土→苯海",   WaterItemId = ItemBenzene,  WaterHeight = -0.3f, TintColor = new Color(0.45f, 0.52f, 0.78f, 1f), OceanMatRefTheme = 13 },
        };

        private static bool _applied;
        private static FieldInfo _algoPlanetField;

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            try
            {
                MethodInfo calc = AccessTools.Method(typeof(PlanetAlgorithm), "CalcWaterPercent");
                if (calc != null)
                {
                    harmony.Patch(calc, prefix: new HarmonyMethod(
                        typeof(OceanThemesFeature).GetMethod(nameof(CalcWaterPercentPrefix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo(Tag + " 补丁已装：PlanetAlgorithm.CalcWaterPercent Prefix（新海盆地形保障）。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 挂载 CalcWaterPercent 失败（已隔离）：" + ex.Message);
            }
        }

        internal static void OnLoadingFinished()
        {
            if (_applied)
            {
                return;
            }
            _applied = true;
            ApplyOceanThemes();
            EnsureIceWorldOilTheme();
            ExtendWaterPumpTypes();
        }

        private static void ApplyOceanThemes()
        {
            if (LDB.themes == null || LDB.themes.dataArray == null)
            {
                return;
            }
            int updated = 0;
            for (int i = 0; i < Specs.Length; i++)
            {
                OceanThemeSpec spec = Specs[i];
                try
                {
                    ThemeProto theme = LDB.themes.Select(spec.ThemeId);
                    if (theme == null)
                    {
                        Plugin.Log.LogWarning(Tag + " 找不到主题 " + spec.ThemeId + "，跳过 " + spec.Label);
                        continue;
                    }
                    int oldWater = theme.WaterItemId;
                    float oldHeight = theme.WaterHeight;
                    string oldAlgos = theme.Algos != null ? string.Join(",", theme.Algos) : "null";
                    theme.WaterItemId = spec.WaterItemId;
                    theme.WaterHeight = spec.WaterHeight;
                    TryCloneOceanMaterial(theme, spec.OceanMatRefTheme, spec.TintColor);
                    updated++;
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 主题 {1}（{2}）：WaterItemId {3}→{4}，WaterHeight {5:0.##}→{6:0.##}，原 Algos=[{7}]",
                        Tag, spec.ThemeId, spec.Label, oldWater, spec.WaterItemId, oldHeight, spec.WaterHeight, oldAlgos));
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(Tag + " 配置主题 " + spec.ThemeId + " 失败（已隔离）：" + ex.Message);
                }
            }
            // 硫酸海只保留火山灰（13）——核查其它主题不额外携带 1116。
            int acidThemes = 0;
            for (int i = 0; i < LDB.themes.dataArray.Length; i++)
            {
                ThemeProto t = LDB.themes.dataArray[i];
                if (t != null && t.WaterItemId == ItemSulfuricAcid)
                {
                    acidThemes++;
                    if (t.ID != 13)
                    {
                        Plugin.Log.LogWarning(Tag + " 注意：非火山灰主题 " + t.ID + " 也含硫酸海，保持原版未强改。");
                    }
                }
            }
            // 〔v0.19〕火山熔岩主题（9）→ 6212 熔岩海洋：只改 WaterItemId，绝不动 oceanMat / WaterHeight，
            // 保留原版熔岩地形与海盆（因此也不把 ItemLava 加入 IsNewCustomOcean 的地形重生成名单）。
            try
            {
                ThemeProto lavaTheme = LDB.themes.Select(9);
                if (lavaTheme != null)
                {
                    int oldLavaWater = lavaTheme.WaterItemId;
                    lavaTheme.WaterItemId = ItemLava;
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 熔岩主题（9）海洋：WaterItemId {1}→{2}（oceanMat/WaterHeight 保持原版不动）。",
                        Tag, oldLavaWater, ItemLava));
                }
                else
                {
                    Plugin.Log.LogWarning(Tag + " 找不到熔岩主题（9），熔岩海洋未设置。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 设置熔岩主题海洋失败（已隔离）：" + ex.Message);
            }

            Plugin.Log.LogInfo(string.Format("{0} 无生命主题海洋扩展完成：{1}/{2}；当前硫酸海主题数={3}（仅火山灰 13）。",
                Tag, updated, Specs.Length, acidThemes));
        }

        private static void TryCloneOceanMaterial(ThemeProto target, int refThemeId, Color tint)
        {
            if (target == null || LDB.themes == null)
            {
                return;
            }
            try
            {
                ThemeProto refTheme = LDB.themes.Select(refThemeId) ?? LDB.themes.Select(1);
                Material[] srcMats = refTheme != null ? refTheme.oceanMat : null;
                if (srcMats == null || srcMats.Length == 0)
                {
                    return;
                }
                Material[] clonedMats = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    Material srcMat = srcMats[i];
                    if (srcMat == null)
                    {
                        continue;
                    }
                    Material cloned = UnityEngine.Object.Instantiate(srcMat);
                    cloned.name = "MechDawn_Ocean_" + target.ID + "_" + target.WaterItemId + "_" + i;
                    TrySetColor(cloned, "_Color", tint);
                    TrySetColor(cloned, "_Color0", tint);
                    TrySetColor(cloned, "_Color1", tint * 0.6f);
                    TrySetColor(cloned, "_Color2", tint * 1.15f);
                    TrySetColor(cloned, "_TintColor", tint);
                    TrySetColor(cloned, "_WaterColor", tint);
                    clonedMats[i] = cloned;
                }
                target.oceanMat = clonedMats;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(Tag + " 克隆海洋材质失败（保留原材质）：" + ex.Message);
            }
        }

        private static void TrySetColor(Material mat, string prop, Color color)
        {
            if (mat != null && mat.HasProperty(prop))
            {
                mat.SetColor(prop, color);
            }
        }

        /// <summary>
        /// 〔极寒冻土（主题 24）〕补全原版原油矿脉生成配置：
        /// 原版 PlanetAlgorithm.GenerateVeins 把 ThemeProto.VeinSpot/VeinCount/VeinOpacity 的 1 号位起
        /// 复制到 EVeinType 对应位置，所以 0-based 下标 6 就是 EVeinType.Oil(7)。
        /// 该主题原版没有原油矿，这里只在 VeinSpot[6] &lt;= 0 时补上：
        ///   VeinSpot[6]=4（原版再加 Next(-1,2) → 3~5 座油井）、VeinCount[6]=1、VeinOpacity[6]=0.7。
        /// </summary>
        private static void EnsureIceWorldOilTheme()
        {
            try
            {
                if (LDB.themes == null)
                {
                    return;
                }
                ThemeProto theme = LDB.themes.Select(24);
                if (theme == null)
                {
                    // id 随版本可能变动时的兜底：按中文显示名扫描。
                    ThemeProto[] all = LDB.themes.dataArray;
                    if (all != null)
                    {
                        for (int i = 0; i < all.Length; i++)
                        {
                            if (IsIceWorldTheme(all[i]))
                            {
                                theme = all[i];
                                break;
                            }
                        }
                    }
                }
                if (theme == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到极寒冻土主题（id=24 / 显示名），跳过原油配置补全。");
                    return;
                }

                // 原版主题表长度不足 7 时补齐（保留原有元素；null 则新建）。
                theme.VeinSpot = EnsureMinLength(theme.VeinSpot, 7);
                theme.VeinCount = EnsureMinLength(theme.VeinCount, 7);
                theme.VeinOpacity = EnsureMinLength(theme.VeinOpacity, 7);
                if (theme.VeinSpot[6] > 0)
                {
                    return;
                }

                int oldSpot = theme.VeinSpot[6];
                float oldCount = theme.VeinCount[6];
                float oldOpacity = theme.VeinOpacity[6];
                theme.VeinSpot[6] = 4;
                theme.VeinCount[6] = 1f;
                theme.VeinOpacity[6] = 0.7f;
                Plugin.Log.LogInfo(string.Format(
                    "[OceanThemes] 极寒冻土（主题 {0}）补全原版原油生成配置：VeinSpot[6]={1}→4, VeinCount[6]={2:0.##}→1, VeinOpacity[6]={3:0.##}→0.7",
                    theme.ID, oldSpot, oldCount, oldOpacity));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 补全极寒冻土原油生成配置失败（已隔离）：" + ex.Message);
            }
        }

        private static bool IsIceWorldTheme(ThemeProto theme)
        {
            if (theme == null)
            {
                return false;
            }
            string name = theme.DisplayName;
            if (name == "极寒冻土")
            {
                return true;
            }
            if (!string.IsNullOrEmpty(name))
            {
                try
                {
                    if (name.Translate() == "极寒冻土")
                    {
                        return true;
                    }
                }
                catch
                {
                    // 本地化未就绪时忽略，按非极寒冻土处理。
                }
            }
            return false;
        }

        /// <summary>保证数组至少为指定长度：保留原有元素，长度不足时扩容，null 时新建。</summary>
        private static T[] EnsureMinLength<T>(T[] source, int length)
        {
            if (source != null && source.Length >= length)
            {
                return source;
            }
            T[] result = new T[length];
            if (source != null)
            {
                Array.Copy(source, result, source.Length);
            }
            return result;
        }

        private static void ExtendWaterPumpTypes()
        {
            try
            {
                ItemProto pump = LDB.items != null ? LDB.items.Select(WaterPumpItemId) : null;
                if (pump == null || pump.prefabDesc == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到原版抽水机 2306，waterTypes 未扩展。");
                    return;
                }
                int[] merged = MergeWaterTypes(pump.prefabDesc.waterTypes, AllOceanWaterTypes);
                pump.prefabDesc.waterTypes = merged;
                ModelProto model = LDB.models != null ? LDB.models.Select(pump.ModelIndex) : null;
                if (model != null && model.prefabDesc != null)
                {
                    model.prefabDesc.waterTypes = merged;
                }
                if (PlanetFactory.PrefabDescByModelIndex != null
                    && pump.ModelIndex > 0 && pump.ModelIndex < PlanetFactory.PrefabDescByModelIndex.Length
                    && PlanetFactory.PrefabDescByModelIndex[pump.ModelIndex] != null)
                {
                    PlanetFactory.PrefabDescByModelIndex[pump.ModelIndex].waterTypes = merged;
                }
                Plugin.Log.LogInfo(Tag + " 抽水机 2306 waterTypes 已扩展：[" + string.Join(",", merged) + "]");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 扩展抽水机 waterTypes 失败：" + ex.Message);
            }
        }

        internal static int[] MergeWaterTypes(int[] existing, int[] extra)
        {
            List<int> list = new List<int>(8);
            if (existing != null)
            {
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] > 0 && !list.Contains(existing[i])) list.Add(existing[i]);
                }
            }
            if (extra != null)
            {
                for (int i = 0; i < extra.Length; i++)
                {
                    if (extra[i] > 0 && !list.Contains(extra[i])) list.Add(extra[i]);
                }
            }
            return list.ToArray();
        }

        private static bool IsNewCustomOcean(int waterItemId)
        {
            return waterItemId == ItemCrudeOil
                || waterItemId == ItemBrine
                || waterItemId == ItemNaphtha
                || waterItemId == ItemBenzene;
        }

        private static void CalcWaterPercentPrefix(PlanetAlgorithm __instance)
        {
            try
            {
                if (__instance == null)
                {
                    return;
                }
                if (_algoPlanetField == null)
                {
                    _algoPlanetField = AccessTools.Field(typeof(PlanetAlgorithm), "planet");
                }
                PlanetData planet = _algoPlanetField != null ? _algoPlanetField.GetValue(__instance) as PlanetData : null;
                if (planet == null || planet.data == null)
                {
                    return;
                }
                if (!IsNewCustomOcean(planet.waterItemId))
                {
                    return;
                }
                // 若已有工厂说明是旧档，绝不重生成地形以免破坏建筑坐标。
                if (planet.factory != null && planet.factory.entityCursor > 1)
                {
                    return;
                }
                // 仅在新增海洋的 4 个无生命主题上，若几乎无水盆（低地占比过低）则改用带海算法 3 生成一次。
                PlanetRawData raw = planet.data;
                if (raw.heightData == null || raw.heightData.Length == 0)
                {
                    return;
                }
                float threshold = (planet.realRadius + planet.waterHeight) / 0.01f;
                int wet = 0;
                int step = Math.Max(1, raw.heightData.Length / 2000);
                int total = 0;
                for (int i = 0; i < raw.heightData.Length; i += step)
                {
                    total++;
                    if (raw.heightData[i] < threshold) wet++;
                }
                if (total > 0 && (float)wet / total < 0.08f)
                {
                    PlanetAlgorithm3 algo3 = new PlanetAlgorithm3();
                    algo3.Reset(planet.seed, planet);
                    algo3.GenerateTerrain(planet.mod_x, planet.mod_y);
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 星球 {1}(id={2}, theme={3}, water={4}) 原海面过少，已用 PlanetAlgorithm3 生成海盆地形。",
                        Tag, planet.displayName, planet.id, planet.theme, planet.waterItemId));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(Tag + " CalcWaterPercent 地形保障失败（已隔离）：" + ex.Message);
            }
        }
    }
}
