using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 2706 质量驱动器特性入口。FeatureRegistry 反射扫描到本类（static class + Install(Harmony)）后自动挂载。
    ///
    /// 设计要点（详见 NOTES.md）：
    /// - 2706 的 PrefabDesc 来自克隆的 2311 模型/prefab（带 EjectorDesc），因此实体放置时 PlanetFactory 会自动
    ///   NewEjectorComponent，原版 FactorySystem.GameTick 每帧驱动它。我们不改 PrefabDesc 行为，只做
    ///   "输入拦截 + 只喂 1 帆 + 开火观测 + 货物交付"。
    /// - OnLoadingFinished 会打印/校验 PrefabDesc 事实；若 isEjector 意外为 false，则从 2311 克隆一份 PrefabDesc
    ///   修补到 2706（可回滚：不写盘，重启即恢复）。
    /// </summary>
    internal static class MassDriverFeature
    {
        internal static void Install(Harmony harmony)
        {
            try
            {
                MassDriverConfig.Init(Plugin.Instance != null ? Plugin.Instance.Config : null);
                if (!MassDriverConfig.Enabled)
                {
                    // 工厂私有段由 Core/FactorySaveSection 容器在 Plugin.Awake 里统一注册/读写，
                    // 与这里的特性开关无关；这里只跳过 2706 的行为补丁。
                    Plugin.Log.LogInfo("[MassDriver] EnableMassDriver=false：2706 行为停用（工厂私有段容器仍会对称读写）");
                    return;
                }
                MassDriverPatches.AttachPatches(harmony);
                // 〔0.4.1〕投递动画（飞行包裹）配置与日志。
                MassDriverFlight.Init();
                Plugin.Log.LogInfo("[MassDriver] 2706 质量驱动器特性已安装（等待 OnLoadingFinished 校验 PrefabDesc）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MassDriver] Install 异常（特性被隔离，不影响其他特性）: " + ex);
            }
        }

        internal static void OnLoadingFinished()
        {
            try
            {
                // 〔0.5.0 · #14〕建造快捷栏分配：与 MassDriver 的功能开关无关，始终执行并刷新菜单。
                // （原版 UIBuildMenu 只收 cat<=15 且 idx<=12 的 buildIndex，我们 811..819 里 813+ 会被丢弃）
                try
                {
                    BuildBarSlots.Apply();
                    BuildBarSlots.RefreshVanillaMenu();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[BuildBar] 建造栏分配/刷新异常（已隔离）：" + ex.Message);
                }
                if (!MassDriverConfig.Enabled)
                {
                    return;
                }
                ItemProto driver = LDB.items.Select(MassDriverConsts.DriverItemId);
                ItemProto source = LDB.items.Select(MassDriverConsts.SourceEjectorItemId);
                if (driver == null)
                {
                    Plugin.Log.LogError("[MassDriver] LDB 里找不到物品 2706，数据注入失败？");
                    return;
                }
                LogPrefabFacts(driver, source);
                LogBrakeNetFacts();
                EnsureEjectorPrefab(driver, source);
                ApplyPowerOverride(driver);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MassDriver] OnLoadingFinished 异常: " + ex);
            }
        }

        private static void LogPrefabFacts(ItemProto driver, ItemProto source)
        {
            PrefabDesc desc = driver.prefabDesc;
            bool descNone = desc == null || object.ReferenceEquals(desc, PrefabDesc.none);
            Plugin.Log.LogInfo(
                "[MassDriver] PrefabDesc 核查 2706: ModelIndex=" + driver.ModelIndex
                + " prefabDesc=" + (descNone ? "none" : "ok")
                + (descNone
                    ? string.Empty
                    : (" modelIndex=" + desc.modelIndex
                        + " isEjector=" + desc.isEjector
                        + " ejectorBulletId=" + desc.ejectorBulletId
                        + " chargeFrame=" + desc.ejectorChargeFrame
                        + " coldFrame=" + desc.ejectorColdFrame
                        + " workEnergyPerTick=" + desc.workEnergyPerTick
                        + " idleEnergyPerTick=" + desc.idleEnergyPerTick)));
            if (source != null && source.prefabDesc != null)
            {
                PrefabDesc sd = source.prefabDesc;
                Plugin.Log.LogInfo(
                    "[MassDriver] PrefabDesc 参照 2311: ModelIndex=" + source.ModelIndex
                    + " isEjector=" + sd.isEjector
                    + " ejectorBulletId=" + sd.ejectorBulletId
                    + " chargeFrame=" + sd.ejectorChargeFrame
                    + " coldFrame=" + sd.ejectorColdFrame);
            }
            ModelProto model = LDB.models.Select(driver.ModelIndex);
            Plugin.Log.LogInfo(
                "[MassDriver] ModelProto 核查 2706: modelIndex=" + driver.ModelIndex
                + " model=" + (model == null ? "null" : "ok")
                + (model == null ? string.Empty : (" prefabDesc=" + (model.prefabDesc == null ? "null" : (object.ReferenceEquals(model.prefabDesc, PrefabDesc.none) ? "none" : "ok"))))
                + " PrefabDescByModelIndex=" + DescribeArrayEntry(driver.ModelIndex));
        }

        /// <summary>核查减速网物品是否已注册（规格 §12.7.5：DocId 45089 → 运行时 ID 由 GeneratedItems 解析）。</summary>
        private static void LogBrakeNetFacts()
        {
            try
            {
                int netId = MassDriverConsts.BrakeNetItemId;
                if (netId <= 0)
                {
                    Plugin.Log.LogWarning("[MassDriver] 减速网物品未解析到，网模式不可用（每发固定 20 帆）");
                    return;
                }
                ItemProto proto = LDB.items.Select(netId);
                Plugin.Log.LogInfo(
                    "[MassDriver] 减速网物品核查: id=" + netId
                    + " proto=" + (proto == null ? "null" : "ok")
                    + (proto == null ? string.Empty : (" name=" + proto.name + " StackSize=" + proto.StackSize))
                    + " 网模式=" + (MassDriverConfig.EnableBrakeNet ? "启用（目标塔有网时每发 1 帆+1 网）" : "禁用（每发 20 帆）"));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 减速网物品核查异常: " + ex.Message);
            }
        }

        private static string DescribeArrayEntry(int modelIndex)
        {
            try
            {
                PrefabDesc[] array = PlanetFactory.PrefabDescByModelIndex;
                if (array == null)
                {
                    return "数组为空";
                }
                if (modelIndex < 0 || modelIndex >= array.Length)
                {
                    return "索引越界(" + modelIndex + ">=" + array.Length + ")";
                }
                PrefabDesc entry = array[modelIndex];
                if (entry == null)
                {
                    return "null";
                }
                return "isEjector=" + entry.isEjector;
            }
            catch (Exception ex)
            {
                return "读取异常:" + ex.Message;
            }
        }

        /// <summary>
        /// 若 2706 的 PrefabDesc 不是 isEjector（理论上不会发生：克隆模型与 2311 共用 PrefabPath），
        /// 从 2311 克隆一份 PrefabDesc 补到 2706（只改内存，不写盘）。
        /// </summary>
        private static void EnsureEjectorPrefab(ItemProto driver, ItemProto source)
        {
            PrefabDesc desc = driver.prefabDesc;
            if (desc != null && !object.ReferenceEquals(desc, PrefabDesc.none) && desc.isEjector)
            {
                Plugin.Log.LogInfo("[MassDriver] 2706 的 PrefabDesc 已带 isEjector=true，无需修补（组件会由 PlanetFactory 自动创建）");
                return;
            }
            if (source == null || source.prefabDesc == null
                || object.ReferenceEquals(source.prefabDesc, PrefabDesc.none) || !source.prefabDesc.isEjector)
            {
                Plugin.Log.LogError("[MassDriver] 无法修补 2706 的 PrefabDesc：2311 的 prefabDesc 也不是 isEjector。发射行为将不可用。");
                return;
            }
            PrefabDesc clone = ClonePrefabDesc(source.prefabDesc);
            if (clone == null)
            {
                Plugin.Log.LogError("[MassDriver] PrefabDesc.MemberwiseClone 反射失败，无法修补");
                return;
            }
            clone.modelIndex = driver.ModelIndex;
            driver.prefabDesc = clone;
            ModelProto model = LDB.models.Select(driver.ModelIndex);
            if (model != null)
            {
                model.prefabDesc = clone;
            }
            try
            {
                PrefabDesc[] array = PlanetFactory.PrefabDescByModelIndex;
                if (array != null && driver.ModelIndex > 0 && driver.ModelIndex < array.Length)
                {
                    array[driver.ModelIndex] = clone;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 写入 PrefabDescByModelIndex 失败（不影响本次会话）: " + ex.Message);
            }
            Plugin.Log.LogInfo(
                "[MassDriver] 已从 2311 克隆 PrefabDesc 到 2706（isEjector=true ejectorBulletId=" + clone.ejectorBulletId
                + " chargeFrame=" + clone.ejectorChargeFrame + " coldFrame=" + clone.ejectorColdFrame + "）");
        }

        private static PrefabDesc ClonePrefabDesc(PrefabDesc source)
        {
            MethodInfo clone = typeof(PrefabDesc).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
            if (clone == null)
            {
                return null;
            }
            return clone.Invoke(source, null) as PrefabDesc;
        }

        /// <summary>可选：把 2706 的功率改成规格建议值（默认 0 = 不改，保持克隆自 2311 的 1.8MW）。</summary>
        private static void ApplyPowerOverride(ItemProto driver)
        {
            int workMW = MassDriverConfig.WorkPowerMW;
            if (workMW <= 0)
            {
                return;
            }
            try
            {
                PrefabDesc desc = driver.prefabDesc;
                if (desc == null || object.ReferenceEquals(desc, PrefabDesc.none))
                {
                    return;
                }
                long workPerTick = (long)workMW * 1000000L / MassDriverConsts.TicksPerSecond;
                long idlePerTick = workPerTick / 30L;
                desc.workEnergyPerTick = workPerTick;
                desc.idleEnergyPerTick = idlePerTick;
                Plugin.Log.LogInfo("[MassDriver] 2706 功率覆盖为 " + workMW + "MW（workEnergyPerTick=" + workPerTick + " idle=" + idlePerTick + "）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 功率覆盖失败: " + ex.Message);
            }
        }
    }
}
