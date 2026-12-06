using System;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 〔0.6.0 · #1〕2706 弹射器组件的**帧级守卫**：在原版 `EjectorComponent.InternalUpdate`
    /// 之前把质量驱动器的弹射器强制置于「永不发射太阳帆」的状态。
    ///
    /// 为什么需要：用户看到「一次发射喷 300 道太阳帆蓝光」。写入存档的 ejector 里可能带着
    /// `bulletCount = 货舱数量（例如 300）` 与 `autoOrbit = true`；读档后的第一帧里
    /// 原版会在我们零化之前先跑，`autoOrbit` 分支会自己找轨道并把这 300 张帆全部打出去。
    /// 0.5.x 的 `ej.fired = true`（借用原版炮口动画）也会播帆发射视觉。
    ///
    /// 现在改为：只要这台 ejector 属于我们登记过的 2706，就在每帧更新前清零
    /// bulletCount / orbit / autoOrbit / fired / direction / time —— 原版在 `runtimeOrbitId == 0`
    /// 的分支直接 return（`_ref/EjectorComponent.cs.txt` L314-342），**不可能**再 AddBullet、
    /// 也不会再播太阳帆动画。抛射动画由 `MassDriverFlight` 的货物包裹负责（每批 1 次）。
    /// </summary>
    internal static class MassDriverEjectorGuard
    {
        [HarmonyPatch(typeof(EjectorComponent), "InternalUpdate")]
        internal static class InternalUpdateGuard
        {
            [HarmonyPrefix]
            private static void Prefix(EjectorComponent __instance)
            {
                try
                {
                    // 先整体拷一份快照再读字段（避免 Harmony 分析器把参数读当成写）
                    EjectorComponent snap = __instance;
                    int id = snap.id;
                    int entityId = snap.entityId;
                    int planetId = snap.planetId;
                    if (!MassDriverConfig.Enabled || id <= 0 || entityId <= 0)
                    {
                        return;
                    }
                    if (!MassDriverCore.IsDriverEjector(planetId, entityId))
                    {
                        return;
                    }
                    PlanetFactory factory = FindFactory(planetId);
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
                    DriverState st;
                    if (MassDriverCore.TryGetState(factory, entityId, out st) && st != null)
                    {
                        Vector3 aimDir;
                        if (MassDriverCore.TryGetAimLocalDir(factory, st, out aimDir))
                        {
                            ej.localDir = aimDir;
                        }
                    }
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
                    if (ej.direction != 0 || ej.time != 0)
                    {
                        ej.direction = 0;
                        ej.time = 0;
                    }
                    // fired 交给原版 EjectorComponent：默认动画 11 秒后自行清零；
                    // 不再用 AnimationUntilTick 延长/清除，也不会在动画期间逐帧重播。
                }
                catch (Exception ex)
                {
                    MassDriverCore.LogErrorThrottled(MassDriverCore.CurrentTick, "EjectorGuard", ex);
                }
            }

            private static PlanetFactory FindFactory(int planetId)
            {
                GameData data = GameMain.data;
                if (data == null || data.factories == null || planetId <= 0)
                {
                    return null;
                }
                int count = data.factoryCount;
                for (int i = 0; i < count && i < data.factories.Length; i++)
                {
                    PlanetFactory f = data.factories[i];
                    if (f != null && f.planet != null && f.planet.id == planetId)
                    {
                        return f;
                    }
                }
                return null;
            }
        }
    }
}

