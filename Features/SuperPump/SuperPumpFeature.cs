using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DSPMechDawn.Features.Worldgen;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.SuperPump
{
    /// <summary>
    /// 〔#9〕2716 流体采集站（形态 1：海上物流一体，克隆 2105 轨道采集器独立模型 710，紫糖 1994 解锁）：
    ///   - 可部署在任意液态海洋（水/硫酸/原油/卤水/石脑油/苯）；
    ///   - 基础抽液速率 = 30× 普通抽水机（1500/min = 25/s），受采矿速度科技加成；
    ///   - 功耗 = 30× 普通抽水机（约 9 MW 工作 / 360 kW 待机）；
    ///   - 物流接口为行星物流站（localLogic=Supply，storage[0] 自动锁定当前星球海洋流体，10,000 容量，50 运输机）；
    ///   - 传送带端口复制 2103（12 个端口，原生支持出货）。
    /// </summary>
    internal static class SuperPumpFeature
    {
        private const string Tag = "[SuperPump]";
        internal const int ItemId = 2716;
        private const int WaterPumpItemId = 2306;
        private const int LocalStationItemId = 2103;
        private const int MaxStorage = 10000;
        private const float PumpMultiplier = 30f;
        private const float BaseRatePerTick = 50f / 3600f; // 原版抽水机 50/min

        private static readonly Dictionary<long, float> FractAccum = new Dictionary<long, float>();
        private static long _workEnergyPerTick = 150_000L; // 9 MW 兜底
        private static long _idleEnergyPerTick = 6_000L;   // 360 kW 兜底
        private static bool _applied;

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            try
            {
                MethodInfo logicFrame = AccessTools.Method(typeof(GameLogic), "LogicFrame");
                if (logicFrame != null)
                {
                    harmony.Patch(logicFrame, postfix: new HarmonyMethod(
                        typeof(SuperPumpFeature).GetMethod(nameof(LogicFramePostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo(Tag + " 补丁已装：GameLogic.LogicFrame Postfix（30× 高速抽液 + 行星物流自动供应）。");
                }

                MethodInfo lifecyclePostfix = typeof(SuperPumpFeature).GetMethod(
                    nameof(GameLifecyclePostfix), BindingFlags.Static | BindingFlags.NonPublic);
                PatchLifecycle(harmony, "Import", new[] { typeof(BinaryReader) }, lifecyclePostfix);
                PatchLifecycle(harmony, "SetForNewGame", Type.EmptyTypes, lifecyclePostfix);
                PatchLifecycle(harmony, "Destroy", Type.EmptyTypes, lifecyclePostfix);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 安装补丁失败（已隔离）：" + ex);
            }
        }

        private static void PatchLifecycle(Harmony harmony, string methodName, Type[] args, MethodInfo postfix)
        {
            MethodInfo target = AccessTools.Method(typeof(GameData), methodName, args);
            if (target == null)
            {
                Plugin.Log.LogWarning(Tag + " 找不到 GameData." + methodName + "，分数累加器清理补丁未安装。");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            Plugin.Log.LogInfo(Tag + " 补丁已装：GameData." + methodName + " Postfix（清理跨存档分数累加器）。");
        }

        /// <summary>读档、新游戏与销毁时清空分数累加器，避免跨存档残留。</summary>
        private static void GameLifecyclePostfix()
        {
            FractAccum.Clear();
        }

        internal static void OnLoadingFinished()
        {
            if (_applied)
            {
                return;
            }
            _applied = true;
            ConfigurePrefab();
        }

        private static void ConfigurePrefab()
        {
            try
            {
                ItemProto item = LDB.items != null ? LDB.items.Select(ItemId) : null;
                if (item == null || item.prefabDesc == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 2716 流体采集站原型，跳过 PrefabDesc 配置。");
                    return;
                }
                ItemProto pump = LDB.items.Select(WaterPumpItemId);
                if (pump != null && pump.prefabDesc != null)
                {
                    if (pump.prefabDesc.workEnergyPerTick > 0)
                    {
                        _workEnergyPerTick = (long)Math.Round(pump.prefabDesc.workEnergyPerTick * PumpMultiplier);
                    }
                    if (pump.prefabDesc.idleEnergyPerTick > 0)
                    {
                        _idleEnergyPerTick = (long)Math.Round(pump.prefabDesc.idleEnergyPerTick * PumpMultiplier);
                    }
                }
                ItemProto pls = LDB.items.Select(LocalStationItemId);
                Pose[] portPoses = null;
                if (pls != null && pls.prefabDesc != null && pls.prefabDesc.portPoses != null)
                {
                    int copyLen = Math.Min(12, pls.prefabDesc.portPoses.Length);
                    portPoses = new Pose[copyLen];
                    Array.Copy(pls.prefabDesc.portPoses, portPoses, copyLen);
                }

                int[] waterTypes = (int[])OceanThemesFeature.AllOceanWaterTypes.Clone();
                long work = _workEnergyPerTick;
                long idle = _idleEnergyPerTick;
                Action<PrefabDesc> mutate = d =>
                {
                    d.isStation = true;
                    d.isStellarStation = false;
                    d.isCollectStation = false;
                    d.isVeinCollector = false;
                    d.minerType = EMinerType.Water;
                    d.minerPeriod = 24000;
                    d.stationCollectSpeed = 0;
                    d.isPowerConsumer = true;
                    d.isPowerGen = false;
                    d.isPowerNode = false;
                    d.workEnergyPerTick = work;
                    d.idleEnergyPerTick = idle;

                    d.allowBuildInWater = true;
                    d.needBuildInWaterTech = false;
                    d.landPoints = new Vector3[0];
                    d.waterPoints = new Vector3[] { Vector3.zero };
                    d.waterTypes = (int[])waterTypes.Clone();

                    d.stationMaxItemKinds = 1;
                    d.stationMaxItemCount = MaxStorage;
                    d.stationMaxDroneCount = 50;
                    d.stationMaxShipCount = 0;
                    d.stationMaxEnergyAcc = 600_000_000L;
                    if (portPoses != null)
                    {
                        d.portPoses = (Pose[])portPoses.Clone();
                    }
                };

                mutate(item.prefabDesc);
                item.DescFields = new int[]
                {
                    53, // 最大耐久度
                    18, // 开采对象（水源）
                    19, // 开采速度（1500/min）
                    11, // 工作功率
                    12, // 待机功率
                    24, // 仓储物品种类
                    10, // 蓄电量
                    1,  // 制造于
                    40  // 增产效果
                };
                ModelProto model = LDB.models != null ? LDB.models.Select(item.ModelIndex) : null;
                if (model != null && model.prefabDesc != null && !ReferenceEquals(model.prefabDesc, item.prefabDesc))
                {
                    mutate(model.prefabDesc);
                }
                if (PlanetFactory.PrefabDescByModelIndex != null
                    && item.ModelIndex > 0 && item.ModelIndex < PlanetFactory.PrefabDescByModelIndex.Length)
                {
                    PrefabDesc indexed = PlanetFactory.PrefabDescByModelIndex[item.ModelIndex];
                    if (indexed != null && !ReferenceEquals(indexed, item.prefabDesc)
                        && (model == null || !ReferenceEquals(indexed, model.prefabDesc)))
                    {
                        mutate(indexed);
                    }
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 2716 PrefabDesc 配置完成：model={1}, work={2} ({3:0.##} MW), idle={4} ({5:0.##} kW), waterTypes=[{6}], maxStorage={7}, drones=50",
                    Tag, item.ModelIndex, work, work * 60.0 / 1e6, idle, idle * 60.0 / 1e3, string.Join(",", waterTypes), MaxStorage));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 配置 2716 流体采集站 PrefabDesc 失败：" + ex);
            }
        }

        private static void LogicFramePostfix()
        {
            try
            {
                GameData data = GameMain.data;
                if (data == null || data.factories == null)
                {
                    return;
                }
                float miningScale = GameMain.history != null ? GameMain.history.miningSpeedScale : 1f;
                int factoryCount = data.factoryCount;
                for (int f = 0; f < factoryCount && f < data.factories.Length; f++)
                {
                    PlanetFactory factory = data.factories[f];
                    if (factory == null || factory.planet == null || factory.transport == null
                        || factory.transport.stationPool == null || factory.entityPool == null)
                    {
                        continue;
                    }
                    int waterItemId = factory.planet.waterItemId;
                    if (waterItemId <= 0)
                    {
                        continue;
                    }
                    PowerSystem ps = factory.powerSystem;
                    FactoryProductionStat stat = (GameMain.statistics != null && GameMain.statistics.production != null
                        && factory.index >= 0 && factory.index < GameMain.statistics.production.factoryStatPool.Length)
                        ? GameMain.statistics.production.factoryStatPool[factory.index]
                        : null;
                    int[] prodReg = stat != null ? stat.productRegister : null;

                    StationComponent[] pool = factory.transport.stationPool;
                    int cursor = Math.Min(factory.transport.stationCursor, pool.Length);
                    for (int i = 1; i < cursor; i++)
                    {
                        StationComponent st = pool[i];
                        if (st == null || st.id != i || st.entityId <= 0 || st.entityId >= factory.entityCursor)
                        {
                            continue;
                        }
                        if (factory.entityPool[st.entityId].protoId != ItemId)
                        {
                            continue;
                        }
                        if (st.storage == null || st.storage.Length == 0)
                        {
                            continue;
                        }

                        // 自动锁定槽位 0 为当前星球海洋流体并设本地供应
                        if (st.storage[0].itemId != waterItemId)
                        {
                            st.storage[0].itemId = waterItemId;
                            st.storage[0].count = 0;
                        }
                        if (st.storage[0].max < MaxStorage)
                        {
                            st.storage[0].max = MaxStorage;
                        }
                        if (st.storage[0].localLogic != ELogisticStorage.Supply)
                        {
                            st.storage[0].localLogic = ELogisticStorage.Supply;
                        }

                        bool needPump = st.storage[0].count < st.storage[0].max;
                        float serve = 1f;
                        if (ps != null && ps.consumerPool != null && st.pcId > 0 && st.pcId < ps.consumerPool.Length)
                        {
                            long targetWork = needPump ? _workEnergyPerTick : _idleEnergyPerTick;
                            ps.consumerPool[st.pcId].workEnergyPerTick = targetWork;
                            ps.consumerPool[st.pcId].idleEnergyPerTick = _idleEnergyPerTick;
                            int netId = ps.consumerPool[st.pcId].networkId;
                            if (netId > 0 && ps.networkServes != null && netId < ps.networkServes.Length)
                            {
                                serve = ps.networkServes[netId];
                            }
                            else
                            {
                                serve = 0f;
                            }
                        }

                        if (!needPump || serve <= 0.001f)
                        {
                            continue;
                        }

                        long key = ((long)factory.planet.id << 32) | (uint)st.entityId;
                        float acc;
                        FractAccum.TryGetValue(key, out acc);
                        acc += BaseRatePerTick * PumpMultiplier * miningScale * serve;
                        int produce = (int)acc;
                        if (produce > 0)
                        {
                            acc -= produce;
                            int room = st.storage[0].max - st.storage[0].count;
                            if (produce > room) produce = room;
                            if (produce > 0)
                            {
                                st.storage[0].count += produce;
                                if (prodReg != null && waterItemId < prodReg.Length)
                                {
                                    prodReg[waterItemId] += produce;
                                }
                            }
                        }
                        FractAccum[key] = acc;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(Tag + " LogicFrame 异常（已隔离）：" + ex.Message);
            }
        }
    }
}
