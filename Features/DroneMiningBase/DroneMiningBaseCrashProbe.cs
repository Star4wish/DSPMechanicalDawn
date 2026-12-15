using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.DroneMiningBase
{
    /// <summary>
    /// 开发期崩溃探针 / 守卫（0.8.6）。
    ///
    /// 背景：用户反馈「shift 复制无人机采矿基站后落地」时报
    ///   System.IndexOutOfRangeException @ BuildingParameters.ApplyPrebuildParametersToEntity (DMD IL_047C)
    /// 该方法的 Harmony DMD 里还有 DSPQualitySystem / MolecularHub / MultipleDelivery 的补丁。
    ///
    /// 本探针做两件事：
    ///   1) prefix：记录进入 apply 的 entity / protoId / parameters 长度 / 基站仓储与战斗模块规模；
    ///   2) finalizer：只对 2714 的实体捕获异常并打印完整现场后**吞掉**（避免测试档直接崩游戏），
    ///      其它建筑/原版实体保持原样（异常继续抛出）。
    ///
    /// 命中后即可从日志定位是原版还是第三方补丁越界；正式修复后可保留 finalizer 作为最终防线。
    /// </summary>
    internal static class DroneMiningBaseCrashProbe
    {
        private static int logBudget = 24;

        internal static void Install(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(BuildingParameters), "ApplyPrebuildParametersToEntity",
                    new Type[]
                    {
                        typeof(int), typeof(int), typeof(int), typeof(int[]), typeof(string), typeof(PlanetFactory)
                    });
                if (target == null)
                {
                    Plugin.Log.LogWarning("[DroneMining] 崩溃探针：找不到 ApplyPrebuildParametersToEntity，跳过");
                    return;
                }
                MethodInfo prefix = typeof(DroneMiningBaseCrashProbe).GetMethod(nameof(ProbePrefix), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo finalizer = typeof(DroneMiningBaseCrashProbe).GetMethod(nameof(ProbeFinalizer), BindingFlags.Static | BindingFlags.NonPublic);
                if (prefix == null || finalizer == null)
                {
                    Plugin.Log.LogWarning("[DroneMining] 崩溃探针：反射取方法失败，跳过");
                    return;
                }
                harmony.Patch(target,
                    prefix: new HarmonyMethod(prefix),
                    finalizer: new HarmonyMethod(finalizer));
                Plugin.Log.LogInfo("[DroneMining] 崩溃探针已挂载：ApplyPrebuildParametersToEntity prefix+finalizer（仅对 2714 吞异常）");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 崩溃探针安装失败：" + e);
            }
        }

        private static void ProbePrefix(int entityId, int[] parameters, PlanetFactory factory)
        {
            try
            {
                if (factory == null || entityId <= 0 || entityId >= factory.entityPool.Length)
                {
                    return;
                }
                int protoId = factory.entityPool[entityId].protoId;
                if (protoId != DroneMiningBaseConsts.ItemId || logBudget <= 0)
                {
                    return;
                }
                logBudget--;
                Plugin.Log.LogInfo("[DroneMining] apply 进入：eid=" + entityId + " proto=" + protoId
                    + " parameters=" + DescribeParameters(parameters)
                    + " 现场=" + DescribeSite(factory, entityId));
            }
            catch
            {
            }
        }

        private static Exception ProbeFinalizer(Exception __exception, int entityId, int[] parameters, PlanetFactory factory)
        {
            if (__exception == null)
            {
                return null;
            }
            int protoId = 0;
            try
            {
                if (factory != null && entityId > 0 && entityId < factory.entityPool.Length)
                {
                    protoId = factory.entityPool[entityId].protoId;
                }
            }
            catch
            {
            }
            if (protoId != DroneMiningBaseConsts.ItemId)
            {
                return __exception; // 不是本建筑的异常：保持原版/第三方行为
            }

            try
            {
                Plugin.Log.LogError("[DroneMining] apply 崩溃已捕获（2714）：eid=" + entityId
                    + " parameters=" + DescribeParameters(parameters)
                    + " 现场=" + DescribeSite(factory, entityId)
                    + "\n" + __exception);
            }
            catch
            {
            }
            return null; // 吞掉，避免测试档直接退出；正式修复前作为最后防线
        }

        private static string DescribeParameters(int[] parameters)
        {
            if (parameters == null)
            {
                return "null";
            }
            if (parameters.Length < 24)
            {
                return "len=" + parameters.Length;
            }
            return string.Format("len={0} [0..7]=[{1}] [8..15]=[{2}]",
                parameters.Length,
                Join(parameters, 0, 8),
                Join(parameters, 8, 8));
        }

        private static string Join(int[] arr, int from, int count)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int end = Mathf.Min(arr.Length, from + count);
            for (int i = from; i < end; i++)
            {
                if (sb.Length > 0)
                {
                    sb.Append(',');
                }
                sb.Append(arr[i]);
            }
            return sb.ToString();
        }

        private static string DescribeSite(PlanetFactory factory, int entityId)
        {
            try
            {
                EntityData entity = factory.entityPool[entityId];
                string site = "storageId=" + entity.storageId + " baseId=" + entity.battleBaseId + " pcId=" + entity.powerConId;
                if (entity.storageId > 0 && factory.factoryStorage != null && entity.storageId < factory.factoryStorage.storagePool.Length)
                {
                    StorageComponent storage = factory.factoryStorage.storagePool[entity.storageId];
                    if (storage != null)
                    {
                        site += " storageSize=" + storage.size + " bans=" + storage.bans + " type=" + storage.type;
                    }
                }
                if (entity.battleBaseId > 0 && factory.defenseSystem != null && entity.battleBaseId < factory.defenseSystem.battleBases.buffer.Length)
                {
                    BattleBaseComponent baseComp = factory.defenseSystem.battleBases.buffer[entity.battleBaseId];
                    if (baseComp != null)
                    {
                        site += " constructModule=" + (baseComp.constructionModule != null)
                              + " combatModule=" + (baseComp.combatModule != null);
                        if (baseComp.combatModule != null)
                        {
                            site += " fleets=" + (baseComp.combatModule.moduleFleets != null ? baseComp.combatModule.moduleFleets.Length : -1);
                            if (baseComp.combatModule.moduleFleets != null && baseComp.combatModule.moduleFleets.Length > 0
                                && baseComp.combatModule.moduleFleets[0].fighters != null)
                            {
                                site += " fighters=" + baseComp.combatModule.moduleFleets[0].fighters.Length;
                            }
                        }
                    }
                }
                return site;
            }
            catch (Exception e)
            {
                return "site-error:" + e.Message;
            }
        }
    }
}
