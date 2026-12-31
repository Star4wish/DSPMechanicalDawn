using System;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕2715 弹射器组件的帧级守卫 + 炮口姿态/蓄能动画。
    ///
    /// 为什么要守卫：2715 复用原版电磁轨道弹射器 2311 的**同一个模型/prefabDesc**（模型 72），
    /// 实体放置时 PlanetFactory 会自动创建 `EjectorComponent`，原版 FactorySystem 每帧驱动它。
    /// 如果不拦截：读档残留的 bulletCount/autoOrbit 会真的把太阳帆打出去、`consumeRegister[1501]` 会涨，
    /// 建筑就变成了"会射帆的弹射器"。
    ///
    /// 做法（与 2706 的 MassDriverEjectorGuard 同款，但判据必须是 **protoId**，不能用 modelIndex——
    /// 共享模型后 entity.modelIndex 与 2311 同为 72，按 modelIndex 会误伤原版弹射器）：
    ///   · 每帧清 bulletCount/bulletInc/orbitId/runtimeOrbitId/findingOrbitId/autoOrbit
    ///     → `runtimeOrbitId == 0` 分支让 InternalUpdate 直接 return，不可能 AddBullet / 扣帆；
    ///   · `direction/time` 由我们接管：蓄能中给 (1, progress×chargeSpend) 播充能动画；其余时刻清零；
    ///   · `localDir` 在有目标时指向"45° 仰角 + 目标方位"的炮口姿态（纯视觉，不参与任何计算）；
    ///   · `fired` 不碰：弹射瞬间由 SlingshotVoyage 置 true，借原版开火动画，约 11 s 后原版自行清零。
    /// </summary>
    internal static class SlingshotEjectorGuard
    {
        internal static void Attach(Harmony harmony)
        {
            try
            {
                SlingshotPatches.Patch(harmony, typeof(EjectorComponent), "InternalUpdate", null,
                    new HarmonyMethod(typeof(SlingshotEjectorGuard).GetMethod(
                        nameof(InternalUpdatePrefix), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)),
                    new HarmonyMethod(typeof(SlingshotEjectorGuard).GetMethod(
                        nameof(InternalUpdatePostfix), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)),
                    "27xx EjectorComponent.InternalUpdate.Prefix+Postfix");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 挂载 EjectorComponent 守卫失败（发射行为降级）：" + ex);
            }
        }

        private static void InternalUpdatePrefix(EjectorComponent __instance)
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                // 先整体拷一份快照再读字段（避免 Harmony 分析器把参数读当成写）
                EjectorComponent snap = __instance;
                int id = snap.id;
                int entityId = snap.entityId;
                int planetId = snap.planetId;
                if (id <= 0 || entityId <= 0)
                {
                    return;
                }
                if (!SlingshotBuildingCore.IsSlingshotEjector(planetId, entityId))
                {
                    // 尚未登记（例如玩家从未打开过 UI，但用分拣器往 2715 里塞了太阳帆）：
                    // 必须先按 protoId 确认是本 MOD 建筑，再懒注册，否则原版会把帆打出去。
                    PlanetFactory probe = SlingshotBuildingCore.FindFactory(planetId);
                    if (probe == null || probe.entityPool == null
                        || entityId >= probe.entityCursor || entityId >= probe.entityPool.Length)
                    {
                        return;
                    }
                    if (probe.entityPool[entityId].id != entityId
                        || probe.entityPool[entityId].protoId != (short)SlingshotConsts.ItemId)
                    {
                        return;
                    }
                    if (SlingshotBuildingCore.TryRegister(probe, entityId) == null)
                    {
                        return;
                    }
                }
                PlanetFactory factory = SlingshotBuildingCore.FindFactory(planetId);
                if (factory == null || factory.factorySystem == null || factory.factorySystem.ejectorPool == null)
                {
                    return;
                }
                EjectorComponent[] pool = factory.factorySystem.ejectorPool;
                if (id >= pool.Length || pool[id].id != id)
                {
                    return;
                }
                ref EjectorComponent ej = ref pool[id];
                // ---- 永不发射太阳帆：清零一切会让原版进入"找轨道 / AddBullet"的字段
                if (ej.bulletCount != 0)
                {
                    ej.bulletCount = 0;
                }
                if (ej.bulletInc != 0)
                {
                    ej.bulletInc = 0;
                }
                if (ej.orbitId != 0 || ej.runtimeOrbitId != 0 || ej.findingOrbitId != 0 || ej.autoOrbit)
                {
                    ej.orbitId = 0;
                    ej.runtimeOrbitId = 0;
                    ej.findingOrbitId = 0;
                    ej.autoOrbit = false;
                }
                // ---- 炮口姿态 + 蓄能动画
                SlingshotBuildingState st;
                bool charging = SlingshotBuildingCore.TryGetState(factory, entityId, out st)
                    && st != null
                    && SlingshotVoyage.IsCharging
                    && SlingshotVoyage.SourcePlanetId == planetId
                    && SlingshotVoyage.SourceEntityId == entityId;
                if (charging && ej.chargeSpend > 0)
                {
                    long elapsed = SlingshotBuildingCore.CurrentTick - SlingshotVoyage.PhaseStartTick;
                    long ticks = SlingshotVoyage.ChargeTicksTotal;
                    double progress = ticks > 0 ? (double)elapsed / ticks : 1.0;
                    if (progress < 0.0)
                    {
                        progress = 0.0;
                    }
                    if (progress > 1.0)
                    {
                        progress = 1.0;
                    }
                    int time = (int)Math.Round(progress * ej.chargeSpend);
                    if (time < 0)
                    {
                        time = 0;
                    }
                    if (time > ej.chargeSpend)
                    {
                        time = ej.chargeSpend;
                    }
                    ej.direction = 1;
                    ej.time = time;
                }
                else if (ej.direction != 0 || ej.time != 0)
                {
                    ej.direction = 0;
                    ej.time = 0;
                }
                // ---- 炮口朝向：目标存在时指向"45° 仰角 + 目标方位"（纯视觉）
                if (st != null && st.TargetPlanetId > 0)
                {
                    Vector3 aimDir;
                    if (TryGetAimLocalDir(factory, st, out aimDir))
                    {
                        ej.localDir = aimDir;
                    }
                }
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "EjectorGuard", ex);
            }
        }

        /// <summary>
        /// 选定目标行星后，原版 EjectorComponent 仍会把“未指定轨道”的白色闪烁齿轮（signType=5）
        /// 写回实体指示器。这里只在 2715 已锁定目标时清掉 5，未选目标时保留齿轮作为提示；
        /// 电力不足等其它状态图标不受影响。
        /// </summary>
        private static void InternalUpdatePostfix(EjectorComponent __instance)
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                EjectorComponent snap = __instance;
                int entityId = snap.entityId;
                int planetId = snap.planetId;
                if (entityId <= 0 || !SlingshotBuildingCore.IsSlingshotEjector(planetId, entityId))
                {
                    return;
                }
                PlanetFactory factory = SlingshotBuildingCore.FindFactory(planetId);
                if (factory == null || factory.entitySignPool == null
                    || entityId >= factory.entitySignPool.Length || entityId >= factory.entityCursor)
                {
                    return;
                }
                SlingshotBuildingState st;
                if (!SlingshotBuildingCore.TryGetState(factory, entityId, out st)
                    || st == null || st.TargetPlanetId <= 0)
                {
                    return;
                }
                if (factory.entitySignPool[entityId].signType == 5u)
                {
                    factory.entitySignPool[entityId].signType = 0u;
                }
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "EjectorGuard.Postfix", ex);
            }
        }

        /// <summary>
        /// 炮口本地朝向：45° 仰角 + 目标行星方位（建筑本地 Y = 地表法线，与 2311 一致）。
        /// 目标可在同星系或其它恒星系，方向投影到当地切平面后取方位角（同星系近距同样适用）。
        /// </summary>
        private static bool TryGetAimLocalDir(PlanetFactory factory, SlingshotBuildingState st, out Vector3 localDir)
        {
            localDir = Vector3.forward;
            try
            {
                if (factory == null || factory.planet == null || factory.entityPool == null
                    || st == null || st.EntityId <= 0 || st.EntityId >= factory.entityCursor)
                {
                    return false;
                }
                PlanetData target = SlingshotBuildingCore.PlanetById(st.TargetPlanetId);
                if (target == null)
                {
                    return false;
                }
                Vector3 entPos = factory.entityPool[st.EntityId].pos;
                Vector3 radial = entPos.normalized;
                VectorLF3 rel = target.uPosition - factory.planet.uPosition;
                VectorLF3 local = Maths.QInvRotateLF(factory.planet.runtimeRotation, rel);
                Vector3 toTarget = new Vector3((float)local.x, (float)local.y, (float)local.z);
                Vector3 tangent = toTarget - radial * Vector3.Dot(toTarget, radial);
                if (tangent.sqrMagnitude < 1e-6f || radial.sqrMagnitude < 1e-6f)
                {
                    return false;
                }
                tangent = tangent.normalized;
                const float elevation = 0.70710678f; // sin45° = cos45°
                Vector3 worldAim = radial * elevation + tangent * elevation;
                localDir = Quaternion.Inverse(factory.entityPool[st.EntityId].rot) * worldAim.normalized;
                return localDir.sqrMagnitude > 1e-6f;
            }
            catch
            {
                return false;
            }
        }
    }
}
