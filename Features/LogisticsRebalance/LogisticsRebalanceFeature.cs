using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;

namespace DSPMechDawn.Features.LogisticsRebalance
{
    /// <summary>
    /// 物流体系再平衡（对标 OrbitalRing，但不依赖它）：
    ///   - 2103 行星物流站：30 架无人机、5,000 仓储；2104 星际物流站：30 架无人机、10 艘飞船、15,000 仓储；
    ///   - 新档与老档一次性提升物流机群载量、无人机/飞船速度（不提前解锁翘曲器）；
    ///   - 3501-3510 物流科技按 OrbitalRing 数值调整解锁值，并严格校验 UnlockFunctions 长度。
    /// 检测到 OrbitalRing 时整体跳过，避免两套物流改动叠加。
    /// </summary>
    internal static class LogisticsRebalanceFeature
    {
        private const string Tag = "[LogisticsRebalance]";
        private const int MigrationFeatureKey = 1900001;

        private static readonly Dictionary<int, double[]> TechUnlockValues = new Dictionary<int, double[]>
        {
            { 3501, new double[] { 1, 5 } },
            { 3502, new double[] { 2, 10 } },
            { 3503, new double[] { 3, 10, 50 } },
            { 3504, new double[] { 3, 10, 50 } },
            { 3505, new double[] { 3, 10, 100 } },
            { 3506, new double[] { 4, 10, 100 } },
            { 3507, new double[] { 4, 10, 100 } },
            { 3508, new double[] { 10, 100 } },
            { 3509, new double[] { 20, 100, 1000, 1000 } },
            { 3510, new double[] { 20, 100, 1000, 1000 } }
        };

        private static bool _disabledByConflict;
        private static bool _prefabApplied;

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            if (DetectOrbitalRingConflict())
            {
                _disabledByConflict = true;
                Plugin.Log.LogWarning(Tag + " 检测到 OrbitalRing 相关插件，跳过物流再平衡，避免与 OrbitalRing 的物流/科技改动叠加。");
                return;
            }
            try
            {
                MethodInfo newGame = AccessTools.Method(typeof(GameData), "SetForNewGame", Type.EmptyTypes);
                if (newGame != null)
                {
                    harmony.Patch(newGame, postfix: new HarmonyMethod(
                        typeof(LogisticsRebalanceFeature).GetMethod(nameof(SetForNewGamePostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }
                else
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 GameData.SetForNewGame，初始物流载量/速度补丁未安装。");
                }

                MethodInfo import = AccessTools.Method(typeof(GameData), "Import", new[] { typeof(BinaryReader) });
                if (import != null)
                {
                    harmony.Patch(import, postfix: new HarmonyMethod(
                        typeof(LogisticsRebalanceFeature).GetMethod(nameof(ImportPostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }
                else
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 GameData.Import(BinaryReader)，老档物流迁移补丁未安装。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 安装补丁失败（已隔离）：" + ex);
            }
        }

        private static void SetForNewGamePostfix(GameData __instance)
        {
            try
            {
                if (_disabledByConflict || DSPGame.IsMenuDemo || __instance == null)
                {
                    return;
                }
                ApplyInitialLogistics(__instance.history);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 新档物流初始化失败：" + ex);
            }
        }

        private static void ImportPostfix(GameData __instance)
        {
            try
            {
                if (_disabledByConflict || DSPGame.IsMenuDemo || __instance == null)
                {
                    return;
                }
                ApplyInitialLogistics(__instance.history);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 老档物流迁移失败：" + ex);
            }
        }

        /// <summary>
        /// 用原版 featureKeys 记住一次性迁移，保证重复读档不会反复叠加。
        /// 新档的 featureKeys 由 SetForNewGame 清空，因此新档会按基础值加一次增量。
        /// </summary>
        private static void ApplyInitialLogistics(GameHistoryData history)
        {
            if (history == null || history.HasFeatureKey(MigrationFeatureKey))
            {
                return;
            }
            history.logisticCourierCarries += 20;
            history.logisticDroneCarries += 300;
            history.logisticShipCarries += 1800;
            history.logisticDroneSpeedScale += 0.5f;
            history.logisticShipSpeedScale += 1.0f;
            history.RegFeatureKey(MigrationFeatureKey);
            Plugin.Log.LogInfo(Tag + " 已应用一次性物流载量/速度提升：Courier=" + history.logisticCourierCarries
                + " Drone=" + history.logisticDroneCarries + " Ship=" + history.logisticShipCarries
                + " DroneSpeed=" + history.logisticDroneSpeedScale.ToString("0.00")
                + " ShipSpeed=" + history.logisticShipSpeedScale.ToString("0.00"));
        }

        internal static void OnLoadingFinished()
        {
            if (_disabledByConflict || _prefabApplied)
            {
                return;
            }
            _prefabApplied = true;
            try
            {
                ConfigureStation(2103, 30, 0, 5000);
                ConfigureStation(2104, 30, 10, 15000);
                int applied = 0;
                int skipped = 0;
                foreach (KeyValuePair<int, double[]> kv in TechUnlockValues)
                {
                    TechProto tech = LDB.techs != null ? LDB.techs.Select(kv.Key) : null;
                    if (tech == null || tech.UnlockFunctions == null || tech.UnlockFunctions.Length != kv.Value.Length)
                    {
                        skipped++;
                        Plugin.Log.LogWarning(Tag + " 科技 " + kv.Key + " 的 UnlockFunctions 数量与预期不一致（期望 "
                            + kv.Value.Length + "，实际 "
                            + (tech != null && tech.UnlockFunctions != null ? tech.UnlockFunctions.Length : -1)
                            + "），已跳过以避免数组越界。");
                        continue;
                    }
                    tech.UnlockValues = kv.Value;
                    applied++;
                }
                Plugin.Log.LogInfo(Tag + " 物流再平衡完成：2103/2104 预制体已更新，科技解锁值 " + applied + " 项，跳过 " + skipped + " 项。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 应用物流再平衡失败：" + ex);
            }
        }

        private static void ConfigureStation(int itemId, int maxDrones, int maxShips, int maxItems)
        {
            ItemProto item = LDB.items != null ? LDB.items.Select(itemId) : null;
            if (item == null)
            {
                Plugin.Log.LogWarning(Tag + " 找不到物流站物品原型 " + itemId + "，跳过。");
                return;
            }
            List<PrefabDesc> targets = new List<PrefabDesc>(3);
            AddUnique(targets, item.prefabDesc);
            ModelProto model = LDB.models != null ? LDB.models.Select(item.ModelIndex) : null;
            if (model != null)
            {
                AddUnique(targets, model.prefabDesc);
            }
            if (PlanetFactory.PrefabDescByModelIndex != null
                && item.ModelIndex > 0 && item.ModelIndex < PlanetFactory.PrefabDescByModelIndex.Length)
            {
                AddUnique(targets, PlanetFactory.PrefabDescByModelIndex[item.ModelIndex]);
            }
            for (int i = 0; i < targets.Count; i++)
            {
                PrefabDesc desc = targets[i];
                if (desc == null)
                {
                    continue;
                }
                desc.stationMaxDroneCount = maxDrones;
                if (maxShips > 0)
                {
                    desc.stationMaxShipCount = maxShips;
                }
                desc.stationMaxItemCount = maxItems;
            }
            Plugin.Log.LogInfo(Tag + " 已更新 " + itemId + "：drones=" + maxDrones + " ships=" + maxShips + " storage=" + maxItems
                + "，PrefabDesc 实例 " + targets.Count + " 个；已部署站点不会截断在途/现有运输机。");
        }

        private static void AddUnique(List<PrefabDesc> list, PrefabDesc desc)
        {
            if (desc == null)
            {
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], desc))
                {
                    return;
                }
            }
            list.Add(desc);
        }

        private static bool DetectOrbitalRingConflict()
        {
            try
            {
                if (Chainloader.PluginInfos == null)
                {
                    return false;
                }
                foreach (KeyValuePair<string, BepInEx.PluginInfo> kv in Chainloader.PluginInfos)
                {
                    string key = kv.Key ?? "";
                    string guid = (kv.Value != null && kv.Value.Metadata != null && kv.Value.Metadata.GUID != null)
                        ? kv.Value.Metadata.GUID
                        : "";
                    if (key.IndexOf("OrbitalRing", StringComparison.OrdinalIgnoreCase) >= 0
                        || guid.IndexOf("OrbitalRing", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(Tag + " 检测 OrbitalRing 冲突失败：" + ex.Message);
            }
            return false;
        }
    }
}
