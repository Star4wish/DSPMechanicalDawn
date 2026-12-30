using System;
using System.Collections.Generic;
using System.Text;
using DSPCore;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 元素熔炉特性入口（FeatureRegistry 反射调用 Install / OnLoadingFinished）。
    ///
    /// 路线（最省侵入，见 NOTES.md 的引擎取证）：
    /// 1. 只把 2713 的 prefabDesc 改成「自定义配方类型 20 的装配器」：
    ///    assemblerRecipeType=(ERecipeType)20、isAssembler=true、assemblerSpeed=4×，
    ///    并**显式收敛物理接口到 2 个**（slotPoses，§10.5 的「1 进 1 出」）。
    ///    → PlanetFactory 建机器时会创建 AssemblerComponent（PrefabDesc.isAssembler 的唯一判据就是 assemblerRecipeType != None）。
    ///    → 原版 UIAssemblerWindow.OnSelectRecipeClick 用 `itemProto.prefabDesc.assemblerRecipeType` 调
    ///      UIRecipePicker.Popup(..., filter)，2713 拿到 20；ElementFurnacePickerLayer 再把 20 改写成 Smelt 打开，
    ///      于是页①=原版 Smelt 层、页②=本层补的 14 条 Type=20 专属。
    /// 2. AssemblerComponent.SetRecipe 不校验配方类型，InternalUpdate 只按配方类型决定产物堆积上限
    ///    ⇒ 数据层直接就能让 2713 跑 Smelt 配方（C 项：遗迹开局路径不依赖 UI 补丁）；
    ///    Type=20 专属配方由本特性在 SetRecipe 后置把 recipeType 改写成 Smelt 以获得更大的输出上限（D 项）。
    /// 3. CommonAPI 的 AssemblerRecipeSystem 子模块**未加载**（Plugin.cs 的 CommonAPISubmoduleDependency 里没有它），
    ///    所以它的「拒绝未绑定 Type=20 配方」前缀与 UI transpiler 都不存在，不会与我们冲突。
    /// </summary>
    internal static class ElementFurnaceFeature
    {
        private const string Tag = "[元素熔炉]";

        private static bool _prefabConfigured;
        private static bool _warnedMissingItem;
        private static bool _warnedMissingPrefab;
        private static bool _warnedSharedPrefab;
        private static bool _warnedSharedPower;
        private static bool _warnedSlotPoses;
        private static bool _inventoryVerified;
        private static bool _inventoryWarned;
        private static bool _inventoryPageWarned;
        private static bool _inventoryTypeErrorLogged;
        private static IDisposable _recipeTypeMatcher;

        internal static void Install(Harmony harmony)
        {
            try
            {
                ElementFurnaceConfig.Init(Plugin.Instance != null ? Plugin.Instance.Config : null);
                if (!ElementFurnaceConfig.Enabled)
                {
                    Plugin.Log.LogInfo(Tag + " 已禁用（Features/EnableElementFurnace = false），本特性不生效。");
                    return;
                }

                // DSPCore 原生 UIRecipePicker 以 filter=20 作为机器类型：2713 精确接受 Type20 专属配方，
                // 并按配置通过公开 matcher 接受普通 Smelt(1)，从而继续显示「普通冶炼 + 专属」两类，
                // 不再依赖旧自建选择器或把 filter 改写成1。
                if (_recipeTypeMatcher != null)
                {
                    _recipeTypeMatcher.Dispose();
                    _recipeTypeMatcher = null;
                }
                _recipeTypeMatcher = Plugin.Mod.RegisterRecipeTypeMatcher(
                    (ERecipeType)ElementFurnaceConsts.CustomRecipeType,
                    recipeType => (byte)recipeType == ElementFurnaceConsts.CustomRecipeType
                        || (ElementFurnaceConfig.ShowSmeltRecipes && (byte)recipeType == ElementFurnaceConsts.SmeltRecipeType));
                Plugin.Log.LogInfo(Tag + " 已向 DSPCore 注册机器类型" + ElementFurnaceConsts.CustomRecipeType
                    + "的公开 matcher（旧式独立枚举槽；旧数据标记20已由框架保留）：接受专属Type"
                    + ElementFurnaceConsts.CustomRecipeType
                    + (ElementFurnaceConfig.ShowSmeltRecipes ? " + 普通Smelt(1)" : "（不显示普通Smelt）") + "。");

                Plugin.Log.LogInfo(string.Format(
                    "{0} 特性已挂载：2713 接受 Type={1} 专属配方；工作速度 {2}×（assemblerSpeed={3}）；" +
                    "物理接口 {4} 个（slotPoses，1 进 1 出）；输入缓冲每类 {5}；输出缓冲走 Smelt 上限分支；" +
                    "工作功耗 {6:0.##} MW（workEnergyPerTick={7}）/ 待机 {8:0.##} kW（idleEnergyPerTick={9}，方案 §2.6）。",
                    Tag, ElementFurnaceConsts.CustomRecipeType, ElementFurnaceConfig.SpeedMultiplier,
                    ElementFurnaceBuffers.FurnaceSpeed, ElementFurnaceConfig.TwoSlotInterface ? ElementFurnaceConsts.SlotPoseCount : 0,
                    ElementFurnaceConfig.LargeInputBuffer ? ElementFurnaceConfig.InputBufferPerType : 0,
                    ElementFurnaceConsts.WorkPowerMw, ElementFurnaceConsts.WorkEnergyPerTick,
                    ElementFurnaceConsts.IdlePowerKw, ElementFurnaceConsts.IdleEnergyPerTick));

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
                if (!ElementFurnaceConfig.Enabled)
                {
                    return;
                }
                // PostLoad 末尾（CommonAPI ProtoRegistry.PostLoad → onLoadingFinished）触发时：
                // items 已 Preload（ItemProto.prefabDesc 已指向 ModelProto 708 的 PrefabDesc）、
                // PlanetFactory.PrefabDescByModelIndex 已由 InitPrefabDescArray 建立（引用数组，改字段立即可见）。
                EnsurePrefabConfigured("OnLoadingFinished");
                DumpConfiguration("OnLoadingFinished");
                VerifyRecipeInventoryOnce();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " OnLoadingFinished 失败（已隔离）：" + e);
            }
        }

        /// <summary>
        /// 幂等地把 2713 的 PrefabDesc 改造成「自定义配方类型 20 的装配器 + 2 个物理接口」。
        /// 可以从 OnLoadingFinished 调，也可以在 UI 补丁里作为兜底 lazy 调用（防止 prefab 尚未就绪或存档场景）。
        /// </summary>
        internal static bool EnsurePrefabConfigured(string reason)
        {
            if (!ElementFurnaceConfig.Enabled)
            {
                return false;
            }
            try
            {
                if (LDB.items == null)
                {
                    return false;
                }
                ItemProto item = LDB.items.Select(ElementFurnaceConsts.ItemId);
                if (item == null)
                {
                    if (!_warnedMissingItem)
                    {
                        _warnedMissingItem = true;
                        Plugin.Log.LogWarning(string.Format("{0} 还没找到物品 {1}（LDB 未就绪），稍后重试。来源：{2}",
                            Tag, ElementFurnaceConsts.ItemId, reason));
                    }
                    return false;
                }

                PrefabDesc desc = item.prefabDesc;
                if (desc == null)
                {
                    if (!_warnedMissingPrefab)
                    {
                        _warnedMissingPrefab = true;
                        Plugin.Log.LogWarning(string.Format("{0} 物品 {1} 的 prefabDesc 为空（模型 {2} 可能未加载），稍后重试。来源：{3}",
                            Tag, ElementFurnaceConsts.ItemId, item.ModelIndex, reason));
                    }
                    return false;
                }

                int desiredSpeed = ElementFurnaceBuffers.FurnaceSpeed;
                bool changed = false;
                ApplyToDesc(desc, desiredSpeed, ref changed);
                // §2.6：功耗写 2713 自己的深克隆 PrefabDesc（工作 5.4 MW / 待机 240 kW），不写克隆源 2315。
                ApplyPowerToDesc(desc, ref changed);
                // §10.5：物理接口显式收敛为 2 个（1 进 1 出）。与上面 3 个字段同一份 PrefabDesc，幂等。
                ApplySlotPoses(desc, ref changed);
                // 〔#3〕替换 2713 独立深克隆 PrefabDesc 为前文明自定义 3D 模型（严禁修改源模型 194）。
                if (!IsSharedWithSourcePrefab(desc) && ElementFurnaceModel.ApplyToPrefabDesc(desc))
                {
                    changed = true;
                }

                // ItemProto.prefabDesc 与 ModelProto.prefabDesc 正常是同一引用；若因某种原因不是，同步一次。
                if (LDB.models != null)
                {
                    ModelProto model = LDB.models.Select(item.ModelIndex);
                    if (model != null && model.prefabDesc != null && !ReferenceEquals(model.prefabDesc, desc))
                    {
                        ApplyToDesc(model.prefabDesc, desiredSpeed, ref changed);
                        ApplyPowerToDesc(model.prefabDesc, ref changed);
                        ApplySlotPoses(model.prefabDesc, ref changed);
                        if (!IsSharedWithSourcePrefab(model.prefabDesc) && ElementFurnaceModel.ApplyToPrefabDesc(model.prefabDesc))
                        {
                            changed = true;
                        }
                    }
                }

                if (changed || !_prefabConfigured)
                {
                    _prefabConfigured = true;
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 已配置 2713：assemblerRecipeType={1}（旧式独立枚举槽 26；数据标记 20 由框架保留）、isAssembler={2}、" +
                        "assemblerSpeed={3}（{4}×）、slotPoses={5}、workEnergyPerTick={6}（{7:0.##} MW）、" +
                        "idleEnergyPerTick={8}（{9:0.##} kW）。来源：{10}",
                        Tag, (byte)desc.assemblerRecipeType, desc.isAssembler, desc.assemblerSpeed,
                        desc.assemblerSpeed / (float)ElementFurnaceConsts.SpeedUnit,
                        desc.slotPoses == null ? 0 : desc.slotPoses.Length,
                        desc.workEnergyPerTick, ElementFurnaceConsts.WorkPowerMw,
                        desc.idleEnergyPerTick, ElementFurnaceConsts.IdlePowerKw, reason));
                }
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 配置 2713 prefabDesc 失败（已隔离）：" + e);
                return false;
            }
        }

        private static void ApplyToDesc(PrefabDesc desc, int desiredSpeed, ref bool changed)
        {
            if ((byte)desc.assemblerRecipeType != ElementFurnaceConsts.CustomRecipeType)
            {
                desc.assemblerRecipeType = (ERecipeType)ElementFurnaceConsts.CustomRecipeType;
                changed = true;
            }
            if (!desc.isAssembler)
            {
                desc.isAssembler = true;
                changed = true;
            }
            if (desc.assemblerSpeed != desiredSpeed)
            {
                desc.assemblerSpeed = desiredSpeed;
                changed = true;
            }
        }

        /// <summary>
        /// 方案 v3.0 §2.6：2713 工作功耗 5.4 MW（90000/tick，区间 4.8–6.0 MW 内选定）、待机 240 kW（4000/tick）。
        /// 2713 的 PrefabDesc 由 DSPCore `CloneBuilding` 深克隆（独立对象），写这里不会改到克隆源
        /// 2315 位面熔炉/模型 194；沿用 slotPoses 的安全护栏：若发现竟然共享同一引用则跳过并告警。
        /// 已建旧实体/旧存档的 consumer 由 ElementFurnacePower.AlignConsumer 在 SetPCState 前缀里按实体校准。
        /// </summary>
        private static void ApplyPowerToDesc(PrefabDesc desc, ref bool changed)
        {
            if (IsSharedWithSourcePrefab(desc))
            {
                if (!_warnedSharedPower)
                {
                    _warnedSharedPower = true;
                    Plugin.Log.LogWarning(string.Format(
                        "{0} 2713 的 PrefabDesc 与克隆源 {1}/{2} 是同一引用，跳过功耗设置" +
                        "（避免把原版位面熔炉改成 5.4 MW）。",
                        Tag, ElementFurnaceConsts.SourceItemId, ElementFurnaceConsts.SourceModelId));
                }
                return;
            }
            if (desc.workEnergyPerTick != ElementFurnaceConsts.WorkEnergyPerTick)
            {
                desc.workEnergyPerTick = ElementFurnaceConsts.WorkEnergyPerTick;
                changed = true;
            }
            if (desc.idleEnergyPerTick != ElementFurnaceConsts.IdleEnergyPerTick)
            {
                desc.idleEnergyPerTick = ElementFurnaceConsts.IdleEnergyPerTick;
                changed = true;
            }
        }

        /// <summary>
        /// §10.5「slotPoses = 2（1 进 1 出）」——把 2713 的分拣器挂点显式收敛到 2 个。
        ///
        /// 引擎事实（GameFull.cs L224653-224671 / L216994-217063）：
        /// - `PrefabDesc.slotPoses` 由预制体的 `SlotConfig.insertPoses` 生成，长度 = 克隆源（2315 位面熔炉）的挂点数；
        /// - 装配器投料时 `PlanetFactory.InsertInto` **按物品 ID 匹配 requires、忽略 slot 偏移**，
        ///   所以 slotPoses 只决定「能挂几只分拣器、挂在哪」，改成 2 个不会破坏投料/取货逻辑。
        ///
        /// 做法（优先保证不崩、不破坏现有建造/分拣器行为）：
        /// 1. 已经是 2 个 → 直接跳过（幂等）；
        /// 2. 克隆源有 ≥2 个 → 挑**朝向最相反**（前后）的一对，保留原位置/朝向（最安全，坐标一定合法）；
        /// 3. 克隆源 <2 个 → 按 `buildCollider` 的尺寸在机器前后各构造一个（位置 = 边缘 + 0.5 格，
        ///    朝向 = 朝外；奇数/偶数尺寸布局都成立）。
        /// 安全护栏：若 2713 的 PrefabDesc 竟然与克隆源（2315/194）是同一引用，放弃修改并告警，
        /// 避免把原版位面熔炉也改成 2 口。
        /// </summary>
        private static void ApplySlotPoses(PrefabDesc desc, ref bool changed)
        {
            if (!ElementFurnaceConfig.TwoSlotInterface)
            {
                return;
            }
            try
            {
                Pose[] current = desc.slotPoses;
                if (current != null && current.Length == ElementFurnaceConsts.SlotPoseCount)
                {
                    return; // 已达标（幂等：OnLoadingFinished / UI 兜底 / prefab 重建都会走到这里）
                }
                if (IsSharedWithSourcePrefab(desc))
                {
                    if (!_warnedSharedPrefab)
                    {
                        _warnedSharedPrefab = true;
                        Plugin.Log.LogWarning(string.Format(
                            "{0} 2713 的 PrefabDesc 与克隆源 {1}/{2} 是同一引用，跳过 slotPoses 收敛" +
                            "（避免把原版位面熔炉改成 2 口）。当前 slotPoses={3}。",
                            Tag, ElementFurnaceConsts.SourceItemId, ElementFurnaceConsts.SourceModelId,
                            current == null ? 0 : current.Length));
                    }
                    return;
                }

                string how = "从克隆源挑朝向相反的两点";
                Pose[] pair = PickOppositePair(current);
                if (pair == null)
                {
                    how = "按机器尺寸构造前后两点";
                    pair = BuildSyntheticPair(desc, current);
                }
                if (pair == null || pair.Length != ElementFurnaceConsts.SlotPoseCount)
                {
                    if (!_warnedSlotPoses)
                    {
                        _warnedSlotPoses = true;
                        Plugin.Log.LogWarning(Tag + " 2713 的 slotPoses 收敛失败（机器尺寸不可用？），保持原样。");
                    }
                    return;
                }

                desc.slotPoses = pair;
                changed = true;
                Plugin.Log.LogInfo(string.Format(
                    "{0} 2713 物理接口 slotPoses：{1} 个 → {2} 个（1 进 1 出，设计 §10.5；来源：{3}）\r\n" +
                    "    [0] 位置={4} 朝向={5}\r\n    [1] 位置={6} 朝向={7}",
                    Tag, current == null ? 0 : current.Length, pair.Length, how,
                    Fmt(pair[0].position), Fmt(pair[0].forward),
                    Fmt(pair[1].position), Fmt(pair[1].forward)));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 配置 2713 slotPoses 失败（已隔离，保持原样）：" + e);
            }
        }

        /// <summary>
        /// 从克隆源的挂点里挑一对「朝向最相反（前后）、且间距足够」的点。
        /// 打分 = 朝向相反度 × 100 + 水平间距；朝向相反度 = -dot(forward_i, forward_j)（相反 = +1）。
        /// </summary>
        private static Pose[] PickOppositePair(Pose[] source)
        {
            if (source == null || source.Length < 2)
            {
                return null;
            }
            int bestI = -1;
            int bestJ = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < source.Length; i++)
            {
                Vector3 fi = source[i].forward;
                Vector3 pi = source[i].position;
                for (int j = i + 1; j < source.Length; j++)
                {
                    float opposite = -Vector3.Dot(fi, source[j].forward); // 相反 → +1
                    float dx = pi.x - source[j].position.x;
                    float dz = pi.z - source[j].position.z;
                    float distance = Mathf.Sqrt(dx * dx + dz * dz);
                    float score = opposite * 100f + distance;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestI = i;
                        bestJ = j;
                    }
                }
            }
            if (bestI < 0 || bestJ < 0)
            {
                return null;
            }
            Pose[] pair = new Pose[ElementFurnaceConsts.SlotPoseCount];
            pair[0] = source[bestI];
            pair[1] = source[bestJ];
            return pair;
        }

        /// <summary>
        /// 克隆源没有可用挂点时的兜底：按 `buildCollider` 在机器前后各造一个挂点。
        /// 位置 = 边缘 + 0.5 格（3×3 的 ext=1.5 → 2.0；4×4 的 ext=2.0 → 2.5，都是相邻格中心）；
        /// 朝向：+z 侧 identity、-z 侧 180°（分拣器朝机器外侧，Pose.forward 即外侧方向，见 GameFull.cs L140095-140102）。
        /// </summary>
        private static Pose[] BuildSyntheticPair(PrefabDesc desc, Pose[] source)
        {
            ColliderData collider = desc.buildCollider;
            float halfZ = collider.ext.z;
            if (halfZ < 0.01f)
            {
                halfZ = 1.5f; // 兜底按 3×3 机器
            }
            float offset = halfZ + 0.5f;
            Vector3 center = collider.pos;
            float y = 0f;
            if (source != null && source.Length > 0)
            {
                y = source[0].position.y;
            }
            else if (collider.ext.y > 0.01f)
            {
                y = center.y - collider.ext.y; // 机器底面高度
            }
            if (Mathf.Abs(y) < 0.01f)
            {
                y = 0f;
            }

            Pose[] pair = new Pose[ElementFurnaceConsts.SlotPoseCount];
            pair[0] = new Pose(new Vector3(center.x, y, center.z + offset), Quaternion.identity);
            pair[1] = new Pose(new Vector3(center.x, y, center.z - offset), Quaternion.Euler(0f, 180f, 0f));
            return pair;
        }

        /// <summary>安全护栏：确认 2713 的 PrefabDesc 不是克隆源（2315 物品 / 194 模型）的同一个对象。</summary>
        private static bool IsSharedWithSourcePrefab(PrefabDesc desc)
        {
            try
            {
                if (LDB.items != null)
                {
                    ItemProto src = LDB.items.Select(ElementFurnaceConsts.SourceItemId);
                    if (src != null && src.prefabDesc != null && ReferenceEquals(src.prefabDesc, desc))
                    {
                        return true;
                    }
                }
                if (LDB.models != null)
                {
                    ModelProto model = LDB.models.Select(ElementFurnaceConsts.SourceModelId);
                    if (model != null && model.prefabDesc != null && ReferenceEquals(model.prefabDesc, desc))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // 护栏本身失败时按「未被共享」处理（后续 ApplySlotPoses 仍有 try/catch）。
            }
            return false;
        }

        private static string Fmt(Vector3 v)
        {
            return string.Format("({0:0.##},{1:0.##},{2:0.##})", v.x, v.y, v.z);
        }

        /// <summary>
        /// 打印当前 2713 的实际配置（Lead 实机验证时按关键字 grep 这一行即可）。
        /// </summary>
        internal static void DumpConfiguration(string reason)
        {
            try
            {
                if (Plugin.Log == null || LDB.items == null)
                {
                    return;
                }
                ItemProto item = LDB.items.Select(ElementFurnaceConsts.ItemId);
                PrefabDesc desc = item != null ? item.prefabDesc : null;
                if (desc == null)
                {
                    Plugin.Log.LogWarning(Tag + " 配置快照：物品/prefabDesc 不可用（" + reason + "）。");
                    return;
                }
                int slotCount = desc.slotPoses == null ? 0 : desc.slotPoses.Length;
                Plugin.Log.LogInfo(string.Format(
                    "{0} 配置快照（{1}）：item={2} model={3} buildIndex={4} assemblerRecipeType={5} isAssembler={6} " +
                    "assemblerSpeed={7} slotPoses={8} workEnergyPerTick={9}（{10:0.##} MW） " +
                    "idleEnergyPerTick={11}（{12:0.##} kW）",
                    Tag, reason, ElementFurnaceConsts.ItemId, item.ModelIndex, item.BuildIndex,
                    (byte)desc.assemblerRecipeType, desc.isAssembler, desc.assemblerSpeed, slotCount,
                    desc.workEnergyPerTick, ElementFurnaceConsts.WorkPowerMw,
                    desc.idleEnergyPerTick, ElementFurnaceConsts.IdlePowerKw));

                if (slotCount > 0)
                {
                    Pose p0 = desc.slotPoses[0];
                    Pose p1 = slotCount > 1 ? desc.slotPoses[1] : p0;
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 接口快照（{1}）：slotPoses[0]={2} 朝向{3}；slotPoses[1]={4} 朝向{5}（共 {6} 个，设计 §10.5 要求 2 个 = 1 进 1 出）",
                        Tag, reason, Fmt(p0.position), Fmt(p0.forward),
                        Fmt(p1.position), Fmt(p1.forward), slotCount));
                }

                if (ElementFurnaceConfig.PlanetWideDiagnostics)
                {
                    Plugin.Log.LogInfo(Tag + " " + ElementFurnacePlanetWide.DescribeStatus());
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 配置快照失败（已隔离）：" + e);
            }
        }

        /// <summary>
        /// 核查 LDB 里 Type=20 的配方清单（14 条专属）与它们所在的配方页。
        /// 注意：新增配方（46163/46164/46174–46177）由 LDBTool 的 PostAdd 在
        /// onLoadingFinished **之后**才注入，所以 OnLoadingFinished 时可能还没出现——此时只记一次提示，
        /// 之后由 UI 补丁 lazy 重试，直到 14 条专属配方全部就位才打「核查通过」。
        /// </summary>
        internal static void VerifyRecipeInventoryOnce()
        {
            if (_inventoryVerified || !ElementFurnaceConfig.Enabled)
            {
                return;
            }
            try
            {
                if (LDB.recipes == null || LDB.recipes.dataArray == null)
                {
                    return;
                }

                RecipeProto[] arr = LDB.recipes.dataArray;
                List<int> customIds = new List<int>();
                for (int i = 0; i < arr.Length; i++)
                {
                    RecipeProto proto = arr[i];
                    if (proto != null && (byte)proto.Type == ElementFurnaceConsts.CustomRecipeType)
                    {
                        customIds.Add(proto.ID);
                    }
                }

                List<int> missing = new List<int>();
                List<string> wrongTypes = new List<string>();
                for (int i = 0; i < ElementFurnaceConsts.SpecExclusiveRecipeIds.Length; i++)
                {
                    int id = ElementFurnaceConsts.SpecExclusiveRecipeIds[i];
                    int runtimeId = Injector.ResolveRecipeId(id);
                    RecipeProto proto = LDB.recipes.Select(runtimeId);
                    if (proto == null)
                    {
                        missing.Add(runtimeId);
                        continue;
                    }
                    if ((byte)proto.Type != ElementFurnaceConsts.CustomRecipeType)
                    {
                        wrongTypes.Add(runtimeId + "(type=" + (byte)proto.Type + ")");
                    }
                }

                if (wrongTypes.Count > 0)
                {
                    if (!_inventoryTypeErrorLogged)
                    {
                        _inventoryTypeErrorLogged = true;
                        Plugin.Log.LogError(string.Format(
                            "{0} 专属配方类型异常：以下 {1} 条仍为 Smelt(1) 或非 CustomRecipeType({2})，未通过自检：{3}。",
                            Tag, wrongTypes.Count, ElementFurnaceConsts.CustomRecipeType, string.Join(", ", wrongTypes)));
                    }
                    return;
                }

                if (missing.Count > 0)
                {
                    if (!_inventoryWarned && ElementFurnaceConfig.VerboseLog)
                    {
                        _inventoryWarned = true;
                        Plugin.Log.LogInfo(string.Format(
                        "{0} 专属配方尚未全部就位（LDB 里 Type={3} 现有 {1} 条），缺：{2}。稍后自动重查。",
                        Tag, customIds.Count, Join(missing), ElementFurnaceConsts.CustomRecipeType));
                    }
                    return;
                }

                _inventoryVerified = true;
                Plugin.Log.LogInfo(string.Format(
                    "{0} 专属配方核查通过：LDB 中 Type={1} 配方共 {2} 条 [{3}]；2713 专属 {4} 条全部就位。",
                    Tag, ElementFurnaceConsts.CustomRecipeType, customIds.Count, Join(customIds),
                    ElementFurnaceConsts.SpecExclusiveRecipeIds.Length));

                // 〔0.4.0 / 0.6.0〕专属配方的 GridIndex 已从 2xxx 统一移到 3xxx（MOD 配方移出原版 1/2 页），
                // 页②不再依赖 GridIndex 页号，而由 ElementFurnacePickerLayer.FillPageByType 按 Type=20 填充。
                // 这里只校验「16 条都存在、类型为 20、GridIndex 可显示（>=1101）」，不再要求 2xxx。
                int visible = 0;
                List<string> bad = new List<string>();
                for (int i = 0; i < ElementFurnaceConsts.SpecExclusiveRecipeIds.Length; i++)
                {
                    int id = ElementFurnaceConsts.SpecExclusiveRecipeIds[i];
                    int runtimeId = Injector.ResolveRecipeId(id);
                    RecipeProto proto = LDB.recipes.Select(runtimeId);
                    if (proto == null)
                    {
                        bad.Add(runtimeId + "@missing");
                        continue;
                    }
                    if (proto.GridIndex >= 1101 && (byte)proto.Type == ElementFurnaceConsts.CustomRecipeType)
                    {
                        visible++;
                    }
                    else
                    {
                        bad.Add(runtimeId + "@" + proto.GridIndex + "/type" + (byte)proto.Type);
                    }
                }
                if (bad.Count == 0)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 配方分页核查通过：14/14 专属配方均为 Type={1} 且 GridIndex>=1101（0.4.0 起页②按类型填充，不再要求 2xxx）⇒ 页①Smelt / 页②专属 成立。",
                        Tag, ElementFurnaceConsts.CustomRecipeType));
                }
                else if (!_inventoryPageWarned)
                {
                    _inventoryPageWarned = true;
                    Plugin.Log.LogWarning(string.Format(
                        "{0} 配方分页未达标：{1}/14 条可显示（Type={2} 且 GridIndex>=1101）；异常：{3}。",
                        Tag, visible, ElementFurnaceConsts.CustomRecipeType, JoinText(bad)));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 配方清单核查失败（已隔离）：" + e);
            }
        }

        /// <summary>配方被装到机器上时打印一行（用于验证「只在该机器出现」与「2.0s 生产」）。</summary>
        internal static void LogRecipeSelected(AssemblerComponent assembler, int recipeId)
        {
            try
            {
                if (!ElementFurnaceConfig.Enabled || !ElementFurnaceConfig.VerboseLog || recipeId <= 0)
                {
                    return;
                }
                RecipeProto proto = LDB.recipes != null ? LDB.recipes.Select(recipeId) : null;
                if (proto == null)
                {
                    return;
                }
                if ((byte)proto.Type != ElementFurnaceConsts.CustomRecipeType)
                {
                    return;
                }
                string itemName = proto.name ?? ("recipe " + recipeId);
                Plugin.Log.LogInfo(string.Format(
                    "{0} 机台 entity={1} 装上了专属配方 {2}「{3}」：Type={4} TimeSpend={5}（{6} tick = {7:0.###}s）输入×{8} 产出×{9}",
                    Tag, assembler.entityId, recipeId, itemName, (byte)proto.Type, proto.TimeSpend,
                    proto.TimeSpend, proto.TimeSpend / (double)ElementFurnaceConsts.TicksPerSecond,
                    CountOf(proto.ItemCounts), CountOf(proto.ResultCounts)));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 记录配方选择失败（已隔离）：" + e);
            }
        }

        private static int CountOf(int[] counts)
        {
            if (counts == null)
            {
                return 0;
            }
            int total = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                total += counts[i];
            }
            return total;
        }

        private static string Join(List<int> values)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(values[i]);
            }
            return sb.ToString();
        }

        private static string JoinText(List<string> values)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(values[i]);
            }
            return sb.ToString();
        }
    }
}
