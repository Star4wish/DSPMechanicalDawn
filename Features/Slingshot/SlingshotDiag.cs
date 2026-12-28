using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕诊断入口（供 Lead 的 Core/DevConsole 命令分发调用；本类不直接注册命令）。
    ///
    /// 建议 Lead 挂的命令与参数（均在 DevConsole 的命令通道里执行）：
    ///   sling                      → <see cref="DumpStatus"/>      总览：配置/航行阶段/玩家/能量/建筑数
    ///   slingbuildings             → <see cref="DumpBuildings"/>   全部 2715 建筑（星球/实体/目标/状态）
    ///   slingvoyage                → <see cref="DumpVoyage"/>      航行细节（阶段/目标/距离/能量/速度）
    ///   slingtargets               → <see cref="DumpTargets"/>     候选目标星系/行星 + AU/ly/预计航时
    ///   slingtarget &lt;planetId&gt;  → <see cref="SetTarget"/>        给当前星球的 2715 设置目标行星
    ///   slinglaunch [planetId]     → <see cref="Launch"/>          设置目标并尝试发射（需站在建筑触发距离内）
    ///   slingabort                 → <see cref="AbortVoyage"/>     中止当前航行（测试用）
    ///   slingenergy                → <see cref="DumpEnergy"/>      〔0.12.0〕能耗/电网状态（固定3s、所需功率、发电/储能两分支）
    ///   （0.12.0 移除）slingsave / slingreset → 旧侧车/读档复位已回滚，入口保留仅为兼容旧 dispatch，返回"已移除"
    /// 所有方法都返回可直接 append 到 DevConsole 输出的多行字符串，且不抛异常。
    /// </summary>
    internal static class SlingshotDiag
    {
        /// <summary>总览。</summary>
        internal static string DumpStatus()
        {
            StringBuilder sb = new StringBuilder(512);
            try
            {
                sb.AppendLine("[Slingshot] 引力弹弓 2715 状态");
                sb.AppendLine("  Enabled=" + SlingshotConfig.Enabled
                    + " Installed=" + SlingshotFeature.Installed
                    + " Speed=" + SlingshotConfig.SpeedAU.ToString("0.##") + "AU/s"
                    + " Charge=" + SlingshotConfig.ChargeSeconds.ToString("0.##") + "s"
                    + " Trigger=" + SlingshotConfig.TriggerMeters.ToString("0.##") + "m"
                    + " Arrive=" + SlingshotConfig.ArriveThreshold.ToString("0") + "u");
                sb.AppendLine("  Energy: PowerGW=" + SlingshotConfig.PowerGW.ToString("0.##")
                    + " enabled=" + SlingshotEnergy.Enabled
                    + " active=" + SlingshotEnergy.Active
                    + " 固定蓄能=" + SlingshotConfig.ChargeSeconds.ToString("0.#") + "s"
                    + "（门槛：发电≥所需功率 或 储能≥总能耗，二者其一）"
                    + (SlingshotEnergy.Active && SlingshotEnergy.CurrentPlan != null
                        ? (" 计划总能耗=" + SlingshotEnergy.FormatEnergy(SlingshotEnergy.CurrentPlan.TotalJ)
                            + " 所需功率=" + SlingshotEnergy.FormatPowerFromPerTick(
                                SlingshotEnergy.CurrentPlan.RequiredPowerPerTick)
                            + " 门槛=" + (SlingshotEnergy.CurrentPlan.GateByGeneration ? "发电达标" : "储能达标")
                            + " 供电率=" + (SlingshotEnergy.LastRatio * 100.0).ToString("0") + "%")
                        : string.Empty));
                sb.AppendLine("  Voyage: Phase=" + SlingshotVoyage.Phase
                    + " SourcePlanet=" + SlingshotVoyage.SourcePlanetId
                    + " SourceEntity=" + SlingshotVoyage.SourceEntityId
                    + " Target=" + SlingshotVoyage.TargetPlanetId
                    + "（" + SlingshotBuildingCore.PlanetName(SlingshotVoyage.TargetPlanetId) + "）");
                Player player = GameMain.mainPlayer;
                if (player != null)
                {
                    double altitude = -1.0;
                    PlanetData planet = GameMain.localPlanet;
                    if (planet != null)
                    {
                        altitude = (player.uPosition - planet.uPosition).magnitude - planet.realRadius;
                    }
                    sb.AppendLine("  Player: uPos=" + player.uPosition.ToString()
                        + " movementState=" + player.movementState
                        + " sailing=" + player.sailing + " warping=" + player.warping
                        + " warpState=" + player.warpState.ToString("0.###")
                        + " warpCommand=" + player.warpCommand
                        + " |uVel|=" + player.uVelocity.magnitude.ToString("0")
                        + (altitude >= 0 ? (" altitude=" + altitude.ToString("0") + "u") : " altitude=(不在行星)"));
                    if (player.mecha != null)
                    {
                        sb.AppendLine("  Mecha: coreEnergy=" + player.mecha.coreEnergy.ToString("0")
                            + " cap=" + player.mecha.coreEnergyCap.ToString("0")
                            + " thrusterLevel=" + player.mecha.thrusterLevel
                            + " maxWarpSpeed=" + player.mecha.maxWarpSpeed.ToString("0")
                            + " E1注资=" + SlingshotConfig.EnergyInjection);
                    }
                }
                sb.AppendLine("  Buildings(注册数)=" + SlingshotBuildingCore.StateCount);
                List<SlingshotBuildingState> list = SnapshotAll();
                for (int i = 0; i < list.Count && i < 32; i++)
                {
                    SlingshotBuildingState st = list[i];
                    sb.AppendLine("   · planet=" + st.PlanetId + " entity=" + st.EntityId
                        + " ejector=" + st.EjectorId
                        + " target=" + st.TargetPlanetId + "（" + st.TargetLabel() + "）"
                        + " status=" + st.Status);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("  [异常] " + ex.GetType().Name + ": " + ex.Message);
            }
            return sb.ToString();
        }

        /// <summary>全部 2715 建筑明细（含 EjectorComponent 关键字段，实机验收"永不发射太阳帆"用）。</summary>
        internal static string DumpBuildings()
        {
            StringBuilder sb = new StringBuilder(768);
            try
            {
                sb.AppendLine("[Slingshot] 2715 建筑明细（" + SlingshotBuildingCore.StateCount + " 座）");
                List<SlingshotBuildingState> list = SnapshotAll();
                for (int i = 0; i < list.Count; i++)
                {
                    SlingshotBuildingState st = list[i];
                    sb.AppendLine("  #" + i + " planet=" + st.PlanetId + " entity=" + st.EntityId
                        + " ejector=" + st.EjectorId
                        + " target=" + st.TargetPlanetId + " status=" + st.Status);
                    PlanetFactory factory = SlingshotVoyage.FindFactory(st.PlanetId);
                    if (factory == null || factory.factorySystem == null || factory.factorySystem.ejectorPool == null)
                    {
                        sb.AppendLine("      factory/ejectorPool 未加载（玩家不在该星球）");
                        continue;
                    }
                    EjectorComponent[] pool = factory.factorySystem.ejectorPool;
                    if (st.EjectorId <= 0 || st.EjectorId >= pool.Length || pool[st.EjectorId].id != st.EjectorId)
                    {
                        sb.AppendLine("      ejector 不存在（实体可能已被拆除）");
                        continue;
                    }
                    EjectorComponent ej = pool[st.EjectorId];
                    sb.AppendLine("      ejector: bulletId=" + ej.bulletId + " bulletCount=" + ej.bulletCount
                        + " orbitId=" + ej.orbitId + " runtimeOrbitId=" + ej.runtimeOrbitId
                        + " autoOrbit=" + ej.autoOrbit + " direction=" + ej.direction + " time=" + ej.time
                        + " fired=" + ej.fired + " chargeSpend=" + ej.chargeSpend + " coldSpend=" + ej.coldSpend);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("  [异常] " + ex.GetType().Name + ": " + ex.Message);
            }
            return sb.ToString();
        }

        /// <summary>航行细节（巡航距离/剩余时间/能量，实机验收用）。</summary>
        internal static string DumpVoyage()
        {
            StringBuilder sb = new StringBuilder(512);
            try
            {
                sb.AppendLine("[Slingshot] 航行细节");
                sb.AppendLine("  Phase=" + SlingshotVoyage.Phase
                    + " IsActive=" + SlingshotVoyage.IsActive
                    + " IsCharging=" + SlingshotVoyage.IsCharging
                    + " PhaseStartTick=" + SlingshotVoyage.PhaseStartTick
                    + " nowTick=" + SlingshotBuildingCore.CurrentTick);
                sb.AppendLine("  Source: planet=" + SlingshotVoyage.SourcePlanetId
                    + " entity=" + SlingshotVoyage.SourceEntityId);
                sb.AppendLine("  Target: planet=" + SlingshotVoyage.TargetPlanetId
                    + "（" + SlingshotBuildingCore.PlanetName(SlingshotVoyage.TargetPlanetId) + "）");
                Player player = GameMain.mainPlayer;
                PlanetData target = SlingshotVoyage.TargetPlanet;
                if (player != null && target != null)
                {
                    double dist = (target.uPosition - player.uPosition).magnitude;
                    double surface = dist - target.realRadius;
                    double speed = SlingshotVoyage.PredictedCruiseSpeedU();
                    double eta = speed > 0 ? surface / speed : 0;
                    sb.AppendLine("  距目标: center=" + dist.ToString("0") + "u surface=" + surface.ToString("0") + "u"
                        + "（" + (dist / SlingshotConsts.AU).ToString("0.000") + " AU）"
                        + " 预计剩余=" + SlingshotConsts.FormatEta(dist / SlingshotConsts.AU, speed));
                    double warpBonus = 0.0;
                    try
                    {
                        if (player.controller != null && player.controller.actionSail != null)
                        {
                            warpBonus = player.controller.actionSail.currentWarpSpeed;
                        }
                    }
                    catch
                    {
                    }
                    sb.AppendLine("  速度: 基础=" + SlingshotConfig.SpeedAU.ToString("0.##") + "AU/s("
                        + SlingshotConsts.CruiseSpeedU.ToString("0") + "u/s)"
                        + " 曲速贡献=" + warpBonus.ToString("0") + "u/s"
                        + " 有效=" + speed.ToString("0") + "u/s"
                        + "（" + (speed / SlingshotConsts.AU).ToString("0.##") + " AU/s / "
                        + (speed / SlingshotConsts.LightYear).ToString("0.00") + " ly/s）"
                        + " 实际|uVel|=" + player.uVelocity.magnitude.ToString("0")
                        + " warpState=" + player.warpState.ToString("0.###")
                        + " warpCommand=" + player.warpCommand);
                    if (player.mecha != null)
                    {
                        sb.AppendLine("  能量: coreEnergy=" + player.mecha.coreEnergy.ToString("0")
                            + " / cap=" + player.mecha.coreEnergyCap.ToString("0")
                            + " ratio=" + (player.mecha.coreEnergyCap > 0
                                ? (player.mecha.coreEnergy / player.mecha.coreEnergyCap).ToString("0.000") : "-"));
                    }
                }
                else if (player != null)
                {
                    sb.AppendLine("  距目标: 无（未选择目标）");
                }
                // 〔0.11.0 · issue#3〕能耗/电网实时状态
                sb.AppendLine(SlingshotEnergy.DumpEnergy());
            }
            catch (Exception ex)
            {
                sb.AppendLine("  [异常] " + ex.GetType().Name + ": " + ex.Message);
            }
            return sb.ToString();
        }

        /// <summary>候选目标列表（验证含本星系、按距离排序、排除弹弓/当前所在星球；距离/ETA 文案）。</summary>
        internal static string DumpTargets()
        {
            StringBuilder sb = new StringBuilder(1024);
            try
            {
                StarData current = SlingshotBuildingCore.CurrentStar();
                // 与窗口一致：排除弹弓所在星球；当前没有 2715 时退回排除玩家当前所在星球。
                SlingshotBuildingState localBuilding = FirstBuildingOnCurrentPlanet();
                int excludePlanetId = localBuilding != null
                    ? localBuilding.PlanetId
                    : (GameMain.localPlanet != null ? GameMain.localPlanet.id : 0);
                sb.AppendLine("[Slingshot] 候选目标（当前星系=" + SlingshotBuildingCore.StarName(current)
                    + "，含本星系；已排除当前星球"
                    + (excludePlanetId > 0 ? (" #" + excludePlanetId) : string.Empty) + "）");
                List<StarData> stars = SlingshotBuildingCore.CandidateStars();
                for (int i = 0; i < stars.Count && i < 32; i++)
                {
                    StarData s = stars[i];
                    double ly = SlingshotBuildingCore.StarDistanceLY(current, s);
                    sb.AppendLine("  星系 #" + i + " " + SlingshotBuildingCore.StarName(s)
                        + " id=" + s.id + (current != null && s.id == current.id ? "（本星系）" : string.Empty)
                        + " 距=" + ly.ToString("0.00") + " ly");
                    List<PlanetData> planets = SlingshotBuildingCore.PlanetsOfStar(s, excludePlanetId);
                    for (int j = 0; j < planets.Count && j < 16; j++)
                    {
                        PlanetData p = planets[j];
                        double au = SlingshotBuildingCore.PlanetDistanceAU(p);
                        sb.AppendLine("      行星 " + p.id + " " + SlingshotBuildingCore.PlanetName(p.id)
                            + " type=" + p.typeString + " 距=" + au.ToString("0.0") + " AU 预计="
                            + SlingshotVoyage.EtaText(au));
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("  [异常] " + ex.GetType().Name + ": " + ex.Message);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 〔run6 验收修复〕当前原版弹射器窗口的控件显隐状态：本 MOD 3 行控件、原版控件期望值、
        /// 以及"仍可见的原版文本"泄漏检查（2715 下期望 0）。
        /// </summary>
        internal static string DumpUI()
        {
            return SlingshotWindow.DumpUIState();
        }

        /// <summary>〔0.12.0 · issue#3〕能耗/电网状态（固定 3s 蓄能、所需功率、发电/储能两分支）。</summary>
        internal static string DumpEnergy()
        {
            return SlingshotEnergy.DumpEnergy();
        }

        /// <summary>〔0.12.0 已移除〕0.11.0 的航行快照侧车随 issue#2 回滚整套删除；保留入口仅为兼容旧 DevConsole dispatch。</summary>
        internal static string DumpSave()
        {
            return "[Slingshot] slingsave 已移除：0.11.0 的玩家级航行快照侧车已随 issue#2 回滚（0.12.0 改为自然继承，不再写侧车文件）。\n";
        }

        /// <summary>〔0.12.0 已移除〕读档安全复位随 issue#2 回滚；保留入口仅为兼容旧 DevConsole dispatch。</summary>
        internal static string ResetVoyage()
        {
            return "[Slingshot] slingreset 已移除：读档安全复位已随 issue#2 回滚（0.12.0 不再把玩家传回地面；中止仅清状态）。\n";
        }

        /// <summary>给当前星球的第一座 2715 设置目标行星。</summary>
        internal static string SetTarget(int planetId)
        {
            try
            {
                SlingshotBuildingState st = FirstBuildingOnCurrentPlanet();
                if (st == null)
                {
                    return "[Slingshot] 当前星球没有已注册的 2715 建筑（先打开一次建筑 UI 或先发射过）";
                }
                string reason;
                if (!SlingshotBuildingCore.IsTargetValid(planetId, st.PlanetId, out reason))
                {
                    return "[Slingshot] 目标非法: " + reason;
                }
                st.TargetPlanetId = planetId;
                PlanetData target = SlingshotBuildingCore.PlanetById(planetId);
                st.TargetStarId = target != null && target.star != null ? target.star.id : 0;
                Plugin.Log.LogInfo("[Slingshot] DevConsole 设置目标: entity=" + st.EntityId + " planet=" + planetId);
                return "[Slingshot] 已设置目标 entity=" + st.EntityId + " → " + SlingshotBuildingCore.PlanetName(planetId);
            }
            catch (Exception ex)
            {
                return "[Slingshot] SetTarget 异常: " + ex.Message;
            }
        }

        /// <summary>设置目标并立即尝试发射（需玩家站在建筑触发距离内、机甲核心 ≥ Ⅱ）。</summary>
        internal static string Launch(int planetId)
        {
            StringBuilder sb = new StringBuilder(256);
            try
            {
                SlingshotBuildingState st = FirstBuildingOnCurrentPlanet();
                if (st == null)
                {
                    return "[Slingshot] 当前星球没有已注册的 2715 建筑";
                }
                if (planetId > 0)
                {
                    string reason;
                    if (!SlingshotBuildingCore.IsTargetValid(planetId, st.PlanetId, out reason))
                    {
                        return "[Slingshot] 目标非法: " + reason;
                    }
                    st.TargetPlanetId = planetId;
                    PlanetData target = SlingshotBuildingCore.PlanetById(planetId);
                    st.TargetStarId = target != null && target.star != null ? target.star.id : 0;
                }
                PlanetFactory factory = SlingshotVoyage.FindFactory(st.PlanetId);
                string message;
                bool ok = SlingshotVoyage.TryStartCharge(factory, st, out message);
                SlingshotWindow.NotifyLaunchResult(ok
                    ? ("已开始蓄能：请留在建筑 " + SlingshotConfig.TriggerMeters.ToString("0.#") + " m 内")
                    : message);
                sb.AppendLine("[Slingshot] 发射 " + (ok ? "已开始蓄能" : "被拒绝") + "：" + message);
                sb.AppendLine("  entity=" + st.EntityId + " target=" + st.TargetPlanetId
                    + "（" + SlingshotBuildingCore.PlanetName(st.TargetPlanetId) + "）");
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "[Slingshot] Launch 异常: " + ex.Message;
            }
        }

        /// <summary>中止当前航行（诊断用）。</summary>
        internal static string AbortVoyage()
        {
            try
            {
                if (!SlingshotVoyage.Occupied)
                {
                    return "[Slingshot] 当前没有进行中的航行";
                }
                SlingshotVoyage.Abort("DevConsole 手动中止", false);
                return "[Slingshot] 已中止航行";
            }
            catch (Exception ex)
            {
                return "[Slingshot] Abort 异常: " + ex.Message;
            }
        }

        // ------------------------------------------------------------------ 工具

        private static SlingshotBuildingState FirstBuildingOnCurrentPlanet()
        {
            try
            {
                PlanetData planet = GameMain.localPlanet;
                PlanetFactory factory = planet != null ? planet.factory : null;
                if (factory == null || factory.entityPool == null)
                {
                    return null;
                }
                for (int i = 1; i < factory.entityCursor && i < factory.entityPool.Length; i++)
                {
                    if (factory.entityPool[i].id != i || factory.entityPool[i].protoId != (short)SlingshotConsts.ItemId)
                    {
                        continue;
                    }
                    SlingshotBuildingState st = SlingshotBuildingCore.TryRegister(factory, i);
                    if (st != null)
                    {
                        return st;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>把全部工厂里已注册的 2715 状态汇总成列表（诊断用）。</summary>
        private static List<SlingshotBuildingState> SnapshotAll()
        {
            List<SlingshotBuildingState> list = new List<SlingshotBuildingState>();
            try
            {
                GameData data = GameMain.data;
                if (data == null || data.factories == null)
                {
                    return list;
                }
                for (int i = 0; i < data.factoryCount && i < data.factories.Length; i++)
                {
                    PlanetFactory f = data.factories[i];
                    if (f != null && f.planet != null)
                    {
                        SlingshotBuildingCore.SnapshotPlanet(f.planet.id, list);
                    }
                }
            }
            catch
            {
            }
            return list;
        }
    }
}
