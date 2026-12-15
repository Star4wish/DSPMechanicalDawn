using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.DroneMiningBase
{
    /// <summary>
    /// 〔0.8.6 修复〕无人机采矿基站 200 格仓储 + 过滤模式下 shift 复制落地的 IndexOutOfRangeException。
    ///
    /// 根因（原版 `BuildingParameters.ApplyPrebuildParametersToEntity` 战场分析基站分支）：
    ///   - 复制副本时 `CopyFromFactoryObject` 对 Filtered 仓储把配置块写到 `parameters[70..]`
    ///     （70=workEnergyPerTick、71=autoPick、72..76=模块开关、77+=战斗机 itemId）；
    ///   - `ToParamsArray` 又把整段 `parameters[10..109]` 原样写进 prebuild 参数数组；
    ///   - 落地时原版过滤格循环是 `for (j = 0; j &lt; storage.size &amp;&amp; j &lt; 70; j++)`
    ///     读 `parameters[10 + j]`。原版战场分析基站只有 60 格 → j 最大 59 → 读不到 70+；安全。
    ///   - 本建筑 200 格 → j 到 69 → 读到 `parameters[70..79]` 的配置值（如 3,500,000），
    ///     再作为 `StorageComponent.itemStackCount[num3]`（int[12000]）下标 → 越界崩溃。
    ///     （用户 2026-12-10 实机栈：IndexOutOfRangeException @ ApplyPrebuildParametersToEntity IL_047C）
    ///
    /// 修复（只对 proto=2714 且 parameters[1]!=0 的落地生效）：
    ///   Prefix：
    ///     1) 备份前 60 格的过滤物品 id（原版复制也只写 60 格）；
    ///     2) 把配置块从 `parameters[70..70+blockLen)` 平移到 `parameters[10..]`，并把 `parameters[1]=0`；
    ///     3) 原版随后走 Default 分支：SetBans + 清空过滤 + 从 `parameters[10..]` 应用能耗/模块设置；
    ///   Postfix：
    ///     4) 把备份的过滤 id 写回 storage（只写有效物品 id），并置 `storage.type = Filtered`。
    ///
    /// 这样既绕开了原版对 200 格的错误索引，又保留了"复制过滤设置"的玩家体验。
    /// 其它建筑/非过滤模式/非本建筑一律不干预。
    /// </summary>
    internal static class DroneMiningBaseCopyFix
    {
        /// <summary>原版 CopyFromFactoryObject 对过滤仓储只序列化前 60 格过滤 id。</summary>
        private const int MaxCopyFilters = 60;

        /// <summary>过滤模式下配置块在参数数组里的基址（原版 num = 70）。</summary>
        private const int FilteredConfigBase = 70;

        /// <summary>默认模式下配置块基址（原版 num = 10）。</summary>
        private const int DefaultConfigBase = 10;

        private static readonly Dictionary<int, int[]> PendingFilters = new Dictionary<int, int[]>();
        private static int logBudget = 8;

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
                    Plugin.Log.LogWarning("[DroneMining] 复制参数修复：找不到 ApplyPrebuildParametersToEntity，跳过（保持原版行为）");
                }
                else
                {
                    MethodInfo prefix = typeof(DroneMiningBaseCopyFix).GetMethod(nameof(FixFilteredParametersPrefix), BindingFlags.Static | BindingFlags.NonPublic);
                    MethodInfo postfix = typeof(DroneMiningBaseCopyFix).GetMethod(nameof(FixFilteredParametersPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                    if (prefix == null || postfix == null)
                    {
                        Plugin.Log.LogWarning("[DroneMining] 复制参数修复：反射取方法失败，跳过");
                    }
                    else
                    {
                        // Priority.First：必须先于原版（以及其它 mod 的 prefix）改写参数布局
                        harmony.Patch(target,
                            prefix: new HarmonyMethod(prefix) { priority = Priority.First },
                            postfix: new HarmonyMethod(postfix));
                        Plugin.Log.LogInfo("[DroneMining] 已挂载 200 格仓储过滤复制修复（ApplyPrebuildParametersToEntity prefix/postfix，仅 2714 过滤模式）");
                    }
                }

                // ── Ctrl+V / 面板粘贴设置到「已存在的 2714」：同族越界（原版粘贴循环 l<storage.size 读 parameters[10+l]，
                //    200 格时读到 parameters[110..209]；配置基址又按 10+size=210 取 → 两处都越界）。
                //    这里对 2714 直接接管粘贴实现（返回 false 跳过原版），按复制布局正确写回。
                MethodInfo pasteTarget = AccessTools.Method(typeof(BuildingParameters), "PasteToFactoryObject",
                    new Type[] { typeof(int), typeof(PlanetFactory) });
                MethodInfo pastePrefix = typeof(DroneMiningBaseCopyFix).GetMethod(nameof(PasteOurBattleBasePrefix), BindingFlags.Static | BindingFlags.NonPublic);
                if (pasteTarget != null && pastePrefix != null)
                {
                    harmony.Patch(pasteTarget, prefix: new HarmonyMethod(pastePrefix) { priority = Priority.First });
                    Plugin.Log.LogInfo("[DroneMining] 已挂载 200 格仓储 Ctrl+V 粘贴修复（PasteToFactoryObject prefix，仅 2714）");
                }
                else
                {
                    Plugin.Log.LogWarning("[DroneMining] 粘贴修复：缺少 PasteToFactoryObject 或 prefix 方法，跳过");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 复制参数修复安装失败：" + e);
            }
        }

        private static void FixFilteredParametersPrefix(int entityId, int[] parameters, PlanetFactory factory)
        {
            PendingFilters.Remove(entityId);
            try
            {
                if (parameters == null || parameters.Length < 2 || parameters[1] == 0)
                {
                    return; // 默认模式/空参数：原版路径本来就安全
                }
                if (!IsOurBattleBase(factory, entityId))
                {
                    return;
                }

                // 1) 备份过滤 id（原版只序列化前 60 格）
                int[] filters = new int[MaxCopyFilters];
                for (int j = 0; j < MaxCopyFilters; j++)
                {
                    int idx = DefaultConfigBase + j;
                    filters[j] = idx < parameters.Length ? parameters[idx] : 0;
                }

                // 2) 配置块长度 = 7 + 战斗机槽位数（从刚创建的战斗模块读取，兜底 12）
                int fighterCount = GetFighterCount(factory, entityId);
                int blockLen = 7 + (fighterCount > 0 ? fighterCount : 12);

                // 3) 配置块平移到 parameters[10..]；缺失时保守清零，避免任何越界读
                for (int i = 0; i < blockLen; i++)
                {
                    int dst = DefaultConfigBase + i;
                    if (dst >= parameters.Length)
                    {
                        break;
                    }
                    int src = FilteredConfigBase + i;
                    parameters[dst] = src < parameters.Length ? parameters[src] : 0;
                }
                parameters[1] = 0; // 让原版走 Default 分支（num=10）

                PendingFilters[entityId] = filters;
                if (logBudget > 0)
                {
                    logBudget--;
                    Plugin.Log.LogInfo(string.Format(
                        "[DroneMining] 过滤复制参数已改写：eid={0} len={1} fighters={2} 备份过滤格={3} 配置块 70..{4} -> 10..{5}",
                        entityId, parameters.Length, fighterCount, MaxCopyFilters,
                        FilteredConfigBase + blockLen - 1, DefaultConfigBase + blockLen - 1));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 过滤复制修复 Prefix 异常（本次回退原版行为）：" + e.Message);
            }
        }

        private static void FixFilteredParametersPostfix(int entityId, PlanetFactory factory)
        {
            int[] filters;
            if (!PendingFilters.TryGetValue(entityId, out filters))
            {
                return;
            }
            PendingFilters.Remove(entityId);
            try
            {
                if (factory == null || entityId <= 0 || entityId >= factory.entityPool.Length)
                {
                    return;
                }
                EntityData entity = factory.entityPool[entityId];
                if (entity.id != entityId || entity.storageId <= 0 || factory.factoryStorage == null)
                {
                    return;
                }
                StorageComponent storage = factory.factoryStorage.storagePool[entity.storageId];
                if (storage == null)
                {
                    return;
                }
                int applied = 0;
                for (int j = 0; j < MaxCopyFilters && j < storage.size; j++)
                {
                    int itemId = filters[j];
                    if (itemId <= 0 || LDB.items.Select(itemId) == null)
                    {
                        continue;
                    }
                    storage.SetFilter(j, itemId);
                    applied++;
                }
                if (applied > 0)
                {
                    storage.type = EStorageType.Filtered;
                    storage.NotifyStorageChange();
                }
                if (logBudget > 0)
                {
                    logBudget--;
                    Plugin.Log.LogInfo(string.Format(
                        "[DroneMining] 过滤复制已回填：eid={0} storage={1} 格 写入过滤={2} 格 type={3}",
                        entityId, storage.size, applied, storage.type));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 过滤复制修复 Postfix 异常：" + e.Message);
            }
        }

        /// <summary>
        /// Ctrl+V / 面板粘贴：对「已存在的 2714」接管原版 PasteToFactoryObject 的战场分析基站分支。
        ///
        /// 原版该分支对 storage.size 硬编码：
        ///   - 过滤循环 `l &lt; storage.size` 读 parameters[10+l]（200 格 → parameters[209]，越界）；
        ///   - 设置块基址 = `10 + storage.size`（200 格 → parameters[210]，越界）。
        /// 复制来源参数的布局约定（CopyFromFactoryObject）：默认模式设置块在 10，过滤模式设置块在 70、过滤在 10..69。
        /// 本 Prefix 按该约定正确写回；返回 false 跳过原版；任何异常返回 true 交还原版。
        /// </summary>
        private static bool PasteOurBattleBasePrefix(ref BuildingParameters __instance, int objectId, PlanetFactory factory, ref bool __result)
        {
            try
            {
                if (__instance.type != BuildingType.BattleBase || __instance.parameters == null)
                {
                    return true;
                }
                if (!IsOurBattleBase(factory, objectId))
                {
                    return true;
                }
                EntityData entity = factory.entityPool[objectId];
                if (entity.storageId <= 0 || factory.factoryStorage == null || factory.defenseSystem == null)
                {
                    return true;
                }
                StorageComponent storage = factory.factoryStorage.storagePool[entity.storageId];
                BattleBaseComponent baseComp = factory.defenseSystem.battleBases.buffer[entity.battleBaseId];
                if (storage == null || baseComp == null)
                {
                    return true;
                }
                int[] p = __instance.parameters;
                int configBase;
                storage.SetBans(__instance.mode0);
                if (__instance.mode1 == 0)
                {
                    for (int i = 0; i < storage.size; i++)
                    {
                        storage.SetFilter(i, 0);
                    }
                    storage.type = EStorageType.Default;
                    configBase = DefaultConfigBase;
                }
                else
                {
                    storage.type = EStorageType.Filtered;
                    int maxFilters = Math.Min(MaxCopyFilters, Math.Min(storage.size, Math.Max(0, p.Length - DefaultConfigBase)));
                    int applied = 0;
                    for (int i = 0; i < maxFilters; i++)
                    {
                        int itemId = p[DefaultConfigBase + i];
                        if (itemId > 0 && LDB.items.Select(itemId) != null)
                        {
                            storage.SetFilter(i, itemId);
                            applied++;
                        }
                    }
                    configBase = FilteredConfigBase;
                    if (logBudget > 0)
                    {
                        logBudget--;
                        Plugin.Log.LogInfo("[DroneMining] Ctrl+V 粘贴到 2714：过滤模式，写入过滤 " + applied + " 格，设置块基址=" + configBase);
                    }
                }
                storage.NotifyStorageChange();

                int fighterCount = GetFighterCount(factory, objectId);
                int blockLen = 7 + (fighterCount > 0 ? fighterCount : 12);
                if (p.Length > configBase)
                {
                    if (baseComp.pcId > 0 && baseComp.pcId < factory.powerSystem.consumerPool.Length)
                    {
                        factory.powerSystem.consumerPool[baseComp.pcId].workEnergyPerTick = p[configBase];
                    }
                    if (p.Length > configBase + 1)
                    {
                        baseComp.autoPickEnabled = p[configBase + 1] == 1;
                    }
                    if (baseComp.combatModule != null)
                    {
                        if (p.Length > configBase + 2)
                        {
                            baseComp.combatModule.autoReplenishFleet = p[configBase + 2] == 1;
                        }
                        if (p.Length > configBase + 3)
                        {
                            baseComp.combatModule.moduleEnabled = p[configBase + 3] == 1;
                        }
                        // 无人机采矿基站：战斗模块必须运行时禁用（设计口径，保留组件）
                        baseComp.combatModule.moduleEnabled = false;
                    }
                    if (baseComp.constructionModule != null)
                    {
                        if (p.Length > configBase + 4)
                        {
                            baseComp.constructionModule.autoReconstruct = p[configBase + 4] == 1;
                        }
                        if (p.Length > configBase + 5)
                        {
                            baseComp.constructionModule.droneEnabled = p[configBase + 5] == 1;
                        }
                        if (p.Length > configBase + 6)
                        {
                            baseComp.constructionModule.ChangeDronesPriority(factory, p[configBase + 6]);
                        }
                    }
                    if (baseComp.combatModule != null && baseComp.combatModule.moduleFleets != null
                        && baseComp.combatModule.moduleFleets.Length > 0 && baseComp.combatModule.moduleFleets[0].fighters != null)
                    {
                        ModuleFighter[] fighters = baseComp.combatModule.moduleFleets[0].fighters;
                        for (int k = 0; k < fighters.Length; k++)
                        {
                            if (fighters[k].count == 0)
                            {
                                int idx = configBase + 7 + k;
                                if (idx < p.Length)
                                {
                                    fighters[k].itemId = p[idx];
                                }
                            }
                        }
                    }
                }
                if (logBudget > 0)
                {
                    logBudget--;
                    Plugin.Log.LogInfo(string.Format(
                        "[DroneMining] Ctrl+V 粘贴完成（接管原版）：eid={0} storage={1} 格 type={2} bans={3} 设置块基址={4}",
                        objectId, storage.size, storage.type, storage.bans, configBase));
                }
                __result = true; // 原版返回 true 表示粘贴成功（调用方据此计数/提示）
                return false; // 跳过原版（其对 200 格会越界）
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] Ctrl+V 粘贴修复异常（回退原版，可能触发越界）：" + e.Message);
                return true;
            }
        }

        private static bool IsOurBattleBase(PlanetFactory factory, int entityId)
        {
            if (factory == null || factory.entityPool == null || entityId <= 0 || entityId >= factory.entityPool.Length)
            {
                return false;
            }
            EntityData entity = factory.entityPool[entityId];
            return entity.id == entityId
                   && entity.protoId == (short)DroneMiningBaseConsts.ItemId
                   && entity.battleBaseId != 0;
        }

        private static int GetFighterCount(PlanetFactory factory, int entityId)
        {
            try
            {
                EntityData entity = factory.entityPool[entityId];
                if (entity.battleBaseId <= 0 || factory.defenseSystem == null
                    || factory.defenseSystem.battleBases.buffer == null
                    || entity.battleBaseId >= factory.defenseSystem.battleBases.buffer.Length)
                {
                    return 0;
                }
                BattleBaseComponent baseComp = factory.defenseSystem.battleBases.buffer[entity.battleBaseId];
                if (baseComp == null || baseComp.combatModule == null || baseComp.combatModule.moduleFleets == null
                    || baseComp.combatModule.moduleFleets.Length == 0 || baseComp.combatModule.moduleFleets[0].fighters == null)
                {
                    return 0;
                }
                return baseComp.combatModule.moduleFleets[0].fighters.Length;
            }
            catch
            {
                return 0;
            }
        }
    }
}
