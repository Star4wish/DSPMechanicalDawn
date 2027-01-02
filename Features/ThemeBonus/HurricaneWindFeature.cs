using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.ThemeBonus
{
    /// <summary>
    /// 〔0.8.3 → 0.17.x 扩展〕主题环境加成：
    ///  - 飓风石林（theme 19）：风能利用率 → 1000%（Wind=10），太阳能利用率 → 45%（luminosity=0.45）；
    ///  - 熔岩星球（theme 9）：太阳能利用率 → 200%（luminosity=2.0）；
    ///  - 新宇宙 PlanetGen.CreatePlanet 后置 + 旧档 NotifyFactoryLoaded 后置 + 星球预览 OnPlanetDataSet 同步生效；
    ///  - 星球预览「风能利用率」（≥1000%）与「太阳能利用率」（≥200%）使用亮黄色高亮。
    /// </summary>
    internal static class HurricaneWindFeature
    {
        internal const float WindMultiplier = 10f;
        internal const float HurricaneSolarMultiplier = 0.45f;
        internal const float LavaSolarMultiplier = 2.0f;
        private const string WindLabel = "风能利用率";
        private const string SolarLabel = "光能利用率";

        private static FieldInfo _entriesField;
        private static bool _loggedTheme;

        internal static void Install(Harmony harmony)
        {
            try
            {
                MethodInfo createPlanet = AccessTools.Method(typeof(PlanetGen), "CreatePlanet");
                if (createPlanet != null)
                {
                    harmony.Patch(createPlanet, postfix: new HarmonyMethod(
                        typeof(HurricaneWindFeature).GetMethod(nameof(CreatePlanetPostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[ThemeBonus] 补丁已装：PlanetGen.CreatePlanet Postfix（熔岩太阳能 200% / 飓风太阳能 45% & 风能 1000%）。");
                }

                MethodInfo notify = AccessTools.Method(typeof(PlanetData), "NotifyFactoryLoaded");
                if (notify != null)
                {
                    harmony.Patch(notify, postfix: new HarmonyMethod(
                        typeof(HurricaneWindFeature).GetMethod(nameof(NotifyFactoryLoadedPostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[ThemeBonus] 补丁已装：PlanetData.NotifyFactoryLoaded Postfix。");
                }
                else
                {
                    Plugin.Log.LogWarning("[ThemeBonus] 找不到 PlanetData.NotifyFactoryLoaded，旧档主题加成不会自动补全。");
                }

                MethodInfo ui = AccessTools.Method(typeof(UIPlanetDetail), "OnPlanetDataSet");
                if (ui != null)
                {
                    harmony.Patch(ui,
                        prefix: new HarmonyMethod(typeof(HurricaneWindFeature).GetMethod(
                            nameof(OnPlanetDataSetPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                        postfix: new HarmonyMethod(typeof(HurricaneWindFeature).GetMethod(
                            nameof(OnPlanetDataSetPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[ThemeBonus] 补丁已装：UIPlanetDetail.OnPlanetDataSet Prefix/Postfix（高亮 1000% 风能 / 200% 太阳能）。");
                }
                else
                {
                    Plugin.Log.LogWarning("[ThemeBonus] 找不到 UIPlanetDetail.OnPlanetDataSet，星球预览高亮不可用。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[HurricaneWind] 安装补丁失败（已隔离）：" + ex);
            }
        }

        /// <summary>LDB 就绪后把所有飓风石林主题的 Wind 改成 10（1000%，新宇宙生成时直接生效）。</summary>
        internal static void OnLoadingFinished()
        {
            try
            {
                if (LDB.themes == null || LDB.themes.dataArray == null)
                {
                    return;
                }
                int changed = 0;
                for (int i = 0; i < LDB.themes.dataArray.Length; i++)
                {
                    ThemeProto theme = LDB.themes.dataArray[i];
                    if (theme == null || !IsHurricaneTheme(theme))
                    {
                        continue;
                    }
                    if (Mathf.Abs(theme.Wind - WindMultiplier) > 0.001f)
                    {
                        theme.Wind = WindMultiplier;
                        changed++;
                    }
                }
                if (!_loggedTheme)
                {
                    _loggedTheme = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[ThemeBonus] 飓风石林主题 Wind → {0}（修改 {1} 个主题；预览显示 1000%），太阳能 熔岩=200% / 飓风=45%。",
                        WindMultiplier, changed));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[HurricaneWind] 设置主题 Wind 失败：" + ex.Message);
            }
        }

        private static void ApplyPlanetThemeBonuses(PlanetData planet, bool logChange)
        {
            if (planet == null)
            {
                return;
            }
            if (IsHurricanePlanet(planet))
            {
                bool changed = Mathf.Abs(planet.windStrength - WindMultiplier) > 0.001f
                    || Mathf.Abs(planet.luminosity - HurricaneSolarMultiplier) > 0.001f;
                planet.windStrength = WindMultiplier;
                planet.luminosity = HurricaneSolarMultiplier;
                if (logChange && changed)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[ThemeBonus] 飓风石林 {0}(id={1}) 已应用：风能={2} (1000%)，太阳能={3} (45%)。",
                        planet.displayName, planet.id, WindMultiplier, HurricaneSolarMultiplier));
                }
            }
            else if (IsLavaPlanet(planet))
            {
                bool changed = Mathf.Abs(planet.luminosity - LavaSolarMultiplier) > 0.001f;
                planet.luminosity = LavaSolarMultiplier;
                if (logChange && changed)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[ThemeBonus] 熔岩星球 {0}(id={1}) 已应用：太阳能={2} (200%)。",
                        planet.displayName, planet.id, LavaSolarMultiplier));
                }
            }
        }

        private static void CreatePlanetPostfix(PlanetData __result)
        {
            try
            {
                ApplyPlanetThemeBonuses(__result, false);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[ThemeBonus] CreatePlanet 后置失败：" + ex.Message);
            }
        }

        private static void NotifyFactoryLoadedPostfix(PlanetData __instance)
        {
            try
            {
                ApplyPlanetThemeBonuses(__instance, true);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[ThemeBonus] NotifyFactoryLoaded 后置失败：" + ex.Message);
            }
        }

        private static void OnPlanetDataSetPrefix(UIPlanetDetail __instance)
        {
            try
            {
                PlanetData planet = __instance == null ? null : __instance.planet;
                ApplyPlanetThemeBonuses(planet, false);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[ThemeBonus] 预览前缀失败：" + ex.Message);
            }
        }

        private static void OnPlanetDataSetPostfix(UIPlanetDetail __instance)
        {
            try
            {
                PlanetData planet = __instance == null ? null : __instance.planet;
                if (planet == null)
                {
                    return;
                }
                bool highlightWind = planet.windStrength >= WindMultiplier - 0.001f;
                bool highlightSolar = planet.luminosity >= LavaSolarMultiplier - 0.001f;
                if (!highlightWind && !highlightSolar)
                {
                    return;
                }
                if (_entriesField == null)
                {
                    _entriesField = typeof(UIPlanetDetail).GetField("entries",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                }
                if (_entriesField == null)
                {
                    return;
                }
                List<UIResAmountEntry> entries = _entriesField.GetValue(__instance) as List<UIResAmountEntry>;
                if (entries == null)
                {
                    return;
                }
                string windLabel = WindLabel.Translate();
                string solarLabel = SolarLabel.Translate();
                for (int i = 0; i < entries.Count; i++)
                {
                    UIResAmountEntry entry = entries[i];
                    if (entry == null || entry.labelText == null || entry.valueText == null)
                    {
                        continue;
                    }
                    string text = entry.labelText.text;
                    if (highlightWind && text == windLabel)
                    {
                        entry.valueText.text = ((int)Mathf.Round(planet.windStrength * 100f)) + "%";
                        entry.labelText.color = entry.highlightColor;
                        entry.valueText.color = entry.highlightColor;
                    }
                    else if (highlightSolar && text == solarLabel)
                    {
                        entry.valueText.text = ((int)Mathf.Round(planet.luminosity * 100f)) + "%";
                        entry.labelText.color = entry.highlightColor;
                        entry.valueText.color = entry.highlightColor;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[ThemeBonus] 预览黄色高亮失败：" + ex.Message);
            }
        }

        private static bool IsLavaPlanet(PlanetData planet)
        {
            try
            {
                if (planet == null || LDB.themes == null)
                {
                    return false;
                }
                return IsLavaTheme(LDB.themes.Select(planet.theme));
            }
            catch
            {
                return false;
            }
        }

        private static bool IsLavaTheme(ThemeProto theme)
        {
            if (theme == null)
            {
                return false;
            }
            if (theme.ID == 9)
            {
                return true;
            }
            string haystack;
            try
            {
                haystack = string.Concat(theme.sid, "\u0001", theme.SID, "\u0001", theme.Name, "\u0001", theme.DisplayName, "\u0001", theme.displayName);
            }
            catch
            {
                haystack = string.Concat(theme.Name, "\u0001", theme.DisplayName);
            }
            if (string.IsNullOrEmpty(haystack))
            {
                return false;
            }
            return haystack.IndexOf("熔岩", StringComparison.OrdinalIgnoreCase) >= 0
                || haystack.IndexOf("lava", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsHurricanePlanet(PlanetData planet)
        {
            try
            {
                if (planet == null || LDB.themes == null)
                {
                    return false;
                }
                ThemeProto theme = LDB.themes.Select(planet.theme);
                return IsHurricaneTheme(theme);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsHurricaneTheme(ThemeProto theme)
        {
            if (theme == null)
            {
                return false;
            }
            // 固定开局星系实测 theme id=19 = 飓风石林（名称/本地化可能变化，作为兜底）。
            if (theme.ID == 19)
            {
                return true;
            }
            string haystack;
            try
            {
                haystack = string.Concat(
                    theme.sid, "\u0001", theme.SID, "\u0001", theme.Name, "\u0001",
                    theme.DisplayName, "\u0001", theme.displayName, "\u0001", theme.MaterialPath);
            }
            catch
            {
                haystack = string.Concat(theme.Name, "\u0001", theme.DisplayName);
            }
            if (string.IsNullOrEmpty(haystack))
            {
                return false;
            }
            // 兼容中英文与主题键；固定开局星系第 6 轨的 Desert 主题在 Worldgen 侧已按名称优先命中。
            return haystack.IndexOf("飓风", StringComparison.OrdinalIgnoreCase) >= 0
                || haystack.IndexOf("石林", StringComparison.OrdinalIgnoreCase) >= 0
                || haystack.IndexOf("hurricane", StringComparison.OrdinalIgnoreCase) >= 0
                || haystack.IndexOf("stone forest", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
