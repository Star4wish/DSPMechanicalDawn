using System;
using System.Collections.Generic;
using UnityEngine;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 一座 2715 引力弹弓的运行期状态。
    /// 存档：`TargetPlanetId` 经 `FactorySystem.Export/Import` 私有段（magic `SLNG`）落盘，
    /// 读档后按「工厂（星球）+ entityId」恢复（与 2706 质量驱动器同一套容器机制）。
    /// 其余字段是运行期辅助数据，不落盘。
    /// </summary>
    internal sealed class SlingshotBuildingState
    {
        internal int PlanetId;
        internal int EntityId;
        internal int EjectorId;

        /// <summary>目标行星 ID（0 = 未选择）。同星系/其它恒星系均可，仅排除弹弓所在星球。</summary>
        internal int TargetPlanetId;

        /// <summary>目标行星所在星系 ID（缓存，便于日志/UI）。</summary>
        internal int TargetStarId;

        internal SlingshotStatus Status;
        internal long StatusTick;

        internal string TargetLabel()
        {
            PlanetData p = SlingshotBuildingCore.PlanetById(TargetPlanetId);
            if (p == null)
            {
                return TargetPlanetId > 0 ? ("星球#" + TargetPlanetId + "(不可达)") : "（未选择）";
            }
            string name = string.IsNullOrEmpty(p.displayName) ? ("星球#" + p.id) : p.displayName;
            return name + (p.star != null ? (" @" + SlingshotBuildingCore.StarName(p.star)) : string.Empty);
        }
    }

    /// <summary>
    /// 2715 引力弹弓建筑侧核心逻辑：
    ///   · 运行期状态字典（planetId+entityId → <see cref="SlingshotBuildingState"/>）；
    ///   · 实体/EjectorComponent 解析与懒注册（UI 打开、发射、帧级守卫都会用到）；
    ///   · 目标星球校验（必须存在，且不能是弹弓所在星球；同星系/跨星系均可）；
    ///   · 玩家触发距离判定（水平距离 + 高度差，坡地/建筑高度下更稳，报告 §4.3）；
    ///   · 星系/行星查询与文案辅助。
    /// 帧级行为本身在 SlingshotVoyage / SlingshotPatches（航行）与 SlingshotWindow（UI）。
    /// </summary>
    internal static class SlingshotBuildingCore
    {
        private static readonly Dictionary<long, SlingshotBuildingState> States =
            new Dictionary<long, SlingshotBuildingState>();

        private static readonly object Sync = new object();

        internal static long KeyOf(int planetId, int entityId)
        {
            return ((long)planetId << 32) | (uint)entityId;
        }

        /// <summary>逻辑帧计数（GameMain.gameTick，60 tick/s）。</summary>
        internal static long CurrentTick
        {
            get
            {
                try
                {
                    return GameMain.gameTick;
                }
                catch
                {
                    return 0L;
                }
            }
        }

        /// <summary>该 ejector 是否属于我们所登记过的 2715（帧级守卫用，O(1)）。</summary>
        internal static bool IsSlingshotEjector(int planetId, int entityId)
        {
            if (planetId <= 0 || entityId <= 0)
            {
                return false;
            }
            lock (Sync)
            {
                return States.ContainsKey(KeyOf(planetId, entityId));
            }
        }

        /// <summary>按工厂/实体查已注册状态（不触发注册）。</summary>
        internal static bool TryGetState(PlanetFactory factory, int entityId, out SlingshotBuildingState state)
        {
            state = null;
            if (factory == null || factory.planet == null || entityId <= 0)
            {
                return false;
            }
            lock (Sync)
            {
                return States.TryGetValue(KeyOf(factory.planet.id, entityId), out state) && state != null;
            }
        }

        /// <summary>
        /// 〔0.12.x〕清除 2715 在已锁定目标后残留的「未指定轨道」白色闪烁齿轮（signType=5）。
        /// 为什么不能挂在 EjectorComponent.InternalUpdate 后缀：FactorySystem 在 InternalUpdate 返回
        /// 之后才写 signType=5，会被立刻覆盖。改为每逻辑帧末尾 + EntitySignRenderer.Draw 前缀各清一次。
        /// 只在 TargetPlanetId &gt; 0 时清；未选目标保留齿轮作为提示，电力/堵塞等其它图标不受影响。
        /// </summary>
        internal static void SuppressStandbySigns()
        {
            if (!SlingshotConfig.Enabled)
            {
                return;
            }
            try
            {
                List<SlingshotBuildingState> snapshot;
                lock (Sync)
                {
                    if (States.Count == 0)
                    {
                        return;
                    }
                    snapshot = new List<SlingshotBuildingState>(States.Values);
                }
                for (int i = 0; i < snapshot.Count; i++)
                {
                    SlingshotBuildingState st = snapshot[i];
                    if (st == null || st.EntityId <= 0 || st.PlanetId <= 0 || st.TargetPlanetId <= 0)
                    {
                        continue;
                    }
                    PlanetFactory factory = FindFactory(st.PlanetId);
                    if (factory == null || factory.entityPool == null || factory.entitySignPool == null)
                    {
                        continue;
                    }
                    int eid = st.EntityId;
                    if (eid >= factory.entityCursor || eid >= factory.entityPool.Length
                        || eid >= factory.entitySignPool.Length)
                    {
                        continue;
                    }
                    EntityData e = factory.entityPool[eid];
                    if (e.id != eid || e.protoId != (short)SlingshotConsts.ItemId)
                    {
                        continue;
                    }
                    if (factory.entitySignPool[eid].signType == 5u)
                    {
                        factory.entitySignPool[eid].signType = 0u;
                    }
                }
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(CurrentTick, "SuppressStandbySigns", ex);
            }
        }

        /// <summary>
        /// 是 2715 且带 EjectorComponent 时返回状态（必要时创建）；否则 null。
        /// 读档恢复：pending 记录在这里落到状态上（这时才知道 ejectorId / 当前 tick）。
        /// </summary>
        internal static SlingshotBuildingState TryRegister(PlanetFactory factory, int entityId)
        {
            if (factory == null || factory.entityPool == null || factory.planet == null)
            {
                return null;
            }
            if (entityId <= 0 || entityId >= factory.entityCursor)
            {
                return null;
            }
            EntityData ent = factory.entityPool[entityId];
            if (ent.id != entityId || ent.protoId != (short)SlingshotConsts.ItemId)
            {
                return null;
            }
            FactorySystem fs = factory.factorySystem;
            if (fs == null || fs.ejectorPool == null)
            {
                return null;
            }
            int ejectorId = ent.ejectorId;
            if (ejectorId <= 0 || ejectorId >= fs.ejectorCursor || fs.ejectorPool[ejectorId].id != ejectorId)
            {
                return null;
            }
            long key = KeyOf(factory.planet.id, entityId);
            SlingshotBuildingState st;
            bool isNew;
            lock (Sync)
            {
                isNew = !States.TryGetValue(key, out st) || st == null;
                if (isNew)
                {
                    st = new SlingshotBuildingState();
                    st.PlanetId = factory.planet.id;
                    st.EntityId = entityId;
                    st.EjectorId = ejectorId;
                    st.Status = SlingshotStatus.Idle;
                    st.StatusTick = CurrentTick;
                    States[key] = st;
                }
                else
                {
                    st.EjectorId = ejectorId;
                }
            }
            if (isNew)
            {
                EjectorComponent ej = fs.ejectorPool[ejectorId];
                Plugin.Log.LogInfo(
                    "[Slingshot] 注册建筑 planet=" + st.PlanetId + " entity=" + entityId
                    + " ejector=" + ejectorId + " bulletId=" + ej.bulletId
                    + " chargeSpend=" + ej.chargeSpend + " coldSpend=" + ej.coldSpend);
                SlingshotSaveState.ApplyPending(factory, st);
            }
            return st;
        }

        /// <summary>把某个星球的全部状态做成快照（存档写段用）。</summary>
        internal static void SnapshotPlanet(int planetId, List<SlingshotBuildingState> list)
        {
            if (list == null || planetId <= 0)
            {
                return;
            }
            lock (Sync)
            {
                foreach (KeyValuePair<long, SlingshotBuildingState> kv in States)
                {
                    if (kv.Value != null && kv.Value.PlanetId == planetId)
                    {
                        list.Add(kv.Value);
                    }
                }
            }
        }

        /// <summary>清空某个星球的全部状态（同一进程内重新读档时清残留）。</summary>
        internal static void ClearPlanet(int planetId)
        {
            if (planetId <= 0)
            {
                return;
            }
            lock (Sync)
            {
                List<long> remove = null;
                foreach (KeyValuePair<long, SlingshotBuildingState> kv in States)
                {
                    if (kv.Value != null && kv.Value.PlanetId == planetId)
                    {
                        if (remove == null)
                        {
                            remove = new List<long>();
                        }
                        remove.Add(kv.Key);
                    }
                }
                if (remove == null)
                {
                    return;
                }
                for (int i = 0; i < remove.Count; i++)
                {
                    States.Remove(remove[i]);
                }
            }
        }

        /// <summary>拆除/失效时移除状态。</summary>
        internal static void Remove(SlingshotBuildingState st)
        {
            if (st == null)
            {
                return;
            }
            lock (Sync)
            {
                long key = KeyOf(st.PlanetId, st.EntityId);
                SlingshotBuildingState cur;
                if (States.TryGetValue(key, out cur) && ReferenceEquals(cur, st))
                {
                    States.Remove(key);
                }
            }
        }

        internal static void SetStatus(SlingshotBuildingState st, SlingshotStatus status)
        {
            if (st == null)
            {
                return;
            }
            st.Status = status;
            st.StatusTick = CurrentTick;
        }

        /// <summary>实体仍存在且仍是本 MOD 建筑（用于发射/蓄能期间的对象失效检测）。</summary>
        internal static bool EntityAlive(PlanetFactory factory, int entityId)
        {
            if (factory == null || factory.entityPool == null || entityId <= 0 || entityId >= factory.entityCursor)
            {
                return false;
            }
            EntityData ent = factory.entityPool[entityId];
            return ent.id == entityId && ent.protoId == (short)SlingshotConsts.ItemId;
        }

        /// <summary>建筑的世界（宇宙）坐标：星球中心 + 星球旋转 × 实体本地坐标。</summary>
        internal static bool TryGetEntityUPosition(PlanetFactory factory, int entityId, out VectorLF3 uPos)
        {
            uPos = VectorLF3.zero;
            if (!EntityAlive(factory, entityId) || factory.planet == null)
            {
                return false;
            }
            Vector3 local = factory.entityPool[entityId].pos;
            uPos = factory.planet.uPosition + Maths.QRotateLF(factory.planet.runtimeRotation, (VectorLF3)local);
            return true;
        }

        /// <summary>
        /// 玩家是否在建筑的触发距离内（报告 §4.3：用水平距离 + 高度差，坡地/建筑上方都稳定）。
        /// 只在玩家位于建筑所在星球时有效。
        /// </summary>
        internal static bool IsPlayerNearBuilding(PlanetFactory factory, int entityId, Player player, out double distance)
        {
            distance = double.MaxValue;
            if (factory == null || factory.planet == null || player == null || !EntityAlive(factory, entityId))
            {
                return false;
            }
            if (GameMain.localPlanet == null || GameMain.localPlanet.id != factory.planet.id)
            {
                return false;
            }
            Vector3 entPos = factory.entityPool[entityId].pos;
            Vector3 playerPos = player.position;
            float dx = playerPos.x - entPos.x;
            float dz = playerPos.z - entPos.z;
            float horizontal = (float)Math.Sqrt(dx * dx + dz * dz);
            float vertical = Math.Abs(playerPos.y - entPos.y);
            distance = Math.Sqrt(horizontal * horizontal + vertical * vertical * 0.25);
            return distance <= SlingshotConfig.TriggerMeters;
        }

        // ------------------------------------------------------------------ 工厂查找（带单条缓存）

        private static int _cachedFactoryPlanetId = -1;
        private static PlanetFactory _cachedFactory;

        /// <summary>
        /// 按星球 ID 找 PlanetFactory。
        /// 帧级守卫（EjectorComponent.InternalUpdate 前缀）每帧都会调用，因此带一条单元素缓存；
        /// 工厂数量变化/缓存失效时自动回退到全表扫描。
        /// </summary>
        internal static PlanetFactory FindFactory(int planetId)
        {
            if (planetId <= 0)
            {
                return null;
            }
            PlanetFactory cached = _cachedFactory;
            if (cached != null && cached.planet != null && cached.planet.id == planetId)
            {
                return cached;
            }
            try
            {
                GameData data = GameMain.data;
                if (data == null || data.factories == null)
                {
                    return null;
                }
                for (int i = 0; i < data.factoryCount && i < data.factories.Length; i++)
                {
                    PlanetFactory f = data.factories[i];
                    if (f != null && f.planet != null && f.planet.id == planetId)
                    {
                        _cachedFactoryPlanetId = planetId;
                        _cachedFactory = f;
                        return f;
                    }
                }
            }
            catch
            {
            }
            _cachedFactoryPlanetId = planetId;
            _cachedFactory = null;
            return null;
        }

        /// <summary>最近一次缓存的工厂（诊断用）。</summary>
        internal static int CachedFactoryPlanetId
        {
            get { return _cachedFactoryPlanetId; }
        }

        // ------------------------------------------------------------------ 星球/星系辅助

        internal static PlanetData PlanetById(int planetId)
        {
            try
            {
                if (planetId > 0 && GameMain.data != null && GameMain.data.galaxy != null)
                {
                    return GameMain.data.galaxy.PlanetById(planetId);
                }
            }
            catch
            {
            }
            return null;
        }

        internal static string PlanetName(int planetId)
        {
            PlanetData p = PlanetById(planetId);
            if (p != null)
            {
                return string.IsNullOrEmpty(p.displayName) ? ("星球#" + p.id) : p.displayName;
            }
            return planetId > 0 ? ("星球#" + planetId) : "（未选择）";
        }

        internal static string StarName(StarData star)
        {
            if (star == null)
            {
                return "（未知星系）";
            }
            return string.IsNullOrEmpty(star.displayName) ? ("星系#" + star.id) : star.displayName;
        }

        /// <summary>当前所在星系（玩家可能在太空：此时用 localStar）。</summary>
        internal static StarData CurrentStar()
        {
            try
            {
                if (GameMain.localPlanet != null && GameMain.localPlanet.star != null)
                {
                    return GameMain.localPlanet.star;
                }
                return GameMain.localStar;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 目标是否合法：必须存在，且不能是弹弓所在星球（同星系/跨星系均可，v3.0 §1.4）。
        /// <paramref name="sourcePlanetId"/> 为 0 时只做存在性校验。
        /// </summary>
        internal static bool IsTargetValid(int planetId, out string reason)
        {
            return IsTargetValid(planetId, 0, out reason);
        }

        /// <summary>目标是否合法（带"弹弓所在星球"检查：同星球不可作为弹射目标）。</summary>
        internal static bool IsTargetValid(int planetId, int sourcePlanetId, out string reason)
        {
            reason = string.Empty;
            if (planetId <= 0)
            {
                reason = "尚未选择目标星球";
                return false;
            }
            PlanetData target = PlanetById(planetId);
            if (target == null)
            {
                reason = "目标星球不存在（可能已被移除）";
                return false;
            }
            if (sourcePlanetId > 0 && planetId == sourcePlanetId)
            {
                reason = "目标不能是引力弹弓所在的星球";
                return false;
            }
            return true;
        }

        /// <summary>星系距离（ly，按星系中心 uPosition）。</summary>
        internal static double StarDistanceLY(StarData a, StarData b)
        {
            if (a == null || b == null)
            {
                return 0.0;
            }
            VectorLF3 d = a.uPosition - b.uPosition;
            return d.magnitude / SlingshotConsts.LightYear;
        }

        /// <summary>行星到当前星球的距离（AU）。</summary>
        internal static double PlanetDistanceAU(PlanetData target)
        {
            if (target == null)
            {
                return 0.0;
            }
            try
            {
                if (GameMain.mainPlayer != null)
                {
                    return (target.uPosition - GameMain.mainPlayer.uPosition).magnitude / SlingshotConsts.AU;
                }
            }
            catch
            {
            }
            return 0.0;
        }

        /// <summary>
        /// 列出可选目标星系：**包含玩家所在星系**（距离 0，排在最前）与其余全部星系，
        /// 按距当前星系由近到远排序。同星系目标已解除限制（v3.0 §1.4），不做访问/工厂过滤。
        /// </summary>
        internal static List<StarData> CandidateStars()
        {
            List<StarData> list = new List<StarData>(32);
            try
            {
                GalaxyData galaxy = GameMain.data != null ? GameMain.data.galaxy : null;
                if (galaxy == null || galaxy.stars == null)
                {
                    return list;
                }
                StarData current = CurrentStar();
                List<KeyValuePair<double, StarData>> tmp = new List<KeyValuePair<double, StarData>>(galaxy.starCount);
                for (int i = 0; i < galaxy.starCount && i < galaxy.stars.Length; i++)
                {
                    StarData s = galaxy.stars[i];
                    if (s == null)
                    {
                        continue;
                    }
                    double dist = current != null ? StarDistanceLY(current, s) : i;
                    tmp.Add(new KeyValuePair<double, StarData>(dist, s));
                }
                tmp.Sort(delegate(KeyValuePair<double, StarData> a, KeyValuePair<double, StarData> b)
                {
                    return a.Key.CompareTo(b.Key);
                });
                for (int i = 0; i < tmp.Count; i++)
                {
                    list.Add(tmp[i].Value);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 候选星系列表构建异常（已隔离）：" + ex.Message);
            }
            return list;
        }

        /// <summary>
        /// 某星系的可选行星（气态巨星允许轨道停靠；目标可含卫星）。
        /// 按与玩家当前位置的三维距离由近到远稳定排序；<paramref name="excludePlanetId"/>
        /// 用于排除弹弓所在星球（同星系列表不能选自己）。
        /// </summary>
        internal static List<PlanetData> PlanetsOfStar(StarData star, int excludePlanetId = 0)
        {
            List<PlanetData> list = new List<PlanetData>(8);
            if (star == null || star.planets == null)
            {
                return list;
            }
            try
            {
                for (int i = 0; i < star.planetCount && i < star.planets.Length; i++)
                {
                    PlanetData p = star.planets[i];
                    if (p == null || (excludePlanetId > 0 && p.id == excludePlanetId))
                    {
                        continue;
                    }
                    // 气态巨星允许"轨道停靠"（原版软限制可复用，报告 D7 建议）；这里不排除，仅标注类型。
                    list.Add(p);
                }
                // 按距玩家（站在弹弓旁）的距离由近到远做稳定插入排序；距离相同保持原轨道顺序。
                int count = list.Count;
                if (count > 1)
                {
                    double[] keys = new double[count];
                    for (int i = 0; i < count; i++)
                    {
                        keys[i] = PlanetDistanceAU(list[i]);
                    }
                    for (int i = 1; i < count; i++)
                    {
                        PlanetData cur = list[i];
                        double key = keys[i];
                        int j = i - 1;
                        while (j >= 0 && keys[j] > key)
                        {
                            list[j + 1] = list[j];
                            keys[j + 1] = keys[j];
                            j--;
                        }
                        list[j + 1] = cur;
                        keys[j + 1] = key;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 行星列表构建异常（已隔离）：" + ex.Message);
            }
            return list;
        }

        internal static bool HasAnySlingshotOnPlanet(int planetId)
        {
            if (planetId <= 0)
            {
                return false;
            }
            lock (Sync)
            {
                foreach (KeyValuePair<long, SlingshotBuildingState> kv in States)
                {
                    if (kv.Value != null && kv.Value.PlanetId == planetId)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        internal static int StateCount
        {
            get
            {
                lock (Sync)
                {
                    return States.Count;
                }
            }
        }
    }
}
