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

            // 仅排除无法作为实物流通货物的虚拟项（1099 沙土 / 堆叠上限<=0），流体/气体同样纳入转化。
            ItemProto proto = LDB.items.Select(itemId);
            if (proto == null || proto.ID == 1099 || proto.StackSize <= 0)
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

        /// <summary>
        /// 读取「物质重组速度」的**已完成等级**（0 = 尚未完成任何一级；异常时按 0 处理）。
        /// 科技数据从 1 级起步：完成研究时 `unlocked=true` 且 `curLevel==maxLevel`，返回 maxLevel；
        /// 研究中的 `curLevel=2` 代表已完成 1 级，返回 curLevel-1。
        /// </summary>
        internal static int GetSpeedTechLevel()
        {
            try
            {
                if (GameMain.history == null)
                {
                    return 0;
                }
                TechState ts = GameMain.history.TechState(MaterialReformerConsts.SpeedTechId);
                int completed = ts.unlocked
                    ? ts.maxLevel
                    : Math.Max(0, ts.curLevel - MaterialReformerConsts.SpeedTechBaseLevel);
                if (completed < 0)
                {
                    return 0;
                }
                return completed > MaterialReformerConsts.SpeedMaxLevel
                    ? MaterialReformerConsts.SpeedMaxLevel
                    : completed;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>科技带来的速度倍率：1 + 10% × 已完成等级（加算，初始 0 级 = 1.00×）。</summary>
        internal static double GetTechSpeedMultiplier()
        {
            return 1.0 + MaterialReformerConsts.SpeedPerTechLevel * GetSpeedTechLevel();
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
        /// 当前应计功耗的那一件原料的增产剂等级：与生产循环同一确定性顺序（可转化物品里 ID 最小者）。
        /// 无输入/都不可转化时为 0（未涂）。不分配内存。
        /// </summary>
        internal static int GetActiveSprayLevel(ReformerState state)
        {
            if (state == null)
            {
                return 0;
            }
            int inputId = state.PeekNextConvertibleInputId();
            return inputId > 0 ? state.GetSprayedLevel(inputId) : 0;
        }

        /// <summary>
        /// 物质重组炉的**有效速度倍率**（生产循环与功耗缩放共用的唯一口径）：
        ///   (1 + 0.10 × 3994 科技等级) × (1 + Cargo.accTableMilli[当前原料的平均增产剂等级])。
        /// 生产循环里科技倍率乘进 Accumulator、增产剂倍率除进单件耗时，二者乘积即实际吞吐倍率；
        /// 功耗按方案 v3.0 §2.6 决策**线性**缩放：workEnergyPerTick = 基础 20 MW × 本倍率。
        /// </summary>
        internal static double GetEffectiveSpeedMultiplier(ReformerState state)
        {
            return GetTechSpeedMultiplier() * (1.0 + GetProliferatorSpeedBonus(GetActiveSprayLevel(state)));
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
                // 约每秒一次：清掉已被拆除机器的残留状态，并自愈旧档中因 remainInc 覆盖卡死的分拣器。
                PruneDestroyed(factory, fs);
                HealStuckInserters(factory, fs);
            }
        }

        private static void TickOne(PlanetFactory factory, FactorySystem fs, int assemblerId, int entityId, long time)
        {
            ReformerState state = MaterialReformerStateStore.GetOrCreate(fs, entityId);

            // 同步装配器速度字段：原版窗口/逻辑有时直接读 speed；10000 对应 1.00× 基础速度。
            int speed = (int)Math.Round(10000.0 * GetEffectiveSpeedMultiplier(state));
            if (speed < 10000)
            {
                speed = 10000;
            }
            fs.assemblerPool[assemblerId].speed = speed;
            fs.assemblerPool[assemblerId].speedOverride = speed;

            // 兜底：万一有配方被设进来（老存档/其他 MOD），立刻清掉，否则引擎会按配方跑生产。
            if (fs.assemblerPool[assemblerId].recipeId != 0)
            {
                Plugin.Log.LogWarning(MaterialReformerConsts.LogTag +
                    " 检测到 2705 被设置了配方，已清空（物质重组炉不使用配方面板）。entity=" + entityId);
                fs.assemblerPool[assemblerId].SetRecipe(0, factory.entitySignPool);
            }

            EntityData data = factory.entityPool[entityId];

            long last = state.LastTickTime;
            state.LastTickTime = time;
            if (last < 0)
            {
                state.Status = ReformerStatus.Idle;
                fs.assemblerPool[assemblerId].replicating = false;
                AlignPowerConsumer(factory, entityId, data.powerConId, state);
                return;
            }
            long delta = time - last;
            if (delta <= 0)
            {
                AlignPowerConsumer(factory, entityId, data.powerConId, state);
                return;
            }

            float ratio = GetPowerRatio(factory, data.powerConId);
            if (ratio < 0.1f)
            {
                state.Status = ReformerStatus.NoPower;
                fs.assemblerPool[assemblerId].replicating = false;
                AlignPowerConsumer(factory, entityId, data.powerConId, state);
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
            // 本 tick 的状态/原料/科技已确定：实时把本实体 workEnergyPerTick 更新为
            // 基础 20 MW × 有效速度倍率（线性），并同步 requiredEnergy；待机功耗不缩放。
            AlignPowerConsumer(factory, entityId, data.powerConId, state);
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

        private static int _powerScaleLogCount;
        private static bool _powerScaleVerified;

        /// <summary>
        /// 每 tick 校准本实体 2705 的 PowerConsumerComponent：
        ///   workEnergyPerTick = 基础 20 MW（333333 J/tick） × 有效速度倍率（线性、四舍五入、下限基础值）
        ///   idleEnergyPerTick = 33333 J/tick（≈2 MW，**不缩放**；文档未规定 2705 待机值，保持既有设计）
        ///   requiredEnergy    = 运行 ? 缩放后 work（permillage=1000） : idle
        /// 有效速度倍率 = (1 + 0.10×3994 科技等级) × (1 + 当前原料的增产剂加速)。
        /// prefabDesc 仍保持基础 20 MW（新机器初始 consumer 即基础值，本方法随即按当前等级覆盖）。
        /// 同时在旧存档/外部把 work 字段写回基础值（如 PowerSystem.Import 的旧档刷新）后自动恢复。
        /// 只在数值真正变化或首次确认时打日志；稳态零分配。
        /// </summary>
        private static void AlignPowerConsumer(PlanetFactory factory, int entityId, int pcId, ReformerState state)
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

            double multiplier = GetEffectiveSpeedMultiplier(state);
            long scaledWork = MaterialReformerConsts.ScaleWorkEnergyPerTick(multiplier);
            bool changed = false;
            if (consumer.workEnergyPerTick != scaledWork)
            {
                consumer.workEnergyPerTick = scaledWork;
                changed = true;
            }
            if (consumer.idleEnergyPerTick != MaterialReformerConsts.IdleEnergyPerTick)
            {
                consumer.idleEnergyPerTick = MaterialReformerConsts.IdleEnergyPerTick;
                changed = true;
            }
            bool running = state != null && state.Status == ReformerStatus.Running;
            consumer.SetRequiredEnergy(running, 1000);

            if (changed)
            {
                _powerScaleLogCount++;
                if (_powerScaleLogCount <= 3 || (_powerScaleLogCount % 100) == 0)
                {
                    int sprayLevel = GetActiveSprayLevel(state);
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 2705 运行功耗随有效速度缩放（线性）：entity={1} pcId={2} 基础 {3} J/tick（20 MW） × {4:0.###} 倍" +
                        "（3994 科技 {5} 级 × 当前原料增产剂等级 {6}） = {7} J/tick（{8:0.##} MW）；" +
                        "待机保持 {9} J/tick（{10:0.##} MW），不缩放。",
                        MaterialReformerConsts.LogTag, entityId, pcId,
                        MaterialReformerConsts.WorkEnergyPerTick, multiplier, GetSpeedTechLevel(), sprayLevel,
                        scaledWork, MaterialReformerConsts.WorkPowerMw(multiplier),
                        MaterialReformerConsts.IdleEnergyPerTick,
                        MaterialReformerConsts.IdleEnergyPerTick * 60.0 / 1000000.0));
                }
            }
            else if (!_powerScaleVerified)
            {
                _powerScaleVerified = true;
                int sprayLevel = GetActiveSprayLevel(state);
                Plugin.Log.LogInfo(string.Format(
                    "{0} 2705 功耗生效确认：entity={1} pcId={2} 基础 20 MW；有效速度倍率={3:0.###}" +
                    "（3994 科技 {4} 级 × 当前原料增产剂等级 {5}） → workEnergyPerTick={6}（{7:0.##} MW）；" +
                    "待机={8} J/tick（{9:0.##} MW，不缩放）；状态={10}。",
                    MaterialReformerConsts.LogTag, entityId, pcId, multiplier, GetSpeedTechLevel(), sprayLevel,
                    consumer.workEnergyPerTick, MaterialReformerConsts.WorkPowerMw(multiplier),
                    consumer.idleEnergyPerTick,
                    consumer.idleEnergyPerTick * 60.0 / 1000000.0, state != null ? state.Status.ToString() : "null"));
            }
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

        private static void HealStuckInserters(PlanetFactory factory, FactorySystem fs)
        {
            InserterComponent[] pool = fs.inserterPool;
            if (pool == null)
            {
                return;
            }
            int cursor = Math.Min(fs.inserterCursor, pool.Length);
            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i)
                {
                    continue;
                }
                int target = pool[i].insertTarget;
                if (target <= 0 || !IsReformerEntity(factory, target))
                {
                    continue;
                }
                if (pool[i].itemId > 0 && pool[i].itemCount > 0 && pool[i].stackCount > pool[i].itemCount)
                {
                    int oldStack = pool[i].stackCount;
                    int oldInc = pool[i].itemInc;
                    pool[i].stackCount = pool[i].itemCount;
                    int maxInc = pool[i].itemCount * 4;
                    if (pool[i].itemInc > maxInc)
                    {
                        pool[i].itemInc = (short)maxInc;
                    }
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 运行期自愈卡死分拣器：inserter={1} target={2} item={3} count={4} stackCount {5}->{6} itemInc {7}->{8}",
                        MaterialReformerConsts.LogTag, i, target, pool[i].itemId, pool[i].itemCount,
                        oldStack, pool[i].stackCount, oldInc, pool[i].itemInc));
                }
            }
        }

        /// <summary>一键取回输入缓冲区的全部物品到玩家背包（保留增产点数；背包满则保留剩余）。</summary>
        internal static int TakeAllInputToPlayer(PlanetFactory factory, int entityId, Player player, out bool inventoryFull)
        {
            inventoryFull = false;
            if (factory == null || factory.factorySystem == null || player == null || !IsReformerEntity(factory, entityId))
            {
                return 0;
            }
            ReformerState state;
            if (!MaterialReformerStateStore.TryGet(factory.factorySystem, entityId, out state) || state.InputTotal <= 0)
            {
                return 0;
            }
            List<int> keys = new List<int>(state.Input.Keys);
            keys.Sort();
            int totalTaken = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                int itemId = keys[i];
                int count;
                if (!state.Input.TryGetValue(itemId, out count) || count <= 0)
                {
                    continue;
                }
                int totalInc = 0;
                int rawInc;
                if (state.SprayedIncSum.TryGetValue(itemId, out rawInc) && rawInc > 0)
                {
                    totalInc = Math.Min(rawInc, count * MaterialReformerConsts.ProliferatorMaxLevel);
                }
                int added = player.TryAddItemToPackage(itemId, count, totalInc, false, entityId);
                if (added > 0)
                {
                    totalTaken += added;
                    UIItemup.Up(itemId, added);
                    if (added >= count)
                    {
                        state.Input.Remove(itemId);
                        state.SprayedCount.Remove(itemId);
                        state.SprayedIncSum.Remove(itemId);
                    }
                    else
                    {
                        inventoryFull = true;
                        int remain = count - added;
                        state.Input[itemId] = remain;
                        int sc;
                        if (state.SprayedCount.TryGetValue(itemId, out sc) && sc > remain)
                        {
                            state.SprayedCount[itemId] = remain;
                        }
                        if (totalInc > 0)
                        {
                            int remainInc = (int)Math.Round(totalInc * (double)remain / count);
                            if (remainInc <= 0)
                            {
                                state.SprayedCount.Remove(itemId);
                                state.SprayedIncSum.Remove(itemId);
                            }
                            else
                            {
                                state.SprayedIncSum[itemId] = remainInc;
                            }
                        }
                    }
                }
                else
                {
                    inventoryFull = true;
                }
            }
            state.RecomputeTotals();
            if (state.InputTotal == 0 && state.Status == ReformerStatus.Running)
            {
                state.Status = ReformerStatus.Idle;
            }
            return totalTaken;
        }

        /// <summary>一键取回输出缓冲区的全部物品到玩家背包（背包满则保留剩余）。</summary>
        internal static int TakeAllOutputToPlayer(PlanetFactory factory, int entityId, Player player, out bool inventoryFull)
        {
            inventoryFull = false;
            if (factory == null || factory.factorySystem == null || player == null || !IsReformerEntity(factory, entityId))
            {
                return 0;
            }
            ReformerState state;
            if (!MaterialReformerStateStore.TryGet(factory.factorySystem, entityId, out state) || state.OutputTotal <= 0)
            {
                return 0;
            }
            List<int> keys = new List<int>(state.Output.Keys);
            keys.Sort();
            int totalTaken = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                int itemId = keys[i];
                int count;
                if (!state.Output.TryGetValue(itemId, out count) || count <= 0)
                {
                    continue;
                }
                int added = player.TryAddItemToPackage(itemId, count, 0, false, entityId);
                if (added > 0)
                {
                    totalTaken += added;
                    UIItemup.Up(itemId, added);
                    if (added >= count)
                    {
                        state.Output.Remove(itemId);
                    }
                    else
                    {
                        inventoryFull = true;
                        state.Output[itemId] = count - added;
                    }
                }
                else
                {
                    inventoryFull = true;
                }
            }
            state.RecomputeTotals();
            return totalTaken;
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
            double multiplier = GetEffectiveSpeedMultiplier(state);
            return string.Format(
                "状态={0} 输入={1}/{2} 输出={3}/{4} 核心={5}/{6} 批次进度={7}/{8} 最近转化={9}->{10} 科技={11}级 " +
                "有效速度倍率={12:F2}×（增产剂等级{13}） 运行功耗={14:0.##} MW 映射共{15}对",
                state.Status, state.InputTotal, MaterialReformerConfig.InputCapacity, state.OutputTotal,
                MaterialReformerConfig.OutputCapacity, state.CoreCount, MaterialReformerConfig.CoreCapacity,
                state.Progress, MaterialReformerConfig.CorePerBatch, state.LastInputId, state.LastOutputId,
                GetSpeedTechLevel(), multiplier, GetActiveSprayLevel(state),
                MaterialReformerConsts.WorkPowerMw(multiplier), MaterialReformerMapping.PairCount);
        }
    }
}
