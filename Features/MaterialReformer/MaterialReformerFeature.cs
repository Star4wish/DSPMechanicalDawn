using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 2705 物质重组炉特性入口（FeatureRegistry 反射调用 Install / OnLoadingFinished）。
    ///
    /// 路线（P2，见 spec-machines.md §21.4 与 NOTES.md 的引擎取证）：
    /// 1. prefabDesc 改造：assemblerRecipeType = 自定义 21 ⇒ PrefabDesc.isAssembler 为真
    ///    ⇒ PlanetFactory 建机器时创建 AssemblerComponent（有输入/输出缓冲与装配器窗口）。
    ///    21 不注册任何配方 ⇒ 配方选择器为空 ⇒ 玩家不会给 2705 设配方（规格 §5.3/§7.15.5）。
    /// 2. 投料：2705 保持 recipeId == 0 ⇒ 原版 InsertInto 的装配器分支因 recipeExecuteData == null
    ///    直接 return 0；注入器还会 careNeeds（needs 为空拒绝投料）。所以前缀接管 InsertInto/PickFrom、
    ///    并在 SetInserterInsertTarget 上关掉 careNeeds。
    /// 3. 生产：GameTick 里原版只在 recipeId != 0 时才跑 InternalUpdate ⇒ 2705 完全安全地被跳过；
    ///    本特性在 GameTick 后缀里用 time 参数推进自己的循环（1 件/60 tick，每 8 件扣 1 黎明核心）。
    /// 4. 存档：FactorySystem.Export/Import 段尾追加私有段（magic 校验 + 位置回退，兼容旧档）。
    /// </summary>
    internal static class MaterialReformerFeature
    {
        private static readonly string Tag = MaterialReformerConsts.LogTag;

        private static bool _prefabConfigured;
        private static bool _warnedMissingItem;
        private static bool _mappingVerified;
        private static int _selfHealCount;

        internal static void Install(Harmony harmony)
        {
            try
            {
                MaterialReformerConfig.Init(Plugin.Instance != null ? Plugin.Instance.Config : null);
                if (!MaterialReformerConfig.Enabled)
                {
                    Plugin.Log.LogInfo(Tag + " 已禁用（Features/EnableMaterialReformer = false），本特性不生效。");
                    return;
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 特性已挂载：2705 不设配方，按物品 ID 后继映射表 1:1 转化；{1} tick/件，每 {2} 件消耗 1 个黎明核心（{3}）；功率 {4:0.0} MW。补丁由 Plugin 的 PatchAll 统一挂上。",
                    Tag, MaterialReformerConfig.TicksPerItem, MaterialReformerConfig.CorePerBatch,
                    MaterialReformerConsts.CoreItemId, MaterialReformerConsts.WorkEnergyPerTick * 60.0 / 1000000.0));
                Plugin.Log.LogInfo(string.Format(
                    "{0} 功耗规则（v3.0 §2.6，线性）：运行功耗 = 基础 20 MW × 有效速度倍率（3994 科技 {1:0}%/级 × 当前原料增产剂加速）；" +
                    "每 tick 写入实体 PowerConsumerComponent.workEnergyPerTick（基础 {2} J/tick），prefabDesc 保持基础值；待机保持 {3} J/tick（{4:0.##} MW）不缩放。",
                    Tag, MaterialReformerConsts.SpeedPerTechLevel * 100.0, MaterialReformerConsts.WorkEnergyPerTick,
                    MaterialReformerConsts.IdleEnergyPerTick, MaterialReformerConsts.IdleEnergyPerTick * 60.0 / 1000000.0));
                if (harmony == null)
                {
                    Plugin.Log.LogWarning(Tag + " 收到空 Harmony 实例，补丁可能未挂载（不影响 prefab 改造）。");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " Install 失败（已隔离）：" + e);
            }
        }

        internal static void OnLoadingFinished()
        {
            try
            {
                if (!MaterialReformerConfig.Enabled)
                {
                    return;
                }
                // 此时 ItemProto 已 Preload、PlanetFactory.PrefabDescByModelIndex 已建立（引用数组，改字段立即可见）。
                EnsurePrefabConfigured("OnLoadingFinished");
                DumpConfiguration("OnLoadingFinished");
                VerifyMappingOnce();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " OnLoadingFinished 失败（已隔离）：" + e);
            }
        }

        /// <summary>
        /// 幂等地把 2705 的 PrefabDesc 改造成「自定义配方类型 21 的装配器」。
        /// 可以从 OnLoadingFinished 调，也可以被 GameTick 后缀作为兜底 lazy 调用
        /// （防止 Injector.ApplyBuildingRecipeTypes 在特性之后又把类型写回 Assemble(4)）。
        /// </summary>
        internal static bool EnsurePrefabConfigured(string reason)
        {
            if (!MaterialReformerConfig.Enabled)
            {
                return false;
            }
            try
            {
                ItemProto itemProto = LDB.items != null ? LDB.items.Select(MaterialReformerConsts.BuildingId) : null;
                if (itemProto == null)
                {
                    if (!_warnedMissingItem)
                    {
                        _warnedMissingItem = true;
                        Plugin.Log.LogError(Tag + " 找不到物品 2705（建筑未注册？），无法改造 PrefabDesc。");
                    }
                    return false;
                }
                ModelProto modelProto = LDB.models != null ? LDB.models.Select(MaterialReformerConsts.BuildingModelId) : null;
                bool changed = false;
                changed |= ApplyToDesc(itemProto.prefabDesc, reason);
                if (modelProto != null && !ReferenceEquals(modelProto.prefabDesc, itemProto.prefabDesc))
                {
                    changed |= ApplyToDesc(modelProto.prefabDesc, reason + "/model");
                }
                // 〔模型〕仅替换 2705 的独立深克隆 PrefabDesc；若与克隆源 65/2303 共享引用则跳过，
                // 保证原版 2303 制造台 Mk.I 的模型完全不受影响。
                if (itemProto.prefabDesc != null
                    && !IsSharedWithSourcePrefab(itemProto.prefabDesc)
                    && MaterialReformerModel.ApplyToPrefabDesc(itemProto.prefabDesc))
                {
                    changed = true;
                }
                if (modelProto != null
                    && modelProto.prefabDesc != null
                    && !ReferenceEquals(modelProto.prefabDesc, itemProto.prefabDesc)
                    && !IsSharedWithSourcePrefab(modelProto.prefabDesc)
                    && MaterialReformerModel.ApplyToPrefabDesc(modelProto.prefabDesc))
                {
                    changed = true;
                }
                if (changed || !_prefabConfigured)
                {
                    _prefabConfigured = true;
                    Plugin.Log.LogInfo(string.Format(
                        "{0} PrefabDesc 已配置（{1}）：2705 assemblerRecipeType={2}（自定义，不注册配方）、isAssembler={3}、" +
                        "prefab 基础功耗 {4}/{5} tick（运行功耗由运行时按有效速度倍率线性放大，prefab 不写动态值）。",
                        Tag, reason, (int)MaterialReformerConsts.CustomRecipeType,
                        itemProto.prefabDesc != null && itemProto.prefabDesc.isAssembler,
                        MaterialReformerConsts.WorkEnergyPerTick, MaterialReformerConsts.IdleEnergyPerTick));
                }
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " EnsurePrefabConfigured 失败（已隔离）：" + e);
                return false;
            }
        }

        /// <summary>
        /// 2705 的 PrefabDesc 是否与克隆源（模型 65 / 原版物品 2303 制造台 Mk.I）共享同一引用。
        /// 共享时绝不能写入自定义模型（否则会把原版制造台改掉）。
        /// </summary>
        private static bool IsSharedWithSourcePrefab(PrefabDesc desc)
        {
            try
            {
                if (LDB.items != null)
                {
                    ItemProto src = LDB.items.Select(2303);
                    if (src != null && src.prefabDesc != null && ReferenceEquals(src.prefabDesc, desc))
                    {
                        return true;
                    }
                }
                if (LDB.models != null)
                {
                    ModelProto model = LDB.models.Select(MaterialReformerModel.SrcModelId);
                    if (model != null && model.prefabDesc != null && ReferenceEquals(model.prefabDesc, desc))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // 护栏本身失败时按「未被共享」处理（无共享时才会写入模型，失败也不影响原版）。
            }
            return false;
        }

        private static bool ApplyToDesc(PrefabDesc desc, string reason)
        {
            if (desc == null)
            {
                return false;
            }
            bool changed = false;
            if (desc.assemblerRecipeType != MaterialReformerConsts.CustomRecipeType)
            {
                desc.assemblerRecipeType = MaterialReformerConsts.CustomRecipeType;
                changed = true;
            }
            if (!desc.isAssembler)
            {
                desc.isAssembler = true;
                changed = true;
            }
            if (desc.assemblerSpeed != 10000)
            {
                desc.assemblerSpeed = 10000; // 1×（真正的节拍由本特性按 tick 控制）
                changed = true;
            }
            if (desc.workEnergyPerTick != MaterialReformerConsts.WorkEnergyPerTick)
            {
                desc.workEnergyPerTick = MaterialReformerConsts.WorkEnergyPerTick;
                changed = true;
            }
            if (desc.idleEnergyPerTick != MaterialReformerConsts.IdleEnergyPerTick)
            {
                desc.idleEnergyPerTick = MaterialReformerConsts.IdleEnergyPerTick;
                changed = true;
            }
            return changed;
        }

        /// <summary>PrefabDesc 是否已被外部改回原版装配器形态（自愈判定用）。</summary>
        private static bool IsDescWrong(PrefabDesc desc)
        {
            if (desc == null)
            {
                return false;
            }
            return desc.assemblerRecipeType != MaterialReformerConsts.CustomRecipeType
                || !desc.isAssembler
                || desc.workEnergyPerTick != MaterialReformerConsts.WorkEnergyPerTick;
        }

        /// <summary>
        /// 自愈：Injector.ApplyBuildingRecipeTypes 会把 2705 的类型写回 Assemble(4)，
        /// 而 4 会让装配器窗口显示原版装配配方（玩家就可能给 2705 设配方）。
        /// GameTick 后缀每秒调一次，发现不对就改回 21。
        /// </summary>
        internal static void SelfHealPrefab()
        {
            if (!MaterialReformerConfig.Enabled || !MaterialReformerConfig.SelfHeal)
            {
                return;
            }
            try
            {
                ItemProto itemProto = LDB.items != null ? LDB.items.Select(MaterialReformerConsts.BuildingId) : null;
                if (itemProto == null || itemProto.prefabDesc == null)
                {
                    return;
                }
                bool wrong = IsDescWrong(itemProto.prefabDesc);
                if (!wrong)
                {
                    // Injector 会同时写 item 与 model 两处 PrefabDesc，后者在旧存档实体创建时被读取，
                    // 所以即使 item 侧已正确，也要检查 model 侧（两者可能不是同一个引用）。
                    ModelProto modelProto = LDB.models != null ? LDB.models.Select(MaterialReformerConsts.BuildingModelId) : null;
                    if (modelProto != null && modelProto.prefabDesc != null && modelProto.prefabDesc != itemProto.prefabDesc)
                    {
                        wrong = IsDescWrong(modelProto.prefabDesc);
                    }
                }
                if (!wrong)
                {
                    return;
                }
                _selfHealCount++;
                if (_selfHealCount <= 3 || _selfHealCount % 100 == 0)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "{0} 检测到 2705 的 PrefabDesc 被外部改回（assemblerRecipeType={1}），第 {2} 次自愈为 {3}。",
                        Tag, (int)itemProto.prefabDesc.assemblerRecipeType, _selfHealCount,
                        (int)MaterialReformerConsts.CustomRecipeType));
                }
                EnsurePrefabConfigured("SelfHeal#" + _selfHealCount);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " SelfHealPrefab 失败（已隔离）：" + e);
            }
        }

        internal static void DumpConfiguration(string reason)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(Tag).Append(" 配置（").Append(reason).Append("）：")
                    .Append("启用=").Append(MaterialReformerConfig.Enabled)
                    .Append("，输入缓冲=").Append(MaterialReformerConfig.InputCapacity)
                    .Append("，输出缓冲=").Append(MaterialReformerConfig.OutputCapacity)
                    .Append("，核心缓冲=").Append(MaterialReformerConfig.CoreCapacity)
                    .Append("，每批件数=").Append(MaterialReformerConfig.CorePerBatch)
                    .Append("，单件耗时=").Append(MaterialReformerConfig.TicksPerItem).Append(" tick")
                    .Append("，基础运行功率=").Append(MaterialReformerConsts.FormatPowerMW(1.0))
                    .Append("（运行功耗=基础×有效速度倍率，线性缩放；待机=")
                    .Append((MaterialReformerConsts.IdleEnergyPerTick * 60.0 / 1000000.0).ToString("0.##",
                        System.Globalization.CultureInfo.InvariantCulture))
                    .Append(" MW，不缩放）")
                    .Append("，核心物品=").Append(MaterialReformerConsts.CoreItemId)
                    .Append("，自愈=").Append(MaterialReformerConfig.SelfHeal);
                Plugin.Log.LogInfo(sb.ToString());
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(Tag + " DumpConfiguration 失败（不影响功能）：" + e.Message);
            }
        }

        /// <summary>加载完成后校验一次：2705 存在、映射表建好、抽查若干链是否与规格样例一致（只告警不阻断）。</summary>
        internal static void VerifyMappingOnce()
        {
            if (_mappingVerified)
            {
                return;
            }
            _mappingVerified = true;
            try
            {
                MaterialReformerMapping.EnsureBuilt();
                if (MaterialReformerMapping.PairCount <= 0)
                {
                    Plugin.Log.LogWarning(Tag + " 映射表为空（物品表可能尚未加载完），将在运行时惰性重建。");
                    return;
                }
                MaterialReformerMapping.LogSample(40);

                // 规格 §5.2 的实测样例链：如果不一致只告警（物品表可能被其它 MOD 插号改变，这是已知风险）。
                int[] samples = new int[]
                {
                    2001, 2002, 2011, 2012, 2013, 2101, 2301, 2303, 2304, 2314, 1101, 1102, 1001, 2201,
                };
                StringBuilder sb = new StringBuilder();
                int mismatched = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    int from = samples[i];
                    if (LDB.items.Select(from) == null)
                    {
                        continue;
                    }
                    if (!MaterialReformerMapping.TryGetNext(from, out int next))
                    {
                        sb.Append(" [").Append(from).Append(" 无后继]");
                        mismatched++;
                        continue;
                    }
                    sb.Append(' ').Append(from).Append("->").Append(next);
                }
                Plugin.Log.LogInfo(Tag + " 映射抽样（规格样例核对）：" + sb);
                if (mismatched > 0)
                {
                    Plugin.Log.LogWarning(Tag + " 有 " + mismatched + " 个样例物品没有后继，物品表可能被裁剪或映射生成过早。");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " VerifyMappingOnce 失败（已隔离）：" + e);
            }
        }

        // ────────────────────────────── 诊断入口（DevConsole / 其它特性可调） ──────────────────────────────

        /// <summary>打印所有星球上 2705 的状态（由 Lead 在 DevConsole 里按需调用）。</summary>
        internal static void DumpAllStates()
        {
            try
            {
                int total = 0;
                if (GameMain.data != null && GameMain.data.factories != null)
                {
                    for (int i = 0; i < GameMain.data.factories.Length; i++)
                    {
                        PlanetFactory factory = GameMain.data.factories[i];
                        if (factory == null || factory.factorySystem == null)
                        {
                            continue;
                        }
                        FactoryReformerState all;
                        if (!MaterialReformerStateStore.TryGetFactory(factory.factorySystem, out all) || all.ByEntity.Count == 0)
                        {
                            continue;
                        }
                        foreach (KeyValuePair<int, ReformerState> kv in all.ByEntity)
                        {
                            total++;
                            Plugin.Log.LogInfo(string.Format("{0} 星球 {1} 实体 {2}：{3}", Tag, i, kv.Key,
                                MaterialReformerLogic.Describe(factory.factorySystem, kv.Key)));
                        }
                    }
                }
                Plugin.Log.LogInfo(Tag + " 共 " + total + " 台物质重组炉（映射 " + MaterialReformerMapping.PairCount + " 对）。");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " DumpAllStates 失败（已隔离）：" + e);
            }
        }
    }
}
