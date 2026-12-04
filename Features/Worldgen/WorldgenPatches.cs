using System;
using HarmonyLib;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// Harmony 补丁入口。补丁方法由 <see cref="WorldgenFeature.Install"/> 显式安装
    /// （不用 [HarmonyPatch] 属性：属性会被 Plugin 的 PatchAll 无条件应用，无法用配置开关整体关掉）。
    /// 形参名 __result / __instance 由 Harmony 按名注入（不能用别的名字）。
    /// </summary>
    internal static class WorldgenPatches
    {
        /// <summary>Prefix UniverseGen.CreateGalaxy：标记「正在生成新宇宙」。</summary>
        private static void CreateGalaxyPrefix()
        {
            try
            {
                WorldgenFeature.OnGalaxyCreationStarting();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] CreateGalaxyPrefix 失败：" + ex);
            }
        }

        /// <summary>Prefix GameMain.NewGame(GameDesc)：开新档（之后 CreateGalaxy 应当生效）。</summary>
        private static void NewGamePrefix()
        {
            try
            {
                WorldgenFeature.MarkNewGame();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] NewGamePrefix 失败：" + ex);
            }
        }

        /// <summary>Prefix GameData.Import(BinaryReader)：读旧档（CreateGalaxy 只是按存档重建星系，不得改布局）。</summary>
        private static void ImportPrefix()
        {
            try
            {
                WorldgenFeature.MarkSaveLoad();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] ImportPrefix 失败：" + ex);
            }
        }

        /// <summary>
        /// Postfix GameData.Import(BinaryReader)：读档完成后清理旧版本留下的星球改名。
        /// 0.3.2/0.3.3 曾用 PlanetData.overrideName 把 5/6 号星改成「极寒冻土 / 飓风石林」，
        /// 0.3.4 起口径改为「不改名」（名字由主题表达），但旧档会把 overrideName 持久化在存档里，
        /// 必须在 Import 之后（overrideName 已被读回）清一次，displayName 才会回落到原版「<星名> - N号星」。
        /// </summary>
        private static void ImportPostfix()
        {
            try
            {
                GameData data = GameMain.data;
                BirthGalaxy.ClearLegacyDisplayNames(data == null ? null : data.galaxy,
                    data == null ? null : data.preferences);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Worldgen] 清理旧档星球改名失败（不影响加载）：" + ex.Message);
            }
        }

        /// <summary>
        /// Postfix GamePrefsData.EarlyRestore()：游戏会把 prefs.astroNameOverride 重新写回 overrideName，
        /// 所以清名必须在这之后再做一次（Import 时的清理会被它覆盖）。
        /// </summary>
        private static void PrefsEarlyRestorePostfix(GamePrefsData __instance)
        {
            CleanLegacyNamesAfterRestore(__instance);
        }

        /// <summary>Postfix GamePrefsData.Restore()：同上（另有 UI 恢复阶段的第二次写回）。</summary>
        private static void PrefsRestorePostfix(GamePrefsData __instance)
        {
            CleanLegacyNamesAfterRestore(__instance);
        }

        private static void CleanLegacyNamesAfterRestore(GamePrefsData prefs)
        {
            try
            {
                GameData data = GameMain.data;
                BirthGalaxy.ClearLegacyDisplayNames(data == null ? null : data.galaxy, prefs);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Worldgen] Restore 后清理旧档星球改名失败（不影响加载）：" + ex.Message);
            }
        }

        /// <summary>Postfix UniverseGen.CreateGalaxy：识别「新宇宙」。</summary>
        private static void CreateGalaxyPostfix(GalaxyData __result)
        {
            try
            {
                WorldgenFeature.OnGalaxyCreated(__result);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] CreateGalaxyPostfix 失败：" + ex);
            }
        }

        /// <summary>
        /// Postfix StarGen.CreateStarPlanets：新宇宙的母星系（star.index == 0）重建为 §6.3 的 6 轨布局。
        /// Postfix 位置在 UniverseGen 的 CreateStarPlanets 循环里、UpdatePoses/birthPlanetId 扫描之前，
        /// 因此替换 star.planets 赶得上后续所有流程。
        /// </summary>
        private static void CreateStarPlanetsPostfix(StarData star, GameDesc gameDesc)
        {
            try
            {
                WorldgenFeature.OnStarPlanetsCreated(star, gameDesc);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] CreateStarPlanetsPostfix 失败（已隔离，游戏继续）：" + ex);
            }
        }

        /// <summary>Prefix PlanetData.SummarizeVeinGroups：聚合前注入矿脉。</summary>
        private static void SummarizeVeinGroupsPrefix(PlanetData __instance)
        {
            try
            {
                WorldgenFeature.BeforeSummarizeVeinGroups(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] SummarizeVeinGroupsPrefix 失败：" + ex);
            }
        }

        /// <summary>Postfix PlanetData.SummarizeVeinGroups：输出汇总核对日志。</summary>
        private static void SummarizeVeinGroupsPostfix(PlanetData __instance)
        {
            try
            {
                WorldgenFeature.AfterSummarizeVeinGroups(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] SummarizeVeinGroupsPostfix 失败：" + ex);
            }
        }

        /// <summary>
        /// Postfix PlanetData.NotifyFactoryLoaded：工厂 facting 完成后的稀有矿诊断校验（只读，不改数据）。
        /// 方法不存在时 WorldgenFeature.Install 会跳过挂载并告警，不影响插件加载。
        /// </summary>
        private static void NotifyFactoryLoadedPostfix(PlanetData __instance)
        {
            try
            {
                WorldgenFeature.OnFactoryLoaded(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] NotifyFactoryLoadedPostfix 失败（已隔离，游戏继续）：" + ex);
            }

            // #16 兜底：此时 LDB 与本地化串表都已就绪（比 Startup 阶段稳），
            // 若 RefreshTranslation 后置因故没跑到（例如其它 MOD 改了刷新路径），这里再应用一次矿脉改名（幂等）。
            try
            {
                VeinNaming.Apply();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Worldgen] 矿脉改名兜底应用失败（矿名保持原版）：" + ex.Message);
            }

            // #8 兜底：确保「单质铜脉」原型已注册、建模数组含 type=15，并把其矿脉动画 state 归到 Copper(2)。
            try
            {
                NativeCopperVein.EnsureRegistered();
                NativeCopperVein.EnsureModelingArrays();
                NativeCopperVein.FixAnimState(__instance == null ? null : __instance.factory);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Worldgen] 单质铜脉兜底失败（产物/名称可能退回铜矿外观）：" + ex.Message);
            }
        }
    }
}
