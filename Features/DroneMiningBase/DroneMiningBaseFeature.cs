using System;
using HarmonyLib;

namespace DSPMechDawn.Features.DroneMiningBase
{
    /// <summary>
    /// 无人机采矿基站（item 2714）特性入口。
    /// FeatureRegistry 反射扫描到 static class + Install(Harmony) 后自动挂载。
    ///
    /// 数据侧（Data/GeneratedItems/Recipes/Techs/Text）负责注册物品 2714 / 配方 8216 / 科技 1983；
    /// 本特性只做：
    ///   1) OnLoadingFinished 原地改 2714 的 PrefabDesc（仓储 200 格、拾取范围 100 m、功率字段）；
    ///   2) 逻辑帧驱动：100 m 找矿、每点最多 4 架、每架 180/min、产出进 battleBase.storage、扣 veinPool/veinGroups；
    ///   3) 电力：SetPCState/InternalUpdate 双后置按出动架数线性计费（60 kW 待机 + 1.26 MW/架）；
    ///   4) 战斗模块运行时禁用（组件保留，避免 BattleBaseComponent.Init 硬依赖 NRE）。
    /// </summary>
    internal static class DroneMiningBaseFeature
    {
        internal static void Install(Harmony harmony)
        {
            try
            {
                DroneMiningBaseConfig.Init(Plugin.Instance != null ? Plugin.Instance.Config : null);
                if (!DroneMiningBaseConfig.Enabled)
                {
                    Plugin.Log.LogInfo("[DroneMining] EnableDroneMiningBase=false：特性停用");
                    return;
                }
                DroneMiningBaseCore.ResetSession();
                DroneMiningBasePatches.AttachPatches(harmony);
                Plugin.Log.LogInfo("[DroneMining] 无人机采矿基站特性已安装（等待 OnLoadingFinished 校验/改写 PrefabDesc）");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[DroneMining] Install 异常（特性被隔离，不影响其它特性）：" + e);
            }
        }

        internal static void OnLoadingFinished()
        {
            try
            {
                if (!DroneMiningBaseConfig.Enabled)
                {
                    return;
                }
                DroneMiningBaseCore.ResetSession();
                ApplyPrefab();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[DroneMining] OnLoadingFinished 异常：" + e);
            }
        }

        /// <summary>原地修改 2714 的 PrefabDesc（不替换对象，item/PrefabDescByModelIndex 已持有引用）。</summary>
        private static void ApplyPrefab()
        {
            ItemProto item = LDB.items.Select(DroneMiningBaseConsts.ItemId);
            if (item == null)
            {
                Plugin.Log.LogError("[DroneMining] LDB 里找不到物品 2714，数据注入失败？");
                return;
            }
            PrefabDesc desc = item.prefabDesc;
            if (desc == null || object.ReferenceEquals(desc, PrefabDesc.none))
            {
                Plugin.Log.LogError("[DroneMining] 2714 的 prefabDesc 为空（克隆 3009 失败？）");
                return;
            }

            // 200 格仓储（10 列 × 20 行；UIStorageGrid 硬上限 400，数据层安全）
            desc.storageCol = 10;
            desc.storageRow = 20;
            // 飞行采矿视觉复用原版建造无人机 craft：设定本建筑自带建造无人机数量（默认 24，
            // 视觉模块最多驱动 VisualDroneCount=20 架，其余留给自动建造/修理）。
            desc.constructionDroneCount = DroneMiningBaseConfig.ConstructionDroneCount;
            // 100 m 采矿/拾取半径；建造范围沿用基站 60 m
            desc.battleBasePickRange = DroneMiningBaseCore.ConfigRange;
            desc.constructionRange = 60f;
            // 功耗字段（实际由 SetPCState 后置按架数覆盖；这里给 UI/预估一个合理值）
            desc.idleEnergyPerTick = DroneMiningBaseConsts.BaseIdleEnergyPerTick;
            desc.workEnergyPerTick = 1000L + DroneMiningBaseConsts.MaxDrones * DroneMiningBaseConsts.EnergyPerDronePerTick;
            desc.battleBaseMaxEnergyAcc = 1000000000L;
            // 保留 isBattleBase / isConstructionModule / isCombatModule（BattleBaseComponent.Init 硬依赖后两者）

            Plugin.Log.LogInfo(string.Format(
                "[DroneMining] 2714 PrefabDesc 已改写：isBattleBase={0} isConstructionModule={1} isCombatModule={2} isPowerConsumer={3} " +
                "storage={4}×{5}={6}格 拾取半径={7}m 建造半径={8}m 待机={9}J/tick 工作={10}J/tick",
                desc.isBattleBase, desc.isConstructionModule, desc.isCombatModule, desc.isPowerConsumer,
                desc.storageCol, desc.storageRow, desc.storageCol * desc.storageRow,
                desc.battleBasePickRange, desc.constructionRange,
                desc.idleEnergyPerTick, desc.workEnergyPerTick));

            ItemProto src = LDB.items.Select(DroneMiningBaseConsts.SourceItemId);
            if (src != null && src.prefabDesc != null)
            {
                Plugin.Log.LogInfo(string.Format(
                    "[DroneMining] PrefabDesc 来源核对：3009 源 storage={0}×{1} 拾取={2}m 建造={3}m（本建筑已独立改写，不污染源）",
                    src.prefabDesc.storageCol, src.prefabDesc.storageRow,
                    src.prefabDesc.battleBasePickRange, src.prefabDesc.constructionRange));
            }
            Plugin.Log.LogInfo(string.Format(
                "[DroneMining] 参数：半径={0}m 最大架数={1} 每点并发={2} 单架={3}/min 单架功耗={4:0.00}MW 待机={5:0.00}MW 建造无人机={6}架",
                DroneMiningBaseCore.ConfigRange, DroneMiningBaseConsts.MaxDrones,
                DroneMiningBaseCore.ConfigDronesPerVein,
                DroneMiningBaseCore.ConfigOrePerDronePerTick * 3600.0,
                DroneMiningBaseCore.ConfigEnergyPerDronePerTick * 60.0 / 1000000.0,
                DroneMiningBaseConsts.BaseIdleEnergyPerTick * 60.0 / 1000000.0,
                desc.constructionDroneCount));
        }
    }

    /// <summary>BepInEx 配置（[Features] 节，与现有特性同风格）。</summary>
    internal static class DroneMiningBaseConfig
    {
        internal static bool Enabled = true;

        /// <summary>本建筑自带的建造无人机数量（飞行采矿视觉复用这批 craft；24 可覆盖默认视觉 20 架）。</summary>
        internal static int ConstructionDroneCount = 24;

        internal static void Init(BepInEx.Configuration.ConfigFile config)
        {
            if (config == null)
            {
                return;
            }
            try
            {
                Enabled = config.Bind("Features", "EnableDroneMiningBase", true,
                    "无人机采矿基站（2714）总开关。").Value;
                DroneMiningBaseCore.ConfigRange = config.Bind("DroneMiningBase", "RadiusMeters", DroneMiningBaseConsts.Range,
                    "采矿半径（米，需求 100）。").Value;
                DroneMiningBaseCore.ConfigDronesPerVein = config.Bind("DroneMiningBase", "DronesPerVein", DroneMiningBaseConsts.DronesPerVein,
                    "每个矿点最多并发无人机数（对齐原版 4 环；1–6）。").Value;
                double mw = config.Bind("DroneMiningBase", "EnergyPerDroneMW", 1.26,
                    "单架无人机功耗（MW）；默认 1.26 = 300% 大矿机能效等价，保守档 2.2。").Value;
                DroneMiningBaseCore.ConfigOrePerDronePerTick = config.Bind("DroneMiningBase", "OrePerDronePerMinute", 180.0,
                    "单架采矿速率（矿/分钟）；需求 180。").Value / 60.0 / 60.0;
                DroneMiningBaseConfig.ConstructionDroneCount = config.Bind("DroneMiningBase", "ConstructionDroneCount", 24,
                    "本建筑自带的建造无人机数量（飞行采矿视觉复用它，默认 24；12–64）。").Value;
                DroneMiningBaseConfig.ConstructionDroneCount = Math.Max(12, Math.Min(64, DroneMiningBaseConfig.ConstructionDroneCount));
                DroneMiningBaseCore.ConfigEnergyPerDronePerTick = (long)(mw * 1000000.0 / 60.0);
                DroneMiningBaseCore.ConfigDronesPerVein = Math.Max(1, Math.Min(6, DroneMiningBaseCore.ConfigDronesPerVein));
                if (DroneMiningBaseCore.ConfigRange < 10f || DroneMiningBaseCore.ConfigRange > 300f)
                {
                    DroneMiningBaseCore.ConfigRange = DroneMiningBaseConsts.Range;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 配置读取失败（使用默认值）：" + e.Message);
            }
        }
    }
}
