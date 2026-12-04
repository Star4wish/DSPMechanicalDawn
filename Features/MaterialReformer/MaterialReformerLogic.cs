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
        /// 〔0.5.0 #12〕itemInc = 该批来料的增产剂点数：记录到 Sprayed*，转化时按
        /// `Cargo.accTableMilli[level]` 提高速度（与原版"加速生产"同一张表）。
        /// </summary>
        internal static bool TryInsert(PlanetFactory factory, int entityId, int itemId, byte itemCount, byte itemInc, out int accepted)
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
            if (itemInc > 0)
            {
                state.AddSprayed(itemId, itemCount, itemInc);
            }
            accepted = itemCount;
            if (MaterialReformerConfig.VerboseLog)
            {
                Plugin.Log.LogDebug(string.Format(
                    "{0} 投料：entity={1} +{2}×{3}（增产剂 {4}；输入缓冲 {5}/{6}，核心 {7}/{8}）",
                    MaterialReformerConsts.LogTag, entityId, itemCount, itemId, itemInc, state.InputTotal,
                    MaterialReformerConfig.InputCapacity, state.CoreCount, MaterialReformerConfig.CoreCapacity));
            }
            return true;
        }

        // ────────────────────────〔0.5.0 #12〕速度：无限科技 + 增产剂 ────────────────────────

        /// <summary>读取「物质重组速度」科技等级（0 = 未研究；异常时按 0 处理）。</summary>
        internal static int GetSpeedTechLevel()
        {
            try
            {
                if (GameMain.history == null)
                {
                    return 0;
                }
                TechState ts = GameMain.history.TechState(MaterialReformerConsts.SpeedTechId);
                int level = ts.curLevel;
                if (level < 0)
                {
                    return 0;
                }
                return level > MaterialReformerConsts.SpeedMaxLevel ? MaterialReformerConsts.SpeedMaxLevel : level;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>科技带来的速度倍率：1 + 10% × 科技等级（加算，初始 0 级 = 1.00×）。</summary>
        internal static double GetTechSpeedMultiplier()
        {
            int extraLevels = GetSpeedTechLevel() - MaterialReformerConsts.SpeedTechBaseLevel;
            if (extraLevels < 0)
            {
                extraLevels = 0;
            }
            return 1.0 + MaterialReformerConsts.SpeedPerTechLevel * extraLevels;
        }

        /// <summary>增产剂带来的速度加成（`Cargo.accTableMilli`，与原版加速档位一致）。</summary>
        internal static double GetProliferatorSpeedBonus(int level)
        {
            if (level <= 0)
            {
                return 0.0;
            }
            if (level > MaterialReformerConsts.ProliferatorMaxLevel)
            {
                level = MaterialReformerConsts.ProliferatorMaxLevel;
            }
            try
            {
                return Cargo.accTableMilli[level];
            }
            catch
            {
                return 0.0;
            }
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

            // 〔0.5.0 #12〕时间累积按科技倍率放大；单件成本再按增产剂等级缩小。
            state.Accumulator += delta * Math.Min(1f, ratio) * GetTechSpeedMultiplier();
            double baseTicks = MaterialReformerConfig.TicksPerItem;
            int guard = 0;
            int produced = 0;
            while (guard < MaterialReformerConsts.MaxConversionsPerTick)
            {
                int inId;
                int outId;
                int sprayLevel;
                if (!TryPeekConversion(state, out inId, out outId, out sprayLevel))
                {
                    break;
                }
                double cost = baseTicks / (1.0 + GetProliferatorSpeedBonus(sprayLevel));
                if (state.Accumulator < cost)
                {
                    break;
                }
                guard++;
                CommitConversion(state, inId, outId, sprayLevel);
                state.Accumulator -= cost;
                produced++;
            }
            if (produced == 0 && state.Accumulator >= baseTicks)
            {
                // 停机时不要把时间无限攒起来，否则恢复供料/供电瞬间会爆一串产物。
                state.Accumulator = baseTicks - 1;
            }

            fs.assemblerPool[assemblerId].replicating = state.Status == ReformerStatus.Running;
            ApplySign(factory, entityId, state.Status);
        }

        /// <summary>
        /// 〔0.5.0〕查看"下一件可转化的物品"（不消耗）。成功返回 true，并给出该件的增产剂等级。
        /// 失败时更新 state.Status（空转/输出满/无后继/缺核心）。
        /// </summary>
        private static bool TryPeekConversion(ReformerState state, out int inId, out int outId, out int sprayLevel)
        {
            inId = 0;
            outId = 0;
            sprayLevel = 0;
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
            if (!state.TryTakeConvertible(out inId, out outId))
            {
                // 有输入但没有可转化的（表尾物品）——留缓冲、不消耗、不扣核心。
                state.Status = ReformerStatus.NoSuccessor;
                return false;
            }
            if (state.Progress == 0 && state.CoreCount <= 0)
            {
                state.Status = ReformerStatus.NoCore;
                return false;
            }
            sprayLevel = state.GetSprayedLevel(inId);
            return true;
        }

        /// <summary>提交一件转化（由 TryPeekConversion 成功后的结果驱动）。</summary>
        private static void CommitConversion(ReformerState state, int inId, int outId, int sprayLevel)
        {
            if (state.Progress == 0)
            {
                state.CoreCount--;
            }

            state.Input[inId] = state.Input[inId] - 1;
            if (state.Input[inId] <= 0)
            {
                state.Input.Remove(inId);
            }
            state.InputTotal--;
            state.ConsumeSprayed(inId, sprayLevel);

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
                "状态={0} 输入={1}/{2} 输出={3}/{4} 核心={5}/{6} 批次进度={7}/{8} 最近转化={9}->{10} 科技={11}级 速度倍率={12:F2}× 映射共{13}对",
                state.Status, state.InputTotal, MaterialReformerConfig.InputCapacity, state.OutputTotal,
                MaterialReformerConfig.OutputCapacity, state.CoreCount, MaterialReformerConfig.CoreCapacity,
                state.Progress, MaterialReformerConfig.CorePerBatch, state.LastInputId, state.LastOutputId,
                GetSpeedTechLevel(), GetTechSpeedMultiplier(), MaterialReformerMapping.PairCount);
        }
    }
}
