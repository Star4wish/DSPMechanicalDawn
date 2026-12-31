using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>物质重组炉的运行状态（供 UI 与日志使用）。</summary>
    internal enum ReformerStatus
    {
        /// <summary>空转：输入缓冲为空。</summary>
        Idle = 0,

        /// <summary>正在重组。</summary>
        Running = 1,

        /// <summary>缺少黎明核心（每 8 件消耗 1 个）。</summary>
        NoCore = 2,

        /// <summary>缓冲里的物品在映射表上已是最后一位，无可转化目标。</summary>
        NoSuccessor = 3,

        /// <summary>输出缓冲已满。</summary>
        OutputFull = 4,

        /// <summary>未供电（电力网络供应比例 < 10%）。</summary>
        NoPower = 5,
    }

    /// <summary>
    /// 单台 2705 的运行状态：混装输入缓冲、混装输出缓冲、核心数、批次进度、最近转化对。
    /// 所有字段只在主线程（GameTick / InsertInto / PickFrom / 存档）里读写。
    /// </summary>
    internal sealed class ReformerState
    {
        /// <summary>输入缓冲：itemId -> 件数（混装，总件数受 InputCapacity 约束）。</summary>
        internal readonly Dictionary<int, int> Input = new Dictionary<int, int>();

        /// <summary>输出缓冲：itemId -> 件数（混装，总件数受 OutputCapacity 约束）。</summary>
        internal readonly Dictionary<int, int> Output = new Dictionary<int, int>();

        internal int InputTotal;
        internal int OutputTotal;

        /// <summary>〔0.5.0 #12〕输入缓冲里"涂过增产剂"的件数（按物品 ID；消费时优先扣这部分）。</summary>
        internal readonly Dictionary<int, int> SprayedCount = new Dictionary<int, int>();

        /// <summary>〔0.5.0 #12〕对应物品累计的增产剂点数（用于算该物品的平均增产剂等级）。</summary>
        internal readonly Dictionary<int, int> SprayedIncSum = new Dictionary<int, int>();

        /// <summary>某物品当前的平均增产剂等级（0 = 未涂；1..10）。</summary>
        internal int GetSprayedLevel(int itemId)
        {
            int count;
            if (!SprayedCount.TryGetValue(itemId, out count) || count <= 0)
            {
                return 0;
            }
            int sum;
            if (!SprayedIncSum.TryGetValue(itemId, out sum) || sum <= 0)
            {
                return 0;
            }
            int level = (sum + count - 1) / count; // 向上取整，保守取平均等级
            if (level < 0)
            {
                return 0;
            }
            return level > MaterialReformerConsts.ProliferatorMaxLevel
                ? MaterialReformerConsts.ProliferatorMaxLevel
                : level;
        }

        /// <summary>记录一批"涂过增产剂"的来料（itemInc = 整堆物品的增产剂总点数）。</summary>
        internal void AddSprayed(int itemId, int itemCount, int itemInc)
        {
            if (itemId <= 0 || itemCount <= 0 || itemInc <= 0)
            {
                return;
            }
            int totalInc = Math.Min(itemInc, itemCount * MaterialReformerConsts.ProliferatorMaxLevel);
            SprayedCount[itemId] = (SprayedCount.TryGetValue(itemId, out int c) ? c : 0) + itemCount;
            SprayedIncSum[itemId] = (SprayedIncSum.TryGetValue(itemId, out int s) ? s : 0) + totalInc;
        }

        /// <summary>消费 1 件某物品时同步扣减增产剂追踪（若该件是涂过的）。</summary>
        internal void ConsumeSprayed(int itemId, int usedLevel)
        {
            int count;
            if (!SprayedCount.TryGetValue(itemId, out count) || count <= 0)
            {
                return;
            }
            int sum = SprayedIncSum.TryGetValue(itemId, out int s) ? s : 0;
            count--;
            sum -= usedLevel;
            if (sum < 0)
            {
                sum = 0;
            }
            if (count <= 0)
            {
                SprayedCount.Remove(itemId);
                SprayedIncSum.Remove(itemId);
            }
            else
            {
                SprayedCount[itemId] = count;
                SprayedIncSum[itemId] = sum;
            }
        }

        /// <summary>黎明核心余量（0..CoreCapacity）。</summary>
        internal int CoreCount;

        /// <summary>当前批次已转化件数（0..CorePerBatch-1）；为 0 时下一次转化要先扣 1 个核心。</summary>
        internal int Progress;

        /// <summary>最近一次成功转化的输入物品 ID（0 = 还没有过）。</summary>
        internal int LastInputId;

        /// <summary>最近一次成功转化的输出物品 ID（0 = 还没有过）。</summary>
        internal int LastOutputId;

        /// <summary>累计"已完成时间"（单位 tick，按供电比例缩放），到 TicksPerItem 产出一件。</summary>
        internal double Accumulator;

        /// <summary>上一次参与推进的 GameTick time（-1 = 刚创建/刚读档，第一帧只记录时间不产出）。</summary>
        internal long LastTickTime = -1;

        internal ReformerStatus Status = ReformerStatus.Idle;

        internal void RecomputeTotals()
        {
            InputTotal = Sum(Input);
            OutputTotal = Sum(Output);
        }

        internal static int Sum(Dictionary<int, int> dict)
        {
            int total = 0;
            foreach (KeyValuePair<int, int> kv in dict)
            {
                if (kv.Value > 0)
                {
                    total += kv.Value;
                }
            }
            return total;
        }

        internal void Clear()
        {
            Input.Clear();
            Output.Clear();
            SprayedCount.Clear();
            SprayedIncSum.Clear();
            InputTotal = 0;
            OutputTotal = 0;
            CoreCount = 0;
            Progress = 0;
            LastInputId = 0;
            LastOutputId = 0;
            Accumulator = 0;
            LastTickTime = -1;
            Status = ReformerStatus.Idle;
        }

        /// <summary>按 ID 升序取出输入缓冲里"当前可转化"的第一个物品（确定性，便于复现）。</summary>
        internal bool TryTakeConvertible(out int itemId, out int nextId)
        {
            itemId = 0;
            nextId = 0;
            List<int> keys = null;
            foreach (KeyValuePair<int, int> kv in Input)
            {
                if (kv.Value <= 0)
                {
                    continue;
                }
                if (keys == null)
                {
                    keys = new List<int>(Input.Count);
                }
                keys.Add(kv.Key);
            }
            if (keys == null)
            {
                return false;
            }
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                if (MaterialReformerMapping.CanConvert(keys[i], out nextId))
                {
                    itemId = keys[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 与 <see cref="TryTakeConvertible"/> 相同的确定性顺序（可转化物品里 ID 最小者），但只读取不消耗、
        /// 也不分配 List（字典枚举器是值类型）。功耗缩放用它取“当前正在处理的原料”的增产剂等级，
        /// 保证与生产循环实际加速倍数一致。
        /// </summary>
        internal int PeekNextConvertibleInputId()
        {
            int best = 0;
            foreach (KeyValuePair<int, int> kv in Input)
            {
                if (kv.Value <= 0)
                {
                    continue;
                }
                int nextId;
                if (!MaterialReformerMapping.CanConvert(kv.Key, out nextId))
                {
                    continue;
                }
                if (best == 0 || kv.Key < best)
                {
                    best = kv.Key;
                }
            }
            return best;
        }
    }

    /// <summary>一个星球工厂（FactorySystem）下所有 2705 状态的容器。</summary>
    internal sealed class FactoryReformerState
    {
        internal readonly Dictionary<int, ReformerState> ByEntity = new Dictionary<int, ReformerState>();

        internal ReformerState GetOrCreate(int entityId)
        {
            ReformerState state;
            if (!ByEntity.TryGetValue(entityId, out state))
            {
                state = new ReformerState();
                ByEntity[entityId] = state;
            }
            return state;
        }

        internal bool TryGet(int entityId, out ReformerState state)
        {
            return ByEntity.TryGetValue(entityId, out state);
        }
    }

    /// <summary>
    /// 状态仓库：FactorySystem -> FactoryReformerState（ConditionalWeakTable，随工厂对象回收，不泄漏）。
    /// 为什么不塞进 AssemblerComponent：AssemblerComponent 是 struct，字段被存档按配方长度校验，
    /// 且 Export/Import 用 short 写 recipeId（46184 会被截断），不适合承载混装缓冲（见 NOTES.md 引擎取证）。
    /// </summary>
    internal static class MaterialReformerStateStore
    {
        private static readonly ConditionalWeakTable<FactorySystem, FactoryReformerState> Table =
            new ConditionalWeakTable<FactorySystem, FactoryReformerState>();

        internal static FactoryReformerState ForFactory(FactorySystem factorySystem)
        {
            return Table.GetOrCreateValue(factorySystem);
        }

        internal static bool TryGetFactory(FactorySystem factorySystem, out FactoryReformerState all)
        {
            all = null;
            return factorySystem != null && Table.TryGetValue(factorySystem, out all);
        }

        internal static bool TryGet(FactorySystem factorySystem, int entityId, out ReformerState state)
        {
            state = null;
            if (factorySystem == null)
            {
                return false;
            }
            FactoryReformerState all;
            if (!Table.TryGetValue(factorySystem, out all))
            {
                return false;
            }
            return all.TryGet(entityId, out state);
        }

        internal static ReformerState GetOrCreate(FactorySystem factorySystem, int entityId)
        {
            return ForFactory(factorySystem).GetOrCreate(entityId);
        }

        /// <summary>清空某个工厂的全部状态（读档前/拆机器时用）。</summary>
        internal static void Reset(FactorySystem factorySystem)
        {
            if (factorySystem == null)
            {
                return;
            }
            Table.Remove(factorySystem);
        }

        /// <summary>只清空某个实体的状态。</summary>
        internal static void Remove(FactorySystem factorySystem, int entityId)
        {
            if (factorySystem == null)
            {
                return;
            }
            FactoryReformerState all;
            if (Table.TryGetValue(factorySystem, out all))
            {
                all.ByEntity.Remove(entityId);
            }
        }
    }

    /// <summary>
    /// 存档私有段的读写（**由 Core/FactorySaveSection 统一容器按 magic `MRFN` 分派调用**，
    /// 本类不再自己挂 FactorySystem.Export/Import）。
    /// 特性段 payload 格式（容器已负责 magic/长度）：
    ///   version(1) | count(4) | count × {
    ///     entityId(4) core(4) progress(4) lastIn(4) lastOut(4)
    ///     inputCount(4) inputCount × (itemId(4) count(4))
    ///     outputCount(4) outputCount × (itemId(4) count(4))
    ///     [v2+] sprayedCount(4) sprayedCount × (itemId(4) count(4))
    ///     [v2+] sprayedIncCount(4) sprayedIncCount × (itemId(4) incSum(4)) }
    /// count = -1 表示「本工厂没有物质重组炉状态」（区分空段与无段）；v1 旧档缺少最后两组字段，按空处理。
    /// </summary>
    internal static class MaterialReformerSave
    {
        internal static void Write(BinaryWriter w, FactorySystem factorySystem)
        {
            if (w == null || factorySystem == null)
            {
                return;
            }
            // 容器用 featureMagic(MRFN) 标识本段；特性 payload 内只写自己的版本号。
            w.Write(MaterialReformerConsts.SaveVersion);
            FactoryReformerState all;
            if (!MaterialReformerStateStore.TryGetFactory(factorySystem, out all) || all.ByEntity.Count == 0)
            {
                w.Write(-1); // -1 = 本工厂没有物质重组炉状态
                return;
            }

            List<KeyValuePair<int, ReformerState>> entries = new List<KeyValuePair<int, ReformerState>>(all.ByEntity);
            w.Write(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                int entityId = entries[i].Key;
                ReformerState state = entries[i].Value;
                w.Write(entityId);
                w.Write(state.CoreCount);
                w.Write(state.Progress);
                w.Write(state.LastInputId);
                w.Write(state.LastOutputId);
                WriteDict(w, state.Input);
                WriteDict(w, state.Output);
                // 〔0.5.0〕v2：增产剂追踪（涂过的件数 + 累计点数），旧档读取时为空。
                WriteDict(w, state.SprayedCount);
                WriteDict(w, state.SprayedIncSum);
            }
        }

        /// <summary>
        /// 读取本特性的 payload。仅由容器在 magic 匹配后调用；失败返回 false（容器会消费掉这段字节，
        /// 不会影响其它特性/引擎后续段，本特性按空状态启动）。
        /// </summary>
        internal static bool TryRead(BinaryReader r, FactorySystem factorySystem, out string reason)
        {
            reason = null;
            if (r == null || factorySystem == null)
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
                if (version < MaterialReformerConsts.SaveVersionMin || version > MaterialReformerConsts.SaveVersion)
                {
                    reason = "段版本不匹配：" + version;
                    return false;
                }
                int count = r.ReadInt32();
                if (count < 0)
                {
                    // -1 = 本工厂没有重组炉状态（空段），是合法的，不算错
                    MaterialReformerStateStore.ForFactory(factorySystem).ByEntity.Clear();
                    reason = "空段（本工厂没有留下重组炉状态）";
                    return true;
                }
                if (count > 100000)
                {
                    reason = "存档段条目数异常：" + count;
                    return false;
                }

                FactoryReformerState all = MaterialReformerStateStore.ForFactory(factorySystem);
                all.ByEntity.Clear();
                for (int i = 0; i < count; i++)
                {
                    int entityId = r.ReadInt32();
                    if (entityId <= 0)
                    {
                        MaterialReformerStateStore.ForFactory(factorySystem).ByEntity.Clear();
                        reason = "存档段出现非法 entityId：" + entityId;
                        return false;
                    }
                    ReformerState state = all.GetOrCreate(entityId);
                    state.CoreCount = Clamp(r.ReadInt32(), 0, MaterialReformerConfig.CoreCapacity);
                    state.Progress = Clamp(r.ReadInt32(), 0, Math.Max(0, MaterialReformerConfig.CorePerBatch - 1));
                    state.LastInputId = r.ReadInt32();
                    state.LastOutputId = r.ReadInt32();
                    ReadDict(r, state.Input, MaterialReformerConfig.InputCapacity);
                    ReadDict(r, state.Output, MaterialReformerConfig.OutputCapacity);
                    if (version >= 2)
                    {
                        ReadDict(r, state.SprayedCount, MaterialReformerConfig.InputCapacity);
                        ReadDict(r, state.SprayedIncSum, MaterialReformerConfig.InputCapacity * MaterialReformerConsts.ProliferatorMaxLevel);
                    }
                    state.RecomputeTotals();
                    state.Accumulator = 0;
                    state.LastTickTime = -1;
                }
                reason = "OK，恢复 " + count + " 台";
                return true;
            }
            catch (Exception e)
            {
                reason = "读取异常：" + e.Message;
                return false;
            }
        }

        private static void WriteDict(BinaryWriter w, Dictionary<int, int> dict)
        {
            int count = 0;
            foreach (KeyValuePair<int, int> kv in dict)
            {
                if (kv.Key > 0 && kv.Value > 0)
                {
                    count++;
                }
            }
            w.Write(count);
            foreach (KeyValuePair<int, int> kv in dict)
            {
                if (kv.Key > 0 && kv.Value > 0)
                {
                    w.Write(kv.Key);
                    w.Write(kv.Value);
                }
            }
        }

        private static void ReadDict(BinaryReader r, Dictionary<int, int> dict, int capacity)
        {
            dict.Clear();
            int count = r.ReadInt32();
            if (count < 0 || count > 64)
            {
                throw new InvalidDataException("缓冲物品条目数异常：" + count);
            }
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                int itemId = r.ReadInt32();
                int amount = r.ReadInt32();
                if (itemId <= 0 || amount <= 0)
                {
                    continue;
                }
                int remain = capacity - total;
                if (remain <= 0)
                {
                    continue;
                }
                if (amount > remain)
                {
                    amount = remain;
                }
                dict[itemId] = (dict.TryGetValue(itemId, out int old) ? old : 0) + amount;
                total += amount;
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }
            return value > max ? max : value;
        }
    }
}
