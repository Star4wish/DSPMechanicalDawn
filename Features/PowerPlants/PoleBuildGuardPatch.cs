using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.PowerPlants
{
    /// <summary>
    /// 2711 建造限制：只能在南北极点格点上建、每极点最多 1 座。
    /// 拦截点选 CheckBuildConditions（返回 bool 且写 bp.condition）：
    ///   BuildTool_Click.CheckBuildConditions  —— 手持建筑放置 / 系列放置
    ///   BuildTool_BlueprintPaste.CheckBuildConditions —— 蓝图粘贴（由返回值 gate CreatePrebuilds）
    /// 返回 false 时上层不会 CreatePrebuilds，因此不消耗物品，可回滚。
    /// 文案通过 BuildPreview.conditionText 的 getter 补丁只对我们这一种建筑覆盖。
    /// </summary>
    internal static class PoleBuildGuardPatch
    {
        internal static bool Enabled;
        internal static float CosThreshold = 0.9993908f; // cos(2°)

        internal static void Apply(Harmony harmony)
        {
            Enabled = PowerPlantsFeature.PoleBuildGuard;
            try
            {
                float deg = Plugin.Instance.Config.Bind("Features", "PowerPlants.PoleMaxLatitudeDeg", 2.0f,
                    "2711 离极点的最大纬度偏差（度）。默认 2°，对应 |dir.y| >= 0.99939。").Value;
                if (deg < 0.1f) deg = 0.1f;
                if (deg > 30f) deg = 30f;
                CosThreshold = Mathf.Cos(deg * Mathf.Deg2Rad);
                Plugin.Log.LogInfo(string.Format(
                    "[PowerPlants] 极点判定阈值 |dir.y| >= {0:F6}（{1:F2}°）", CosThreshold, deg));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[PowerPlants] 读取极点阈值配置失败，用默认 2°：" + ex);
                CosThreshold = 0.9993908f;
            }

            if (!Enabled)
            {
                Plugin.Log.LogInfo("[PowerPlants] PoleBuildGuard=false，跳过极点建造补丁。");
                return;
            }

            MethodInfo clickCond = AccessTools.Method(typeof(BuildTool_Click), "CheckBuildConditions");
            MethodInfo bpCond = AccessTools.Method(typeof(BuildTool_BlueprintPaste), "CheckBuildConditions");
            MethodInfo textGetter = AccessTools.PropertyGetter(typeof(BuildPreview), "conditionText");

            if (clickCond == null || bpCond == null || textGetter == null)
            {
                Plugin.Log.LogError(string.Format(
                    "[PowerPlants] 极点补丁目标缺失：Click={0} BlueprintPaste={1} conditionText={2}",
                    clickCond != null, bpCond != null, textGetter != null));
                return;
            }

            harmony.Patch(clickCond,
                null, new HarmonyMethod(AccessTools.Method(typeof(ClickConditionsPostfix), "Postfix")));
            harmony.Patch(bpCond,
                null, new HarmonyMethod(AccessTools.Method(typeof(BlueprintConditionsPostfix), "Postfix")));
            harmony.Patch(textGetter,
                null, new HarmonyMethod(AccessTools.Method(typeof(ConditionTextPostfix), "Postfix")));

            Plugin.Log.LogInfo("[PowerPlants] 已挂载 2711 极点建造拦截（Click / BlueprintPaste / conditionText）。");
        }

        private static void PostfixClick(BuildTool_Click tool, ref bool result)
        {
            if (!Enabled || tool == null)
            {
                return;
            }
            if (PoleRules.EvaluateBatch(tool.buildPreviews, tool.factory))
            {
                result = false;
            }
        }

        private static void PostfixBlueprint(BuildTool_BlueprintPaste tool, ref bool result)
        {
            if (!Enabled || tool == null)
            {
                return;
            }
            if (PoleRules.EvaluateBatch(tool.bpPool, tool.bpCursor, tool.factory))
            {
                result = false;
            }
        }

        private static void PostfixConditionText(BuildPreview preview, ref string result)
        {
            if (!Enabled || preview == null || !PoleRules.IsOurLight(preview))
            {
                return;
            }
            switch (preview.condition)
            {
                case EBuildCondition.BuildInEquator:
                    result = "黎明之光只能建造在南北极点格点上";
                    break;
                case EBuildCondition.ExceededMaximum:
                    result = "该极点已建有黎明之光（每个极点限 1 座）";
                    break;
            }
        }

        // 这三个类只是 Postfix 的宿主；补丁在 Apply() 里显式安装，
        // 不加 [HarmonyPatch] 特性，避免被 Plugin.cs 的 PatchAll(Assembly) 重复打一次。
        private static class ClickConditionsPostfix
        {
            private static void Postfix(BuildTool_Click __instance, ref bool __result)
            {
                try
                {
                    PostfixClick(__instance, ref __result);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] Click.CheckBuildConditions 后处理异常：" + ex);
                }
            }
        }

        private static class BlueprintConditionsPostfix
        {
            private static void Postfix(BuildTool_BlueprintPaste __instance, ref bool __result)
            {
                try
                {
                    PostfixBlueprint(__instance, ref __result);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] BlueprintPaste.CheckBuildConditions 后处理异常：" + ex);
                }
            }
        }

        private static class ConditionTextPostfix
        {
            private static void Postfix(BuildPreview __instance, ref string __result)
            {
                try
                {
                    PostfixConditionText(__instance, ref __result);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] conditionText 后处理异常：" + ex);
                }
            }
        }
    }

    /// <summary>极点判定与批量预检（只读 entityPool，不改游戏状态）。</summary>
    internal static class PoleRules
    {
        internal static bool IsOurLight(BuildPreview bp)
        {
            if (bp == null)
            {
                return false;
            }
            if (bp.desc != null && bp.desc.modelIndex == PowerPlantIds.ModelLight)
            {
                return true;
            }
            return bp.item != null && bp.item.ID == PowerPlantIds.ItemLight;
        }

        /// <summary>1 = 北极，-1 = 南极，0 = 不在极点格点。</summary>
        internal static int PoleOf(Vector3 lpos)
        {
            float m = lpos.magnitude;
            if (m < 1e-3f)
            {
                return 0;
            }
            float y = lpos.y / m;
            if (y >= PoleBuildGuardPatch.CosThreshold)
            {
                return 1;
            }
            if (y <= -PoleBuildGuardPatch.CosThreshold)
            {
                return -1;
            }
            return 0;
        }

        internal static void CountExisting(PlanetFactory factory, out bool north, out bool south)
        {
            north = false;
            south = false;
            if (factory == null || factory.entityPool == null)
            {
                return;
            }
            EntityData[] pool = factory.entityPool;
            int cursor = factory.entityCursor;
            if (cursor > pool.Length)
            {
                cursor = pool.Length;
            }
            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i)
                {
                    continue;
                }
                if (pool[i].protoId != PowerPlantIds.ItemLight
                    && pool[i].modelIndex != PowerPlantIds.ModelLight)
                {
                    continue;
                }
                int pole = PoleOf(pool[i].pos);
                if (pole > 0)
                {
                    north = true;
                }
                else if (pole < 0)
                {
                    south = true;
                }
                if (north && south)
                {
                    return;
                }
            }
        }

        internal static bool EvaluateBatch(List<BuildPreview> previews, PlanetFactory factory)
        {
            if (previews == null || previews.Count == 0)
            {
                return false;
            }
            return EvaluateBatch(previews, previews.Count, factory);
        }

        internal static bool EvaluateBatch(BuildPreview[] pool, int count, PlanetFactory factory)
        {
            if (pool == null || count <= 0)
            {
                return false;
            }
            if (count > pool.Length)
            {
                count = pool.Length;
            }
            return EvaluateBatch((IList<BuildPreview>)pool, count, factory);
        }

        private static bool EvaluateBatch(IList<BuildPreview> previews, int count, PlanetFactory factory)
        {
            // 先便宜地判断这批预览里到底有没有 2711；没有就完全不动（避免每帧扫实体池）。
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                BuildPreview p = previews[i];
                if (p != null && p.condition == EBuildCondition.Ok && IsOurLight(p))
                {
                    any = true;
                    break;
                }
            }
            if (!any)
            {
                return false;
            }

            bool northTaken;
            bool southTaken;
            CountExisting(factory, out northTaken, out southTaken);

            bool blocked = false;
            for (int i = 0; i < count; i++)
            {
                BuildPreview bp = previews[i];
                if (bp == null || bp.condition != EBuildCondition.Ok || !IsOurLight(bp))
                {
                    continue;
                }

                int pole = PoleOf(bp.lpos);
                if (pole == 0)
                {
                    bp.condition = EBuildCondition.BuildInEquator;
                    blocked = true;
                    continue;
                }

                bool taken = pole > 0 ? northTaken : southTaken;
                if (taken)
                {
                    bp.condition = EBuildCondition.ExceededMaximum;
                    blocked = true;
                    continue;
                }

                if (pole > 0)
                {
                    northTaken = true;
                }
                else
                {
                    southTaken = true;
                }
            }
            return blocked;
        }
    }
}
