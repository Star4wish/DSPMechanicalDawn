using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.LegacyCleanup
{
    /// <summary>
    /// 〔0.4.0〕旧档清理：破碎机 2701 / 焦炉 2702 / 电解槽 2703 / 单晶炉 2704 四座自建建筑已删除。
    ///
    /// 用户明确选择：**旧存档里已建好的实体直接删除，不返还物品**。
    ///
    /// 为什么这四座建筑的 ItemProto/模型仍然注册（见 Data/GeneratedItems.ItemDef.LegacyShell）：
    ///   旧存档的 `factory.entityPool[i].protoId` / `prebuildPool[i].protoId` 存的是建筑 ID（short）。
    ///   如果 LDB 里查不到对应 ItemProto，读档/建模阶段就可能报错或错位（那时还没走到本清理补丁）。
    ///   所以 4 个 ItemProto 保留为「旧档兼容壳」：BuildIndex=0（引擎建造菜单 StaticLoad 只收 BuildIndex&gt;0
    ///   的物品，见 UIBuildingGrid.StaticLoad）、四条建造配方 46180–46183 已删除，玩家无法再新建。
    ///
    /// 本特性的三个补丁点（都幂等、都不会误删其它 protoId）：
    ///   1. `PlanetFactory.Import(int, GameData, Stream, BinaryReader)` Postfix
    ///      —— 读档时每个星球工厂导入完成、子系统（cargoTraffic/factorySystem/powerSystem…）都已就绪，
    ///      此时立刻删掉 4 种 protoId 的 entity 与 prebuild。这样**没被访问过的星球也不会在存档里残留**。
    ///   2. `PlanetData.NotifyFactoryLoaded()` Postfix
    ///      —— 工厂首次加载完成后再扫一遍兜底（Lead 指定的时机），正常情况第 1 步已经清空、这里是空操作。
    ///      与 Features/Relic 的同名 Postfix 共存（Harmony 支持同方法多个 Postfix）。
    ///   3. `PlanetFactory.AddPrebuildDataWithComponents(PrebuildData)` Prefix
    ///      —— 禁止再新建（旧蓝图粘贴 / 调试 spawn / 其它 MOD 重建）；旧档导入走 `PlanetFactory.Import`
    ///      的裸数据通道，不经过这个方法，所以不影响读档。
    ///
    /// 删除方式统一用引擎自带的 `PlanetFactory.RemoveEntityWithComponents(id, returnItems:false)`
    /// 与 `RemovePrebuildWithComponents(id)`：它们会断开分拣器/传送带连接、移除装配器/电力等组件、
    /// 释放模型与碰撞体并把槽位回收，等价于「玩家手动拆除但不返还物品」。
    /// </summary>
    internal static class LegacyCleanupFeature
    {
        private const string Tag = "[旧档清理]";

        /// <summary>0.4.0 删除的四座自建建筑文档 ID。</summary>
        private static readonly int[] LegacyProtoIds = new int[] { 2701, 2702, 2703, 2704 };

        private static readonly HashSet<int> LegacyProtoSet = new HashSet<int>(LegacyProtoIds);

        private static bool installed;
        private static int totalEntityRemoved;
        private static int totalPrebuildRemoved;
        private static int totalFailures;
        private static int blockedBuilds;

        internal static void Install(Harmony harmony)
        {
            if (installed)
            {
                return;
            }
            installed = true;

            PatchFactoryImport(harmony);
            PatchNotifyFactoryLoaded(harmony);
            PatchPrebuildCreation(harmony);

            Plugin.Log.LogInfo(string.Format(
                "{0} 特性已安装：旧档里 2701 破碎机 / 2702 焦炉 / 2703 电解槽 / 2704 单晶炉 的实体与预建造，"
                + "在工厂导入完成 / 星球工厂加载完成时删除（不返还物品）；ItemProto 保留为兼容壳（BuildIndex=0），并禁止再新建。",
                Tag));
        }

        // ---------- 1. 读档：每个星球工厂导入完成即清理 ----------

        private static void PatchFactoryImport(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(
                    typeof(PlanetFactory),
                    "Import",
                    new Type[] { typeof(int), typeof(GameData), typeof(Stream), typeof(BinaryReader) });
                if (target == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 PlanetFactory.Import(int, GameData, Stream, BinaryReader)，读档整档清理补丁未安装。");
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(
                    typeof(LegacyCleanupFeature).GetMethod(nameof(FactoryImportPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Plugin.Log.LogInfo(Tag + " 补丁已装：PlanetFactory.Import Postfix（读档时逐星球清理 2701–2704）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 安装 PlanetFactory.Import 补丁失败（已隔离）：" + ex);
            }
        }

        private static void FactoryImportPostfix(PlanetFactory __instance)
        {
            try
            {
                CleanupFactory(__instance, "工厂导入");
            }
            catch (Exception ex)
            {
                // 清理失败绝不能让读档失败。
                Plugin.Log.LogError(Tag + " 工厂导入后清理失败（已隔离，游戏继续）：" + ex);
            }
        }

        // ---------- 2. 工厂首次加载完成：兜底再扫一遍（Lead 指定时机） ----------

        private static void PatchNotifyFactoryLoaded(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(PlanetData), "NotifyFactoryLoaded", new Type[0]);
                if (target == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 PlanetData.NotifyFactoryLoaded()，加载完成兜底补丁未安装。");
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(
                    typeof(LegacyCleanupFeature).GetMethod(nameof(NotifyFactoryLoadedPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Plugin.Log.LogInfo(Tag + " 补丁已装：PlanetData.NotifyFactoryLoaded Postfix（加载完成兜底清理）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 安装 NotifyFactoryLoaded 补丁失败（已隔离）：" + ex);
            }
        }

        private static void NotifyFactoryLoadedPostfix(PlanetData __instance)
        {
            try
            {
                if (__instance == null || __instance.factory == null)
                {
                    return;
                }
                CleanupFactory(__instance.factory, "工厂加载完成");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 工厂加载完成后清理失败（已隔离，游戏继续）：" + ex);
            }
        }

        // ---------- 3. 禁止再新建（蓝图粘贴 / 调试 spawn / 其它 MOD） ----------

        private static void PatchPrebuildCreation(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(
                    typeof(PlanetFactory),
                    "AddPrebuildDataWithComponents",
                    new Type[] { typeof(PrebuildData) });
                if (target == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 PlanetFactory.AddPrebuildDataWithComponents(PrebuildData)，防重建补丁未安装。");
                    return;
                }
                harmony.Patch(target, prefix: new HarmonyMethod(
                    typeof(LegacyCleanupFeature).GetMethod(nameof(AddPrebuildDataWithComponentsPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
                Plugin.Log.LogInfo(Tag + " 补丁已装：PlanetFactory.AddPrebuildDataWithComponents Prefix（禁止再新建 2701–2704）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 安装防重建补丁失败（已隔离）：" + ex);
            }
        }

        /// <summary>
        /// 返回 true = 放行原方法；拦截时写 __result = 0（原方法语义：0 表示预建造失败），调用方只会「放不下」。
        /// </summary>
        private static bool AddPrebuildDataWithComponentsPrefix(PrebuildData prebuild, ref int __result)
        {
            try
            {
                if (LegacyProtoSet.Contains((int)prebuild.protoId))
                {
                    __result = 0;
                    blockedBuilds++;
                    if (blockedBuilds == 1 || blockedBuilds == 10 || blockedBuilds % 100 == 0)
                    {
                        Plugin.Log.LogWarning(string.Format(
                            "{0} 拦截新建已删除建筑 protoId={1}（第 {2} 次；这些建筑 0.4.0 起不可新建，旧档实体由清理补丁删除）。",
                            Tag, prebuild.protoId, blockedBuilds));
                    }
                    return false;
                }
            }
            catch (Exception ex)
            {
                // 判断失败时放行原逻辑，绝不阻断正常建造。
                Plugin.Log.LogWarning(Tag + " 判断 prebuild 是否为已删除建筑时失败（放行）：" + ex.Message);
            }
            return true;
        }

        // ---------- 公共清理实现 ----------

        private static void CleanupFactory(PlanetFactory factory, string when)
        {
            if (factory == null)
            {
                return;
            }
            PlanetData planet = factory.planet;

            List<int> entityIds = new List<int>();
            if (factory.entityPool != null)
            {
                int n = Math.Min(factory.entityCursor, factory.entityPool.Length);
                for (int i = 1; i < n; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id != 0 && LegacyProtoSet.Contains((int)e.protoId))
                    {
                        entityIds.Add(e.id);
                    }
                }
            }

            List<int> prebuildIds = new List<int>();
            if (factory.prebuildPool != null)
            {
                int n = Math.Min(factory.prebuildCursor, factory.prebuildPool.Length);
                for (int i = 1; i < n; i++)
                {
                    PrebuildData p = factory.prebuildPool[i];
                    if (p.id != 0 && LegacyProtoSet.Contains((int)p.protoId))
                    {
                        prebuildIds.Add(p.id);
                    }
                }
            }

            if (entityIds.Count == 0 && prebuildIds.Count == 0)
            {
                return; // 幂等：已经清理过（或本档没有这四座建筑），保持安静不刷日志。
            }

            bool wasLoaded = planet != null && planet.factoryLoaded;
            if (planet != null)
            {
                // 与 Features/Relic 同口径：删除时临时置 false，跳过显示端刷新（非活跃星球可能没有 factoryModel）。
                planet.factoryLoaded = false;
            }

            int okEntity = 0;
            int okPrebuild = 0;
            int failed = 0;
            try
            {
                for (int i = 0; i < entityIds.Count; i++)
                {
                    try
                    {
                        factory.RemoveEntityWithComponents(entityIds[i], false);
                        okEntity++;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        Plugin.Log.LogWarning(string.Format(
                            "{0} 删除旧实体 entityId={1}（protoId 见扫描）失败：{2}", Tag, entityIds[i], ex.Message));
                    }
                }
                for (int i = 0; i < prebuildIds.Count; i++)
                {
                    try
                    {
                        factory.RemovePrebuildWithComponents(prebuildIds[i]);
                        okPrebuild++;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        Plugin.Log.LogWarning(string.Format(
                            "{0} 删除旧预建造 prebuildId={1} 失败：{2}", Tag, prebuildIds[i], ex.Message));
                    }
                }
            }
            finally
            {
                if (planet != null)
                {
                    planet.factoryLoaded = wasLoaded;
                }
            }

            // 活跃星球：删除的是用电建筑，刷新电力消费者列表/图标，避免 UI 残留。
            if (okEntity > 0 && wasLoaded && planet != null && planet.factoryModel != null)
            {
                try
                {
                    planet.factoryModel.RefreshPowerConsumers();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(Tag + " 清理后刷新电力消费者失败（不影响功能）：" + ex.Message);
                }
            }

            totalEntityRemoved += okEntity;
            totalPrebuildRemoved += okPrebuild;
            totalFailures += failed;

            string planetName = "未知星球";
            if (planet != null)
            {
                try
                {
                    planetName = planet.displayName + "(id=" + planet.id + ")";
                }
                catch
                {
                }
            }
            Plugin.Log.LogInfo(string.Format(
                "{0} {1}：星球 {2} 删除 2701–2704 旧实体 {3} 个 / 旧预建造 {4} 个（不返还物品，失败 {5}）；本进程累计 {6} 实体 + {7} 预建造。",
                Tag, when, planetName, okEntity, okPrebuild, failed,
                totalEntityRemoved, totalPrebuildRemoved));

            if (failed > 0)
            {
                Plugin.Log.LogWarning(string.Format(
                    "{0} 有 {1} 个对象删除失败（本进程累计失败 {2}）；保存后可能仍有残留，请把日志发回排查。",
                    Tag, failed, totalFailures));
            }
        }
    }
}
