using System;
using HarmonyLib;

namespace DSPMechDawn.Features.PowerPlants
{
    /// <summary>2710/2711 的标识与数值常量。数值来源见 NOTES.md。</summary>
    internal static class PowerPlantIds
    {
        public const int ItemEngine = 2710;   // 黎明引擎
        public const int ItemLight = 2711;    // 黎明之光
        public const int ModelEngine = 706;
        public const int ModelLight = 707;

        public const int RodHydrogen = 1801;   // 氢燃料棒
        public const int RodDeuteron = 1802;   // 氘核燃料棒
        public const int RodAntimatter = 1803; // 反物质燃料棒
        public const int RodGold = 1804;       // 金色燃料棒（本地化：奇异湮灭燃料棒）

        /// <summary>
        /// 私有燃料掩码位。原版掩码无「只吃 4 种燃料棒」的位：
        /// mask=1 含煤/油/氢等，mask=2 只有氘核棒，mask=4 只有反物质+金色棒。
        /// 用第 5 位（32）并在 OnLoadingFinished 里把 fuelNeeds[32] 指到 4 种燃料棒。
        /// </summary>
        public const int PrivateFuelMask = 32;

        /// <summary>满负荷热耗：72MW / 60tick = 1,200,000。2710/2711 共用（契约「同耗料」）。</summary>
        public const long HeatPerTick = 1_200_000L;

        /// <summary>2710 基准（氢棒 25×）出力：1.8GW / 60 = 30,000,000。</summary>
        public const long EngineBaseGenPerTick = 30_000_000L;

        /// <summary>2711 基准（氢棒 250×）出力：18GW / 60 = 300,000,000。</summary>
        public const long LightBaseGenPerTick = 300_000_000L;

        public static readonly int[] FuelRods = { RodHydrogen, RodDeuteron, RodAntimatter, RodGold };

        /// <summary>
        /// 〔0.6.0〕运行期解析 2710 的当前模型 ID。
        /// 0.6.0 起 data 侧把 2710↔2711 的模型互换（设计 §8.2：引擎=原黎明之光模型，反之亦然），
        /// 因此这里**禁止硬编码 706**，一律以 ItemProto.ModelIndex 为准；解析失败才退回旧常量。
        /// </summary>
        internal static int ResolveEngineModelId()
        {
            return ResolveModelId(ItemEngine, ModelEngine);
        }

        /// <summary>〔0.6.0〕运行期解析 2711 的当前模型 ID（见 ResolveEngineModelId）。</summary>
        internal static int ResolveLightModelId()
        {
            return ResolveModelId(ItemLight, ModelLight);
        }

        private static int ResolveModelId(int itemId, int fallback)
        {
            try
            {
                ItemProto item = LDB.items.Select(itemId);
                if (item != null && item.ModelIndex > 0)
                {
                    return item.ModelIndex;
                }
            }
            catch
            {
            }
            return fallback;
        }

        /// <summary>燃料棒 → 出力倍率（相对基准档）。与总设计 §11.2/§11.5.2 表一致。</summary>
        public static long TierScale(int itemId)
        {
            switch (itemId)
            {
                case RodHydrogen: return 1L;
                case RodDeuteron: return 2L;
                case RodAntimatter: return 4L;
                case RodGold: return 6L;
                default: return 1L;
            }
        }

        /// <summary>
        /// 由组件当前 genEnergyPerTick 反推它属于 2710 族还是 2711 族。
        /// 两族取值集合不相交：2710 ∈ {30M,60M,120M,180M}，2711 ∈ {300M,600M,1.2G,1.8G}。
        /// </summary>
        public static bool TryGetBase(long genEnergyPerTick, out long baseGen)
        {
            baseGen = 0L;
            if (genEnergyPerTick == 30_000_000L || genEnergyPerTick == 60_000_000L
                || genEnergyPerTick == 120_000_000L || genEnergyPerTick == 180_000_000L)
            {
                baseGen = EngineBaseGenPerTick;
                return true;
            }
            if (genEnergyPerTick == 300_000_000L || genEnergyPerTick == 600_000_000L
                || genEnergyPerTick == 1_200_000_000L || genEnergyPerTick == 1_800_000_000L)
            {
                baseGen = LightBaseGenPerTick;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 2710 黎明引擎 / 2711 黎明之光。
    /// FeatureRegistry 通过反射找到 Install(Harmony) 与 OnLoadingFinished() 后自动挂载。
    /// </summary>
    internal static class PowerPlantsFeature
    {
        internal static bool Enabled;
        internal static bool DynamicFuelTier;
        internal static bool PoleBuildGuard;

        /// <summary>prefabDesc / fuelNeeds 是否已注入过（供 InitFuelNeeds 补丁判断）。</summary>
        internal static bool DataApplied;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var cfg = Plugin.Instance.Config;
                Enabled = cfg.Bind("Features", "EnablePowerPlants", true,
                    "总开关：2710 黎明引擎 / 2711 黎明之光的发电参数与极点建造限制。").Value;
                DynamicFuelTier = cfg.Bind("Features", "PowerPlants.DynamicFuelTier", true,
                    "按投入的燃料棒动态调整出力（1.8/3.6/7.2/10.8 GW，2711 为 10 倍）。").Value;
                PoleBuildGuard = cfg.Bind("Features", "PowerPlants.PoleBuildGuard", true,
                    "2711 仅允许建造在南北极点格点、南北极各最多 1 座（全星球最多 2 座；候选位置由 PoleSnapPatch 在放置预览阶段吸附）。").Value;

                if (!Enabled)
                {
                    Plugin.Log.LogInfo("[PowerPlants] 已禁用（EnablePowerPlants=false），不应用任何补丁。");
                    return;
                }

                Plugin.Log.LogInfo(string.Format(
                    "[PowerPlants] 安装中：DynamicFuelTier={0} PoleBuildGuard={1}",
                    DynamicFuelTier, PoleBuildGuard));

                // 〔0.4.1〕2710 黎明引擎建造吸附极点（配置 + 日志）。
                PoleSnapPatch.Init();

                try
                {
                    EngineFuelTierPatch.Apply(harmony);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] 发电功率补丁安装失败：" + ex);
                }

                try
                {
                    PoleBuildGuardPatch.Apply(harmony);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] 极点建造补丁安装失败：" + ex);
                }

                // 燃料表兜底补丁（FuelNeedsRestorePatch）是 [HarmonyPatch] 形式，
                // 由 Plugin.cs 的 PatchAll(Assembly) 统一应用，这里无需重复安装。
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[PowerPlants] Install 失败：" + ex);
            }
        }

        internal static void OnLoadingFinished()
        {
            if (!Enabled)
            {
                return;
            }

            try
            {
                // 0.6.0：模型 2710↔2711 互换由 data 侧完成，这里按 ItemProto.ModelIndex 运行期解析，
                // 避免硬编码 706/707 在互换后把引擎参数写到黎明之光模型上。
                int engineModel = PowerPlantIds.ResolveEngineModelId();
                int lightModel = PowerPlantIds.ResolveLightModelId();
                Plugin.Log.LogInfo(string.Format(
                    "[PowerPlants] 模型解析（0.6.0 互换后）：2710→model {0}，2711→model {1}；" +
                    "2710 无位置/数量限制（#10/#12），2711 仅极点 + 南北极各 1 座（全星球最多 2 座）+ 预览吸附（#11）",
                    engineModel, lightModel));

                ApplyPrefabDesc(engineModel, "2710 黎明引擎",
                    PowerPlantIds.EngineBaseGenPerTick, PowerPlantIds.ItemEngine);
                ApplyPrefabDesc(lightModel, "2711 黎明之光",
                    PowerPlantIds.LightBaseGenPerTick, PowerPlantIds.ItemLight);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[PowerPlants] prefabDesc 注入失败：" + ex);
            }

            try
            {
                ApplyFuelNeeds();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[PowerPlants] 燃料表注入失败：" + ex);
            }

            DataApplied = true;
        }

        private static void ApplyPrefabDesc(int modelId, string label, long baseGenPerTick, int itemId)
        {
            ModelProto model = LDB.models.Select(modelId);
            if (model == null || model.prefabDesc == null)
            {
                Plugin.Log.LogError(string.Format(
                    "[PowerPlants] 找不到模型 {0} 的 PrefabDesc，{1} 参数未注入。", modelId, label));
                return;
            }

            PrefabDesc d = model.prefabDesc;
            long oldGen = d.genEnergyPerTick;
            long oldUse = d.useFuelPerTick;
            int oldMask = d.fuelMask;

            d.isPowerGen = true;
            d.genEnergyPerTick = baseGenPerTick;
            d.useFuelPerTick = PowerPlantIds.HeatPerTick;
            d.fuelMask = PowerPlantIds.PrivateFuelMask;
            // 克隆来源可能带副产物/催化参数（人造恒星/微型聚变正常为 0），显式清零防止意外产出。
            d.powerCatalystId = 0;
            d.powerCatalystMask = 0;
            d.powerProductId = 0;
            d.powerProductHeat = 0L;

            Plugin.Log.LogInfo(string.Format(
                "[PowerPlants] {0} (item {1} / model {2}) prefabDesc 已改：genEnergyPerTick {3}→{4} ({5:N0} MW 基准)，useFuelPerTick {6}→{7}，fuelMask {8}→{9}；isPowerGen={10} photovoltaic={11} wind={12} geothermal={13}",
                label, itemId, modelId,
                oldGen, d.genEnergyPerTick, d.genEnergyPerTick * 60.0 / 1e6,
                oldUse, d.useFuelPerTick,
                oldMask, d.fuelMask,
                d.isPowerGen, d.photovoltaic, d.windForcedPower, d.geothermal));
        }

        /// <summary>把 fuelNeeds[32] 指向 4 种燃料棒（必须在 CommonAPI 的 InitFuelNeeds 之后执行）。</summary>
        internal static void ApplyFuelNeeds()
        {
            if (ItemProto.fuelNeeds == null || ItemProto.fuelNeeds.Length <= PowerPlantIds.PrivateFuelMask)
            {
                Plugin.Log.LogError("[PowerPlants] ItemProto.fuelNeeds 不可用，燃料表未注入。");
                return;
            }

            int[] rods = new int[PowerPlantIds.FuelRods.Length];
            Array.Copy(PowerPlantIds.FuelRods, rods, rods.Length);
            ItemProto.fuelNeeds[PowerPlantIds.PrivateFuelMask] = rods;
            Plugin.Log.LogInfo(string.Format(
                "[PowerPlants] fuelNeeds[32] 已设为 {{{0}}}（2710/2711 只吃这 4 种燃料棒）。",
                string.Join(", ", rods)));
        }
    }

    /// <summary>其它模块若重建 ItemProto.fuelNeeds，补丁后把私有位再填回去。</summary>
    [HarmonyPatch(typeof(ItemProto), "InitFuelNeeds")]
    internal static class FuelNeedsRestorePatch
    {
        private static void Postfix()
        {
            try
            {
                if (!PowerPlantsFeature.Enabled || !PowerPlantsFeature.DataApplied)
                {
                    return;
                }
                PowerPlantsFeature.ApplyFuelNeeds();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[PowerPlants] fuelNeeds 恢复失败：" + ex);
            }
        }
    }
}
