using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.ThemeBonus
{
    /// <summary>
    /// 0.8.3 飓风石林风电 800%：
    ///  - ThemeProto.Wind = 8 → 新宇宙该主题的风能利用率 800%（原版 PlanetData.windStrength = ThemeProto.Wind）；
    ///  - PlanetData.NotifyFactoryLoaded 后置：旧档/已生成星球也把 windStrength 拉到 8；
    ///  - 星球预览 UIPlanetDetail.OnPlanetDataSet：前缀修正 windStrength，后置把「风能利用率」标签与数值
    ///    改成与稀有资源相同的亮黄色（UIResAmountEntry.highlightColor）。
    /// </summary>
    internal static class HurricaneWindFeature
    {
        internal const float WindMultiplier = 8f;
        private const string WindLabel = "风能利用率";

        private static FieldInfo _entriesField;
        private static bool _loggedTheme;

        internal static void Install(Harmony harmony)
        {
            try
            {
                MethodInfo notify = AccessTools.Method(typeof(PlanetData), "NotifyFactoryLoaded");
                if (notify != null)
                {
                    harmony.Patch(notify, postfix: new HarmonyMethod(
                        typeof(HurricaneWindFeature).GetMethod(nameof(NotifyFactoryLoadedPostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[HurricaneWind] 补丁已装：PlanetData.NotifyFactoryLoaded Postfix。");
                }
                else
                {
                    Plugin.Log.LogWarning("[HurricaneWind] 找不到 PlanetData.NotifyFactoryLoaded，旧档风力不会被补到 800%。");
                }

                MethodInfo ui = AccessTools.Method(typeof(UIPlanetDetail), "OnPlanetDataSet");
                if (ui != null)
                {
                    harmony.Patch(ui,
                        prefix: new HarmonyMethod(typeof(HurricaneWindFeature).GetMethod(
                            nameof(OnPlanetDataSetPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                        postfix: new HarmonyMethod(typeof(HurricaneWindFeature).GetMethod(
                            nameof(OnPlanetDataSetPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[HurricaneWind] 补丁已装：UIPlanetDetail.OnPlanetDataSet Prefix/Postfix（800% 黄色高亮）。");
                }
                else
                {
                    Plugin.Log.LogWarning("[HurricaneWind] 找不到 UIPlanetDetail.OnPlanetDataSet，星球预览高亮不可用。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[HurricaneWind] 安装补丁失败（已隔离）：" + ex);
            }
        }

        /// <summary>LDB 就绪后把所有飓风石林主题的 Wind 改成 8（新宇宙生成时直接生效）。</summary>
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
                        "[HurricaneWind] 飓风石林主题 Wind → {0}（本次修改 {1} 个主题；星球预览显示 800%）。",
                        WindMultiplier, changed));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[HurricaneWind] 设置主题 Wind 失败：" + ex.Message);
            }
        }

        private static void NotifyFactoryLoadedPostfix(PlanetData __instance)
        {
            try
            {
                if (__instance != null && IsHurricanePlanet(__instance) && Mathf.Abs(__instance.windStrength - WindMultiplier) > 0.001f)
                {
                    __instance.windStrength = WindMultiplier;
                    Plugin.Log.LogInfo(string.Format(
                        "[HurricaneWind] 旧档/已生成星球 {0}(id={1}) 风力补到 {2}。",
                        __instance.displayName, __instance.id, WindMultiplier));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[HurricaneWind] NotifyFactoryLoaded 后置失败：" + ex.Message);
            }
        }

        private static void OnPlanetDataSetPrefix(UIPlanetDetail __instance)
        {
            try
            {
                PlanetData planet = __instance == null ? null : __instance.planet;
                if (planet != null && IsHurricanePlanet(planet))
                {
                    planet.windStrength = WindMultiplier;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug("[HurricaneWind] 预览前缀失败：" + ex.Message);
            }
        }

        private static void OnPlanetDataSetPostfix(UIPlanetDetail __instance)
        {
            try
            {
                PlanetData planet = __instance == null ? null : __instance.planet;
                if (planet == null || planet.windStrength < WindMultiplier - 0.001f)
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
                string label = WindLabel.Translate();
                for (int i = 0; i < entries.Count; i++)
                {
                    UIResAmountEntry entry = entries[i];
                    if (entry == null || entry.labelText == null || entry.valueText == null)
                    {
                        continue;
                    }
                    if (entry.labelText.text != label)
                    {
                        continue;
                    }
                    // 与稀有资源同一个 highlightColor（亮黄色）：标签 + 数值一起突出。
                    entry.labelText.color = entry.highlightColor;
                    entry.valueText.color = entry.highlightColor;
                    break;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[HurricaneWind] 预览黄色高亮失败：" + ex.Message);
            }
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
