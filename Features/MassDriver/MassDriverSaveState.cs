using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 2706 存档私有段的常量（设计 §12.8.1：先写 version=1，以后加字段放末尾）。
    ///
    /// 挂载方式（v0.5.1 起）：本特性的段由 `Core/FactorySaveSection` 统一容器管理，
    /// `SaveMagic` 作为容器里的 **featureMagic**（`MDRV`），payload 内只写自己的版本号 + 数据。
    /// 为什么不是每个特性自己 Postfix `FactorySystem.Export/Import`：2705 与 2706 两个 Postfix 的注册时机
    /// 不同（PatchAll vs 运行时 harmony.Patch），无法保证 Export 追加顺序 == Import 读取顺序，
    /// 一旦错位就会把别的段当自己的数据读 → 后续引擎数据整体错位、读档坏档（实测 0.2.0）。
    /// 容器固定注册顺序 + 读侧按 magic 分派后，顺序与补丁注册时机无关。
    /// </summary>
    internal static class MassDriverSaveConsts
    {
        /// <summary>'M''D''R''V'：容器段里本特性的 featureMagic。</summary>
        internal const uint SaveMagic = 0x4D445256u;

        /// <summary>本特性 payload 的版本号（v2：末尾新增 brakeNetCount）。</summary>
        internal const byte SaveVersion = 2;

        /// <summary>段内条目数上限（防坏档把内存撑爆）。</summary>
        internal const int MaxEntries = 200000;

        /// <summary>单个 tick 计数字段上限（24 分钟），用于钳制坏档。</summary>
        internal const int MaxTicksField = 86400;
    }

    /// <summary>
    /// 一台 2706 的存档记录。存档键 = 工厂（星球）+ entityId；目标塔只存 planetId + stationId，
    /// gid 不落盘（设计 §12.5.5：塔被拆/重建后索引会变，读档后按 planetId+stationId 重新解析）。
    /// 字段顺序对应设计 §12.8.1 的字段表。
    /// </summary>
    internal sealed class DriverSaveEntry
    {
        internal int EntityId;
        internal int CargoItemId;
        internal int CargoCount;
        internal int CargoInc;
        internal int SailCount;
        internal int TargetPlanetId;
        internal int TargetStationId;
        /// <summary>0 = 帆模式，1 = 减速网模式（上一次/本次装填的模式）。</summary>
        internal byte BrakeMode;
        internal byte LaunchPending;
        internal int SailCost;
        internal byte NetTaken;
        internal int NetItemId;
        internal int NetInc;
        /// <summary>离「下次可装填」还剩多少 tick（不存绝对 tick，读档后按当前 tick 重新算）。</summary>
        internal int ReadyTicksRemaining;
        /// <summary>若处于待发射，本次装填已经等了多少 tick。</summary>
        internal int LaunchElapsedTicks;
        internal byte Status;
        /// <summary>v2 新增：本体独立货物减速网缓冲数量（0..20）。</summary>
        internal int BrakeNetCount;
    }

    /// <summary>
    /// 2706 存档私有段的读写（**由 Core/FactorySaveSection 统一容器按 magic `MDRV` 分派调用**，
    /// 本类不再自己挂 `FactorySystem.Export/Import`）。
    ///
    /// 本特性 payload 格式（容器已负责 featureMagic / payload 长度）：
    ///   byte  Version = 1
    ///   int32 Count（-1 = 本工厂没有留下 2706 状态，用于区分「空段」与「无段」）
    ///   Count × {
    ///     int32 entityId            // 工厂内实体 ID（存档键的另一半是工厂/星球）
    ///     int32 cargoItemId
    ///     int32 cargoCount
    ///     int32 cargoInc
    ///     int32 sailCount
    ///     int32 targetPlanetId
    ///     int32 targetStationId
    ///     byte  brakeMode           // 0=帆，1=网
    ///     byte  launchPending
    ///     int32 sailCost
    ///     byte  netTaken
    ///     int32 netItemId
    ///     int32 netInc
    ///     int32 readyTicksRemaining
    ///     int32 launchElapsedTicks
    ///     byte  status
    ///   }
    /// 「先完整序列化、再写出去」由容器负责（容器每个特性建独立 MemoryStream）；
    /// 读侧版本/条目数不对按空状态处理（字节由容器消费，不会影响其它特性与引擎后续段）。
    /// </summary>
    internal static class MassDriverSave
    {
        /// <summary>
        /// 读档暂存：`FactorySystem.Import` 时先按 entityId 收好，
        /// 等 `MassDriverCore.TryRegister` 第一次扫到该实体时再恢复（那时才知道 ejectorId / 当前 tick，
        /// 也能正确处理「存档里有、但这次没扫到」的孤儿记录）。
        /// </summary>
        private static readonly ConditionalWeakTable<FactorySystem, Dictionary<int, DriverSaveEntry>> Pending =
            new ConditionalWeakTable<FactorySystem, Dictionary<int, DriverSaveEntry>>();

        // ------------------------------------------------------------------
        // 写
        // ------------------------------------------------------------------

        /// <summary>
        /// 把本工厂里全部 2706 状态写成容器内的特性 payload（version + body）。
        /// 由 Core/FactorySaveSection 在固定顺序里调用；本方法抛异常时容器会丢弃该段（不会写坏存档）。
        /// </summary>
        internal static void Write(BinaryWriter w, FactorySystem fs)
        {
            if (w == null || fs == null)
            {
                return;
            }
            w.Write(MassDriverSaveConsts.SaveVersion);
            w.Write(BuildPayload(fs));
        }

        private static byte[] EmptyPayload()
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(-1);
                bw.Flush();
                return ms.ToArray();
            }
        }

        private static byte[] BuildPayload(FactorySystem fs)
        {
            List<DriverState> list = new List<DriverState>();
            int planetId = fs.planet != null ? fs.planet.id : 0;
            if (planetId > 0)
            {
                MassDriverCore.SnapshotPlanet(planetId, list);
            }
            if (list.Count == 0)
            {
                return EmptyPayload();
            }
            long now = MassDriverCore.CurrentTick;
            // 先滤掉非法项再写 count（否则读侧会按 count 多读，整段错位）
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null || list[i].EntityId <= 0)
                {
                    list.RemoveAt(i);
                }
            }
            if (list.Count == 0)
            {
                return EmptyPayload();
            }
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    DriverState st = list[i];
                    bw.Write(st.EntityId);
                    bw.Write(st.CargoItemId > 0 ? st.CargoItemId : 0);
                    bw.Write(st.CargoCount > 0 ? st.CargoCount : 0);
                    bw.Write(st.CargoInc > 0 ? st.CargoInc : 0);
                    // 〔0.5.0〕sailCount 槽位已废弃（帆不再参与发射），改存「累计发射次数」，
                    // 这样存档格式完全不变、旧档照常可读。
                    bw.Write(st.LaunchCount > 0 ? st.LaunchCount : 0);
                    bw.Write(st.TargetPlanetId > 0 ? st.TargetPlanetId : 0);
                    bw.Write(st.TargetStationId > 0 ? st.TargetStationId : 0);
                    bw.Write(st.NetMode ? (byte)1 : (byte)0);
                    bw.Write(st.LaunchPending ? (byte)1 : (byte)0);
                    bw.Write(st.SailCost > 0 ? st.SailCost : 0);
                    bw.Write(st.NetTaken ? (byte)1 : (byte)0);
                    bw.Write(st.NetItemId > 0 ? st.NetItemId : 0);
                    bw.Write(st.NetInc > 0 ? st.NetInc : 0);
                    long readyRemain = st.ReadyTick - now;
                    if (readyRemain < 0)
                    {
                        readyRemain = 0;
                    }
                    if (readyRemain > MassDriverSaveConsts.MaxTicksField)
                    {
                        readyRemain = MassDriverSaveConsts.MaxTicksField;
                    }
                    bw.Write((int)readyRemain);
                    long launchElapsed = st.LaunchPending ? (now - st.LaunchTick) : 0L;
                    if (launchElapsed < 0)
                    {
                        launchElapsed = 0;
                    }
                    if (launchElapsed > MassDriverSaveConsts.MaxTicksField)
                    {
                        launchElapsed = MassDriverSaveConsts.MaxTicksField;
                    }
                    bw.Write((int)launchElapsed);
                    bw.Write((byte)((int)st.Status < 0 ? 0 : ((int)st.Status > 255 ? 255 : (int)st.Status)));
                    bw.Write(st.BrakeNetCount > 0 ? st.BrakeNetCount : 0);
                }
                bw.Flush();
                return ms.ToArray();
            }
        }

        // ------------------------------------------------------------------
        // 读
        // ------------------------------------------------------------------

        /// <summary>
        /// 读取本特性 payload（容器已按 magic 匹配并消费掉 payload 字节）。
        /// 返回 false 表示版本/数据不可用，本特性按空状态启动；不会影响其它特性与引擎后续段。
        /// 即使特性当前被关闭也由容器调用（读到就恢复状态/或丢弃；字节消费由容器负责）。
        /// </summary>
        internal static bool TryRead(BinaryReader r, FactorySystem fs, out string reason)
        {
            reason = null;
            if (r == null || fs == null || r.BaseStream == null)
            {
                reason = "空读/空工厂";
                return false;
            }
            try
            {
                if (r.BaseStream.Length - r.BaseStream.Position < 5)
                {
                    reason = "payload 过短（不足 version+count）";
                    return false;
                }
                byte version = r.ReadByte();
                if (version != 1 && version != MassDriverSaveConsts.SaveVersion)
                {
                    reason = "段版本不匹配：" + version;
                    return false;
                }
                List<DriverSaveEntry> entries;
                string parseError;
                if (!ParseEntries(r, version, out entries, out parseError))
                {
                    reason = "存档段解析失败（按空状态处理）：" + parseError;
                    return false;
                }

                if (!MassDriverConfig.Enabled)
                {
                    ClearPending(fs);
                    reason = "特性已关闭，丢弃存档段状态（字节由容器消费，不影响后续存档段）";
                    return true;
                }

                Dictionary<int, DriverSaveEntry> map = Pending.GetOrCreateValue(fs);
                map.Clear();
                for (int i = 0; i < entries.Count; i++)
                {
                    DriverSaveEntry e = entries[i];
                    if (e == null || e.EntityId <= 0)
                    {
                        continue;
                    }
                    map[e.EntityId] = e;
                }
                reason = "OK，待恢复 " + map.Count + " 台";
                return true;
            }
            catch (Exception ex)
            {
                reason = "读取异常：" + ex.Message;
                return false;
            }
        }

        private static bool ParseEntries(BinaryReader br, byte version, out List<DriverSaveEntry> entries, out string error)
        {
            entries = null;
            error = null;
            try
            {
                int count = br.ReadInt32();
                if (count == -1)
                {
                    entries = new List<DriverSaveEntry>();
                    return true;
                }
                if (count < 0 || count > MassDriverSaveConsts.MaxEntries)
                {
                    error = "条目数异常：" + count;
                    return false;
                }
                entries = new List<DriverSaveEntry>(Math.Min(count, 1024));
                for (int i = 0; i < count; i++)
                {
                    DriverSaveEntry e = new DriverSaveEntry();
                    e.EntityId = br.ReadInt32();
                    e.CargoItemId = br.ReadInt32();
                    e.CargoCount = br.ReadInt32();
                    e.CargoInc = br.ReadInt32();
                    e.SailCount = br.ReadInt32();
                    e.TargetPlanetId = br.ReadInt32();
                    e.TargetStationId = br.ReadInt32();
                    e.BrakeMode = br.ReadByte();
                    e.LaunchPending = br.ReadByte();
                    e.SailCost = br.ReadInt32();
                    e.NetTaken = br.ReadByte();
                    e.NetItemId = br.ReadInt32();
                    e.NetInc = br.ReadInt32();
                    e.ReadyTicksRemaining = br.ReadInt32();
                    e.LaunchElapsedTicks = br.ReadInt32();
                    e.Status = br.ReadByte();
                    if (version >= 2)
                    {
                        e.BrakeNetCount = br.ReadInt32();
                        if (e.BrakeNetCount < 0)
                        {
                            e.BrakeNetCount = 0;
                        }
                    }
                    else
                    {
                        e.BrakeNetCount = 0;
                    }
                    if (e.EntityId <= 0)
                    {
                        error = "出现非法 entityId：" + e.EntityId;
                        return false;
                    }
                    if (e.SailCount < 0)
                    {
                        e.SailCount = 0;
                    }
                    if (e.CargoCount < 0)
                    {
                        e.CargoCount = 0;
                    }
                    entries.Add(e);
                }
                if (br.BaseStream.Position < br.BaseStream.Length)
                {
                    Plugin.Log.LogWarning(
                        "[MassDriver] 存档段尾部有 " + (br.BaseStream.Length - br.BaseStream.Position)
                        + " 字节未识别（可能是更新版本写的），已忽略");
                }
                return true;
            }
            catch (Exception ex)
            {
                entries = null;
                error = ex.Message;
                return false;
            }
        }

        // ------------------------------------------------------------------
        // 待恢复表
        // ------------------------------------------------------------------

        /// <summary>取走某实体的读档记录（取走后删除；重复注册不会重复恢复）。</summary>
        internal static bool TryTakePending(FactorySystem fs, int entityId, out DriverSaveEntry entry)
        {
            entry = null;
            if (fs == null || entityId <= 0)
            {
                return false;
            }
            Dictionary<int, DriverSaveEntry> map;
            if (!Pending.TryGetValue(fs, out map) || map == null)
            {
                return false;
            }
            if (!map.TryGetValue(entityId, out entry) || entry == null)
            {
                entry = null;
                return false;
            }
            map.Remove(entityId);
            return true;
        }

        /// <summary>
        /// 扫完一整轮后调用：仍没被认领的记录 = 存档里有但实体已不存在（被拆/被 MOD 卸装）。
        /// 丢弃并打警告（设计 §12.8.1：跨存档实体缺失时丢弃该条并打日志）。
        /// </summary>
        internal static int DiscardUnconsumed(FactorySystem fs, int planetId)
        {
            if (fs == null)
            {
                return 0;
            }
            Dictionary<int, DriverSaveEntry> map;
            if (!Pending.TryGetValue(fs, out map) || map == null || map.Count == 0)
            {
                return 0;
            }
            int dropped = map.Count;
            foreach (KeyValuePair<int, DriverSaveEntry> kv in map)
            {
                Plugin.Log.LogWarning(
                    "[MassDriver] 存档记录找不到实体（planet=" + planetId + " entity=" + kv.Key + "），已丢弃该条（不崩、不刷屏）");
            }
            map.Clear();
            return dropped;
        }

        private static void ClearPending(FactorySystem fs)
        {
            if (fs == null)
            {
                return;
            }
            Dictionary<int, DriverSaveEntry> map;
            if (Pending.TryGetValue(fs, out map) && map != null)
            {
                map.Clear();
            }
        }
    }
}
