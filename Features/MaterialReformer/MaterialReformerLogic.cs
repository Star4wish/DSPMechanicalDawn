using System;
using System.Collections.Generic;
using System.Text;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 2705 物质重组炉的核心逻辑：
    /// - TryInsert / TryPick：投料与取货（由 PlanetFactory.InsertInto / PickFrom 的前缀调用）；
    /// - Tick：生产循环（由 FactorySystem.GameTick 的后缀调用）。
    ///
    /// 为什么不用原版 AssemblerComponent.InternalUpdate：没有配方（recipeId == 0）时
    /// recipeExecuteData 为 null，UpdateNeeds/InternalUpdate 会直接 NRE；
    /// 而 GameTick 里 `if (recipeId != 0)` 才会调它们 —— 所以让 2705 永远保持 recipeId == 0，
    /// 引擎对它就只做 SetPCState/图标这些安全操作，生产循环由本类的 Tick 接管。
    /// </summary>
    internal static class MaterialReformerLogic
    {
        // ────────────────────────────── 投料 / 取货 ──────────────────────────────

        /// <summary>判断这个实体是不是物质重组炉（entityId 有效、protoId == 2705）。</summary>
        internal static bool IsReformerEntity(PlanetFactory factory, int entityId)
        {
            if (factory == null || entityId <= 0)
            {
                return false;
            }
            EntityData[] pool = factory.entityPool;
            if (pool == null || entityId >= pool.Length)
            {
                return false;
            }
            ref EntityData data = ref pool[entityId];
            return data.id == entityId && (int)data.protoId == MaterialReformerConsts.BuildingId;
        }

        /// <summary>
        /// 投料：把 itemId × itemCount 放进 2705 的自定义缓冲。
        /// 整堆接受或整堆拒绝（注入器每次投 1~6 件，不存在"半堆"语义），返回是否接受。
        /// 黎明核心进核心缓冲（容量 10），其它物品进混装输入缓冲（容量 100）。
        /// </summary>
        internal static bool TryInsert(PlanetFactory factory, int entityId, int itemId, byte itemCount, out int accepted)
        {
            accepted = 0;
            if (!MaterialReformerConfig.Enabled || itemId <= 0 || itemCount == 0)
            {
                return false;
            }
            if (!IsReformerEntity(factory, entityId))
            {
                return false;
            }
            FactorySystem fs = factory.factorySystem;
            if (fs == null)
            {
                return false;
            }
            ReformerState state = MaterialReformerStateStore.GetOrCreate(fs, entityId);

            if (itemId == MaterialReformerConsts.CoreItemId)
            {
                int coreCapacity = MaterialReformerConfig.CoreCapacity;
                if (state.CoreCount + itemCount > coreCapacity)
                {
                    return false;
                }
                state.CoreCount += itemCount;
                accepted = itemCount;
                return true;
            }

            // 液体/气体不允许送入（传送带本来就送不进来，这里再兜一层）。
            ItemProto proto = LDB.items.Select(itemId);
            if (proto == null || proto.IsFluid)
            {
                return false;
            }
            if (state.InputTotal + itemCount > MaterialReformerConfig.InputCapacity)
            {
                return false;
            }
            state.Input[itemId] = (state.Input.TryGetValue(itemId, out int exist) ? exist : 0) + itemCount;
            state.InputTotal += itemCount;
            accepted = itemCount;
            if (MaterialReformerConfig.VerboseLog)
            {
                Plugin.Log.LogDebug(string.Format(
                    "{0} 投料：entity={1} +{2}×{3}（输入缓冲 {4}/{5}，核心 {6}/{7}）",
                    MaterialReformerConsts.LogTag, entityId, itemCount, itemId, state.InputTotal,
                    MaterialReformerConfig.InputCapacity, state.CoreCount, MaterialReformerConfig.CoreCapacity));
            }
            return true;
        }

        /// <summary>
        /// 取货：从 2705 的输出缓冲里取 1 件（注入器每次取 1 件）。
        /// filter = 0 表示不限，否则只取该物品；needs 为下游缓冲需求（null = 不限）。
        /// 取到返回物品 ID（>0），取不到返回 0。
        /// </summary>
        internal static int TryPick(PlanetFactory factory, int assemblerId, int filter, int[] needs)
        {
            if (!MaterialReformerConfig.Enabled || factory == null)
            {
                return 0;
            }
            FactorySystem fs = factory.factorySystem;
            if (fs == null || assemblerId <= 0 || assemblerId >= fs.assemblerCursor)
            {
                return 0;
            }
            int entityId;
            try
            {
                if (fs.assemblerPool[assemblerId].id != assemblerId)
                {
                    return 0;
                }
                entityId = fs.assemblerPool[assemblerId].entityId;
            }
            catch (IndexOutOfRangeException)
            {
                return 0;
            }
            if (!IsReformerEntity(factory, entityId))
            {
                return 0;
            }
            ReformerState state;
            if (!MaterialReformerStateStore.TryGet(fs, entityId, out state) || state.OutputTotal <= 0)
            {
                return 0;
            }

            int picked = PickCore(state, filter, needs);
            if (picked > 0)
            {
                state.OutputTotal--;
                if (state.Output[picked] <= 0)
                {
                    state.Output.Remove(picked);
                }
                return picked;
            }
            return 0;
        }

        private static int PickCore(ReformerState state, int filter, int[] needs)
        {
            List<int> keys = null;
            foreach (KeyValuePair<int, int> kv in state.Output)
            {
                if (kv.Value <= 0)
                {
                    continue;
                }
                if (filter != 0 && filter != kv.Key)
                {
                    continue;
                }
                if (needs != null && !NeedsContains(needs, kv.Key))
                {
                    continue;
                }
                if (keys == null)
                {
                    keys = new List<int>(state.Output.Count);
                }
                keys.Add(kv.Key);
            }
            if (keys == null)
            {
                return 0;
            }
            keys.Sort();
            int chosen = keys[0];
            state.Output[chosen] = state.Output[chosen] - 1;
            return chosen;
        }

        private static bool NeedsContains(int[] needs, int itemId)
        {
            int count = Math.Min(needs.Length, 6);
            for (int i = 0; i < count; i++)
            {
                if (needs[i] == itemId)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>清空状态（拆机器/蓝图粘贴后重建等场景可调用）。</summary>
        internal static void Forget(FactorySystem fs, int entityId)
        {
            MaterialReformerStateStore.Remove(fs, entityId);
        }

        // ────────────────────────────── 生产循环 ──────────────────────────────

        /// <summary>
        /// 每个 GameTick 调用（后缀）：遍历装配器池，挑出 2705 并推进生产。
        /// 用 GameTick 的 time 参数算 dt，所以低帧率、非活跃星球（每 15 tick 才进一次）都不会失真。
        /// </summary>
        internal static void Tick(FactorySystem fs, long time)
        {
            if (!MaterialReformerConfig.Enabled || fs == null)
            {
                return;
            }
            PlanetFactory factory = fs.factory;
            if (factory == null || factory.entityPool == null || fs.assemblerPool == null)
            {
                return;
            }
            MaterialReformerMapping.EnsureBuilt();

            int cursor = fs.assemblerCursor;
            StringBuilder summary = (MaterialReformerConfig.VerboseLog && (time % 300) == 0) ? new StringBuilder() : null;
            for (int j = 1; j < cursor; j++)
            {
                try
                {
                    if (fs.assemblerPool[j].id != j)
                    {
                        continue;
                    }
                    int entityId = fs.assemblerPool[j].entityId;
                    if (!IsReformerEntity(factory, entityId))
                    {
                        continue;
                    }
                    TickOne(factory, fs, j, entityId, time);
                    if (summary != null)
                    {
                        summary.Append(" [").Append(entityId).Append(':').Append(Describe(fs, entityId)).Append(']');
                    }
                }
                catch (Exception e)
                {
                    // 单台机器异常不影响其它机器（每台都隔离，避免一次 NRE 打断整个工厂 tick）。
                    Plugin.Log.LogError(MaterialReformerConsts.LogTag + " 单台机器 tick 失败（已隔离）：" + e);
                }
            }

            if (summary != null && summary.Length > 0)
            {
                Plugin.Log.LogInfo(MaterialReformerConsts.LogTag + " 工厂状态：" + summary);
            }

            if ((time & 0x3F) == 0)
            {
                // 约每秒一次：清掉已被拆除机器的残留状态。
                PruneDestroyed(factory, fs);
            }
        }

        private static void TickOne(PlanetFactory factory, FactorySystem fs, int assemblerId, int entityId, long time)
        {
            ReformerState state = MaterialReformerStateStore.GetOrCreate(fs, entityId);

            // 兜底：万一有配方被设进来（老存档/其他 MOD），立刻清掉，否则引擎会按配方跑生产。
            if (fs.assemblerPool[assemblerId].recipeId != 0)
            {
                Plugin.Log.LogWarning(MaterialReformerConsts.LogTag +
                    " 检测到 2705 被设置了配方，已清空（物质重组炉不使用配方面板）。entity=" + entityId);
                fs.assemblerPool[assemblerId].SetRecipe(0, factory.entitySignPool);
            }

            EntityData data = factory.entityPool[entityId];
            AlignPowerConsumer(factory, data.powerConId, state, time);

            long last = state.LastTickTime;
            state.LastTickTime = time;
            if (last < 0)
            {
                state.Status = ReformerStatus.Idle;
                fs.assemblerPool[assemblerId].replicating = false;
                return;
            }
            long delta = time - last;
            if (delta <= 0)
            {
                return;
            }

            float ratio = GetPowerRatio(factory, data.powerConId);
            if (ratio < 0.1f)
            {
                state.Status = ReformerStatus.NoPower;
                fs.assemblerPool[assemblerId].replicating = false;
                ApplySign(factory, entityId, state.Status);
                return;
            }

            state.Accumulator += delta * Math.Min(1f, ratio);
            int guard = 0;
            int produced = 0;
            while (state.Accumulator >= MaterialReformerConfig.TicksPerItem && guard < MaterialReformerConsts.MaxConversionsPerTick)
            {
                guard++;
                if (!TryConvertOne(state))
                {
                    break;
                }
                state.Accumulator -= MaterialReformerConfig.TicksPerItem;
                produced++;
            }
            if (produced == 0 && state.Accumulator >= MaterialReformerConfig.TicksPerItem)
            {
                // 停机时不要把时间无限攒起来，否则恢复供料/供电瞬间会爆一串产物。
                state.Accumulator = MaterialReformerConfig.TicksPerItem - 1;
            }

            fs.assemblerPool[assemblerId].replicating = state.Status == ReformerStatus.Running;
            ApplySign(factory, entityId, state.Status);
        }

        /// <summary>推进一件转化；成功返回 true，并更新 state.Status（成功=Running，失败=对应停机原因）。</summary>
        private static bool TryConvertOne(ReformerState state)
        {
            if (state.InputTotal <= 0)
            {
                state.Status = ReformerStatus.Idle;
                return false;
            }
            if (state.OutputTotal >= MaterialReformerConfig.OutputCapacity)
            {
                state.Status = ReformerStatus.OutputFull;
                return false;
            }
            if (!state.TryTakeConvertible(out int inId, out int outId))
            {
                // 有输入但没有可转化的（表尾物品）——留缓冲、不消耗、不扣核心。
                state.Status = ReformerStatus.NoSuccessor;
                return false;
            }
            if (state.Progress == 0)
            {
                if (state.CoreCount <= 0)
                {
                    state.Status = ReformerStatus.NoCore;
                    return false;
                }
                state.CoreCount--;
            }

            state.Input[inId] = state.Input[inId] - 1;
            if (state.Input[inId] <= 0)
            {
                state.Input.Remove(inId);
            }
            state.InputTotal--;

            state.Output[outId] = (state.Output.TryGetValue(outId, out int exist) ? exist : 0) + 1;
            state.OutputTotal++;

            state.LastInputId = inId;
            state.LastOutputId = outId;
            state.Progress++;
            if (state.Progress >= MaterialReformerConfig.CorePerBatch)
            {
                state.Progress = 0;
            }
            state.Status = ReformerStatus.Running;
            return true;
        }

        private static void ApplySign(PlanetFactory factory, int entityId, ReformerStatus status)
        {
            if (factory.entitySignPool == null || entityId >= factory.entitySignPool.Length)
            {
                return;
            }
            uint sign;
            if (status == ReformerStatus.Running)
            {
                sign = 0u;
            }
            else if (status == ReformerStatus.Idle)
            {
                sign = 4u; // 原版"无配方待机"
            }
            else
            {
                sign = 6u; // 原版"缺料/停机"图标
            }
            factory.entitySignPool[entityId].signType = sign;
        }

        /// <summary>
        /// 旧存档里 2705 的耗电值是建机器时从克隆源（装配器 Mk1）抄下来的，
        /// 这里按当前 prefabDesc 校准回来（同时保证 UI 显示的 20 MW 正确）。
        /// </summary>
        private static void AlignPowerConsumer(PlanetFactory factory, int pcId, ReformerState state, long time)
        {
            PowerSystem ps = factory.powerSystem;
            if (ps == null || ps.consumerPool == null || pcId <= 0 || pcId >= ps.consumerPool.Length)
            {
                return;
            }
            if (ps.consumerPool[pcId].id != pcId)
            {
                return;
            }
            ref PowerConsumerComponent consumer = ref ps.consumerPool[pcId];
            if (consumer.workEnergyPerTick != MaterialReformerConsts.WorkEnergyPerTick)
            {
                consumer.workEnergyPerTick = MaterialReformerConsts.WorkEnergyPerTick;
            }
            if (consumer.idleEnergyPerTick != MaterialReformerConsts.IdleEnergyPerTick)
            {
                consumer.idleEnergyPerTick = MaterialReformerConsts.IdleEnergyPerTick;
            }
            consumer.SetRequiredEnergy(state.Status == ReformerStatus.Running, 1000);
        }

        internal static float GetPowerRatio(PlanetFactory factory, int pcId)
        {
            PowerSystem ps = factory != null ? factory.powerSystem : null;
            if (ps == null || ps.consumerPool == null || ps.networkServes == null)
            {
                return 0f;
            }
            if (pcId <= 0 || pcId >= ps.consumerPool.Length)
            {
                return 0f;
            }
            int networkId = ps.consumerPool[pcId].networkId;
            if (networkId <= 0 || networkId >= ps.networkServes.Length)
            {
                return 0f;
            }
            return ps.networkServes[networkId];
        }

        private static void PruneDestroyed(PlanetFactory factory, FactorySystem fs)
        {
            FactoryReformerState all;
            if (!MaterialReformerStateStore.TryGetFactory(fs, out all) || all.ByEntity.Count == 0)
            {
                return;
            }
            List<int> dead = null;
            foreach (int entityId in all.ByEntity.Keys)
            {
                if (!IsReformerEntity(factory, entityId))
                {
                    if (dead == null)
                    {
                        dead = new List<int>();
                    }
                    dead.Add(entityId);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                {
                    all.ByEntity.Remove(dead[i]);
                }
                if (MaterialReformerConfig.VerboseLog)
                {
                    Plugin.Log.LogDebug(MaterialReformerConsts.LogTag + " 清理已拆除机器的残留状态 " + dead.Count + " 条。");
                }
            }
        }

        // ────────────────────────────── 诊断 ──────────────────────────────

        /// <summary>生成一段状态描述（DevConsole / 日志用）。</summary>
        internal static string Describe(FactorySystem fs, int entityId)
        {
            ReformerState state;
            if (!MaterialReformerStateStore.TryGet(fs, entityId, out state))
            {
                return "（无状态）";
            }
            return string.Format(
                "状态={0} 输入={1}/{2} 输出={3}/{4} 核心={5}/{6} 批次进度={7}/{8} 最近转化={9}->{10} 映射共{11}对",
                state.Status, state.InputTotal, MaterialReformerConfig.InputCapacity, state.OutputTotal,
                MaterialReformerConfig.OutputCapacity, state.CoreCount, MaterialReformerConfig.CoreCapacity,
                state.Progress, MaterialReformerConfig.CorePerBatch, state.LastInputId, state.LastOutputId,
                MaterialReformerMapping.PairCount);
        }
    }
}
