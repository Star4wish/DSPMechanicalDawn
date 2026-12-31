using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 〔0.8.6〕质量驱动器投递：
    /// - **不再生成任何货物实体 / TrashObject / 抛物线包裹**；
    /// - 同星球投递：由调用方立即 AddItem（瞬时到达），发射端只播放一次原版炮口动画；
    /// - 跨星球投递：按目标星球与驱动星球的中心距换算 AU，**10 秒 / AU** 后入库；
    /// - 到达时目标塔拒收则把货物退回驱动器货舱，绝不静默丢失。
    /// </summary>
    internal static class MassDriverFlight
    {
        /// <summary>1 AU 对应的游戏世界单位（GameFull.cs orbitRadius * 40000）。</summary>
        private const double MetersPerAU = 40000.0;

        /// <summary>跨星球飞行时间：10 秒 / AU（可在配置里调整，默认 10）。</summary>
        internal static float SecondsPerAU = 10f;

        private sealed class Delivery
        {
            public int ItemId;
            public int Count;
            public int Inc;
            public int StationId;
            public int TargetPlanetId;
            public int DriverPlanetId;
            public int EntityId;
            public long DeliverAtTick;
            public double DistanceAU;
        }

        private static readonly List<Delivery> Pending = new List<Delivery>(8);
        private static ConfigEntry<float> _secondsPerAU;
        private static int _warned;

        internal static void Init()
        {
            try
            {
                ConfigFile cfg = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (cfg != null)
                {
                    _secondsPerAU = cfg.Bind("Features", "MassDriverInterplanetarySecondsPerAU", 10f,
                        "跨星球货物投递时间（秒 / AU）。默认 10；同星球始终瞬时到达。");
                    SecondsPerAU = Mathf.Clamp(_secondsPerAU.Value, 0.1f, 120f);
                }
                Plugin.Log.LogInfo("[MassDriver] 投递：同星球瞬时到达；跨星球 " + SecondsPerAU
                    + " 秒/AU；不生成货物实体。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 投递配置读取失败（按默认 10 秒/AU）：" + ex.Message);
            }
        }

        /// <summary>
        /// 跨星球投递才返回 true（货物已从货舱扣除、预约到达 tick）；
        /// 同星球返回 false，调用方立即 AddItem。
        /// </summary>
        internal static bool TryDeliver(PlanetFactory factory, DriverState st, StationComponent target, int count, int targetPlanetId = 0)
        {
            if (factory == null || factory.planet == null || st == null || target == null
                || st.CargoItemId <= 0 || count <= 0)
            {
                return false;
            }
            int targetPid = targetPlanetId > 0
                ? targetPlanetId
                : MassDriverCore.ResolveStationPlanetId(target,
                    st.TargetPlanetId > 0 ? st.TargetPlanetId : factory.planet.id);
            if (targetPid <= 0)
            {
                return false;
            }
            // 星球内投递：瞬时到达，由调用方 AddItem；不排跨星球队列。
            if (targetPid == factory.planet.id)
            {
                return false;
            }
            if (GameMain.data == null || GameMain.data.galaxy == null)
            {
                return false;
            }
            PlanetData targetPlanet;
            try
            {
                targetPlanet = GameMain.data.galaxy.PlanetById(targetPid);
            }
            catch
            {
                targetPlanet = null;
            }
            if (targetPlanet == null)
            {
                return false;
            }
            double distanceAU = DistanceAU(factory.planet.uPosition, targetPlanet.uPosition);
            long ticks = Math.Max(1L, (long)Math.Round(distanceAU * SecondsPerAU * 60.0));
            Pending.Add(new Delivery
            {
                ItemId = st.CargoItemId,
                Count = count,
                Inc = st.CargoInc,
                StationId = target.id,
                TargetPlanetId = targetPid,
                DriverPlanetId = factory.planet.id,
                EntityId = st.EntityId,
                DeliverAtTick = MassDriverCore.CurrentTick + ticks,
                DistanceAU = distanceAU,
            });
            Plugin.Log.LogInfo(string.Format(
                "[MassDriver] entity={0} 跨星球投递排队：{1} x{2} → 塔 station {3}@planet {4}，距离 {5:0.###} AU，预计 {6:0.0} 秒后到达（{7:0.#} 秒/AU）",
                st.EntityId, MassDriverConsts.ItemName(st.CargoItemId), count, target.id, targetPid,
                distanceAU, ticks / 60.0, SecondsPerAU));
            return true;
        }

        /// <summary>每逻辑帧检查跨星球预约；到点入库，失败退回驱动器货舱。</summary>
        internal static void Tick()
        {
            if (Pending.Count == 0)
            {
                return;
            }
            long now = MassDriverCore.CurrentTick;
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                Delivery d = Pending[i];
                if (d == null)
                {
                    Pending.RemoveAt(i);
                    continue;
                }
                if (now < d.DeliverAtTick)
                {
                    continue;
                }
                Pending.RemoveAt(i);
                Complete(d);
            }
        }

        private static void Complete(Delivery d)
        {
            StationComponent station = MassDriverCore.FindStationById(d.TargetPlanetId, d.StationId);
            int added = 0;
            if (station != null && station.id == d.StationId && MassDriverCore.ResolveStationPlanetId(station, d.TargetPlanetId) == d.TargetPlanetId)
            {
                try
                {
                    added = station.AddItem(d.ItemId, d.Count, d.Inc);
                }
                catch (Exception ex)
                {
                    WarnOnce("[MassDriver] 跨星球到货 AddItem 异常：" + ex.Message);
                }
            }
            if (added <= 0)
            {
                bool restored = MassDriverCore.RestoreFlightCargo(d.DriverPlanetId, d.EntityId,
                    d.ItemId, d.Count, d.Inc);
                Plugin.Log.LogWarning("[MassDriver] entity=" + d.EntityId + " 跨星球货物到货但目标塔不可收（"
                    + MassDriverConsts.ItemName(d.ItemId) + " x" + d.Count
                    + (restored ? "，已退回货舱）" : "，无法退回，请检查驱动器状态）"));
                return;
            }
            if (added < d.Count)
            {
                MassDriverCore.RestoreFlightCargo(d.DriverPlanetId, d.EntityId,
                    d.ItemId, d.Count - added, d.Inc);
                Plugin.Log.LogWarning("[MassDriver] entity=" + d.EntityId + " 跨星球货物部分入库："
                    + added + "/" + d.Count + "，剩余已退回货舱");
            }
            Plugin.Log.LogInfo("[MassDriver] entity=" + d.EntityId + " 跨星球投递到达入库："
                + MassDriverConsts.ItemName(d.ItemId) + " x" + added + " → 塔 station " + d.StationId
                + "（距离 " + d.DistanceAU.ToString("0.###") + " AU）");
            try
            {
                if (GameMain.data != null && GameMain.data.galacticTransport != null)
                {
                    GameMain.data.galacticTransport.RefreshTraffic();
                }
            }
            catch
            {
            }
        }

        private static double DistanceAU(VectorLF3 a, VectorLF3 b)
        {
            double dx = a.x - b.x;
            double dy = a.y - b.y;
            double dz = a.z - b.z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz) / MetersPerAU;
        }

        private static StationComponent FindStation(int stationId)
        {
            try
            {
                if (stationId <= 0 || GameMain.data == null || GameMain.data.factories == null)
                {
                    return null;
                }
                PlanetFactory[] factories = GameMain.data.factories;
                int count = Math.Min(GameMain.data.factoryCount, factories.Length);
                for (int f = 0; f < count; f++)
                {
                    PlanetFactory pf = factories[f];
                    if (pf == null || pf.transport == null || pf.transport.stationPool == null)
                    {
                        continue;
                    }
                    StationComponent[] pool = pf.transport.stationPool;
                    int cursor = Math.Min(pf.transport.stationCursor, pool.Length);
                    for (int i = 1; i < cursor; i++)
                    {
                        StationComponent s = pool[i];
                        if (s != null && s.id == stationId)
                        {
                            return s;
                        }
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static void WarnOnce(string message)
        {
            if (_warned++ < 3)
            {
                Plugin.Log.LogWarning(message);
            }
        }
    }
}
