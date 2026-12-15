using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 新增「单质铜脉」独立矿脉原型（用户第 4 轮 #8：地中海出生星铜应为 220,000 单质铜，
    /// 悬停名称不得再出现「黄铜矿」）。
    ///
    /// 【为什么必须新增原型】
    /// `VeinProto` 按 `EVeinType` **全局共享**：〔0.8.0〕黄铜矿（6180，普通铜脉）与单质铜（1002，新类型 15）分属不同类型，
    /// 所以 0.5.x 里出生星的天然铜矿簇只能显示「黄铜矿脉」，观感仍是黄铜矿。
    /// 本类在运行时注册一个**新的矿脉类型 15**（原版只用到 1..14，`EVeinType.Max=15` 是尾巴哨兵）：
    ///   * 克隆 Copper 的模型（`ModelIndex/ModelCount`）、图标（`IconPath/IconTag`）、挖掘音效/时长/矿机外观；
    ///   * `MiningItem = 1002`（单质铜；原版 1002 改名）；
    ///   * 名称走 `VeinNaming` 的映射（中文「单质铜脉」/ 英文「Native Copper Veins」）；
    ///   * **只在出生星注入**（`WorldgenRules` 里天然铜只出现在地中海出生星规则表）。
    ///
    /// 【引擎侧接入点（反编译 `Features/Worldgen/_scratch/GameFull.cs`）】
    ///   * `VeinProto`：`ID/Name/IconPath/ModelIndex/ModelCount/MiningItem/...` 全是 public 字段（:295213-295247）；
    ///   * `ProtoSet<T>.dataArray` public、`Select(id)` 走私有 `dataIndices` 字典（:289778-289825）；
    ///   * `VeinProtoSet.OnAfterDeserialize()` 额外构建私有 `veinTypeByItemId`（:295285-295297）；
    ///   * `PlanetModelingManager.PrepareWorks()`（:551344-551377）按 `max(VeinProto.ID)+1` 一次性构建
    ///     `veinProducts/veinModelIndexs/veinModelCounts/veinProtos` 四个数组 —— 这些字段是 **public static**；
    ///   * `VeinData.type` 存档写 **short**（:238395）、`VeinGroup.type` 写 **int**（:238549）→ 新类型 15 可持久化；
    ///   * 统计用 `veinAmounts = new long[64]` / `veinCounts = new int[64]`（:206161/:206260/:231382）→ 15 不越界；
    ///   * 原版 `GenerateVeins` 只遍历 `1..14`（:545070 `for (num10 = 1; num10 < 15; num10++)`），
    ///     因此新类型不会被原版随机生成，只在我们的注入里出现。
    ///
    /// 【时序】在 `PlanetModelingManager.PrepareWorks` **Prefix** 里注册 → 随后 PrepareWorks 自然按 16 个原型构建数组，
    /// 无需事后重建；Postfix 再兜底重建一次（预防注册发生在数组构建之后）。
    ///
    /// 【风险与兜底】
    ///   * 注册失败（LDB 未就绪/反射失败）→ `WorldgenRules` 自动退回旧行为（Copper 外观 + productId=1002），不崩；
    ///   * `veinAnimPool.state` 被写成 15，可能影响矿脉动画帧；工厂加载后置统一改回 Copper 的 state（见 `FixAnimState`）；
    ///   * 旧存档没有 type 15，读档不受影响；新存档在未装本 MOD 的客户端会显示为未知类型（MOD 存档本身已绑定 MOD）。
    /// </summary>
    internal static class NativeCopperVein
    {
        private const string Tag = "[Worldgen][单质铜脉]";

        /// <summary>新矿脉类型号：原版 EVeinType 只用到 1..14（Max=15 是哨兵），15 空闲。</summary>
        internal const int TypeId = 15;

        internal const string NameCn = "单质铜脉";

        internal const string NameEn = "Native Copper Veins";

        /// <summary>
        /// 矿脉描述（悬停 tooltip 正文；VeinProto.Description 是本地化键，这个键不在游戏本地化表里，
        /// `Translate()` 会原样返回，所以先用中文文本兜底；VeinNaming 会在刷新时按当前语言直写
        /// `VeinProto.description`，中英双语都由它负责）。
        /// </summary>
        internal const string DescCn = "铜的单质天然形态，可直接开采；只出现在地中海类型星球。";

        internal const string DescEn = "Native copper in its natural form, directly minable. Found only on Mediterranean-type planets.";

        private static bool _registered;
        private static bool _failed;
        private static bool _patched;
        private static bool _animWarned;

        /// <summary>原版 `LDB.veins` 条数（类型 1..14；`EVeinType.Max`=15 是哨兵，不是真实类型）。</summary>
        private const int VanillaVeinProtoCount = (int)EVeinType.Max - 1;

        // ---- 沙盒矿脉面板防御（见 InstallSandboxGuard）----
        private static FieldInfo _sandboxTableField;
        private static FieldInfo _sandboxLoadedField;
        private static bool _sandboxWarned;

        internal static bool Registered
        {
            get { return _registered; }
        }

        internal static bool Failed
        {
            get { return _failed; }
        }

        /// <summary>注入用：新类型号（未注册成功时返回 -1，调用方回退旧行为）。</summary>
        internal static int UsableTypeId
        {
            get { return _registered ? TypeId : -1; }
        }

        /// <summary>由 WorldgenFeature.Install 调用：挂 PrepareWorks 前后置（注册 + 数组兜底）。</summary>
        internal static void InstallPatches(Harmony harmony)
        {
            if (_patched || harmony == null)
            {
                return;
            }
            // 〔issue#3 注册完整性〕先把「追加第 15 个原型」带来的沙盒面板越界风险挡住（与本方法的
            // PrepareWorks 注册无关，注册成功后才真正出现 15 条，但补丁要先挂上）。
            InstallSandboxGuard(harmony);
            try
            {
                MethodInfo prepare = AccessTools.Method(typeof(PlanetModelingManager), "PrepareWorks", new Type[0]);
                if (prepare == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 PlanetModelingManager.PrepareWorks，改在工厂加载时兜底注册（注入可能退回铜矿外观）。");
                    _patched = true;
                    return;
                }
                harmony.Patch(prepare,
                    prefix: new HarmonyMethod(typeof(NativeCopperVein).GetMethod(
                        nameof(PrepareWorksPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(NativeCopperVein).GetMethod(
                        nameof(PrepareWorksPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                _patched = true;
                Plugin.Log.LogInfo(Tag + " 补丁已装：PlanetModelingManager.PrepareWorks Prefix/Postfix（注册新矿脉原型 type=15）。");
            }
            catch (Exception ex)
            {
                _patched = true;
                Plugin.Log.LogError(Tag + " 安装 PrepareWorks 补丁失败（将在注入时兜底回退铜矿外观）：" + ex);
            }
        }

        private static void PrepareWorksPrefix()
        {
            try
            {
                EnsureRegistered();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " PrepareWorks Prefix 注册失败：" + ex);
            }
        }

        private static void PrepareWorksPostfix()
        {
            try
            {
                EnsureRegistered();
                EnsureModelingArrays();
                VeinNaming.Apply();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " PrepareWorks Postfix 兜底失败：" + ex);
            }
        }

        /// <summary>
        /// 注册新矿脉原型（幂等）。返回 true = 已可用。
        /// 只在主线程调用（PrepareWorks / 工厂加载后置）。
        /// </summary>
        internal static bool EnsureRegistered()
        {
            if (_registered)
            {
                // 〔issue#3〕LDB 若被其它插件/重载重建过，dataIndices 可能丢掉我们这条；
                // 用一次查询自检（失败按已注册处理，避免反复重建）。
                try
                {
                    if (LDB.veins != null && LDB.veins.Select(TypeId) != null)
                    {
                        return true;
                    }
                    _registered = false;
                    Plugin.Log.LogWarning(Tag + " LDB.veins 里已查不到 type=" + TypeId + "（LDB 被重建？），重新登记。");
                }
                catch
                {
                    return true;
                }
            }
            if (_failed)
            {
                return false;
            }
            try
            {
                if (LDB.veins == null || LDB.veins.dataArray == null)
                {
                    return false; // LDB 还没就绪，等下一次调用（不算失败）
                }
                if (LDB.veins.Exist(TypeId))
                {
                    _registered = true;
                    return true;
                }

                // 〔issue#3〕重建/自检路径：dataArray 里可能已经有我们的原型（只是索引丢了），
                // 此时只补索引，绝不能再追加一条同 ID 的原型（否则会出现两个 ID=15）。
                VeinProto[] before = LDB.veins.dataArray;
                for (int i = 0; i < before.Length; i++)
                {
                    if (before[i] != null && before[i].ID == TypeId)
                    {
                        RegisterIndexes(before[i]);
                        _registered = true;
                        Plugin.Log.LogInfo(Tag + " dataArray 里已有 type=" + TypeId + " 原型，只补登记索引（不重复追加）。");
                        return true;
                    }
                }

                VeinProto copper = LDB.veins.Select((int)EVeinType.Copper);
                if (copper == null)
                {
                    _failed = true;
                    Plugin.Log.LogError(Tag + " LDB.veins 里找不到 Copper 原型，无法克隆单质铜脉（回退铜矿外观）。");
                    return false;
                }

                // 〔0.8.0〕1002 ↔ 6180 身份对调：普通铜矿脉（Copper type=2，其它星球）产物改为 6180 黄铜矿；
                // 出生星「单质铜脉」type=15 的产物为 1002 单质铜。必须先于克隆/PrepareWorks 数组构建。
                copper.MiningItem = WorldgenRules.ItemChalcopyrite;

                VeinProto proto = new VeinProto();
                proto.ID = TypeId;
                // 本地化键直接用中文名；VeinNaming 会把该键登记为 CN「单质铜脉」/ EN「Native Copper Veins」。
                proto.Name = NameCn;
                proto.SID = "MechDawn_NativeCopperVein";
                // 〔issue#3〕描述不能照抄 Copper（那会让 tooltip 正文说「黄铜矿脉」）：用单质铜脉自己的文案。
                // 该键不在游戏本地化表里 → Translate() 原样返回中文；VeinNaming 负责按语言直写 description。
                proto.Description = DescCn;
                proto.IconPath = copper.IconPath;
                proto.IconTag = copper.IconTag;
                proto.ModelIndex = copper.ModelIndex;
                proto.ModelCount = copper.ModelCount;
                proto.CircleRadius = copper.CircleRadius;
                proto.MiningItem = WorldgenRules.ItemNaturalCopper;
                proto.MiningTime = copper.MiningTime;
                proto.MiningAudio = copper.MiningAudio;
                proto.MiningEffect = copper.MiningEffect;
                proto.MinerBaseModelIndex = copper.MinerBaseModelIndex;
                proto.MinerCircleModelIndex = copper.MinerCircleModelIndex;

                // 追加进 dataArray（Select(ID) 依赖私有 dataIndices；VeinProtoSet 还依赖私有 veinTypeByItemId）
                VeinProto[] old = LDB.veins.dataArray;
                VeinProto[] grown = new VeinProto[old.Length + 1];
                Array.Copy(old, grown, old.Length);
                grown[old.Length] = proto;
                LDB.veins.dataArray = grown;

                if (!RegisterIndexes(proto))
                {
                    // 反射失败时的兜底：OnAfterDeserialize 会重建 dataIndices/veinTypeByItemId
                    // （副作用是把所有矿名重置为本地化键，随后 VeinNaming.Apply 会恢复我们的新矿名）
                    try
                    {
                        LDB.veins.OnAfterDeserialize();
                    }
                    catch (Exception ex)
                    {
                        _failed = true;
                        Plugin.Log.LogError(Tag + " 注册索引失败且兜底 OnAfterDeserialize 也失败：" + ex);
                        return false;
                    }
                }

                // 〔0.8.0〕1002 ↔ 6180 身份对调：把「6180 黄铜矿 → Copper(2)」与「1002 单质铜 → 单质铜脉(15)」
                // 写回 VeinProtoSet.veinTypeByItemId（矿机 AddMiningFlag 等按产物反查类型用）。
                FixCopperReverseMap(copper);

                // 载入图标 Sprite / prefabDesc（复用铜矿模型的资产）
                try
                {
                    proto.Preload();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(Tag + " 新原型 Preload 失败（图标/模型可能缺失）：" + ex.Message);
                }

                _registered = true;
                Plugin.Log.LogInfo(string.Format(
                    "{0} 已注册：type={1} 名称「{2}/{3}」产物={4} 模型={5}（克隆 Copper，图标 {6}）",
                    Tag, TypeId, NameCn, NameEn, proto.MiningItem, proto.ModelIndex, proto.IconPath));
                // 名称立刻落地（含中英）
                try
                {
                    VeinNaming.Apply();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(Tag + " 新原型改名失败（将显示为「" + NameCn + "」键）：" + ex.Message);
                }
                return true;
            }
            catch (Exception ex)
            {
                _failed = true;
                Plugin.Log.LogError(Tag + " 注册新矿脉原型失败（回退铜矿外观，游戏继续）：" + ex);
                return false;
            }
        }

        /// <summary>
        /// 〔0.8.0〕把 1002↔6180 对调后的「产物 → 矿脉类型」反向映射写回：
        /// 6180（黄铜矿）→ Copper(2)，1002（单质铜）→ type 15（单质铜脉）。
        /// 只在主线程/PrepareWorks 前后调用；反射失败只告警（矿机 mining flag 观感受影响，不影响产出）。
        /// </summary>
        private static void FixCopperReverseMap(VeinProto copper)
        {
            try
            {
                FieldInfo typeField = typeof(VeinProtoSet).GetField("veinTypeByItemId",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (typeField == null)
                {
                    Plugin.Log.LogWarning(Tag + " 反射拿不到 veinTypeByItemId（1002/6180 反向映射未更新，不影响矿脉产出）。");
                    return;
                }
                Dictionary<int, EVeinType> byItem = typeField.GetValue(LDB.veins) as Dictionary<int, EVeinType>;
                if (byItem == null)
                {
                    Plugin.Log.LogWarning(Tag + " veinTypeByItemId 为 null（1002/6180 反向映射未更新，不影响矿脉产出）。");
                    return;
                }
                byItem[WorldgenRules.ItemChalcopyrite] = (EVeinType)copper.ID;
                byItem[WorldgenRules.ItemNaturalCopper] = (EVeinType)TypeId;
                Plugin.Log.LogInfo(string.Format(
                    "{0} 产物身份对调已生效：{1}(黄铜矿)→Copper，{2}(单质铜)→type {3}。",
                    Tag, WorldgenRules.ItemChalcopyrite, WorldgenRules.ItemNaturalCopper, TypeId));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 更新 1002/6180 反向映射失败（不影响矿脉产出）：" + ex.Message);
            }
        }

        /// <summary>
        /// 把新原型登记进 `ProtoSet.dataIndices`（Select 用）与 `VeinProtoSet.veinTypeByItemId`（按产物反查类型用）。
        /// 反射只改字典内容，不触发 OnAfterDeserialize 的全表副作用。
        /// </summary>
        private static bool RegisterIndexes(VeinProto proto)
        {
            try
            {
                FieldInfo idxField = typeof(VeinProtoSet).GetField("dataIndices",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (idxField == null)
                {
                    idxField = typeof(ProtoSet<VeinProto>).GetField("dataIndices",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                }
                bool ok = false;
                if (idxField != null)
                {
                    Dictionary<int, int> indexer = idxField.GetValue(LDB.veins) as Dictionary<int, int>;
                    if (indexer != null)
                    {
                        indexer[proto.ID] = LDB.veins.dataArray.Length - 1;
                        ok = true;
                    }
                }

                FieldInfo typeField = typeof(VeinProtoSet).GetField("veinTypeByItemId",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (typeField != null)
                {
                    Dictionary<int, EVeinType> byItem = typeField.GetValue(LDB.veins) as Dictionary<int, EVeinType>;
                    if (byItem != null)
                    {
                        byItem[proto.MiningItem] = (EVeinType)proto.ID;
                        ok = true;
                    }
                }
                else
                {
                    Plugin.Log.LogWarning(Tag + " 反射拿不到 veinTypeByItemId（GetVeinTypeByItemId 查不到单质铜，不影响矿脉/挖掘）。");
                }
                if (!ok)
                {
                    Plugin.Log.LogWarning(Tag + " 反射拿不到 ProtoSet.dataIndices，改用 OnAfterDeserialize 兜底。");
                }
                return ok;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 注册索引异常（改用 OnAfterDeserialize 兜底）：" + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 确保 `PlanetModelingManager` 的四个按类型索引的数组长度 ≥ TypeId+1（值取自 LDB.veins.dataArray）。
        /// PrepareWorks 正常会一次建好；这里兜底处理「注册晚于数组构建」的情况。
        /// </summary>
        internal static void EnsureModelingArrays()
        {
            if (!_registered)
            {
                return;
            }
            try
            {
                int need = TypeId + 1;
                VeinProto[] protos = PlanetModelingManager.veinProtos;
                if (protos != null && protos.Length >= need && protos[TypeId] != null)
                {
                    return;
                }

                VeinProto[] src = LDB.veins.dataArray;
                int size = need;
                for (int i = 0; i < src.Length; i++)
                {
                    if (src[i] != null && src[i].ID + 1 > size)
                    {
                        size = src[i].ID + 1;
                    }
                }
                int[] products = new int[size];
                int[] models = new int[size];
                int[] counts = new int[size];
                VeinProto[] arr = new VeinProto[size];
                for (int i = 0; i < src.Length; i++)
                {
                    VeinProto p = src[i];
                    if (p == null)
                    {
                        continue;
                    }
                    products[p.ID] = p.MiningItem;
                    models[p.ID] = p.ModelIndex;
                    counts[p.ID] = p.ModelCount;
                    arr[p.ID] = p;
                }
                PlanetModelingManager.veinProducts = products;
                PlanetModelingManager.veinModelIndexs = models;
                PlanetModelingManager.veinModelCounts = counts;
                PlanetModelingManager.veinProtos = arr;
                Plugin.Log.LogInfo(string.Format(
                    "{0} 建模数组已重建：长度 {1}（type={2} 产物={3} 模型={4}×{5}）",
                    Tag, size, TypeId, products[TypeId], models[TypeId], counts[TypeId]));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 重建建模数组失败（新矿脉可能无模型）：" + ex.Message);
            }
        }

        /// <summary>
        /// 把 type=15 的矿脉动画 state 改回 Copper(2)：`veinAnimPool.state` 由
        /// `PlanetFactory.AddVeinData`/`PlanetModelingManager` 写成 `(uint)vein.type`，
        /// 渲染端按 state 选动画帧组，未知 state 可能显示异常；模型本身仍是铜矿模型。
        /// </summary>
        internal static void FixAnimState(PlanetFactory factory)
        {
            if (!_registered || factory == null || factory.veinPool == null || factory.veinAnimPool == null)
            {
                return;
            }
            try
            {
                int cursor = Math.Min(factory.veinCursor, factory.veinPool.Length);
                int animLen = factory.veinAnimPool.Length;
                int fixedCount = 0;
                for (int i = 1; i < cursor && i < animLen; i++)
                {
                    if (factory.veinPool[i].id != i || (int)factory.veinPool[i].type != TypeId)
                    {
                        continue;
                    }
                    if (factory.veinAnimPool[i].state != (uint)EVeinType.Copper)
                    {
                        factory.veinAnimPool[i].state = (uint)EVeinType.Copper;
                        fixedCount++;
                    }
                }
                if (fixedCount > 0 && !_animWarned)
                {
                    _animWarned = true;
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 已把 {1} 个 type={2} 矿脉的动画 state 归到 Copper(2)（避免未知 state 的渲染异常）。",
                        Tag, fixedCount, TypeId));
                }
            }
            catch (Exception ex)
            {
                if (!_animWarned)
                {
                    _animWarned = true;
                    Plugin.Log.LogWarning(Tag + " 修正矿脉动画 state 失败（不影响产物/名称）：" + ex.Message);
                }
            }
        }

        /// <summary>
        /// 〔issue#3 注册完整性〕原版 `UISandboxMenu.StaticLoad()`（dump:391397-391417）把
        /// `LDB.veins.dataArray` 按**数组下标**塞进固定二维表 `private static VeinProto[,] veinProtos
        /// = new VeinProto[3, 9]`（dump:391337）：
        ///   * `proto.ID &lt; 7` →  `veinProtos[1, i + 1]`
        ///   * 否则            →  `veinProtos[2, i - 7 + 2]`
        /// 原版 dataArray 是 14 条（ID 1..14 占下标 0..13）→ 第二维 1..8 刚好放下。
        /// 本 MOD 追加第 15 条（ID=15，下标 14）后，`i - 7 + 2 = 9` → **IndexOutOfRangeException**。
        /// 实测时序上 `UIRoot._OnCreate`（dump:466118-466121）→ `uiGame._Create()` →
        /// `UISandboxMenu._OnCreate` → `StaticLoad()` 发生在 `PlanetModelingManager.PrepareWorks` 注册之前
        /// （注册在 `GameMain.Start` → `UniverseGen.Start` → `PrepareWorks`），所以当前不会真的抛；
        /// 但这属于「新增第 15 个矿脉原型」带来的隐性越界，任何加载顺序变化都会变成建造/沙盒菜单初始化失败，
        /// 因此这里做一个防御性前缀：一旦 dataArray 超过原版 14 条，就用带边界检查的等价实现，
        /// 把超出原版槽位的类型（本 MOD 的 15）跳过（沙盒手动放置面板本就不该出现单质铜脉）。
        /// </summary>
        private static void InstallSandboxGuard(Harmony harmony)
        {
            try
            {
                MethodInfo load = AccessTools.Method(typeof(UISandboxMenu), "StaticLoad", new Type[0]);
                if (load == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 UISandboxMenu.StaticLoad（沙盒面板越界防御未安装；正常游戏流程不受影响）。");
                    return;
                }
                MethodInfo prefix = typeof(NativeCopperVein).GetMethod(nameof(SandboxStaticLoadPrefix),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (prefix == null)
                {
                    return;
                }
                harmony.Patch(load, prefix: new HarmonyMethod(prefix));
                Plugin.Log.LogInfo(Tag + " 沙盒矿脉面板防御已装：UISandboxMenu.StaticLoad Prefix（dataArray>14 时带边界检查，跳过 type>14）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 安装沙盒面板越界防御失败（不影响正常游戏）：" + ex.Message);
            }
        }

        private static bool SandboxStaticLoadPrefix()
        {
            try
            {
                if (_sandboxTableField == null)
                {
                    _sandboxTableField = typeof(UISandboxMenu).GetField("veinProtos",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    _sandboxLoadedField = typeof(UISandboxMenu).GetField("staticLoaded",
                        BindingFlags.Static | BindingFlags.NonPublic);
                }
                if (_sandboxLoadedField != null && (bool)_sandboxLoadedField.GetValue(null))
                {
                    return false; // 已装载过：等价原版的 staticLoaded 提前返回
                }
                VeinProto[] data = LDB.veins != null ? LDB.veins.dataArray : null;
                if (data == null || data.Length <= VanillaVeinProtoCount)
                {
                    return true; // 原版长度（≤14 条）：完全交给原版实现
                }
                Array table = _sandboxTableField != null ? _sandboxTableField.GetValue(null) as Array : null;
                if (table == null)
                {
                    return true; // 反射拿不到表：保持原版行为（不改变既有风险）
                }
                int categoryCount = table.GetLength(0);
                int childCount = table.GetLength(1);
                int placed = 0;
                int skipped = 0;
                for (int i = 0; i < data.Length; i++)
                {
                    VeinProto proto = data[i];
                    if (proto == null)
                    {
                        continue;
                    }
                    int category;
                    int child;
                    if (proto.ID < 7)
                    {
                        category = 1;
                        child = i + 1;
                    }
                    else
                    {
                        category = 2;
                        child = i - 7 + 2;
                    }
                    if (category < 0 || category >= categoryCount || child < 0 || child >= childCount)
                    {
                        skipped++; // type>14 的槽位（本 MOD 单质铜脉 15）不进沙盒面板
                        continue;
                    }
                    table.SetValue(proto, category, child);
                    placed++;
                }
                if (_sandboxLoadedField != null)
                {
                    _sandboxLoadedField.SetValue(null, true);
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 沙盒矿脉面板已用带边界检查的实现装载：{1} 条入表、{2} 条跳过（跳过的是超出原版 14 槽的新类型）。",
                    Tag, placed, skipped));
                return false;
            }
            catch (Exception ex)
            {
                if (!_sandboxWarned)
                {
                    _sandboxWarned = true;
                    Plugin.Log.LogWarning(Tag + " 沙盒面板防御性装载失败，回退原版实现：" + ex.Message);
                }
                return true;
            }
        }

        /// <summary>诊断用一行描述。</summary>
        internal static string Describe()
        {
            return string.Format("type={0} {1}/{2} 产物={3} registered={4} failed={5}",
                TypeId, NameCn, NameEn, WorldgenRules.ItemNaturalCopper, _registered, _failed);
        }
    }
}
