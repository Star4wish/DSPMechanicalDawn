using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕2715 的工厂私有存档段常量。
    /// 挂载方式与 2706 质量驱动器一致：由 `Core/FactorySaveSection` 统一容器按 magic 分派读，
    /// 本特性只注册「怎么写 / 怎么读」，不自己 Postfix FactorySystem.Export/Import
    /// （两段各自 Postfix 会因注册顺序不确定而错位坏档，见 Core/FactorySaveSection.cs 注释）。
    /// </summary>
    internal static class SlingshotSaveConsts
    {
        /// <summary>'S''L''N''G'：容器段里本特性的 featureMagic。</summary>
        internal const uint SaveMagic = 0x534C4E47u;

        /// <summary>本特性 payload 版本号（以后加字段放末尾并升版本）。</summary>
        internal const byte SaveVersion = 1;

        /// <summary>段内条目上限（防坏档把内存撑爆）。</summary>
        internal const int MaxEntries = 100000;
    }

    /// <summary>一条存档记录：目标行星 ID。存档键 = 工厂（星球）+ entityId。</summary>
    internal sealed class SlingshotSaveEntry
    {
        internal int EntityId;
        internal int TargetPlanetId;
    }

    /// <summary>
    /// 2715 存档私有段的读写（**由 Core/FactorySaveSection 统一容器按 magic `SLNG` 分派调用**）。
    ///
    /// payload 格式：
    ///   byte  Version = 1
    ///   int32 Count
    ///   Count × { int32 entityId; int32 targetPlanetId }
    /// </summary>
    internal static class SlingshotSaveState
    {
        /// <summary>读档暂存：Import 时先按 entityId 收好，等建筑第一次被扫到（TryRegister）再落到运行态。</summary>
        private static readonly ConditionalWeakTable<FactorySystem, Dictionary<int, SlingshotSaveEntry>> Pending =
            new ConditionalWeakTable<FactorySystem, Dictionary<int, SlingshotSaveEntry>>();

        // ------------------------------------------------------------------ 写

        internal static void Write(BinaryWriter w, FactorySystem fs)
        {
            if (w == null || fs == null)
            {
                return;
            }
            List<SlingshotBuildingState> list = new List<SlingshotBuildingState>();
            int planetId = fs.planet != null ? fs.planet.id : 0;
            if (planetId > 0)
            {
                SlingshotBuildingCore.SnapshotPlanet(planetId, list);
            }
            w.Write(SlingshotSaveConsts.SaveVersion);
            // 先滤掉非法项再写 count（否则读侧按 count 多读整段错位）。
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null || list[i].EntityId <= 0)
                {
                    list.RemoveAt(i);
                    continue;
                }
                // 工厂已加载时校验实体仍在：建筑被拆掉后要丢掉旧记录，避免读档时 entityId 复用把目标串到新建筑上。
                PlanetFactory sameFactory = SlingshotBuildingCore.FindFactory(list[i].PlanetId);
                if (sameFactory != null && !SlingshotBuildingCore.EntityAlive(sameFactory, list[i].EntityId))
                {
                    list.RemoveAt(i);
                }
            }
            w.Write(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                SlingshotBuildingState st = list[i];
                w.Write(st.EntityId);
                w.Write(st.TargetPlanetId);
            }
        }

        // ------------------------------------------------------------------ 读

        internal static bool TryRead(BinaryReader r, FactorySystem fs, out string reason)
        {
            reason = string.Empty;
            if (r == null || fs == null)
            {
                reason = "参数为空";
                return false;
            }
            byte version = r.ReadByte();
            if (version != SlingshotSaveConsts.SaveVersion)
            {
                reason = "段版本 " + version + " ≠ " + SlingshotSaveConsts.SaveVersion;
                return false;
            }
            int count = r.ReadInt32();
            if (count < 0 || count > SlingshotSaveConsts.MaxEntries)
            {
                reason = "条目数异常 " + count;
                return false;
            }
            if (count == 0)
            {
                reason = "本工厂没有 2715 记录";
                return true;
            }
            Dictionary<int, SlingshotSaveEntry> dict = new Dictionary<int, SlingshotSaveEntry>(count);
            for (int i = 0; i < count; i++)
            {
                SlingshotSaveEntry e = new SlingshotSaveEntry();
                e.EntityId = r.ReadInt32();
                e.TargetPlanetId = r.ReadInt32();
                if (e.EntityId > 0)
                {
                    dict[e.EntityId] = e;
                }
            }
            Pending.Remove(fs);
            Pending.Add(fs, dict);
            reason = "读取 " + dict.Count + " 条 2715 记录（待实体扫描时恢复）";
            return true;
        }

        /// <summary>把读档记录落到运行期状态（建筑首次被扫到时调用）。</summary>
        internal static void ApplyPending(PlanetFactory factory, SlingshotBuildingState st)
        {
            if (factory == null || factory.factorySystem == null || st == null)
            {
                return;
            }
            try
            {
                Dictionary<int, SlingshotSaveEntry> dict;
                if (!Pending.TryGetValue(factory.factorySystem, out dict) || dict == null)
                {
                    return;
                }
                SlingshotSaveEntry e;
                if (!dict.TryGetValue(st.EntityId, out e) || e == null)
                {
                    return;
                }
                dict.Remove(st.EntityId);
                st.TargetPlanetId = e.TargetPlanetId;
                PlanetData target = SlingshotBuildingCore.PlanetById(e.TargetPlanetId);
                st.TargetStarId = target != null && target.star != null ? target.star.id : 0;
                Plugin.Log.LogInfo("[Slingshot] 读档恢复：entity=" + st.EntityId
                    + " target=" + st.TargetPlanetId + "（" + SlingshotBuildingCore.PlanetName(st.TargetPlanetId) + "）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 读档记录恢复异常（已隔离）：" + ex.Message);
            }
        }

        /// <summary>读档开始时清掉本工厂上一次的暂存（防止同进程重复读档残留）。</summary>
        internal static void ClearPending(FactorySystem fs)
        {
            if (fs == null)
            {
                return;
            }
            try
            {
                Pending.Remove(fs);
            }
            catch
            {
            }
        }

        /// <summary>注册到 Core/FactorySaveSection 统一容器（Feature Install 时调用一次）。</summary>
        internal static void Register()
        {
            try
            {
                FactorySaveSection.Register(
                    SlingshotSaveConsts.SaveMagic,
                    "Slingshot(2715)",
                    delegate(BinaryWriter w, FactorySystem fs)
                    {
                        if (!SlingshotConfig.Enabled)
                        {
                            return;
                        }
                        Write(w, fs);
                    },
                    delegate(BinaryReader r, FactorySystem fs)
                    {
                        string reason;
                        bool ok = TryRead(r, fs, out reason);
                        if (ok)
                        {
                            Plugin.Log.LogInfo("[Slingshot] 存档私有段：" + reason);
                        }
                        else
                        {
                            Plugin.Log.LogInfo("[Slingshot] 存档私有段未读取（" + reason + "），按空状态启动");
                        }
                    });
                FactorySaveSection.RegisterImportBegin(delegate(FactorySystem fs)
                {
                    if (fs != null && fs.planet != null)
                    {
                        SlingshotBuildingCore.ClearPlanet(fs.planet.id);
                    }
                    ClearPending(fs);
                });
                Plugin.Log.LogInfo("[Slingshot] 已注册工厂私有段 magic=SLNG（2715 目标行星存档）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 注册工厂私有段失败（目标不落盘，不影响加载）：" + ex);
            }
        }
    }
}
