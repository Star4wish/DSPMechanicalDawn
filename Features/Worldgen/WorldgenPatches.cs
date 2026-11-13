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

        /// <summary>Prefix GameMain.Import(BinaryReader)：读旧档（CreateGalaxy 只是按存档重建星系，不得改布局）。</summary>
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
        }
    }
}
