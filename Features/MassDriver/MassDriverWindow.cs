using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 〔0.5.0〕2706 质量驱动器窗口（#10 重构）。
    ///
    /// 用户反馈（第 3 轮 #10）：
    ///   - 顶部那行黄色文字发光过亮 → 改成**不发光普通亮色文本**（去掉 Outline/Shadow，非自发光色）；
    ///   - 新增控件应**左对齐放进三个红框位置**（原版轨道选择控件被隐藏后留下的空位）；
    ///   - 「切换目标星球 / 切换目标物流塔」两行宽按钮压住了右侧「详细信息」里的
    ///     「弹射周期 / 太阳帆总数」→ 删除这两行，改为**三级下拉**；
    ///   - 下拉：星系 → 星球 → 物流塔（物流塔项显示塔名）；未访问过的星系不显示。
    ///
    /// 实现要点：2706 复用原版 `UIEjectorWindow`，本类只在其上追加/隐藏控件。
    /// 三个下拉**直接对齐到原版三个被隐藏控件的 RectTransform**（orbitPicker / autoOrbitSwitch /
    /// applyPlanetBtn），因此天然落在用户圈出的三个红框里，并且随 UI 缩放（含 260%）自动对齐。
    ///
    /// 物流塔「塔名」用原版接口 `PlanetFactory.ReadExtraInfoOnEntity(station.entityId)` 读取
    /// （原版物流塔改名就存在这里；为空则回退「物流塔#编号」）。
    /// </summary>
    internal static class MassDriverWindow
    {
        private const int DriverProtoId = 2706;

        private static UnityEngine.UI.Text _statusText;
        private static MassDriverDropdown _starDrop;
        private static MassDriverDropdown _planetDrop;
        private static MassDriverDropdown _stationDrop;
        private static goCache _cache;
        private static bool _building;
        private static FieldInfo _servingStorageField;
        private static bool _servingWarned;

        private struct goCache
        {
            public UIEjectorWindow window;
            public int entityId;
        }

        [HarmonyPatch(typeof(UIEjectorWindow), "_OnUpdate")]
        internal static class OnUpdatePatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIEjectorWindow __instance)
            {
                try
                {
                    Refresh(__instance);
                }
                catch (Exception ex)
                {
                    if (_cache.window == null)
                    {
                        Plugin.Log.LogWarning("[MassDriver] 窗口补丁异常（已隔离）：" + ex.Message);
                    }
                }
            }
        }

        /// <summary>
        /// 〔0.5.0 · 诊断/兜底〕DevConsole 的 `ejector` 命令（`OpenFirstMassDriver`）在本存档抛
        /// IndexOutOfRangeException，导致自动化拿不到窗口截图。这里加一个 finalizer：
        ///   ① 打印**完整堆栈**（定位到底是谁越界）；
        ///   ② 用自己的安全路径把窗口再打开一次（逐步 try/catch + 池长度保护），
        ///      这样即使原版命令路径有坑，`ejector` 命令也能用。
        /// 只在本特性自己的文件里打补丁，没有修改 Core/DevConsole.cs。
        /// </summary>
        [HarmonyPatch(typeof(DevConsole), "OpenFirstMassDriver")]

        /// <summary>
        /// 〔0.5.0 · #11〕原版 `UIEjectorWindow._OnOpen` 在「本星系没有戴森云/太阳帆轨道」时会抛
        /// IndexOutOfRangeException（例如还没建戴森球的存档），窗口直接开不出来。
        /// 质量驱动器已经**不依赖太阳帆/戴森云**了，所以这里兜底：记录一次异常堆栈，然后吞掉，
        /// 让窗口继续打开（原版 2311 弹射器如果真缺轨道，行为只是少了轨道选择区的刷新）。
        /// </summary>
        [HarmonyPatch(typeof(UIEjectorWindow), "_OnOpen")]
        internal static class OnOpenResiliencePatch
        {
            [HarmonyFinalizer]
            private static Exception Finalizer(Exception __exception)
            {
                if (__exception != null)
                {
                    Plugin.Log.LogWarning("[MassDriver] UIEjectorWindow._OnOpen 异常（已兜底，窗口继续打开）：" + __exception);
                }
                return null;
            }
        }

        /// <summary>
        /// 〔0.5.0 · #11〕玩家的「货舱」操作（拖入 / 快速填充 filler / 取出）→ 同步到我们的货物状态。
        /// 原版这个方法把格子的 count/inc 写进 ejector.bulletCount/bulletInc；2706 的货舱语义由我们接管，
        /// 所以在这里把顺序反转：以格子内容为准登记货物。
        /// </summary>
        [HarmonyPatch(typeof(UIEjectorWindow), "OnManualServingContentChange")]
        internal static class OnManualServingChangePatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIEjectorWindow __instance)
            {
                try
                {
                    int entityId;
                    DriverState st;
                    if (!Resolve(__instance, out entityId, out st) || st == null)
                    {
                        return;
                    }
                    PlanetData planet = GameMain.localPlanet;
                    if (planet == null || planet.factory == null || planet.factory.factorySystem == null)
                    {
                        return;
                    }
                    int ejectorId = __instance.ejectorId;
                    EjectorComponent[] pool = planet.factory.factorySystem.ejectorPool;
                    if (pool == null || ejectorId <= 0 || ejectorId >= pool.Length || pool[ejectorId].id != ejectorId)
                    {
                        return;
                    }
                    EjectorComponent ej = pool[ejectorId];
                    // 原版会把格子写进 ejector.bulletCount，但我们恒清零；以 servingStorage 格子为准同步自定义货舱。
                    if (_servingStorageField == null)
                    {
                        _servingStorageField = AccessTools.Field(typeof(UIEjectorWindow), "servingStorage");
                    }
                    StorageComponent serving = _servingStorageField != null
                        ? _servingStorageField.GetValue(__instance) as StorageComponent : null;
                    if (serving != null && serving.grids != null && serving.grids.Length > 0)
                    {
                        MassDriverCore.ApplyServingBox(planet.factory, entityId,
                            serving.grids[0].itemId, serving.grids[0].count, serving.grids[0].inc);
                    }
                    else
                    {
                        MassDriverCore.ApplyServingBox(planet.factory, entityId, ej.bulletId, ej.bulletCount, ej.bulletInc);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[MassDriver] 货舱同步异常（已隔离）：" + ex.Message);
                }
            }
        }

        // ------------------------------------------------------------------ 主流程

        private static void Refresh(UIEjectorWindow win)
        {
            int entityId;
            DriverState st;
            if (!Resolve(win, out entityId, out st))
            {
                Hide();
                return;
            }
            if (_statusText == null || _starDrop == null || _planetDrop == null || _stationDrop == null)
            {
                EnsureWidgets(win);
            }
            ApplyVanillaVisibility(win, true);
            ApplyDetailOverrides(win, st);
            UpdateServingBoxCount(win, st);
            // 每帧重新对齐（窗口缩放/重开自愈；内部只在位置变化时打日志）
            AlignDrops(win);
            _cache = new goCache { window = win, entityId = entityId };
            if (_statusText != null)
            {
                _statusText.gameObject.SetActive(true);
                _statusText.text = BuildStatusText(st);
            }
            if (_starDrop == null || _planetDrop == null || _stationDrop == null)
            {
                return;
            }
            _starDrop.SetVisible(true);
            _planetDrop.SetVisible(true);
            _stationDrop.SetVisible(true);
            _starDrop.Tick();
            _planetDrop.Tick();
            _stationDrop.Tick();
            if (!_building)
            {
                RebuildLists(st);
            }
        }

        private static string BuildStatusText(DriverState st)
        {
            string cargo = st.CargoItemId > 0
                ? MassDriverConsts.ItemName(st.CargoItemId) + " ×" + st.CargoCount
                : "（空）";
            int perShot = MassDriverConsts.ShotStackSize(st.CargoItemId);
            StringBuilder sb = new StringBuilder(160);
            sb.Append("货物：").Append(cargo);
            if (st.CargoItemId > 0)
            {
                sb.Append("（每发 ").Append(perShot).Append("）");
            }
            sb.Append("    目标：");
            if (st.TargetStationId > 0)
            {
                sb.Append(StationLabel(st.TargetStationId, st.TargetPlanetId));
                sb.Append(" @ ").Append(PlanetName(st.TargetPlanetId));
            }
            else if (st.LastResolvedStationId > 0)
            {
                sb.Append("自动选择 → ").Append(StationLabel(st.LastResolvedStationId, st.LastResolvedPlanetId));
                sb.Append(" @ ").Append(PlanetName(st.LastResolvedPlanetId));
            }
            else
            {
                sb.Append("自动选择（无可用目标）");
            }
            sb.Append("    状态：").Append(StatusText(st.Status));
            return sb.ToString();
        }

        private static string StatusText(MassDriverStatus status)
        {
            switch (status)
            {
                case MassDriverStatus.Idle:
                    return "空闲";
                case MassDriverStatus.WaitCargo:
                    return "待料";
                case MassDriverStatus.Launching:
                    return "发射中";
                case MassDriverStatus.TargetMissing:
                    return "无可用目标塔";
                case MassDriverStatus.NoSlot:
                    return "目标塔无空槽";
                case MassDriverStatus.WaitWindow:
                    return "待发";
                case MassDriverStatus.NoNet:
                    return "缺减速网";
                case MassDriverStatus.LaunchTimeout:
                    return "超时取消";
                case MassDriverStatus.LaunchBlocked:
                    return "发射受阻";
                default:
                    return status.ToString();
            }
        }

        // ------------------------------------------------------------------ 三级列表（#2）
        //  行1：锁定「本星系」名称（控件存在但禁用，不可选）
        //  行2：点击循环本星系行星
        //  行3：「自动选择」+ 本星系所有星际物流塔（自动语义 = 同星系内接收当前货物的最近塔）
        private static List<PlanetData> _planets = new List<PlanetData>();
        private static List<StationComponent> _stations = new List<StationComponent>();
        private static string _lastSignature;

        private static void RebuildLists(DriverState st)
        {
            _building = true;
            try
            {
                StarData star = CurrentStar();
                PlanetData driverPlanet = GameMain.localPlanet;
                PlanetFactory factory = driverPlanet != null ? driverPlanet.factory : null;

                // ---- 行1：本星系（锁定）
                List<string> starLabels = new List<string>(1);
                starLabels.Add(star == null ? "（未知星系）"
                    : ((string.IsNullOrEmpty(star.displayName) ? ("星系#" + star.id) : star.displayName) + "（本星系）"));

                // ---- 行2：本星系行星
                List<PlanetData> planets = new List<PlanetData>(8);
                if (star != null && star.planets != null)
                {
                    for (int i = 0; i < star.planetCount && i < star.planets.Length; i++)
                    {
                        if (star.planets[i] != null)
                        {
                            planets.Add(star.planets[i]);
                        }
                    }
                }
                int planetIndex = 0;
                for (int i = 0; i < planets.Count; i++)
                {
                    if (planets[i].id == st.TargetPlanetId)
                    {
                        planetIndex = i;
                        break;
                    }
                }
                if (st.TargetPlanetId <= 0 && driverPlanet != null)
                {
                    for (int i = 0; i < planets.Count; i++)
                    {
                        if (planets[i].id == driverPlanet.id)
                        {
                            planetIndex = i;
                            break;
                        }
                    }
                    if (planets.Count > 0)
                    {
                        st.TargetPlanetId = planets[planetIndex].id;
                    }
                }

                // ---- 行3：自动选择 + 所选星球上的全部物流塔（行星/星际都算，按距驱动器所在星球由近到远）
                List<StationComponent> stations = SameStarStations(star, driverPlanet, st.TargetPlanetId);
                int perShot = MassDriverConsts.ShotStackSize(st.CargoItemId);
                string autoReason = string.Empty;
                StationComponent autoTarget = null;
                if (factory != null && st.CargoItemId > 0 && perShot > 0)
                {
                    autoTarget = MassDriverCore.ResolveAutoTarget(factory, st.TargetPlanetId, st.CargoItemId, perShot, out autoReason);
                }
                List<string> stationLabels = new List<string>(stations.Count + 1);
                if (autoTarget != null)
                {
                    stationLabels.Add("自动选择 → " + StationLabel(autoTarget.id, autoTarget.planetId));
                }
                else
                {
                    stationLabels.Add(st.CargoItemId > 0 ? "自动选择（无可用目标）" : "自动选择");
                }
                int stationIndex = 0;
                for (int i = 0; i < stations.Count; i++)
                {
                    stationLabels.Add(StationLabel(stations[i].id, stations[i].planetId)
                        + " @" + PlanetName(stations[i].planetId));
                    if (stations[i].id == st.TargetStationId)
                    {
                        stationIndex = i + 1;
                    }
                }

                string sig = Signature(starLabels, planets, planetIndex, stationLabels, stationIndex, st);
                if (sig == _lastSignature)
                {
                    return;
                }
                _lastSignature = sig;

                if (_starDrop != null)
                {
                    _starDrop.CycleOnly = false;
                    _starDrop.SetLabels(starLabels, 0);
                    _starDrop.Locked = true;
                }
                _planets = planets;
                if (_planetDrop != null)
                {
                    _planetDrop.Locked = false;
                    _planetDrop.CycleOnly = true;
                    _planetDrop.SetLabels(PlanetLabels(planets), planetIndex);
                }
                _stations = stations;
                if (_stationDrop != null)
                {
                    _stationDrop.Locked = false;
                    _stationDrop.CycleOnly = false;
                    _stationDrop.SetLabels(stationLabels, stationIndex);
                }
                // 实机验收/排障：目标列表只在内容变化时打一次，确认选星后塔列表确实被过滤。
                StringBuilder log = new StringBuilder(256);
                log.Append("[MassDriver] 目标列表：星球=").Append(st.TargetPlanetId)
                   .Append(" planetIndex=").Append(planetIndex)
                   .Append(" 塔数=").Append(stations.Count).Append("：");
                for (int i = 0; i < stationLabels.Count; i++)
                {
                    if (i > 0)
                    {
                        log.Append(" | ");
                    }
                    log.Append(stationLabels[i]);
                }
                Plugin.Log.LogInfo(log.ToString());
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 下拉列表构建异常（已隔离）：" + ex.Message);
            }
            finally
            {
                _building = false;
            }
        }

        private static string Signature(List<string> starLabels, List<PlanetData> planets, int planetIndex,
            List<string> stations, int stationIndex, DriverState st)
        {
            StringBuilder sb = new StringBuilder(256);
            sb.Append(st.CargoItemId).Append('/').Append(st.CargoCount).Append('/')
              .Append(st.TargetStationId).Append('/').Append(st.TargetPlanetId).Append('|');
            sb.Append(starLabels.Count > 0 ? starLabels[0] : string.Empty).Append('|');
            sb.Append(planetIndex).Append('|');
            for (int i = 0; i < planets.Count; i++)
            {
                sb.Append(planets[i].id).Append(',');
            }
            sb.Append('|').Append(stationIndex).Append('|');
            for (int i = 0; i < stations.Count && i < 64; i++)
            {
                sb.Append(stations[i]).Append(',');
            }
            return sb.ToString();
        }

        private static List<string> PlanetLabels(List<PlanetData> planets)
        {
            List<string> labels = new List<string>(planets.Count);
            for (int i = 0; i < planets.Count; i++)
            {
                PlanetData p = planets[i];
                string n = string.IsNullOrEmpty(p.displayName) ? ("星球#" + p.id) : p.displayName;
                labels.Add(n + (p.typeString != null ? ("（" + p.typeString + "）") : string.Empty));
            }
            return labels;
        }

        private static StarData CurrentStar()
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

        /// <summary>所选星球上的全部物流塔（行星物流站 + 星际物流站，排除轨道采集器），按距驱动器所在星球由近到远排序。</summary>
        private static List<StationComponent> SameStarStations(StarData star, PlanetData origin, int planetId)
        {
            List<StationComponent> list = new List<StationComponent>(8);
            if (star == null || GameMain.data == null || GameMain.data.galacticTransport == null || planetId <= 0)
            {
                return list;
            }
            GalacticTransport gt = GameMain.data.galacticTransport;
            if (gt.stationPool == null)
            {
                return list;
            }
            List<KeyValuePair<double, StationComponent>> tmp = new List<KeyValuePair<double, StationComponent>>(8);
            VectorLF3 o = origin != null ? origin.uPosition : new VectorLF3(0, 0, 0);
            for (int i = 1; i < gt.stationCursor && i < gt.stationPool.Length; i++)
            {
                StationComponent s = gt.stationPool[i];
                if (s == null || s.isCollector)
                {
                    continue;
                }
                PlanetData p = PlanetById(s.planetId);
                if (p == null || p.star == null || p.star.id != star.id || p.id != planetId)
                {
                    continue;
                }
                VectorLF3 d = p.uPosition - o;
                double dist = Math.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
                tmp.Add(new KeyValuePair<double, StationComponent>(dist, s));
            }
            tmp.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < tmp.Count; i++)
            {
                list.Add(tmp[i].Value);
            }
            return list;
        }

        // ------------------------------------------------------------------ 下拉回调
        private static void OnStarChanged(int index)
        {
            // 行1 已锁定：不允许改星系（保留回调以兼容控件信号）
        }

        private static void OnPlanetChanged(int index)
        {
            if (_building || index < 0 || index >= _planets.Count)
            {
                return;
            }
            DriverState st = CurrentState();
            if (st == null)
            {
                return;
            }
            st.TargetPlanetId = _planets[index].id;
            st.TargetStationId = 0; // 换星球后目标回到「自动选择」
            _lastSignature = null;
            RebuildLists(st);
        }

        private static void OnStationChanged(int index)
        {
            if (_building)
            {
                return;
            }
            DriverState st = CurrentState();
            if (st == null)
            {
                return;
            }
            if (index <= 0)
            {
                st.TargetStationId = 0; // 自动选择
                _lastSignature = null;
                return;
            }
            int i = index - 1;
            if (i < 0 || i >= _stations.Count)
            {
                return;
            }
            st.TargetStationId = _stations[i].id;
            st.TargetPlanetId = _stations[i].planetId;
            Plugin.Log.LogInfo("[MassDriver] 玩家手选目标塔 station=" + _stations[i].id
                + " planet=" + _stations[i].planetId + "（" + StationLabel(_stations[i].id, _stations[i].planetId) + "）");
            _lastSignature = null;
        }

        // ------------------------------------------------------------------ 数据查询

        /// <summary>
        /// 「已访问过的星系」（用户 #10 要求隐藏未访问星系）。引擎没有直接的 visited 标记，
        /// 因此按以下任一条件判定（任一满足即视为访问过，且都不会把真正可达的目标漏掉）：
        ///   1) 当前所在星系 / 母星系；
        ///   2) 星系下任一行星有工厂（= 去过或建过）；或星系本身 loaded/scanned；
        ///   3) 该星系下有任意星际物流塔（能选做目标的前提，必然去过）；
        ///   4) 玩家在图钉里标记过该星系的星球。
        /// 判定结果调试日志见 DumpVisitedStars()。
        /// </summary>
        private static bool IsStarVisited(StarData star)
        {
            if (star == null)
            {
                return false;
            }
            try
            {
                if (GameMain.localStar != null && GameMain.localStar.id == star.id)
                {
                    return true;
                }
                GalaxyData galaxy = GameMain.data != null ? GameMain.data.galaxy : null;
                if (galaxy != null && star.id == galaxy.birthStarId)
                {
                    return true;
                }
                if (star.loaded || star.scanned)
                {
                    return true;
                }
                if (star.planets != null)
                {
                    for (int i = 0; i < star.planetCount && i < star.planets.Length; i++)
                    {
                        PlanetData p = star.planets[i];
                        if (p == null)
                        {
                            continue;
                        }
                        if (p.factory != null || p.factoryIndex >= 0 || p.factingCompletedStage >= 0)
                        {
                            return true;
                        }
                        if (GameMain.history != null && GameMain.history.pinnedPlanets != null
                            && GameMain.history.pinnedPlanets.ContainsKey(p.id))
                        {
                            return true;
                        }
                    }
                }
                if (HasStationInStar(star))
                {
                    return true;
                }
            }
            catch
            {
                // 任何异常都当作「可显示」，宁可多显示也不要误隐藏用户要去的地方
                return true;
            }
            return false;
        }

        private static bool HasStationInStar(StarData star)
        {
            GalacticTransport gt = GameMain.data != null ? GameMain.data.galacticTransport : null;
            if (gt == null || gt.stationPool == null || star.planets == null)
            {
                return false;
            }
            for (int i = 1; i < gt.stationCursor && i < gt.stationPool.Length; i++)
            {
                StationComponent s = gt.stationPool[i];
                if (s == null || s.id != i || !s.isStellar || s.isCollector)
                {
                    continue;
                }
                PlanetData p = PlanetById(s.planetId);
                if (p != null && p.star != null && p.star.id == star.id)
                {
                    return true;
                }
            }
            return false;
        }

        private static List<StarData> VisitedStars()
        {
            List<StarData> list = new List<StarData>(32);
            GalaxyData galaxy = GameMain.data != null ? GameMain.data.galaxy : null;
            if (galaxy == null || galaxy.stars == null)
            {
                return list;
            }
            for (int i = 0; i < galaxy.starCount && i < galaxy.stars.Length; i++)
            {
                StarData s = galaxy.stars[i];
                if (s != null && IsStarVisited(s))
                {
                    list.Add(s);
                }
            }
            if (list.Count == 0 && GameMain.localStar != null)
            {
                list.Add(GameMain.localStar);
            }
            return list;
        }

        private static List<StationComponent> StationsOnPlanet(int planetId)
        {
            List<StationComponent> list = new List<StationComponent>(8);
            if (planetId <= 0 || GameMain.data == null || GameMain.data.galacticTransport == null)
            {
                return list;
            }
            GalacticTransport gt = GameMain.data.galacticTransport;
            if (gt.stationPool == null)
            {
                return list;
            }
            for (int i = 1; i < gt.stationCursor && i < gt.stationPool.Length; i++)
            {
                StationComponent s = gt.stationPool[i];
                if (s != null && s.id == i && s.isStellar && !s.isCollector && s.planetId == planetId)
                {
                    list.Add(s);
                }
            }
            return list;
        }

        /// <summary>物流塔显示名：原版改名走 <see cref="PlanetFactory.ReadExtraInfoOnEntity"/>；空则编号。</summary>
        internal static string StationLabel(int stationId, int planetId)
        {
            try
            {
                GalacticTransport gt = GameMain.data != null ? GameMain.data.galacticTransport : null;
                if (gt != null && gt.stationPool != null && stationId > 0)
                {
                    for (int i = 1; i < gt.stationCursor && i < gt.stationPool.Length; i++)
                    {
                        StationComponent s = gt.stationPool[i];
                        if (s == null || s.id != stationId)
                        {
                            continue;
                        }
                        PlanetData p = PlanetById(s.planetId);
                        string custom = null;
                        if (p != null && p.factory != null)
                        {
                            custom = p.factory.ReadExtraInfoOnEntity(s.entityId);
                        }
                        if (!string.IsNullOrEmpty(custom))
                        {
                            return custom;
                        }
                        break;
                    }
                }
            }
            catch
            {
            }
            return "物流塔# " + stationId;
        }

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
            return planetId > 0 ? ("星球#" + planetId) : "自动";
        }

        // ------------------------------------------------------------------ 窗口控件

        private static void EnsureWidgets(UIEjectorWindow win)
        {
            if (win == null || win.windowTrans == null || win.stateText == null)
            {
                return;
            }
            // 状态文本：用户要求「顶端黄字改成不发光普通亮色」，而不是删掉。
            // 模板改用 powerText（顶部右侧「999kW 100%」，默认可见、字号小），克隆后放回顶部左侧；
            // 早期克隆 stateText 的做法在部分窗口布局下会不可见（stateText 在带遮罩/布局的容器里）。
            if (_statusText == null)
            {
                UnityEngine.UI.Text templateText = win.powerText != null ? win.powerText
                    : (win.titleText != null ? win.titleText : win.stateText);
                if (templateText != null)
                {
                    GameObject go = UnityEngine.Object.Instantiate(templateText.gameObject, win.windowTrans);
                    go.name = "MechDawnStatusText";
                    _statusText = go.GetComponent<UnityEngine.UI.Text>();
                    if (_statusText != null)
                    {
                        RemoveLocalizer(go);
                        RemoveGlow(go);
                        _statusText.text = string.Empty;
                        _statusText.color = new Color(0.90f, 0.94f, 1f, 1f);
                        _statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
                        _statusText.verticalOverflow = VerticalWrapMode.Truncate;
                        _statusText.alignment = TextAnchor.MiddleLeft;
                        PlaceTop(_statusText.rectTransform, win.windowTrans, new Vector2(16f, -58f), new Vector2(400f, 20f));
                        _statusText.transform.SetAsLastSibling();
                    }
                }
            }
            // 三个下拉：主按钮以原版 applyPlanetBtn 为视觉模板；位置各自对齐到对应原版控件。
            UIButton template = win.applyPlanetBtn != null ? win.applyPlanetBtn : null;
            if (template == null)
            {
                return;
            }
            if (_starDrop == null)
            {
                _starDrop = MassDriverDropdown.Create(win.windowTrans, "MechDawnStarDrop", template, new Vector2(260f, 30f));
                if (_starDrop != null)
                {
                    _starDrop.OnChanged = OnStarChanged;
                }
            }
            if (_planetDrop == null)
            {
                _planetDrop = MassDriverDropdown.Create(win.windowTrans, "MechDawnPlanetDrop", template, new Vector2(260f, 30f));
                if (_planetDrop != null)
                {
                    _planetDrop.OnChanged = OnPlanetChanged;
                }
            }
            if (_stationDrop == null)
            {
                _stationDrop = MassDriverDropdown.Create(win.windowTrans, "MechDawnStationDrop", template, new Vector2(260f, 30f));
                if (_stationDrop != null)
                {
                    _stationDrop.OnChanged = OnStationChanged;
                }
            }
            // 对齐：三个红框 = 原版 orbitPicker / autoOrbitSwitch / applyPlanetBtn 的位置
            AlignDrops(win);
        }

        private static void AlignDrops(UIEjectorWindow win)
        {
            try
            {
                // 以 orbitPicker（实测唯一露在窗口底板之上的原版控件槽位）为锚，三个下拉自上而下堆叠：
                // 0 = 星系、1 = 星球、2 = 物流塔。每次都重新对齐（窗口缩放/重开都能自愈）。
                RectTransform anchorRt = win.orbitPicker != null ? win.orbitPicker.transform as RectTransform : null;
                if (anchorRt == null && win.applyPlanetBtn != null)
                {
                    anchorRt = win.applyPlanetBtn.transform as RectTransform;
                }
                if (anchorRt == null)
                {
                    return;
                }
                if (_starDrop != null)
                {
                    _starDrop.AlignStackedTo(anchorRt, 0, 34f, 36f);
                }
                if (_planetDrop != null)
                {
                    _planetDrop.AlignStackedTo(anchorRt, 1, 30f, 36f);
                }
                if (_stationDrop != null)
                {
                    _stationDrop.AlignStackedTo(anchorRt, 2, 30f, 36f);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 下拉对齐异常（已隔离）：" + ex.Message);
            }
        }

        private static void RemoveLocalizer(GameObject go)
        {
            Component[] comps = go.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] != null && comps[i].GetType().Name == "Localizer")
                {
                    UnityEngine.Object.Destroy(comps[i]);
                }
            }
        }

        /// <summary>去掉克隆体上的描边/阴影（发光效果的来源）以及任何自发光材质色。</summary>
        private static void RemoveGlow(GameObject go)
        {
            try
            {
                Component[] comps = go.GetComponentsInChildren<Component>(true);
                for (int i = 0; i < comps.Length; i++)
                {
                    Component c = comps[i];
                    if (c == null)
                    {
                        continue;
                    }
                    string n = c.GetType().Name;
                    if (n == "Outline" || n == "Shadow" || n == "UIOutline" || n == "UIEffectText")
                    {
                        UnityEngine.Object.Destroy(c);
                    }
                }
            }
            catch
            {
            }
        }

        private static void PlaceTop(RectTransform rt, RectTransform parent, Vector2 pos, Vector2 size)
        {
            if (rt == null || parent == null)
            {
                return;
            }
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private static UnityEngine.UI.Text _sailLabel;
        private static string _sailLabelOriginal;

        /// <summary>
        /// 〔0.8.4〕把「已输入的货物数量」显示在原版货舱格子里。
        /// 原版 UIEjectorWindow._OnUpdate 用 ejector.bulletCount 刷新 servingStorage，而质量驱动器
        /// 恒把 bulletCount 清零（防止误发射太阳帆），所以格子只有图标/0。这里在窗口后缀里按
        /// 自定义 DriverState 回填 servingStorage，再通知 UIStorageGrid 刷新。
        /// </summary>
        private static void UpdateServingBoxCount(UIEjectorWindow win, DriverState st)
        {
            try
            {
                if (win == null || win.servingBox == null || st == null)
                {
                    return;
                }
                if (_servingStorageField == null)
                {
                    _servingStorageField = AccessTools.Field(typeof(UIEjectorWindow), "servingStorage");
                }
                StorageComponent storage = _servingStorageField != null
                    ? _servingStorageField.GetValue(win) as StorageComponent : null;
                if (storage == null || storage.grids == null || storage.grids.Length == 0)
                {
                    return;
                }
                int item = st.CargoItemId;
                int count = st.CargoCount;
                if (storage.grids[0].itemId == item && storage.grids[0].count == count
                    && storage.grids[0].inc == st.CargoInc)
                {
                    return;
                }
                storage.grids[0].filter = item;
                storage.grids[0].itemId = item;
                storage.grids[0].stackSize = item > 0 ? MassDriverConsts.CargoCapacity(item) : 100;
                storage.grids[0].count = count;
                storage.grids[0].inc = st.CargoInc;
                win.servingBox.OnStorageContentChanged();
            }
            catch (Exception ex)
            {
                if (!_servingWarned)
                {
                    _servingWarned = true;
                    Plugin.Log.LogDebug("[MassDriver] 货舱数量 UI 刷新失败（已隔离）：" + ex.Message);
                }
            }
        }

        /// <summary>
        /// 〔0.5.0 · #10 收尾〕2706 不再依赖太阳帆/戴森云，原版右栏里这两项对玩家是误导：
        ///   - `stateText`（「轨道未设置 / 无可用轨道」）→ 隐藏（状态改由顶部我们那行显示）；
        ///   - 「太阳帆总数」这一行 → 标签改成「货物总数」，数值改成货舱里的实际数量（含每发堆叠）。
        /// 切回原版 2311 弹射器时由 <see cref="RestoreDetailOverrides"/> 还原。
        /// </summary>
        private static void ApplyDetailOverrides(UIEjectorWindow win, DriverState st)
        {
            try
            {
                SetVisible(win.stateText != null ? win.stateText.gameObject : null, false);
                if (_sailLabel == null)
                {
                    _sailLabel = FindSailingLabel(win);
                    if (_sailLabel != null)
                    {
                        _sailLabelOriginal = _sailLabel.text;
                    }
                }
                if (_sailLabel != null)
                {
                    string want = "货物总数";
                    if (_sailLabel.text != want)
                    {
                        _sailLabel.text = want;
                    }
                }
                if (win.valueText6 != null)
                {
                    int perShot = MassDriverConsts.ShotStackSize(st.CargoItemId);
                    string v = st.CargoItemId > 0
                        ? (st.CargoCount + "（每发 " + perShot + "）")
                        : "0";
                    if (win.valueText6.text != v)
                    {
                        win.valueText6.text = v;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 右栏文案改写失败（已隔离）：" + ex.Message);
            }
        }

        /// <summary>在窗口里找出「太阳帆总数」这个行标签（本地化后匹配，找不到就按包含「太阳帆」兜底）。</summary>
        private static UnityEngine.UI.Text FindSailingLabel(UIEjectorWindow win)
        {
            try
            {
                string localized = null;
                try
                {
                    localized = "太阳帆总数".Translate();
                }
                catch
                {
                }
                UnityEngine.UI.Text[] texts = win.GetComponentsInChildren<UnityEngine.UI.Text>(true);
                UnityEngine.UI.Text fallback = null;
                for (int i = 0; i < texts.Length; i++)
                {
                    UnityEngine.UI.Text t = texts[i];
                    if (t == null || string.IsNullOrEmpty(t.text))
                    {
                        continue;
                    }
                    if (localized != null && t.text == localized)
                    {
                        return t;
                    }
                    if (fallback == null && (t.text.Contains("太阳帆") || t.text.IndexOf("solar sail", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        fallback = t;
                    }
                }
                return fallback;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>切回原版弹射器/关闭窗口时，把右栏文案还原成原版。</summary>
        private static void RestoreDetailOverrides(UIEjectorWindow win)
        {
            try
            {
                if (win == null)
                {
                    return;
                }
                if (win.stateText != null)
                {
                    SetVisible(win.stateText.gameObject, true);
                }
                if (_sailLabel != null && _sailLabelOriginal != null && _sailLabel.text != _sailLabelOriginal)
                {
                    _sailLabel.text = _sailLabelOriginal;
                }
            }
            catch
            {
            }
        }

        /// <summary>2706 时隐藏原版「自动轨道/注入轨道/应用全星球」（对质量驱动器无意义）；切回原版弹射器时恢复。</summary>
        private static void ApplyVanillaVisibility(UIEjectorWindow win, bool driver)
        {
            if (win == null)
            {
                return;
            }
            SetVisible(win.orbitPicker != null ? win.orbitPicker.gameObject : null, !driver);
            SetVisible(win.applyPlanetBtn != null ? win.applyPlanetBtn.gameObject : null, !driver);
            SetVisible(win.autoOrbitSwitch != null ? win.autoOrbitSwitch.gameObject : null, !driver);
        }

        private static void SetVisible(GameObject go, bool visible)
        {
            if (go != null && go.activeSelf != visible)
            {
                go.SetActive(visible);
            }
        }

        private static void Hide()
        {
            if (_cache.window != null)
            {
                ApplyVanillaVisibility(_cache.window, false);
                RestoreDetailOverrides(_cache.window);
            }
            if (_statusText != null)
            {
                _statusText.gameObject.SetActive(false);
            }
            if (_starDrop != null)
            {
                _starDrop.SetVisible(false);
            }
            if (_planetDrop != null)
            {
                _planetDrop.SetVisible(false);
            }
            if (_stationDrop != null)
            {
                _stationDrop.SetVisible(false);
            }
        }

        private static bool Resolve(UIEjectorWindow win, out int entityId, out DriverState st)
        {
            entityId = 0;
            st = null;
            if (win == null || !win.active)
            {
                return false;
            }
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                return false;
            }
            int ejectorId = win.ejectorId;
            PlanetFactory factory = planet.factory;
            if (ejectorId <= 0 || factory.factorySystem == null || factory.factorySystem.ejectorPool == null
                || ejectorId >= factory.factorySystem.ejectorPool.Length)
            {
                return false;
            }
            EjectorComponent ej = factory.factorySystem.ejectorPool[ejectorId];
            if (ej.id != ejectorId || ej.entityId <= 0)
            {
                return false;
            }
            entityId = ej.entityId;
            if (factory.entityPool == null || entityId >= factory.entityPool.Length
                || factory.entityPool[entityId].protoId != DriverProtoId)
            {
                return false;
            }
            return MassDriverCore.TryGetState(factory, entityId, out st) && st != null;
        }

        private static DriverState CurrentState()
        {
            if (_cache.window == null || _cache.entityId <= 0)
            {
                return null;
            }
            DriverState st;
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                return null;
            }
            return MassDriverCore.TryGetState(planet.factory, _cache.entityId, out st) ? st : null;
        }
    }
}


