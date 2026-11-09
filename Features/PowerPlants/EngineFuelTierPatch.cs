using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.PowerPlants
{
    /// <summary>
    /// 原版发电机每个建筑只有一个固定的 genEnergyPerTick，燃料种类只决定「一根棒能烧多久」。
    /// 设计要「同耗料、按燃料档位改变出力」，因此这里在每次算功率/扣燃料之前，
    /// 按当前燃烧的燃料棒把组件 genEnergyPerTick 幂等地缩放到 base × 档位倍率：
    ///   2710: 30M/60M/120M/180M（1.8/3.6/7.2/10.8 GW）
    ///   2711: 300M/600M/1.2G/1.8G（18/36/72/108 GW）
    /// 热耗 useFuelPerTick 恒为 1,200,000（72 MW），于是效率 = 25×/50×/100×/150×（2711 再 ×10）。
    /// </summary>
    internal static class EngineFuelTierPatch
    {
        internal static void Apply(Harmony harmony)
        {
            if (!PowerPlantsFeature.DynamicFuelTier)
            {
                Plugin.Log.LogInfo("[PowerPlants] DynamicFuelTier=false，跳过发电功率补丁。");
                return;
            }

            MethodInfo energyCap = AccessTools.Method(typeof(PowerGeneratorComponent), "EnergyCap_Fuel");
            MethodInfo genByFuel = AccessTools.Method(typeof(PowerGeneratorComponent), "GenEnergyByFuel");
            if (energyCap == null || genByFuel == null)
            {
                Plugin.Log.LogError("[PowerPlants] 找不到 PowerGeneratorComponent.EnergyCap_Fuel / GenEnergyByFuel，功率补丁未安装。");
                return;
            }

            MethodInfo prefix = AccessTools.Method(typeof(EngineFuelTierPatch), "Prefix", new Type[] { typeof(PowerGeneratorComponent).MakeByRefType() });
            if (prefix == null)
            {
                Plugin.Log.LogError("[PowerPlants] 找不到 EngineFuelTierPatch.Prefix，功率补丁未安装。");
                return;
            }

            harmony.Patch(energyCap, new HarmonyMethod(prefix), null);
            harmony.Patch(genByFuel, new HarmonyMethod(prefix), null);
            Plugin.Log.LogInfo("[PowerPlants] 已挂载 PowerGeneratorComponent.EnergyCap_Fuel / GenEnergyByFuel 前缀补丁（按燃料档位缩放出力）。");
        }

        // 注意：ref __instance 让前缀能写回 genPool 里的 struct 本体。
        private static void Prefix(ref PowerGeneratorComponent __instance)
        {
            try
            {
                ApplyTier(ref __instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[PowerPlants] 燃料档位缩放异常（已忽略，本 tick 用原值）：" + ex);
            }
        }

        private static void ApplyTier(ref PowerGeneratorComponent g)
        {
            if (!PowerPlantsFeature.Enabled || !PowerPlantsFeature.DynamicFuelTier)
            {
                return;
            }

            // 只处理我们设定的「恒定 72MW 热耗」发电机，绝不碰原版任何发电机。
            if (g.useFuelPerTick != PowerPlantIds.HeatPerTick)
            {
                return;
            }

            long baseGen;
            if (!PowerPlantIds.TryGetBase(g.genEnergyPerTick, out baseGen))
            {
                return;
            }

            int fuelId = g.curFuelId != 0 ? (int)g.curFuelId : (int)g.fuelId;
            long scale = PowerPlantIds.TierScale(fuelId);
            long target = baseGen * scale;
            if (g.genEnergyPerTick != target)
            {
                if (FuelTierLogOnce(fuelId))
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[PowerPlants] 燃料档位生效：fuel={0} 基准 {1:N0} → genEnergyPerTick {2:N0}（{3:N0} MW）",
                        fuelId, baseGen, target, target * 60.0 / 1e6));
                }
                g.genEnergyPerTick = target;
            }
        }

        // 每种燃料只打印一次，避免每 tick 刷日志。
        private static readonly System.Collections.Generic.HashSet<int> LoggedFuels =
            new System.Collections.Generic.HashSet<int>();

        private static bool FuelTierLogOnce(int fuelId)
        {
            return LoggedFuels.Add(fuelId);
        }
    }
}
