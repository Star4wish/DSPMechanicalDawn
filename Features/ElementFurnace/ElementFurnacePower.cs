using System;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 的每实体功耗校准（方案 v3.0 §2.6：工作 5.4 MW = 90000 J/tick；待机 240 kW = 4000 J/tick）。
    ///
    /// 引擎事实（GameFull.cs 行号）：
    /// - 新机器：`PlanetFactory.BuildEntity` 用 `prefabDesc.workEnergyPerTick/idleEnergyPerTick` 建
    ///   `PowerConsumerComponent`（L208469）。2713 的 prefabDesc 初值由 ElementFurnaceFeature 写成 90000/4000。
    /// - 每 tick：装配器循环无条件调用 `AssemblerComponent.SetPCState(consumerPool)`（L99040 / L99063），
    ///   `SetPCState` 再 `pcPool[pcId].SetRequiredEnergy(replicating, 1000 + extraPowerRatio)`（L25523-25526），
    ///   而 `SetRequiredEnergy(working, permillage)` = `working ? workEnergyPerTick*permillage/1000 : idleEnergyPerTick`
    ///   （L58915-58918）。UIAssemblerWindow 的功率显示与电网结算读的是 `consumerPool[pcId].requiredEnergy`
    ///   （L467886-467890）。
    /// - 旧存档：consumer 的 work/idle 字段随 `PowerConsumerComponent.Export` 写盘（L58875-58876）、
    ///   `Import` 读回（L58898-58899）；已建的 2713 保存的是旧值（克隆源 2315 位面熔炉原值），
    ///   不会因为 prefabDesc 改了而自动更新。所以每 tick 在 SetPCState 前缀里按实体校准一次工作/待机字段
    ///   （幂等：校准后就是常量比较），让 requiredEnergy、鼠标悬停与 `power` 统计一致。
    ///
    /// 识别 2713：`AssemblerComponent` 没有 protoId；沿用 `ElementFurnaceBuffers` 的既有约定——
    /// `speed == 10000 × 配置倍率`（默认 40000）。原版最快装配器只有 20000（重组式制造台），不会误命中；
    /// 这里不依赖 recipeId，因此无配方/待机的 2713 也会被校准。若配置改了速度倍率，旧机台 speed 与当前
    /// 配置不一致时会被安全跳过（与缓冲放大同样的已知边界）。
    ///
    /// 兜底：`AssemblerComponent.SetPCState` 标注了 `[MethodImpl(MethodImplOptions.AggressiveInlining)]`，
    /// 在 Mono JIT 下这种极小方法可能被内联（尤其在 FactorySystem/并行装配器紧循环里），从而绕过 Harmony 前缀。
    /// 引擎的 SetPCState 只会改写 `requiredEnergy`，不会改写 work/idle 字段；因此再加一条
    /// `GameLogic.LogicFrame` 低频兜底（约每秒一次，按实体 protoId==2713 精确识别），把 work/idle 写回常量，
    /// 引擎后续每 tick 用它们重算 requiredEnergy 即恢复正确。两条路径都幂等、稳态零分配。
    /// </summary>
    internal static class ElementFurnacePower
    {
        private static bool _loggedVerified;
        private static int _alignedCount;

        /// <summary>这台装配器的速度是不是 2713 的配置速度（不要求已装配方）。</summary>
        internal static bool IsFurnaceBySpeed(AssemblerComponent assembler)
        {
            int speed = ElementFurnaceBuffers.FurnaceSpeed;
            return assembler.speed == speed || assembler.speedOverride == speed;
        }

        /// <summary>`AssemblerComponent.SetPCState` 前缀调用：把 2713 的 consumer 工作/待机功耗字段校准为常量。</summary>
        internal static void AlignConsumer(ref AssemblerComponent assembler, PowerConsumerComponent[] pcPool)
        {
            try
            {
                if (!ElementFurnaceConfig.Enabled || pcPool == null)
                {
                    return;
                }
                if (!IsFurnaceBySpeed(assembler))
                {
                    return;
                }
                AlignConsumerCore(ref assembler, pcPool);
            }
            catch (Exception e)
            {
                // 每 tick 热路径：异常只记一次，绝不影响装配器/工厂 tick。
                Plugin.Log.LogError("[元素熔炉] 2713 功耗校准异常（已隔离）：" + e);
            }
        }

        /// <summary>
        /// 核心校准：把 consumer 的 work/idle 每 tick 能量写成常量（90000/4000），并按与原版
        /// `SetPCState` 相同的公式立即重算 `requiredEnergy`（working ? work*permillage/1000 : idle），
        /// 使 SetPCState 前缀与低频兜底两条路径效果一致。调用方保证 pcPool 非空。幂等、稳态零分配。
        /// </summary>
        internal static void AlignConsumerCore(ref AssemblerComponent assembler, PowerConsumerComponent[] pcPool)
        {
            int pcId = assembler.pcId;
            if (pcId <= 0 || pcId >= pcPool.Length)
            {
                return;
            }
            ref PowerConsumerComponent consumer = ref pcPool[pcId];
            if (consumer.id != pcId)
            {
                return;
            }

            long oldWork = consumer.workEnergyPerTick;
            long oldIdle = consumer.idleEnergyPerTick;
            bool changed = false;
            if (oldWork != ElementFurnaceConsts.WorkEnergyPerTick)
            {
                consumer.workEnergyPerTick = ElementFurnaceConsts.WorkEnergyPerTick;
                changed = true;
            }
            if (oldIdle != ElementFurnaceConsts.IdleEnergyPerTick)
            {
                consumer.idleEnergyPerTick = ElementFurnaceConsts.IdleEnergyPerTick;
                changed = true;
            }

            // 原版 SetPCState 的等价重算（permillage 含增产剂加速带来的额外功耗比例）。
            consumer.SetRequiredEnergy(assembler.replicating, 1000 + assembler.extraPowerRatio);

            if (changed)
            {
                _alignedCount++;
                if (_alignedCount <= 3 || (_alignedCount % 100) == 0)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[元素熔炉] 2713 功耗校准（旧实体/旧存档）：entity={0} pcId={1} 工作 {2}→{3} J/tick（{4:0.##} MW），" +
                        "待机 {5}→{6} J/tick（{7:0.##} kW）。",
                        assembler.entityId, pcId, oldWork, ElementFurnaceConsts.WorkEnergyPerTick,
                        ElementFurnaceConsts.WorkPowerMw, oldIdle, ElementFurnaceConsts.IdleEnergyPerTick,
                        ElementFurnaceConsts.IdlePowerKw));
                }
            }
            else if (!_loggedVerified)
            {
                _loggedVerified = true;
                Plugin.Log.LogInfo(string.Format(
                    "[元素熔炉] 2713 功耗生效确认：entity={0} pcId={1} workEnergyPerTick={2}（{3:0.##} MW）" +
                    " idleEnergyPerTick={4}（{5:0.##} kW）；requiredEnergy 按 replicating/extraPowerRatio 重算。",
                    assembler.entityId, pcId, consumer.workEnergyPerTick, ElementFurnaceConsts.WorkPowerMw,
                    consumer.idleEnergyPerTick, ElementFurnaceConsts.IdlePowerKw));
            }
        }

        /// <summary>
        /// 低频兜底（约 1 秒一次，由 `GameLogic.LogicFrame` 后缀调用）：按实体 protoId == 2713 精确识别装配器，
        /// 不依赖 speed/配置，也不依赖 SetPCState 前缀是否被 JIT 内联绕过；同时覆盖无配方待机与旧存档。
        /// 只写常量值，与 SetPCState 前缀幂等。稳态零分配。
        /// </summary>
        internal static void AlignAllFurnaces()
        {
            if (!ElementFurnaceConfig.Enabled)
            {
                return;
            }
            try
            {
                GameData data = GameMain.data;
                if (data == null || data.factories == null)
                {
                    return;
                }
                int count = Math.Min(data.factoryCount, data.factories.Length);
                for (int i = 0; i < count; i++)
                {
                    PlanetFactory factory = data.factories[i];
                    if (factory == null)
                    {
                        continue;
                    }
                    FactorySystem fs = factory.factorySystem;
                    PowerSystem ps = factory.powerSystem;
                    if (fs == null || ps == null)
                    {
                        continue;
                    }
                    AssemblerComponent[] pool = fs.assemblerPool;
                    PowerConsumerComponent[] consumers = ps.consumerPool;
                    EntityData[] entities = factory.entityPool;
                    if (pool == null || consumers == null || entities == null)
                    {
                        continue;
                    }
                    int cursor = Math.Min(fs.assemblerCursor, pool.Length);
                    for (int j = 1; j < cursor; j++)
                    {
                        if (pool[j].id != j)
                        {
                            continue;
                        }
                        int entityId = pool[j].entityId;
                        if (entityId <= 0 || entityId >= entities.Length)
                        {
                            continue;
                        }
                        if (entities[entityId].id != entityId
                            || (int)entities[entityId].protoId != ElementFurnaceConsts.ItemId)
                        {
                            continue;
                        }
                        AlignConsumerCore(ref pool[j], consumers);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[元素熔炉] 2713 功耗周期兜底校准异常（已隔离）：" + e);
            }
        }
    }
}
