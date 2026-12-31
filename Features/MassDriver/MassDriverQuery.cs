using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 一台质量驱动器（2706）在面板里需要展示的全部字段（#13 物流总控面板 / 诊断用）。
    /// 全部是纯数据（无 Unity 对象引用），面板可以缓存/排序后再渲染。
    /// </summary>
    internal struct MassDriverInfo
    {
        /// <summary>驱动器所在星球 ID。</summary>
        internal int PlanetId;
        internal string PlanetName;

        /// <summary>驱动器实体 ID（点击定位用：planetId + entityId 唯一确定一台）。</summary>
        internal int EntityId;
        internal int EjectorId;

        /// <summary>目标物流塔：全局 stationId / 塔实体 ID / 所在星球。</summary>
        internal int TargetStationId;
        internal int TargetStationEntityId;
        internal int TargetPlanetId;
        internal string TargetPlanetName;
        /// <summary>目标塔显示名（原版塔改名走 PlanetFactory.ReadExtraInfoOnEntity；未改名为「物流塔# 编号」）。</summary>
        internal string TargetStationName;

        /// <summary>货舱里配置的货物（0 = 空）。</summary>
        internal int CargoItemId;
        internal string CargoItemName;
        internal int CargoCount;
        /// <summary>每发发射数量（= 该物品一个堆叠）。</summary>
        internal int PerShot;

        /// <summary>〔#10〕本体独立减速网库存与上限（20）。</summary>
        internal bool HasBrakeNet;
        internal int BrakeNetCount;
        internal int BrakeNetMax;

        /// <summary>累计发射次数 + 最后一次发射的逻辑 tick。</summary>
        internal int LaunchCount;
        internal long LastLaunchTick;

        /// <summary>状态码（<see cref="MassDriverStatus"/>）与按当前语言生成的显示描述。</summary>
        internal int Status;
        internal string StatusText;

        /// <summary>驱动器在所属星球本地坐标系的位置 + 经纬度（度，南纬/西经为负）。</summary>
        internal Vector3 LocalPos;
        internal double Latitude;
        internal double Longitude;
    }

    /// <summary>
    /// 〔0.5.0〕质量驱动器只读查询接口（供 #13 物流总控面板 / devcmd / 诊断使用）。
    ///
    /// 约定：本类只读取 <see cref="MassDriverCore"/> 的运行态与工厂/物流塔数据，**不修改任何状态**，
    /// 因此可以在 UI 每帧调用（内部按帧缓存，见 <see cref="CollectAll"/> 的重建节流）。
    /// 面板若要「点击定位」，用 <see cref="MassDriverInfo.PlanetId"/> + <see cref="MassDriverInfo.EntityId"/>
    /// 即可：`GameMain.data.galaxy.PlanetById(planetId).factory.entityPool[entityId].pos`。
    /// </summary>
    internal static class MassDriverQuery
    {
        private const int CacheTicks = 15;

        private static readonly List<MassDriverInfo> _cache = new List<MassDriverInfo>();
        private static long _cacheTick = long.MinValue;

        /// <summary>当前已加载工厂里所有质量驱动器的数量。</summary>
        internal static int Count
        {
            get { return MassDriverCore.DriverCount; }
        }

        /// <summary>
        /// 列出**全部已加载星球**上的质量驱动器。带短缓存（15 逻辑帧），面板可每帧调用。
        /// 返回的 List 是内部缓存的副本，调用方可以安全保存/排序。
        /// </summary>
        internal static List<MassDriverInfo> CollectAll(bool forceRefresh = false)
        {
            long now = MassDriverCore.CurrentTick;
            if (!forceRefresh && _cacheTick != long.MinValue && now - _cacheTick < CacheTicks && now >= _cacheTick)
            {
                return new List<MassDriverInfo>(_cache);
            }
            _cache.Clear();
            try
            {
                GameData data = GameMain.data;
                if (data != null && data.factories != null)
                {
                    int count = data.factoryCount;
                    for (int i = 0; i < count && i < data.factories.Length; i++)
                    {
                        PlanetFactory factory = data.factories[i];
                        if (factory == null || factory.planet == null)
                        {
                            continue;
                        }
                        CollectInto(factory.planet.id, factory, _cache);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 查询全部驱动器失败（已隔离）：" + ex.Message);
            }
            _cacheTick = now;
            return new List<MassDriverInfo>(_cache);
        }

        /// <summary>列出指定星球上的质量驱动器（不缓存，适合面板按星球过滤）。</summary>
        internal static List<MassDriverInfo> CollectPlanet(int planetId)
        {
            List<MassDriverInfo> list = new List<MassDriverInfo>();
            if (planetId <= 0)
            {
                return list;
            }
            try
            {
                PlanetData planet = MassDriverWindow.PlanetById(planetId);
                PlanetFactory factory = planet != null ? planet.factory : null;
                if (factory != null)
                {
                    CollectInto(planetId, factory, list);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 查询星球驱动器失败（已隔离）：" + ex.Message);
            }
            return list;
        }

        /// <summary>取单台驱动器的信息；找不到返回 false。</summary>
        internal static bool TryGet(int planetId, int entityId, out MassDriverInfo info)
        {
            info = default(MassDriverInfo);
            List<MassDriverInfo> list = CollectPlanet(planetId);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].EntityId == entityId)
                {
                    info = list[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>一行摘要（日志/悬浮提示用）。</summary>
        internal static string Format(MassDriverInfo i)
        {
            StringBuilder sb = new StringBuilder(200);
            sb.Append("星球 ").Append(i.PlanetName).Append('#').Append(i.PlanetId)
              .Append(" entity=").Append(i.EntityId)
              .Append(" 坐标 ").Append(i.Latitude.ToString("0.0")).Append("°/").Append(i.Longitude.ToString("0.0")).Append('°')
              .Append(" 货物=").Append(i.CargoItemName).Append('×').Append(i.CargoCount).Append("（每发").Append(i.PerShot).Append('）')
              .Append(" 目标=").Append(i.TargetStationName)
              .Append('@').Append(i.TargetPlanetName)
              .Append(" 减速网=").Append(i.HasBrakeNet ? ("有(" + i.BrakeNetCount + ")") : "无")
              .Append(" 发射=").Append(i.LaunchCount).Append("次")
              .Append(" 状态=").Append(i.StatusText);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ 内部

        private static void CollectInto(int planetId, PlanetFactory factory, List<MassDriverInfo> output)
        {
            if (factory == null || factory.factorySystem == null || output == null)
            {
                return;
            }
            List<DriverState> states = new List<DriverState>();
            MassDriverCore.SnapshotPlanet(planetId, states);
            if (states.Count == 0)
            {
                return;
            }
            PlanetData planet = factory.planet;
            GalacticTransport gt = GameMain.data != null ? GameMain.data.galacticTransport : null;
            for (int k = 0; k < states.Count; k++)
            {
                DriverState st = states[k];
                if (st == null || st.EntityId <= 0)
                {
                    continue;
                }
                MassDriverInfo info = new MassDriverInfo();
                info.PlanetId = planetId;
                string planetFallback = UiText.T("星球#", "Planet #") + planetId;
                info.PlanetName = planet != null ? DisplayName(planet.displayName, planetFallback) : planetFallback;
                info.EntityId = st.EntityId;
                info.EjectorId = st.EjectorId;
                info.CargoItemId = st.CargoItemId;
                info.CargoItemName = st.CargoItemId > 0
                    ? MassDriverConsts.ItemDisplayName(st.CargoItemId)
                    : UiText.T("（空）", "(empty)");
                info.CargoCount = st.CargoCount;
                info.PerShot = MassDriverConsts.ShotStackSize(st.CargoItemId);
                // 〔0.6.0 · #2〕自动模式不落手选字段：显示用「上次解析结果」
                info.TargetStationId = st.TargetStationId > 0 ? st.TargetStationId : st.LastResolvedStationId;
                info.TargetPlanetId = st.TargetStationId > 0 ? st.TargetPlanetId : st.LastResolvedPlanetId;
                info.LaunchCount = st.LaunchCount;
                info.LastLaunchTick = st.LaunchTick;
                info.Status = (int)st.Status;
                info.StatusText = StatusName(st.Status);

                // 位置：实体本地坐标 + 经纬度
                try
                {
                    if (factory.entityPool != null && st.EntityId < factory.entityCursor
                        && factory.entityPool[st.EntityId].id == st.EntityId)
                    {
                        Vector3 pos = factory.entityPool[st.EntityId].pos;
                        info.LocalPos = pos;
                        int latd, latf, logd, logf;
                        bool north, south, west, east;
                        Maths.GetLatitudeLongitude(pos, out latd, out latf, out logd, out logf,
                            out north, out south, out west, out east);
                        info.Latitude = (north ? 1.0 : (south ? -1.0 : 0.0)) * (latd + latf / 60.0);
                        info.Longitude = (east ? 1.0 : (west ? -1.0 : 0.0)) * (logd + logf / 60.0);
                    }
                }
                catch
                {
                }

                // 〔#10〕减速网以质量驱动器本体槽位为准（上限 20）。
                info.BrakeNetCount = st.BrakeNetCount;
                info.BrakeNetMax = MassDriverConsts.BrakeNetBufferMax;
                info.HasBrakeNet = st.BrakeNetCount > 0;

                // 目标塔（同时支持 PLS 2103 与 ILS 2104）
                int resolvedStationId = info.TargetStationId;
                int resolvedPlanetId = info.TargetPlanetId;
                if (resolvedStationId > 0)
                {
                    StationComponent station = MassDriverCore.FindStationById(resolvedPlanetId, resolvedStationId);
                    if (station != null)
                    {
                        info.TargetStationEntityId = station.entityId;
                        int realPid = MassDriverCore.ResolveStationPlanetId(station, resolvedPlanetId);
                        info.TargetPlanetId = realPid;
                        info.TargetPlanetName = MassDriverWindow.PlanetName(realPid);
                        info.TargetStationName = MassDriverWindow.StationLabel(station.id, realPid);
                    }
                }
                if (string.IsNullOrEmpty(info.TargetStationName))
                {
                    info.TargetStationName = resolvedStationId > 0
                        ? (UiText.T("物流塔# ", "Station # ") + resolvedStationId)
                        : UiText.T("自动（目标行星内最近）", "Auto (nearest in target planet)");
                }
                if (string.IsNullOrEmpty(info.TargetPlanetName))
                {
                    info.TargetPlanetName = resolvedPlanetId > 0 ? MassDriverWindow.PlanetName(resolvedPlanetId) : "-";
                }
                output.Add(info);
            }
        }

        private static int CountInStation(StationComponent station, int itemId)
        {
            if (station == null || station.storage == null || itemId <= 0)
            {
                return 0;
            }
            for (int i = 0; i < station.storage.Length; i++)
            {
                if (station.storage[i].itemId == itemId && station.storage[i].count > 0)
                {
                    return station.storage[i].count;
                }
            }
            return 0;
        }

        private static string DisplayName(string name, string fallback)
        {
            return string.IsNullOrEmpty(name) ? fallback : name;
        }

        internal static string StatusName(MassDriverStatus status)
        {
            switch (status)
            {
                case MassDriverStatus.Idle:
                    return UiText.T("空闲", "Idle");
                case MassDriverStatus.WaitCargo:
                    return UiText.T("待料", "Awaiting cargo");
                case MassDriverStatus.Launching:
                    return UiText.T("发射中", "Launching");
                case MassDriverStatus.TargetMissing:
                    return UiText.T("无可用目标塔", "No target station");
                case MassDriverStatus.NoSlot:
                    return UiText.T("目标塔无法接收", "Target station cannot accept");
                case MassDriverStatus.WaitWindow:
                    return UiText.T("待发", "Ready to launch");
                case MassDriverStatus.NoNet:
                    return UiText.T("目标塔不接收该货物", "Station refuses this cargo");
                case MassDriverStatus.LaunchTimeout:
                    return UiText.T("超时取消", "Cancelled (timeout)");
                case MassDriverStatus.LaunchBlocked:
                    return UiText.T("发射受阻", "Launch blocked");
                default:
                    return status.ToString();
            }
        }
    }
}
