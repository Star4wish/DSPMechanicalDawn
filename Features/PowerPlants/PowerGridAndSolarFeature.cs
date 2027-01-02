using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DSPMechDawn.Features.Worldgen;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.PowerPlants
{
    /// <summary>
    /// 〔#6/#13/#14〕电力连接上限放宽、黎明之光全球电网、卫星配电站范围翻倍与太阳能板赤道 4 等分定点重做：
    ///   - #6: 2711 黎明之光开启 isPowerNode，connectDistance=420m，coverRadius=420m，覆盖全星且抑制刺眼巨型蓝球渲染；
    ///   - #13: 2212 卫星配电站 connectDistance ×2，coverRadius ×2（同步旧档已有节点）；
    ///   - #14: 2205 太阳能板 36MW（600_000/tick）、配方 67 成本 ×10、isPowerNode + connectDistance=295m（相邻 90° 互连 282.84m < 295m < 400m）、
    ///          coverRadius=12m，且只能在赤道 4 个等分定点（±X, ±Z）建造（每点限 1 座，全星最多 4 座）；
    ///   - 共享 Transpiler: 将 BuildTool_Click / BuildTool_BlueprintPaste 的 4900f（70m²）预览连接上限抬高到 200000f（~447m²）。
    /// </summary>
    internal static class PowerGridAndSolarFeature
    {
        private const string Tag = "[PowerGrid]";

        internal const int ItemSolar = 2205;
        internal const int ItemSatellite = 2212;
        internal const int ItemWindTurbine = 2203;
        internal const int RecipeSolar = 67;

        internal const float LightConnectDist = 420f;
        internal const float LightCoverRadius = 420f;

        internal const long SolarGenPerTick = 600_000L; // 36 MW
        internal const float SolarConnectDist = 295f;
        internal const float SolarCoverRadius = 12f;

        private const float MaxSolarAngleDeg = 2.5f;
        private const float SolarSlotTakenDeg = 5.0f;
        private static readonly float SolarAngleCos = Mathf.Cos(MaxSolarAngleDeg * Mathf.Deg2Rad);
        private static readonly float SolarTakenCos = Mathf.Cos(SolarSlotTakenDeg * Mathf.Deg2Rad);

        private static readonly Vector3[] EquatorDirs = new Vector3[]
        {
            new Vector3(1f, 0f, 0f),
            new Vector3(-1f, 0f, 0f),
            new Vector3(0f, 0f, 1f),
            new Vector3(0f, 0f, -1f),
        };

        private static bool _appliedProto;
        private static bool _solarRecipeScaled;
        private static float _satTargetConnect;
        private static float _satTargetCover;
        private static long _windTargetGenPerTick;
        private static int _solarSnapLogCount;
        private static int _solarSnapWarnCount;

        private const int NeverMarkedFrame = -100000;
        private static int _notEqPointFrame = NeverMarkedFrame;
        private static int _eqPointTakenFrame = NeverMarkedFrame;

        internal static string TextNotEquatorPoint =>
            UiText.T("太阳能板只能建造在赤道 4 个等分定点上",
                "Solar Panels can only be built at the 4 evenly spaced equatorial anchor points");

        internal static string TextEquatorPointTaken =>
            UiText.T("该赤道定点已建有太阳能板（每星球赤道 4 等分各限 1 座）",
                "This equatorial anchor already has a Solar Panel (max 1 per anchor, 4 per planet)");

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            // 1) 放宽 4900f（70m²）电力连接预览上限
            TryPatchConnLimit(harmony, typeof(BuildTool_Click), "CheckBuildConditions", "BuildTool_Click.CheckBuildConditions");
            TryPatchConnLimit(harmony, typeof(BuildTool_BlueprintPaste), "CheckBuildConditions", "BuildTool_BlueprintPaste.CheckBuildConditions");

            // 2) 抑制 2711 的 420m 巨型蓝色覆盖球渲染
            TryPatchPostfix(harmony, typeof(PowerSystemRenderer), "RefreshPowerCover", nameof(RefreshPowerCoverPostfix));

            // 3) 旧档加载工厂时校准 2711 / 2212 / 2205 实体参数
            TryPatchPostfix(harmony, typeof(PlanetData), "NotifyFactoryLoaded", nameof(NotifyFactoryLoadedPostfix));

            // 4) 太阳能板赤道 4 等分定点吸附与建造拦截
            TryPatchPostfix(harmony, typeof(BuildTool_Click), "UpdateRaycast", nameof(SolarSnapPostfix));
            TryPatchPostfix(harmony, typeof(BuildTool_Click), "CheckBuildConditions", nameof(SolarClickGuardPostfix));
            TryPatchPostfix(harmony, typeof(BuildTool_BlueprintPaste), "CheckBuildConditions", nameof(SolarBpGuardPostfix));
            TryPatchPostfix(harmony, typeof(BuildTool_BlueprintPaste), "CheckBuildConditionsPrestage", nameof(SolarBpPrestageGuardPostfix));

            try
            {
                MethodInfo getter = AccessTools.PropertyGetter(typeof(BuildPreview), "conditionText");
                if (getter != null)
                {
                    harmony.Patch(getter, postfix: new HarmonyMethod(
                        typeof(PowerGridAndSolarFeature).GetMethod(nameof(ConditionTextPostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 挂载 BuildPreview.conditionText 失败：" + ex.Message);
            }
            TryPatchPrefix(harmony, typeof(BuildPreview), "GetConditionText", nameof(StaticConditionTextPrefix));

            Plugin.Log.LogInfo(Tag + " 电力与太阳能改造补丁安装完成（#6 全球电网 / #13 卫星×2 / #14 太阳能 36MW 赤道 4 定点）。");
        }

        internal static void OnLoadingFinished()
        {
            if (_appliedProto)
            {
                return;
            }
            _appliedProto = true;
            ApplyDawnlightGlobalGrid();
            ApplySatelliteDoubled();
            ApplyWindTurbineBoost();
            ApplySolarOverhaul();
        }

        private static void ApplyDawnlightGlobalGrid()
        {
            try
            {
                ItemProto light = LDB.items != null ? LDB.items.Select(PowerPlantIds.ItemLight) : null;
                if (light == null || light.prefabDesc == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 2711 黎明之光，跳过全球电网原型配置。");
                    return;
                }
                int modelId = light.ModelIndex;
                Action<PrefabDesc> mutate = d =>
                {
                    d.isPowerNode = true;
                    d.powerConnectDistance = LightConnectDist;
                    d.powerCoverRadius = LightCoverRadius;
                    if (d.powerPoint.sqrMagnitude < 0.01f)
                    {
                        d.powerPoint = new Vector3(0f, 12f, 0f);
                    }
                };
                ApplyToPrefabAndModel(light, modelId, mutate);
                Plugin.Log.LogInfo(string.Format(
                    "{0} 2711 黎明之光全球电网已配置：model={1}, isPowerNode=true, conn={2}m, cover={3}m",
                    Tag, modelId, LightConnectDist, LightCoverRadius));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 配置 2711 全球电网失败：" + ex);
            }
        }

        private static void ApplySatelliteDoubled()
        {
            try
            {
                ItemProto sat = LDB.items != null ? LDB.items.Select(ItemSatellite) : null;
                if (sat == null || sat.prefabDesc == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 2212 卫星配电站，跳过翻倍配置。");
                    return;
                }
                if (_satTargetConnect <= 0f)
                {
                    _satTargetConnect = sat.prefabDesc.powerConnectDistance * 2f;
                    _satTargetCover = sat.prefabDesc.powerCoverRadius * 2f;
                }
                float conn = _satTargetConnect;
                float cover = _satTargetCover;
                ApplyToPrefabAndModel(sat, sat.ModelIndex, d =>
                {
                    d.powerConnectDistance = conn;
                    d.powerCoverRadius = cover;
                });
                Plugin.Log.LogInfo(string.Format(
                    "{0} 2212 卫星配电站范围已翻倍：conn={1:0.##}m, cover={2:0.##}m",
                    Tag, conn, cover));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 配置 2212 卫星配电站失败：" + ex);
            }
        }

        private static void ApplyWindTurbineBoost()
        {
            try
            {
                ItemProto wind = LDB.items != null ? LDB.items.Select(ItemWindTurbine) : null;
                if (wind == null || wind.prefabDesc == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 2203 风力涡轮机，跳过发电量 +50% 配置。");
                    return;
                }
                if (_windTargetGenPerTick <= 0L)
                {
                    _windTargetGenPerTick = (long)Math.Round(wind.prefabDesc.genEnergyPerTick * 1.5);
                }
                long target = _windTargetGenPerTick;
                ApplyToPrefabAndModel(wind, wind.ModelIndex, d =>
                {
                    d.genEnergyPerTick = target;
                });
                Plugin.Log.LogInfo(string.Format(
                    "{0} 2203 风力涡轮机发电量已提升 50%：genEnergyPerTick={1} ({2:0.#} kW)",
                    Tag, target, target * 60.0 / 1e3));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 配置 2203 风力涡轮机失败：" + ex);
            }
        }

        private static void ApplySolarOverhaul()
        {
            try
            {
                ItemProto solar = LDB.items != null ? LDB.items.Select(ItemSolar) : null;
                if (solar == null || solar.prefabDesc == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 2205 太阳能板，跳过改造配置。");
                    return;
                }
                ApplyToPrefabAndModel(solar, solar.ModelIndex, d =>
                {
                    d.isPowerGen = true;
                    d.genEnergyPerTick = SolarGenPerTick;
                    d.isPowerNode = true;
                    d.powerConnectDistance = SolarConnectDist;
                    d.powerCoverRadius = SolarCoverRadius;
                    d.allowBuildInWater = true;
                    d.needBuildInWaterTech = false;
                    d.waterTypes = OceanThemesFeature.MergeWaterTypes(d.waterTypes, OceanThemesFeature.AllOceanWaterTypes);
                    if (d.powerPoint.sqrMagnitude < 0.01f)
                    {
                        d.powerPoint = new Vector3(0f, 2f, 0f);
                    }
                });
                if (!_solarRecipeScaled && LDB.recipes != null)
                {
                    RecipeProto r = LDB.recipes.Select(RecipeSolar);
                    if (r != null && r.ItemCounts != null)
                    {
                        for (int i = 0; i < r.ItemCounts.Length; i++)
                        {
                            r.ItemCounts[i] *= 10;
                        }
                        _solarRecipeScaled = true;
                        Plugin.Log.LogInfo(Tag + " 配方 67（太阳能板）制造成本已提高至 10×：[" + string.Join(",", r.ItemCounts) + "]");
                    }
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 2205 太阳能板改造完成：gen={1} (36 MW), isPowerNode=true, conn={2}m, cover={3}m, allowBuildInWater=true, 赤道 4 等分定点建造",
                    Tag, SolarGenPerTick, SolarConnectDist, SolarCoverRadius));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 配置 2205 太阳能板失败：" + ex);
            }
        }

        private static void ApplyToPrefabAndModel(ItemProto item, int modelId, Action<PrefabDesc> mutate)
        {
            if (item != null && item.prefabDesc != null)
            {
                mutate(item.prefabDesc);
            }
            ModelProto model = LDB.models != null && modelId > 0 ? LDB.models.Select(modelId) : null;
            if (model != null && model.prefabDesc != null && !ReferenceEquals(model.prefabDesc, item != null ? item.prefabDesc : null))
            {
                mutate(model.prefabDesc);
            }
            if (PlanetFactory.PrefabDescByModelIndex != null
                && modelId > 0 && modelId < PlanetFactory.PrefabDescByModelIndex.Length)
            {
                PrefabDesc indexed = PlanetFactory.PrefabDescByModelIndex[modelId];
                if (indexed != null
                    && !ReferenceEquals(indexed, item != null ? item.prefabDesc : null)
                    && !ReferenceEquals(indexed, model != null ? model.prefabDesc : null))
                {
                    mutate(indexed);
                }
            }
        }

        // ------------------------------------------------------------------ 4900f 距离上限 Transpiler

        private static void TryPatchConnLimit(Harmony harmony, Type targetType, string methodName, string label)
        {
            try
            {
                MethodInfo target = AccessTools.Method(targetType, methodName);
                if (target == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 " + label + "，跳过 4900f 距离上限放宽。");
                    return;
                }
                MethodInfo transpiler = AccessTools.Method(typeof(PowerGridAndSolarFeature), nameof(RaiseConnLimitTranspiler));
                harmony.Patch(target, transpiler: new HarmonyMethod(transpiler));
                Plugin.Log.LogInfo(Tag + " 已挂载 " + label + " 4900f→200000f Transpiler。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 挂载 " + label + " 距离上限 Transpiler 失败：" + ex.Message);
            }
        }

        private static IEnumerable<CodeInstruction> RaiseConnLimitTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            int count = 0;
            foreach (CodeInstruction ci in instructions)
            {
                if (ci.opcode == OpCodes.Ldc_R4 && ci.operand is float f && Math.Abs(f - 4900f) < 0.01f)
                {
                    ci.operand = 200000f;
                    count++;
                }
                yield return ci;
            }
            if (count > 0)
            {
                Plugin.Log.LogInfo(Tag + " Transpiler 已放宽 4900f 电力连接上限 " + count + " 处 → 200000f。");
            }
        }

        // ------------------------------------------------------------------ 抑制 2711 巨型蓝球渲染

        private static void RefreshPowerCoverPostfix(PowerSystemRenderer __instance)
        {
            try
            {
                if (__instance == null || __instance.coverArr == null || __instance.coverBuffer == null)
                {
                    return;
                }
                PowerDiskRD[] arr = __instance.coverArr;
                bool changed = false;
                for (int i = 0; i < arr.Length; i++)
                {
                    if (arr[i].r >= 299f)
                    {
                        arr[i].r = 0f;
                        changed = true;
                    }
                }
                if (changed)
                {
                    __instance.coverBuffer.SetData(arr);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(Tag + " 抑制 2711 覆盖圈渲染异常：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 旧档实体校准

        private static void NotifyFactoryLoadedPostfix(PlanetData __instance)
        {
            try
            {
                PlanetFactory factory = __instance != null ? __instance.factory : null;
                if (factory == null || factory.entityPool == null || factory.powerSystem == null)
                {
                    return;
                }
                PowerSystem ps = factory.powerSystem;
                int cursor = Math.Min(factory.entityCursor, factory.entityPool.Length);
                int fixedLight = 0, fixedSat = 0, fixedSolar = 0, fixedWind = 0;
                for (int e = 1; e < cursor; e++)
                {
                    ref EntityData ent = ref factory.entityPool[e];
                    if (ent.id != e) continue;
                    int pid = ent.protoId;
                    if (pid == PowerPlantIds.ItemLight)
                    {
                        if (EnsureNode(ps, ref ent, LightConnectDist, LightCoverRadius)) fixedLight++;
                    }
                    else if (pid == ItemSatellite && _satTargetConnect > 0f)
                    {
                        if (ent.powerNodeId > 0 && ps.nodePool != null && ent.powerNodeId < ps.nodeCursor)
                        {
                            ref PowerNodeComponent node = ref ps.nodePool[ent.powerNodeId];
                            if (node.id == ent.powerNodeId
                                && (Mathf.Abs(node.connectDistance - _satTargetConnect) > 0.1f
                                    || Mathf.Abs(node.coverRadius - _satTargetCover) > 0.1f))
                            {
                                node.connectDistance = _satTargetConnect;
                                node.coverRadius = _satTargetCover;
                                fixedSat++;
                            }
                        }
                    }
                    else if (pid == ItemWindTurbine && _windTargetGenPerTick > 0L)
                    {
                        if (ent.powerGenId > 0 && ps.genPool != null && ent.powerGenId < ps.genCursor)
                        {
                            ref PowerGeneratorComponent gen = ref ps.genPool[ent.powerGenId];
                            if (gen.id == ent.powerGenId && gen.genEnergyPerTick != _windTargetGenPerTick)
                            {
                                gen.genEnergyPerTick = _windTargetGenPerTick;
                                fixedWind++;
                            }
                        }
                    }
                    else if (pid == ItemSolar)
                    {
                        bool any = false;
                        if (ent.powerGenId > 0 && ps.genPool != null && ent.powerGenId < ps.genCursor)
                        {
                            ref PowerGeneratorComponent gen = ref ps.genPool[ent.powerGenId];
                            if (gen.id == ent.powerGenId && gen.genEnergyPerTick != SolarGenPerTick)
                            {
                                gen.genEnergyPerTick = SolarGenPerTick;
                                any = true;
                            }
                        }
                        if (EnsureNode(ps, ref ent, SolarConnectDist, SolarCoverRadius)) any = true;
                        if (any) fixedSolar++;
                    }
                }
                if (fixedLight > 0 || fixedSat > 0 || fixedSolar > 0 || fixedWind > 0)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 旧档工厂 {1} 校准完成：2711={2}, 2212={3}, 2205={4}, 2203={5}",
                        Tag, __instance.displayName, fixedLight, fixedSat, fixedSolar, fixedWind));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " NotifyFactoryLoaded 校准异常（已隔离）：" + ex.Message);
            }
        }

        private static bool EnsureNode(PowerSystem ps, ref EntityData ent, float conn, float cover)
        {
            if (ps == null || ps.nodePool == null) return false;
            if (ent.powerNodeId <= 0 || ent.powerNodeId >= ps.nodeCursor || ps.nodePool[ent.powerNodeId].id != ent.powerNodeId)
            {
                int nodeId = ps.NewNodeComponent(ent.id, conn, cover);
                if (nodeId > 0)
                {
                    ent.powerNodeId = nodeId;
                    return true;
                }
                return false;
            }
            ref PowerNodeComponent node = ref ps.nodePool[ent.powerNodeId];
            if (Mathf.Abs(node.connectDistance - conn) > 0.1f || Mathf.Abs(node.coverRadius - cover) > 0.1f)
            {
                node.connectDistance = conn;
                node.coverRadius = cover;
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ 太阳能板赤道 4 等分定点吸附与拦截

        private static int FindNearestEquatorSlot(Vector3 pos, out Vector3 unitDir)
        {
            Vector3 n = pos.normalized;
            int best = 0;
            float bestDot = float.NegativeInfinity;
            for (int i = 0; i < EquatorDirs.Length; i++)
            {
                float d = Vector3.Dot(n, EquatorDirs[i]);
                if (d > bestDot)
                {
                    bestDot = d;
                    best = i;
                }
            }
            unitDir = EquatorDirs[best];
            return best;
        }

        private static bool IsOnEquatorAnchor(Vector3 pos, out int slotIndex)
        {
            slotIndex = -1;
            if (pos.sqrMagnitude < 0.01f) return false;
            Vector3 n = pos.normalized;
            for (int i = 0; i < EquatorDirs.Length; i++)
            {
                if (Vector3.Dot(n, EquatorDirs[i]) >= SolarAngleCos)
                {
                    slotIndex = i;
                    return true;
                }
            }
            return false;
        }

        private static void SolarSnapPostfix(BuildTool_Click __instance)
        {
            try
            {
                if (__instance == null || __instance.handItem == null || __instance.handItem.ID != ItemSolar)
                {
                    return;
                }
                PlayerAction_Build build = __instance.actionBuild;
                if (build == null || build.planetAux == null)
                {
                    return;
                }
                Vector3 snapped = __instance.castGroundPosSnapped;
                if (snapped.sqrMagnitude < 0.01f)
                {
                    return;
                }
                float radius = snapped.magnitude;
                Vector3 dir;
                int slot = FindNearestEquatorSlot(snapped, out dir);
                Vector3 target = dir * radius;
                Vector3 onGrid = build.planetAux.Snap(target, __instance.castTerrain);
                if (onGrid.sqrMagnitude < 0.01f)
                {
                    onGrid = target;
                }
                if (_solarSnapLogCount < 5)
                {
                    _solarSnapLogCount++;
                    Plugin.Log.LogInfo(string.Format("{0} 2205 太阳能板预览吸附赤道定点 #{1}：{2}", Tag, slot, onGrid));
                }
                __instance.castGroundPos = target;
                __instance.castGroundPosSnapped = onGrid;
                __instance.cursorTarget = onGrid;
                if (__instance.controller != null)
                {
                    __instance.controller.cmd.test = onGrid;
                    __instance.controller.cmd.target = onGrid;
                }
            }
            catch (Exception ex)
            {
                if (_solarSnapWarnCount++ < 3)
                {
                    Plugin.Log.LogWarning(Tag + " 2205 赤道吸附异常（已隔离）：" + ex.Message);
                }
            }
        }

        private static bool IsSlotOccupied(PlanetFactory factory, int slotIndex, HashSet<int> batchSlots)
        {
            if (batchSlots != null && batchSlots.Contains(slotIndex)) return true;
            if (factory == null) return false;
            Vector3 dir = EquatorDirs[slotIndex];
            if (factory.entityPool != null)
            {
                int n = Math.Min(factory.entityCursor, factory.entityPool.Length);
                for (int e = 1; e < n; e++)
                {
                    if (factory.entityPool[e].id == e && factory.entityPool[e].protoId == ItemSolar)
                    {
                        Vector3 p = factory.entityPool[e].pos;
                        if (p.sqrMagnitude > 0.01f && Vector3.Dot(p.normalized, dir) >= SolarTakenCos)
                        {
                            return true;
                        }
                    }
                }
            }
            if (factory.prebuildPool != null)
            {
                int n = Math.Min(factory.prebuildCursor, factory.prebuildPool.Length);
                for (int b = 1; b < n; b++)
                {
                    if (factory.prebuildPool[b].id == b && factory.prebuildPool[b].protoId == ItemSolar)
                    {
                        Vector3 p = factory.prebuildPool[b].pos;
                        if (p.sqrMagnitude > 0.01f && Vector3.Dot(p.normalized, dir) >= SolarTakenCos)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool EvaluateSolarBatch(IList<BuildPreview> previews, int count, PlanetFactory factory, BuildTool_BlueprintPaste reporter)
        {
            if (previews == null || count <= 0) return false;
            bool blocked = false;
            HashSet<int> batchSlots = null;
            for (int i = 0; i < count && i < previews.Count; i++)
            {
                BuildPreview bp = previews[i];
                if (bp == null || bp.item == null || bp.item.ID != ItemSolar) continue;
                int slot;
                if (!IsOnEquatorAnchor(bp.lpos, out slot))
                {
                    bp.condition = EBuildCondition.BuildInEquator;
                    _notEqPointFrame = Time.frameCount;
                    if (reporter != null) reporter.AddErrorMessage(EBuildCondition.BuildInEquator, bp);
                    blocked = true;
                    continue;
                }
                if (batchSlots == null) batchSlots = new HashSet<int>();
                if (IsSlotOccupied(factory, slot, batchSlots))
                {
                    bp.condition = EBuildCondition.ExceededMaximum;
                    _eqPointTakenFrame = Time.frameCount;
                    if (reporter != null) reporter.AddErrorMessage(EBuildCondition.ExceededMaximum, bp);
                    blocked = true;
                    continue;
                }
                batchSlots.Add(slot);
            }
            return blocked;
        }

        private static void SolarClickGuardPostfix(BuildTool_Click __instance, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance.buildPreviews == null) return;
                if (EvaluateSolarBatch(__instance.buildPreviews, __instance.buildPreviews.Count, __instance.factory, null))
                {
                    __result = false;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 2205 手持建造拦截异常：" + ex.Message);
            }
        }

        private static void SolarBpGuardPostfix(BuildTool_BlueprintPaste __instance, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance.bpPool == null) return;
                if (EvaluateSolarBatch(__instance.bpPool, __instance.bpCursor, __instance.factory, __instance))
                {
                    __result = false;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 2205 蓝图粘贴拦截异常：" + ex.Message);
            }
        }

        private static void SolarBpPrestageGuardPostfix(BuildTool_BlueprintPaste __instance, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance.bpPool == null) return;
                if (EvaluateSolarBatch(__instance.bpPool, __instance.bpCursor, __instance.factory, __instance))
                {
                    __result = false;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 2205 蓝图预检拦截异常：" + ex.Message);
            }
        }

        private static void ConditionTextPostfix(BuildPreview __instance, ref string __result)
        {
            try
            {
                if (__instance == null || __instance.item == null || __instance.item.ID != ItemSolar) return;
                if (__instance.condition == EBuildCondition.BuildInEquator)
                {
                    __result = TextNotEquatorPoint;
                    _notEqPointFrame = Time.frameCount;
                }
                else if (__instance.condition == EBuildCondition.ExceededMaximum)
                {
                    __result = TextEquatorPointTaken;
                    _eqPointTakenFrame = Time.frameCount;
                }
            }
            catch
            {
            }
        }

        private static bool StaticConditionTextPrefix(EBuildCondition __0, ref string __result)
        {
            try
            {
                int frame = Time.frameCount;
                if (__0 == EBuildCondition.BuildInEquator && frame - _notEqPointFrame >= 0 && frame - _notEqPointFrame <= 1)
                {
                    __result = TextNotEquatorPoint;
                    return false;
                }
                if (__0 == EBuildCondition.ExceededMaximum && frame - _eqPointTakenFrame >= 0 && frame - _eqPointTakenFrame <= 1)
                {
                    __result = TextEquatorPointTaken;
                    return false;
                }
            }
            catch
            {
            }
            return true;
        }

        // ------------------------------------------------------------------ 挂载辅助

        private static void TryPatchPrefix(Harmony harmony, Type type, string method, string hostName)
        {
            try
            {
                MethodInfo t = AccessTools.Method(type, method);
                MethodInfo h = AccessTools.Method(typeof(PowerGridAndSolarFeature), hostName);
                if (t != null && h != null) harmony.Patch(t, prefix: new HarmonyMethod(h));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 挂载 " + type.Name + "." + method + " Prefix 失败：" + ex.Message);
            }
        }

        private static void TryPatchPostfix(Harmony harmony, Type type, string method, string hostName)
        {
            try
            {
                MethodInfo t = AccessTools.Method(type, method);
                MethodInfo h = AccessTools.Method(typeof(PowerGridAndSolarFeature), hostName);
                if (t != null && h != null) harmony.Patch(t, postfix: new HarmonyMethod(h));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 挂载 " + type.Name + "." + method + " Postfix 失败：" + ex.Message);
            }
        }
    }
}
