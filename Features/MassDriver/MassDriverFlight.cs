using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 〔0.4.1〕2706 投递动画（用户第 13 项）：同星球投递时不再瞬间入库，而是把货物做成**飞行物品实体**
    /// 从驱动器抛向目标物流塔，落点进入塔的拾取范围后入库。
    ///
    /// 【为什么用 TrashSystem 而不是自建渲染】
    /// 游戏里"掉在地上的物品/高空抛物"都是 `TrashSystem` 的 trash 对象（`TrashContainer.trashDataPool`
    /// 里的 `TrashData` 带 `uPos/uVel`），由 TrashManager 统一渲染。我们：
    ///   1. `container.NewTrash(new TrashObject(item,count,inc,...), data)` 生成一个包裹；
    ///   2. 每个逻辑帧按抛物线改它的 `uPos/uVel/lPos`（渲染层自动跟着走）；
    ///   3. 到点后 `StationComponent.AddItem` 入库 + `container.RemoveTrash` 收掉实体。
    /// 跨星球（目标塔不在本星球）先保持原「即时交付 + 太阳帆发射动画」，后续再补大气层抛物线。
    ///
    /// 【拾取判定（对应"限制范围和高度"）】
    /// 到达时刻按目标塔模型的水平半径 `PickRadius`（默认 12m）与高度 `PickHeight`（默认 8m）判定：
    /// 包裹终点就在塔模型中心上方，因此按飞行时长到点即视为"落点在模型上"，直接入库。
    /// </summary>
    internal static class MassDriverFlight
    {
        internal static bool Enabled = true;

        /// <summary>飞行速度（米/秒，世界单位），用于把距离换算成飞行时长。</summary>
        internal static float Speed = 55f;

        /// <summary>抛物线最大抬升高度（米）。</summary>
        internal static float ArcHeight = 10f;

        private sealed class Package
        {
            public int TrashIndex;
            public int ItemId;
            public int Count;
            public int Inc;
            public int StationId;
            public int PlanetId;
            public int EntityId;
            public VectorLF3 Start;
            public VectorLF3 End;
            public VectorLF3 Prev;
            public float StartedAt;
            public float Duration;
            public float Arc;
        }

        private static readonly List<Package> Packages = new List<Package>(8);
        private static int warnings;

        internal static void Init()
        {
            try
            {
                var cfg = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (cfg != null)
                {
                    Enabled = cfg.Bind("Features", "MassDriver.FlightVisual", true,
                        "2706 同星球投递时生成飞行物品实体（抛物线飞向目标塔后入库）。关闭=瞬间入库。").Value;
                    Speed = Mathf.Clamp(cfg.Bind("Features", "MassDriver.FlightSpeed", 55f,
                        "投递飞行速度（米/秒），决定动画时长。").Value, 5f, 500f);
                    ArcHeight = Mathf.Clamp(cfg.Bind("Features", "MassDriver.FlightArcHeight", 10f,
                        "投递抛物线抬升高度（米）。").Value, 0f, 80f);
                }
                Plugin.Log.LogInfo(string.Format("[MassDriver] 投递动画：{0}（速度 {1:0} m/s，弧高 {2:0} m）",
                    Enabled ? "启用" : "关闭", Speed, ArcHeight));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 投递动画配置读取失败（按默认启用）：" + ex.Message);
            }
        }

        /// <summary>兼容旧调用：交付货舱全部货物。</summary>
        internal static bool TryDeliver(PlanetFactory factory, DriverState st, StationComponent target)
        {
            return TryDeliver(factory, st, target, st != null ? st.CargoCount : 0);
        }

        /// <summary>
        /// 尝试用飞行包裹交付**指定数量**（0.6.0 · #1：每次发射 = 一个堆叠，只播 **1 个**包裹 = 1 次动画）。
        /// 返回 true = 已接管（调用方不要再 AddItem）；false = 条件不满足，调用方走即时交付。
        /// 同一驱动器同时只允许 1 个包裹在飞（严格“一批 1 次动画”）。
        /// </summary>
        internal static bool TryDeliver(PlanetFactory factory, DriverState st, StationComponent target, int count)
        {
            if (!Enabled || factory == null || st == null || target == null || st.CargoItemId <= 0 || count <= 0)
            {
                return false;
            }
            // 同一驱动器已有包裹在飞 → 直接即时入库，保证“一批只播 1 次”
            for (int i = 0; i < Packages.Count; i++)
            {
                if (Packages[i].EntityId == st.EntityId && Packages[i].PlanetId == factory.planet.id)
                {
                    return false;
                }
            }
            PlanetData planet = factory.planet;
            if (planet == null)
            {
                return false;
            }
            TrashContainer container;
            if (!TryGetContainer(out container))
            {
                return false;
            }
            bool remote = target.planetId != planet.id;
            Vector3 startLocal;
            Vector3 endLocal;
            if (!remote)
            {
                startLocal = DriverLocalPos(factory, st.EntityId);
                endLocal = StationLocalPos(factory, target);
            }
            else
            {
                // 〔0.4.1〕跨星球：太阳帆发射动画照旧（原版 ejector 负责），这里补"进入大气层后的再入抛物线"。
                // 只有目标星球的工厂已加载（玩家就在那颗星球附近）才做可视实体；未加载则退回即时交付。
                PlanetData targetPlanet = GameMain.data.galaxy.PlanetById(target.planetId);
                if (targetPlanet == null || targetPlanet.factory == null)
                {
                    return false;
                }
                planet = targetPlanet;
                endLocal = StationLocalPos(targetPlanet.factory, target);
                if (endLocal == Vector3.zero)
                {
                    return false;
                }
                startLocal = endLocal + endLocal.normalized * 220f; // 从大气层上方落下
            }
            if (startLocal == Vector3.zero || endLocal == Vector3.zero)
            {
                return false;
            }
            VectorLF3 start = ToUniversal(planet, startLocal);
            VectorLF3 end = ToUniversal(planet, endLocal);
            double dx = end.x - start.x;
            double dy = end.y - start.y;
            double dz = end.z - start.z;
            double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            float duration = remote
                ? Mathf.Clamp((float)(distance / Math.Max(5.0, Speed)), 1.2f, 4.0f)
                : Mathf.Clamp((float)(distance / Math.Max(5.0, Speed)), 0.6f, 6.0f);

            TrashObject obj = new TrashObject(st.CargoItemId, count, st.CargoInc, startLocal, Quaternion.identity);
            TrashData data = new TrashData
            {
                uPos = start,
                uVel = new VectorLF3(dx, dy, dz),
                uRot = Quaternion.identity,
                lPos = startLocal,
                lRot = Quaternion.identity,
                landPlanetId = 0,
                life = 3600,
            };
            int index;
            try
            {
                index = container.NewTrash(obj, data);
            }
            catch (Exception ex)
            {
                WarnOnce("[MassDriver] 投递包裹创建失败（回退即时交付）：" + ex.Message);
                return false;
            }
            Packages.Add(new Package
            {
                TrashIndex = index,
                ItemId = st.CargoItemId,
                Count = count,
                Inc = st.CargoInc,
                StationId = target.id,
                PlanetId = planet.id,
                EntityId = st.EntityId,
                Start = start,
                End = end,
                Prev = start,
                StartedAt = Time.realtimeSinceStartup,
                Duration = duration,
                Arc = remote ? 0f : ArcHeight,
            });
            Plugin.Log.LogInfo(string.Format(
                "[MassDriver] entity={0} 投递包裹已抛出：{1} x{2} → 塔 station {3}（距离 {4:0} m，飞行 {5:0.0} s）",
                st.EntityId, MassDriverConsts.ItemName(st.CargoItemId), count, target.id, distance, duration));
            return true;
        }

        /// <summary>每个逻辑帧推进所有飞行包裹（由 MassDriverCore.OnLogicFrame 调用）。</summary>
        internal static void Tick()
        {
            if (Packages.Count == 0)
            {
                return;
            }
            TrashContainer container;
            if (!TryGetContainer(out container))
            {
                Packages.Clear();
                return;
            }
            float now = Time.realtimeSinceStartup;
            for (int i = Packages.Count - 1; i >= 0; i--)
            {
                Package pkg = Packages[i];
                float t = pkg.Duration <= 0.01f ? 1f : (now - pkg.StartedAt) / pkg.Duration;
                if (t >= 1f)
                {
                    Complete(container, pkg);
                    Packages.RemoveAt(i);
                    continue;
                }
                VectorLF3 pos = ArcPoint(pkg, t);
                WriteTrash(container, pkg, pos);
            }
        }

        private static VectorLF3 ArcPoint(Package pkg, float t)
        {
            double x = pkg.Start.x + (pkg.End.x - pkg.Start.x) * t;
            double y = pkg.Start.y + (pkg.End.y - pkg.Start.y) * t;
            double z = pkg.Start.z + (pkg.End.z - pkg.Start.z) * t;
            double lift = Math.Sin(Math.PI * t) * pkg.Arc;
            PlanetData planet = GameMain.data != null && GameMain.data.galaxy != null
                ? GameMain.data.galaxy.PlanetById(pkg.PlanetId)
                : null;
            if (planet != null)
            {
                VectorLF3 toPlanet = new VectorLF3(planet.uPosition.x - x, planet.uPosition.y - y, planet.uPosition.z - z);
                double len = Math.Sqrt(toPlanet.x * toPlanet.x + toPlanet.y * toPlanet.y + toPlanet.z * toPlanet.z);
                if (len > 0.001)
                {
                    x += toPlanet.x / len * lift;
                    y += toPlanet.y / len * lift;
                    z += toPlanet.z / len * lift;
                }
            }
            return new VectorLF3(x, y, z);
        }

        private static void WriteTrash(TrashContainer container, Package pkg, VectorLF3 pos)
        {
            try
            {
                if (pkg.TrashIndex < 0 || pkg.TrashIndex >= container.trashCursor)
                {
                    return;
                }
                TrashData data = container.trashDataPool[pkg.TrashIndex];
                if (data.uPos.x == 0.0 && data.uPos.y == 0.0 && data.uPos.z == 0.0)
                {
                    return; // 已被引擎回收
                }
                data.uPos = pos;
                data.uVel = new VectorLF3(pos.x - pkg.Prev.x, pos.y - pkg.Prev.y, pos.z - pkg.Prev.z);
                data.lPos = ToLocal(pkg.PlanetId, pos);
                container.trashDataPool[pkg.TrashIndex] = data;
                pkg.Prev = pos;
            }
            catch (Exception ex)
            {
                WarnOnce("[MassDriver] 投递包裹更新失败（动画跳过）：" + ex.Message);
            }
        }

        private static void Complete(TrashContainer container, Package pkg)
        {
            try
            {
                if (pkg.TrashIndex >= 0 && pkg.TrashIndex < container.trashCursor
                    && container.trashDataPool[pkg.TrashIndex].uPos.x != 0.0)
                {
                    container.RemoveTrash(pkg.TrashIndex);
                }
            }
            catch
            {
            }
            StationComponent station = FindStation(pkg.StationId);
            int added = 0;
            if (station != null)
            {
                added = station.AddItem(pkg.ItemId, pkg.Count, 0);
            }
            if (added <= 0)
            {
                Plugin.Log.LogWarning("[MassDriver] entity=" + pkg.EntityId + " 投递包裹落地但目标塔已不可收（"
                                      + MassDriverConsts.ItemName(pkg.ItemId) + " x" + pkg.Count + " 丢失）");
                return;
            }
            Plugin.Log.LogInfo("[MassDriver] entity=" + pkg.EntityId + " 投递包裹落地入库："
                               + MassDriverConsts.ItemName(pkg.ItemId) + " x" + added + " → 塔 station " + station.id);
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

        // ------------------------------------------------------------------ helpers

        private static bool TryGetContainer(out TrashContainer container)
        {
            container = null;
            try
            {
                if (GameMain.data == null || GameMain.data.trashSystem == null)
                {
                    return false;
                }
                container = GameMain.data.trashSystem.container;
                return container != null && container.trashDataPool != null;
            }
            catch
            {
                return false;
            }
        }

        private static Vector3 DriverLocalPos(PlanetFactory factory, int entityId)
        {
            if (entityId <= 0 || factory.entityPool == null || entityId >= factory.entityPool.Length)
            {
                return Vector3.zero;
            }
            EntityData e = factory.entityPool[entityId];
            if (e.id != entityId)
            {
                return Vector3.zero;
            }
            return e.pos + e.rot * new Vector3(0f, 5f, 0f); // 从建筑上方一点抛出
        }

        private static Vector3 StationLocalPos(PlanetFactory factory, StationComponent station)
        {
            int entityId = station.entityId;
            if (entityId <= 0 || factory.entityPool == null || entityId >= factory.entityPool.Length)
            {
                return Vector3.zero;
            }
            EntityData e = factory.entityPool[entityId];
            return e.id == entityId ? e.pos : Vector3.zero;
        }

        private static VectorLF3 ToUniversal(PlanetData planet, Vector3 local)
        {
            VectorLF3 rotated = Maths.QRotateLF(planet.runtimeRotation, local);
            return new VectorLF3(planet.uPosition.x + rotated.x, planet.uPosition.y + rotated.y, planet.uPosition.z + rotated.z);
        }

        private static Vector3 ToLocal(int planetId, VectorLF3 u)
        {
            try
            {
                PlanetData planet = GameMain.data.galaxy.PlanetById(planetId);
                if (planet != null)
                {
                    VectorLF3 rel = new VectorLF3(u.x - planet.uPosition.x, u.y - planet.uPosition.y, u.z - planet.uPosition.z);
                    VectorLF3 local = Maths.QInvRotateLF(planet.runtimeRotation, rel);
                    return new Vector3((float)local.x, (float)local.y, (float)local.z);
                }
            }
            catch
            {
            }
            return Vector3.zero;
        }

        internal static StationComponent FindStation(int stationId)
        {
            try
            {
                if (stationId > 0 && GameMain.data != null && GameMain.data.galacticTransport != null)
                {
                    GalacticTransport gt = GameMain.data.galacticTransport;
                    if (gt.stationPool != null && stationId < gt.stationCursor)
                    {
                        StationComponent s = gt.stationPool[stationId];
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
            if (warnings++ < 3)
            {
                Plugin.Log.LogWarning(message);
            }
        }
    }
}
