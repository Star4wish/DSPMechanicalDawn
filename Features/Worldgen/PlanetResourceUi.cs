using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 〔issue#3 重写〕星球资源列表里的「单质铜」行：改为走原版稀有矿枚举通道，并删除
    /// 「所有 Ocean 星球都插一行 0」的临时 hack。
    ///
    /// 【原版事实（反编译 `_tooling/dump/Assembly-CSharp.full.cs`）】
    ///  * `UIPlanetDetail.OnPlanetDataSet`（dump:450062-450516）只枚举两段矿脉类型：
    ///      - 普通矿 `for (int j = 0; j < 6; j++)` → 类型 1..6（dump:450171-450185）；
    ///      - 稀有矿 `for (int l = 7; l < 15; l++)` → 类型 7..14，且**只有 `veinCounts[type] > 0` 才建行**
    ///        （dump:450278-450297，判定见 dump:450283）。
    ///    type=15（本 MOD 的「单质铜脉」，见 NativeCopperVein.cs）不在任何一段里，所以原版流程不会显示单质铜。
    ///  * 统计通道本身是通用的：`PlanetData.SummarizeVeinAmountsByFilter` 默认分支遍历全部
    ///    `runtimeVeinGroups` 并按 `veinGroups[i].type` 累加到 `veinAmounts[type]`（dump:206352-206364），
    ///    `veinAmounts`/`veinCounts` 长度都是 64（dump:450086/450090）→ `veinAmounts[15]` 一直有正确数据。
    ///  * 数值刷新 `RefreshDynamicProperties`（dump:450518-450621）按 `entry.refId` 取数组，`refId` 为 15
    ///    时走普通矿/珍奇矿同一条分支（dump:450570-450589）→ 只要行是原版建的，数值就会自动正确。
    ///
    /// 【issue#3 根因：0.8.4 那个后置 hack 为什么「每个星球都有单质铜 0」】
    ///  0.8.4 版本在 `OnPlanetDataSet` 后置里手工 `entries.Insert` 补行（本文件旧实现），
    ///  并把 `planet.type == EPlanetType.Ocean` 当作「地中海」判据。但 `EPlanetType.Ocean` 是**星球类型大类**：
    ///  主题表里 18 樱林海 / 22 草原荒漠（显示名「热带草原」）/ 25 潘多拉沼泽 / 16 水世界 / 14-15 红石·草原
    ///  等宜居主题的 `ThemeProto.PlanetType` 全是 `Ocean`（依据：`_analysis/audit/runtime-baseline.md`
    ///  主题表；`BirthGalaxy.ApplyTheme` 里 `planet.type = theme.PlanetType`，BirthGalaxy.cs:786）。
    ///  于是**所有草原/海洋类星球（含草原卫星）都被判成地中海**，被插入一行并不存在的矿脉 →
    ///  行存在但储量 0（数值由 `RefreshDynamicProperties` 用 `veinAmounts[15]=0` 刷新出来）。
    ///  唯一真源的地中海判定是 `RareVeinPolicy.Evaluate(planet)`（RareVeinPolicy.cs:147），
    ///  它按主题（Birth 分布 / Ocean 主题 / 名称关键词 / 配置 id）判定，不是按 `EPlanetType`。
    ///
    /// 【本类现在的做法】
    ///  1. **主路径（正规）**：Transpiler 把原版稀有矿循环的上界（字面量 15，即 `EVeinType.Max` 哨兵）
    ///     替换成 `RareLoopUpperBound()` —— 矿脉原型注册成功时返回 16，否则返回 15（保持原版）。
    ///     这样原版循环自己完成 `LDB.veins.Select(15)` / `LDB.items.Select(1002)` / `GetEntry()` /
    ///     `SetInfo()` / `refId=15` / `SetupVeinHighlightButton()` / 数值刷新 / 布局，和珍奇矿完全同一条通道；
    ///     并天然继承原版语义「没有该矿脉就不建行」，因此**任何非地中海星球（含草原卫星）都不会再有 0 行**。
    ///  2. **兜底**：只有「原版流程没把 type=15 行建出来」时才手工补一行（例如游戏更新导致转译没命中）。
    ///     门槛收紧为 `RareVeinPolicy.Evaluate(planet).Is`（唯一真源）+ `veinCounts[15] > 0`（原版稀有矿语义），
    ///     且发现已有 refId=15 行直接返回。代码里**不再有任何按 `EPlanetType` 判断**的分支。
    ///
    /// 【取舍】地中海旧档若没有 type=15 矿脉（0.5.x 注入的是 type=2 铜脉），按原版语义**不显示**该行，
    /// 而不是显示「单质铜 0」（详见 `_analysis/worldgen-copper/NOTES.md` §4）。
    /// </summary>
    internal static class PlanetResourceUi
    {
        /// <summary>单质铜脉类型号（与 NativeCopperVein 共用同一个真源，避免两处硬编码漂移）。</summary>
        internal const int NativeCopperVeinType = NativeCopperVein.TypeId;

        private const int NativeCopperItemId = 1002;

        /// <summary>原版稀有矿循环上界：`for (int l = 7; l &lt; EVeinType.Max(15); l++)`。</summary>
        private const int VanillaRareLoopUpperBound = (int)EVeinType.Max;

        /// <summary>原版 `LDB.veins` 条数（类型 1..14 各一条；`EVeinType.Max` 是哨兵，不是真实类型）。</summary>
        private const int VanillaVeinProtoCount = (int)EVeinType.Max - 1;

        // ---- 反射缓存（兜底插入用；转译路径完全不需要）----
        private static FieldInfo _entriesField;
        private static FieldInfo _veinAmountsField;
        private static FieldInfo _veinCountsField;
        private static MethodInfo _getEntryMethod;
        private static MethodInfo _setupHighlightMethod;
        private static MethodInfo _rareLoopUpperBoundMethod;

        // ---- 星图（UIStarDetail）反射缓存（兜底插入用；转译路径完全不需要）----
        private static FieldInfo _starEntriesField;
        private static FieldInfo _starVeinAmountsField;
        private static FieldInfo _starVeinCountsField;
        private static FieldInfo _starObservedField;
        private static FieldInfo _starCalculatedField;
        private static MethodInfo _starGetEntryMethod;
        private static MethodInfo _starRefreshDynamicMethod;

        // ---- 状态 ----
        private static bool _warned;
        private static bool _inFallbackInsert;
        private static bool _boundLogged;
        private static int _rowLoggedPlanetId = -1;
        private static bool _inStarFallbackInsert;
        private static int _starRowLoggedId = -1;

        /// <summary>由 FeatureRegistry 反射调用（`DSPMechDawn.Features.*` 下静态类的 `Install(Harmony)`）。</summary>
        internal static void Install(Harmony harmony)
        {
            // 星图（UIStarDetail）的单质铜残留一行：与行星详情相互独立，先装（自带 try/catch 隔离）。
            InstallStarDetail(harmony);

            MethodInfo target = null;
            try
            {
                target = AccessTools.Method(typeof(UIPlanetDetail), "OnPlanetDataSet", new Type[0]);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 查找 UIPlanetDetail.OnPlanetDataSet 失败：" + ex.Message);
            }
            if (target == null)
            {
                // 实在找不到方法时退回按名字查找（重载/签名变化时的保险）。
                try
                {
                    target = AccessTools.Method(typeof(UIPlanetDetail), "OnPlanetDataSet");
                }
                catch
                {
                    target = null;
                }
            }
            if (target == null)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 找不到 UIPlanetDetail.OnPlanetDataSet，单质铜行不可用。");
                return;
            }

            // 兜底所需的字段/方法（反射失败不影响主路径，主路径只依赖 Transpiler）。
            try
            {
                _entriesField = AccessTools.Field(typeof(UIPlanetDetail), "entries");
                _veinAmountsField = AccessTools.Field(typeof(UIPlanetDetail), "veinAmounts");
                _veinCountsField = AccessTools.Field(typeof(UIPlanetDetail), "veinCounts");
                _getEntryMethod = AccessTools.Method(typeof(UIPlanetDetail), "GetEntry", new Type[0]);
                _setupHighlightMethod = AccessTools.Method(typeof(UIPlanetDetail), "SetupVeinHighlightButton",
                    new Type[2] { typeof(UIResAmountEntry), typeof(int) });
                _rareLoopUpperBoundMethod = AccessTools.Method(typeof(PlanetResourceUi), nameof(RareLoopUpperBound), new Type[0]);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 反射缓存部分字段失败（只影响兜底插入）：" + ex.Message);
            }

            // ① 主路径：延长原版稀有矿循环（type 7..14 → 7..15）。
            try
            {
                if (_rareLoopUpperBoundMethod == null)
                {
                    throw new InvalidOperationException("找不到 RareLoopUpperBound 方法");
                }
                MethodInfo transpiler = typeof(PlanetResourceUi).GetMethod(nameof(ExtendRareVeinLoop),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (transpiler == null)
                {
                    throw new InvalidOperationException("找不到 ExtendRareVeinLoop 方法");
                }
                harmony.Patch(target, transpiler: new HarmonyMethod(transpiler));
                Plugin.Log.LogInfo(
                    "[PlanetResourceUi] 主路径已挂：UIPlanetDetail.OnPlanetDataSet Transpiler（稀有矿循环上界 " +
                    VanillaRareLoopUpperBound + " → RareLoopUpperBound()，注册成功后纳入 type=" + NativeCopperVeinType + "）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 主路径（Transpiler）安装失败，改走兜底插入：" + ex.Message);
            }

            // ② 兜底：仅当原版流程没建 type=15 行时才补（严格：地中海 + 有矿脉）。
            try
            {
                MethodInfo postfix = typeof(PlanetResourceUi).GetMethod(nameof(OnPlanetDataSetPostfix),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (postfix == null)
                {
                    throw new InvalidOperationException("找不到 OnPlanetDataSetPostfix 方法");
                }
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                Plugin.Log.LogInfo(
                    "[PlanetResourceUi] 兜底已挂：仅当原版流程未建 type=" + NativeCopperVeinType + " 行时，" +
                    "在地中海星球补行（稀有矿语义：无矿脉不显示；不再按 EPlanetType.Ocean 判断）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 兜底补丁安装失败（若主路径正常则不影响显示）：" + ex.Message);
            }
        }

        // ================= 主路径：Transpiler =================

        /// <summary>
        /// 把 `OnPlanetDataSet` 里稀有矿循环的条件 `l &lt; 15` 改成 `l &lt; RareLoopUpperBound()`。
        ///
        /// 只认唯一形状：`ldloc*` → `ldc.i4.s 15` → `blt/blt.s`（就是 `for (int l = 7; l &lt; 15; l++)` 的
        /// 回边条件）。实测 0.10.35 的 `UIPlanetDetail.OnPlanetDataSet` 里 `ldc.i4.s 15` 只出现一次
        /// （IL 偏移 2947，前置 offset 2945 `ldloc.s V_46`、后置 offset 2949 `blt`），
        /// 所以「恰好命中 1 处才替换，0 处或多处一律不动」是最安全的策略：
        /// 不命中时原版行为不变，由兜底后置补行。
        /// </summary>
        private static IEnumerable<CodeInstruction> ExtendRareVeinLoop(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            int candidates = 0;
            int candidateIndex = -1;
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ins = list[i];
                if (ins.opcode != OpCodes.Ldc_I4_S)
                {
                    continue;
                }
                int constant;
                if (!TryGetSmallInt(ins.operand, out constant) || constant != VanillaRareLoopUpperBound)
                {
                    continue;
                }
                if (i <= 0 || i + 1 >= list.Count)
                {
                    continue;
                }
                if (!IsLoadLocal(list[i - 1].opcode))
                {
                    continue;
                }
                OpCode next = list[i + 1].opcode;
                if (next != OpCodes.Blt && next != OpCodes.Blt_S)
                {
                    continue;
                }
                candidates++;
                candidateIndex = i;
            }

            if (candidates != 1 || candidateIndex < 0)
            {
                Plugin.Log.LogWarning(string.Format(
                    "[PlanetResourceUi] Transpiler 未命中（候选 {0} 处，期望 1 处）：原版稀有矿循环不改，" +
                    "由兜底后置补 type={1} 行。若游戏更新过星图 UI，请重新核对 UIPlanetDetail.OnPlanetDataSet 的 IL。",
                    candidates, NativeCopperVeinType));
                return list;
            }

            CodeInstruction old = list[candidateIndex];
            CodeInstruction call = new CodeInstruction(OpCodes.Call, _rareLoopUpperBoundMethod);
            call.labels.AddRange(old.labels);
            // HarmonyX 的 CodeInstruction 只有 labels/blocks 两个列表（游戏内置 2.5.5：无 exceptionBlock 字段）。
            call.blocks.AddRange(old.blocks);
            list[candidateIndex] = call;
            Plugin.Log.LogInfo(
                "[PlanetResourceUi] Transpiler 已生效：原版稀有矿循环上界改为 RareLoopUpperBound()（type=15 纳入原版建行/刷新流程）。");
            return list;
        }

        /// <summary>
        /// 原版稀有矿循环的实际上界。注册成功（`LDB.veins.Select(15)` 可用）时返回 16（含 type=15），
        /// 否则返回原版 15（哨兵），保证不会因为原型缺失而让原版循环碰到空 `VeinProto`
        /// （原版在判空之前就读了 `veinProto.MiningItem`，dump:450282）。
        /// </summary>
        internal static int RareLoopUpperBound()
        {
            try
            {
                if (NativeCopperVein.Registered && LDB.veins != null
                    && LDB.veins.Select(NativeCopperVeinType) != null)
                {
                    if (!_boundLogged)
                    {
                        _boundLogged = true;
                        Plugin.Log.LogInfo(
                            "[PlanetResourceUi] 稀有矿循环已扩展到 type=" + NativeCopperVeinType +
                            "（原版流程开始按「有矿脉才建行」的稀有矿语义显示单质铜；无矿脉的星球不会出现 0 行）。");
                    }
                    return NativeCopperVeinType + 1;
                }
            }
            catch
            {
                // 任何异常都退回原版行为，绝不影响星图 UI。
            }
            return VanillaRareLoopUpperBound;
        }

        // ================= 星图（UIStarDetail）单质铜行：主路径 + 兜底 =================

        /// <summary>
        /// 星图与行星详情是两套独立 UI：`UIStarDetail.OnStarDataSet` 的原版矿物循环同样写死
        /// `for (int j = 1; j &lt; 15; j++)`（GameFull.cs:452846），因此 type=15 同样不会出现在星图资源列表。
        /// 这里按与行星详情完全相同的策略处理：主路径转译循环上界，兜底后置补行。
        /// </summary>
        private static void InstallStarDetail(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            MethodInfo target = null;
            try
            {
                target = AccessTools.Method(typeof(UIStarDetail), "OnStarDataSet", new Type[0]);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 查找 UIStarDetail.OnStarDataSet 失败：" + ex.Message);
            }
            if (target == null)
            {
                try
                {
                    target = AccessTools.Method(typeof(UIStarDetail), "OnStarDataSet");
                }
                catch
                {
                    target = null;
                }
            }
            if (target == null)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 找不到 UIStarDetail.OnStarDataSet，星图单质铜行不可用。");
                return;
            }

            // 星图兜底所需的字段/方法（转译路径只需要 RareLoopUpperBound）。
            try
            {
                _starEntriesField = AccessTools.Field(typeof(UIStarDetail), "entries");
                _starVeinAmountsField = AccessTools.Field(typeof(UIStarDetail), "veinAmounts");
                _starVeinCountsField = AccessTools.Field(typeof(UIStarDetail), "veinCounts");
                _starObservedField = AccessTools.Field(typeof(UIStarDetail), "observed");
                _starCalculatedField = AccessTools.Field(typeof(UIStarDetail), "calculated");
                _starGetEntryMethod = AccessTools.Method(typeof(UIStarDetail), "GetEntry", new Type[0]);
                _starRefreshDynamicMethod = AccessTools.Method(typeof(UIStarDetail), "RefreshDynamicProperties", new Type[0]);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 星图反射缓存部分字段失败（只影响兜底插入）：" + ex.Message);
            }

            if (_rareLoopUpperBoundMethod == null)
            {
                _rareLoopUpperBoundMethod = AccessTools.Method(typeof(PlanetResourceUi),
                    nameof(RareLoopUpperBound), new Type[0]);
            }

            // ① 主路径：延长星图原版稀有矿循环（type 7..14 → 7..15）。
            try
            {
                if (_rareLoopUpperBoundMethod == null)
                {
                    throw new InvalidOperationException("找不到 RareLoopUpperBound 方法");
                }
                MethodInfo transpiler = typeof(PlanetResourceUi).GetMethod(nameof(ExtendStarRareVeinLoop),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (transpiler == null)
                {
                    throw new InvalidOperationException("找不到 ExtendStarRareVeinLoop 方法");
                }
                harmony.Patch(target, transpiler: new HarmonyMethod(transpiler));
                Plugin.Log.LogInfo(
                    "[PlanetResourceUi] 星图主路径已挂：UIStarDetail.OnStarDataSet Transpiler（稀有矿循环上界 " +
                    VanillaRareLoopUpperBound + " → RareLoopUpperBound()，注册成功后纳入 type=" + NativeCopperVeinType + "）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 星图主路径（Transpiler）安装失败，改走兜底插入：" + ex.Message);
            }

            // ② 兜底：仅当原版流程没建 type=15 行时才补。
            try
            {
                MethodInfo postfix = typeof(PlanetResourceUi).GetMethod(nameof(OnStarDataSetPostfix),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (postfix == null)
                {
                    throw new InvalidOperationException("找不到 OnStarDataSetPostfix 方法");
                }
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                Plugin.Log.LogInfo(
                    "[PlanetResourceUi] 星图兜底已挂：仅当原版流程未建 type=" + NativeCopperVeinType + " 行时，" +
                    "按 observed/calculated 与储量（amount > 0）补行。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 星图兜底补丁安装失败（若主路径正常则不影响显示）：" + ex.Message);
            }
        }

        /// <summary>
        /// 把星图 `OnStarDataSet` 里矿物循环的 `j &lt; 15` 改成 `j &lt; RareLoopUpperBound()`。
        /// 只认唯一形状：`ldloc*` → `ldc.i4.s 15` → `blt/blt.s`；0 处或多处一律不动（退回兜底后置）。
        /// </summary>
        private static IEnumerable<CodeInstruction> ExtendStarRareVeinLoop(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            int candidates = 0;
            int candidateIndex = -1;
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ins = list[i];
                if (ins.opcode != OpCodes.Ldc_I4_S)
                {
                    continue;
                }
                int constant;
                if (!TryGetSmallInt(ins.operand, out constant) || constant != VanillaRareLoopUpperBound)
                {
                    continue;
                }
                if (i <= 0 || i + 1 >= list.Count)
                {
                    continue;
                }
                if (!IsLoadLocal(list[i - 1].opcode))
                {
                    continue;
                }
                OpCode next = list[i + 1].opcode;
                if (next != OpCodes.Blt && next != OpCodes.Blt_S)
                {
                    continue;
                }
                candidates++;
                candidateIndex = i;
            }

            if (candidates != 1 || candidateIndex < 0)
            {
                Plugin.Log.LogWarning(string.Format(
                    "[PlanetResourceUi] 星图 Transpiler 未命中（候选 {0} 处，期望 1 处）：原版星图矿物循环不改，" +
                    "由兜底后置补 type={1} 行。若游戏更新过星图 UI，请重新核对 UIStarDetail.OnStarDataSet 的 IL。",
                    candidates, NativeCopperVeinType));
                return list;
            }

            CodeInstruction old = list[candidateIndex];
            CodeInstruction call = new CodeInstruction(OpCodes.Call, _rareLoopUpperBoundMethod);
            call.labels.AddRange(old.labels);
            call.blocks.AddRange(old.blocks);
            list[candidateIndex] = call;
            Plugin.Log.LogInfo(
                "[PlanetResourceUi] 星图 Transpiler 已生效：UIStarDetail 稀有矿循环上界改为 RareLoopUpperBound()" +
                "（type=15 纳入原版星图建行/刷新流程）。");
            return list;
        }

        /// <summary>
        /// 星图兜底插入。正常情况下 `entries` 里已有主路径建出的 refId=15 行，本方法直接返回；
        /// 仅在转译未命中/未生效时，且 `observed && calculated && veinAmounts[15] > 0` 时补一行
        /// （无矿脉的恒星不会出现「单质铜 0」）。
        /// </summary>
        private static void OnStarDataSetPostfix(UIStarDetail __instance)
        {
            if (_inStarFallbackInsert || __instance == null)
            {
                return;
            }
            try
            {
                StarData star = __instance.star;
                if (star == null)
                {
                    return;
                }
                bool observed = _starObservedField != null && (bool)_starObservedField.GetValue(__instance);
                bool calculated = _starCalculatedField != null && (bool)_starCalculatedField.GetValue(__instance);
                if (!observed || !calculated)
                {
                    return;
                }
                List<UIResAmountEntry> entries = _starEntriesField != null
                    ? _starEntriesField.GetValue(__instance) as List<UIResAmountEntry>
                    : null;
                if (entries == null)
                {
                    return;
                }
                // 原版流程（或主路径）已经建了 type=15 行 → 不重复插。
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null && entries[i].refId == NativeCopperVeinType)
                    {
                        LogStarRowPresent(__instance, star);
                        return;
                    }
                }

                long[] amounts = _starVeinAmountsField != null
                    ? _starVeinAmountsField.GetValue(__instance) as long[]
                    : null;
                int[] counts = _starVeinCountsField != null
                    ? _starVeinCountsField.GetValue(__instance) as int[]
                    : null;
                long amount = amounts != null && amounts.Length > NativeCopperVeinType
                    ? amounts[NativeCopperVeinType]
                    : 0L;
                int count = counts != null && counts.Length > NativeCopperVeinType
                    ? counts[NativeCopperVeinType]
                    : 0;
                if (amount <= 0L)
                {
                    return;
                }

                ItemProto item = LDB.items != null ? LDB.items.Select(NativeCopperItemId) : null;
                if (item == null || _starGetEntryMethod == null)
                {
                    return;
                }
                VeinProto vein = LDB.veins != null ? LDB.veins.Select(NativeCopperVeinType) : null;

                _inStarFallbackInsert = true;
                UIResAmountEntry entry = _starGetEntryMethod.Invoke(__instance, null) as UIResAmountEntry;
                if (entry == null)
                {
                    return;
                }
                Sprite icon = vein != null && vein.iconSprite != null ? vein.iconSprite : item.iconSprite;
                string tip = vein != null ? vein.description : item.description;
                entry.SetInfo(entries.Count, item.name, icon, tip,
                    highlightLabel: true, highlightValue: false, "                ");
                entry.refId = NativeCopperVeinType;

                // 放在最后一条矿物行之后（原版稀有矿行在列表里位于普通矿之后）。
                int insertAt = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    UIResAmountEntry existing = entries[i];
                    if (existing != null && existing.refId >= 1 && existing.refId <= VanillaRareLoopUpperBound - 1)
                    {
                        insertAt = i + 1;
                    }
                }
                if (insertAt <= 0)
                {
                    insertAt = entries.Count;
                }
                entries.Insert(insertAt, entry);
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null)
                    {
                        entries[i].SetIndex(i);
                    }
                }
                __instance.SetResCount(entries.Count);
                // 数值由原版刷新逻辑按 veinAmounts[15] 写入（type=15 走普通矿分支）。
                if (_starRefreshDynamicMethod != null)
                {
                    _starRefreshDynamicMethod.Invoke(__instance, null);
                }
                Plugin.Log.LogInfo(string.Format(
                    "[PlanetResourceUi] 星图兜底补行：恒星 id={0} {1} → 单质铜 {2}（{3} 条矿脉，type={4}）。",
                    star.id, star.displayName, amount.ToString("#,##0"), count, NativeCopperVeinType));
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Log.LogWarning("[PlanetResourceUi] 星图兜底补行失败（已隔离，不影响星图其它内容）：" + ex);
                }
            }
            finally
            {
                _inStarFallbackInsert = false;
            }
        }

        /// <summary>诊断：星图原版流程已建出 type=15 行时，每颗恒星只打印一次储量，便于实机核对。</summary>
        private static void LogStarRowPresent(UIStarDetail instance, StarData star)
        {
            try
            {
                if (star == null || star.id == _starRowLoggedId)
                {
                    return;
                }
                long[] amounts = _starVeinAmountsField != null
                    ? _starVeinAmountsField.GetValue(instance) as long[]
                    : null;
                int[] counts = _starVeinCountsField != null
                    ? _starVeinCountsField.GetValue(instance) as int[]
                    : null;
                long amount = amounts != null && amounts.Length > NativeCopperVeinType
                    ? amounts[NativeCopperVeinType]
                    : 0L;
                int count = counts != null && counts.Length > NativeCopperVeinType
                    ? counts[NativeCopperVeinType]
                    : 0;
                _starRowLoggedId = star.id;
                Plugin.Log.LogInfo(string.Format(
                    "[PlanetResourceUi] 星图原版流程已建单质铜行：恒星 id={0} {1} → 储量 {2}（{3} 条矿脉，type={4}）。",
                    star.id, star.displayName, amount.ToString("N0"), count, NativeCopperVeinType));
            }
            catch
            {
                // 诊断日志失败绝不影响 UI。
            }
        }

        private static bool IsLoadLocal(OpCode opcode)
        {
            return opcode == OpCodes.Ldloc
                || opcode == OpCodes.Ldloc_S
                || opcode == OpCodes.Ldloc_0
                || opcode == OpCodes.Ldloc_1
                || opcode == OpCodes.Ldloc_2
                || opcode == OpCodes.Ldloc_3;
        }

        /// <summary>
        /// `ldc.i4.s` 的操作数在不同 Harmony/ILReader 版本里可能是 sbyte/byte/short/int，
        /// 这里统一取整数值（只用于和哨兵 15 比较）。
        /// </summary>
        private static bool TryGetSmallInt(object operand, out int value)
        {
            value = 0;
            switch (operand)
            {
                case sbyte sb:
                    value = sb;
                    return true;
                case byte b:
                    value = b;
                    return true;
                case short s:
                    value = s;
                    return true;
                case int i:
                    value = i;
                    return true;
                default:
                    return false;
            }
        }

        // ================= 兜底：原版流程没建行时补一行 =================

        /// <summary>
        /// 兜底插入。正常情况下 `entries` 里已经有原版建的 `refId=15` 行（主路径），本方法直接返回。
        /// 只有转译未命中/未生效时才会真正插行，且必须同时满足：
        ///   ① 星球是本 MOD 判定为「地中海类型」的星球（`RareVeinPolicy.Evaluate`，唯一真源）；
        ///   ② `veinCounts[15] > 0`（原版稀有矿行语义：没有矿脉不建行，因此**不会出现「单质铜 0」**）。
        /// </summary>
        private static void OnPlanetDataSetPostfix(UIPlanetDetail __instance)
        {
            if (_inFallbackInsert || __instance == null)
            {
                return;
            }
            try
            {
                PlanetData planet = __instance.planet;
                if (planet == null || planet.type == EPlanetType.Gas)
                {
                    return;
                }
                List<UIResAmountEntry> entries = _entriesField != null
                    ? _entriesField.GetValue(__instance) as List<UIResAmountEntry>
                    : null;
                if (entries == null || entries.Count == 0)
                {
                    return;
                }
                // 原版流程（或主路径）已经建了 type=15 行 → 不重复插。
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null && entries[i].refId == NativeCopperVeinType)
                    {
                        LogRowPresent(__instance, planet);
                        return;
                    }
                }

                long amount;
                int count;
                if (!TryReadVeinStats(__instance, out amount, out count))
                {
                    return;
                }
                if (count <= 0)
                {
                    // 原版稀有矿行语义：没有矿脉不建行（旧实现的「Ocean 也显示 0」兜底已删除）。
                    return;
                }

                RareVeinPolicy.MedVerdict verdict = RareVeinPolicy.Evaluate(planet);
                if (!verdict.Is)
                {
                    return;
                }

                ItemProto item = LDB.items != null ? LDB.items.Select(NativeCopperItemId) : null;
                if (item == null || _getEntryMethod == null)
                {
                    return;
                }
                VeinProto vein = LDB.veins != null ? LDB.veins.Select(NativeCopperVeinType) : null;

                _inFallbackInsert = true;
                UIResAmountEntry entry = _getEntryMethod.Invoke(__instance, null) as UIResAmountEntry;
                if (entry == null)
                {
                    return;
                }
                Sprite icon = vein != null && vein.iconSprite != null ? vein.iconSprite : item.iconSprite;
                string tip = vein != null ? vein.description : item.description;
                entry.SetInfo(entries.Count, item.name, icon, tip,
                    highlightLabel: true, highlightValue: false, "                ");
                entry.refId = NativeCopperVeinType;
                TrySetupHighlightButton(__instance, entry);

                // 放在最后一条矿物行之后（原版里稀有矿行位于「海洋/适建/风能/光能」之后，
                // 所以这里同样是列表末尾，与用户看到的版式一致）。
                int insertAt = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    UIResAmountEntry existing = entries[i];
                    if (existing != null && existing.refId >= 1 && existing.refId <= VanillaRareLoopUpperBound - 1)
                    {
                        insertAt = i + 1;
                    }
                }
                if (insertAt <= 0)
                {
                    insertAt = entries.Count;
                }
                entries.Insert(insertAt, entry);
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null)
                    {
                        entries[i].SetIndex(i);
                    }
                }
                __instance.SetResCount(entries.Count);
                // 数值口径与原版普通/珍奇矿一致（amount 优先；无限资源档原版显示 count，这里也给同一量级）。
                entry.valueString = amount > 0 ? amount.ToString("#,##0") : count.ToString("#,##0");
                entry.SetObserved(true);
                Plugin.Log.LogInfo(string.Format(
                    "[PlanetResourceUi] 兜底补行：星球 id={0} {1} → 单质铜 {2}（{3} 条矿脉）。",
                    planet.id, RareVeinPolicy.DescribePlanet(planet), entry.valueString, count));
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Log.LogWarning("[PlanetResourceUi] 兜底补行失败（已隔离，不影响星图其它内容）：" + ex);
                }
            }
            finally
            {
                _inFallbackInsert = false;
            }
        }

        /// <summary>
        /// 诊断：原版流程（主路径）已经建出 type=15 行时，每个星球只打印一次储量，便于实机核对
        /// 「哪个星球有单质铜行、储量多少」，不必只靠截图。非地中海星球不会有这行日志。
        /// </summary>
        private static void LogRowPresent(UIPlanetDetail instance, PlanetData planet)
        {
            try
            {
                if (planet == null || planet.id == _rowLoggedPlanetId)
                {
                    return;
                }
                long amount;
                int count;
                if (!TryReadVeinStats(instance, out amount, out count))
                {
                    return;
                }
                _rowLoggedPlanetId = planet.id;
                Plugin.Log.LogInfo(string.Format(
                    "[PlanetResourceUi] 原版流程已建单质铜行：星球 id={0} {1} → 储量 {2}（{3} 条矿脉，type={4}）。",
                    planet.id, RareVeinPolicy.DescribePlanet(planet), amount.ToString("N0"), count, NativeCopperVeinType));
            }
            catch
            {
                // 诊断日志失败绝不影响 UI。
            }
        }

        private static bool TryReadVeinStats(UIPlanetDetail instance, out long amount, out int count)
        {
            amount = 0L;
            count = 0;
            long[] amounts = _veinAmountsField != null ? _veinAmountsField.GetValue(instance) as long[] : null;
            int[] counts = _veinCountsField != null ? _veinCountsField.GetValue(instance) as int[] : null;
            if (amounts != null && amounts.Length > NativeCopperVeinType)
            {
                amount = amounts[NativeCopperVeinType];
            }
            if (counts != null && counts.Length > NativeCopperVeinType)
            {
                count = counts[NativeCopperVeinType];
            }
            return amounts != null || counts != null;
        }

        private static void TrySetupHighlightButton(UIPlanetDetail instance, UIResAmountEntry entry)
        {
            if (_setupHighlightMethod == null)
            {
                return;
            }
            try
            {
                _setupHighlightMethod.Invoke(instance, new object[] { entry, NativeCopperVeinType });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PlanetResourceUi] 兜底行挂矿脉高亮按钮失败（不影响显示）：" + ex.Message);
            }
        }
    }
}
