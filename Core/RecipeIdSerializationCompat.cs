using System;
using System.Collections.Generic;
using System.IO;
using CommonAPI.Systems;
using HarmonyLib;

namespace DSPMechDawn
{
    /// <summary>
    /// 配方 ID 序列化兼容层（46xxx → 正数 short 占位符）。
    ///
    /// 【问题】原版把配方 ID 按 `short` 落盘：
    /// - `AssemblerComponent.Export`：GameFull L25119 `w.Write((short)recipeId)`，
    ///   `Import` L25231 `recipeId = r.ReadInt16()`、L25237 `if (recipeId &lt;= 0) return;`。
    ///   本 MOD 的专属/新配方 ID 是 46xxx（&gt; 32767），`(short)46163 = -19373` ⇒ 存档里是负数，
    ///   Import 在**读完 recipeId 后立刻 return**，但 Export 却会写完整详情块（served/needs/produced），
    ///   于是 `FactorySystem.Import` 逐个组件读的字节流错位 ⇒ **坏档**。
    /// - `BlueprintBuilding.Export`：L181899 `w.Write((short)recipeId)`，
    ///   `Import` 四个分支 L181716/L181784/L181819/L181854 都 `r.ReadInt16()` ⇒ 蓝图里的 46xxx 变负数，
    ///   粘贴后配方丢失（不崩）。
    ///
    /// 【方案】不改配方 ID 本体（`RecipeProto.recipeExecuteData` 是 Dictionary、`history.RecipeUnlocked` 是
    /// HashSet，46xxx 本来就没有数组越界问题），只在**写盘时**把 46xxx 编码成 short 正区间里的占位符，
    /// 读盘时解码回真实 ID：
    /// - 编码：`placeholder = 基址 + (配方ID - 46000)`，基址默认 20000 ⇒ 46001 ↔ 20001、46198 ↔ 20198；
    /// - 基址启动时校验「整段 1000 个 ID 在 LDB 里都为空」，被占用则顺延到 21000/22000/…/31000；
    /// - 解码**与基址无关**：所有候选基址的占位符区间互不重叠，逐个试即可（换基址后旧存档仍可解）；
    /// - 占位符一律小于 32768，所以 `(short)` 落盘是正数，`recipeId &gt; 0` 分支正常写/读完整详情块。
    ///
    /// 【装配器特殊处理】
    /// - Export 前缀：把 `recipeId` 临时换成占位符（这样原方法走 `recipeId&gt;0` 分支、served/needs/produced 全保留），
    ///   后置恢复真实 ID；前缀里先做一次「自愈」：如果上一次写在异常路径上没恢复，先把占位符解回真实 ID。
    /// - Import 后置：占位符解回真实 ID，补 `recipeExecuteData = RecipeProto.recipeExecuteData[real]`，
    ///   并按真实配方的 requires/products 长度对齐 `served/incServed/needs/produced`（`Array.Resize` 保留已读值）。
    ///   **不调用 SetRecipe**（那会清空缓冲）。
    ///
    /// 【与 LDBTool 的交互（重要）】
    /// LDBTool（硬依赖）有 `[HarmonyPostfix][HarmonyPriority(600)] AssemblerComponent_Patch.ValidateAndFixRecipeData`：
    /// 它会「若 recipeId&gt;0 且 recipeExecuteData==null，就把该组件清空」。占位符读档瞬间正好满足该条件，
    /// 所以本层的 Import 后置必须**抢在它之前**执行。Harmony 的 Postfix 按优先级**从低到高**执行，
    /// 因此本层用 `[HarmonyPriority(Priority.Last)]`（最低值）让后缀最先跑：解码 + 补齐数据之后，
    /// LDBTool 的长度校验也会顺带通过，不再误清空。
    ///
    /// 【兼容性】
    /// - 本补丁安装**之前**产生的、已经写坏的旧存档（recipeId 为负 + 字节流错位）：无法在 Import 后置里修复
    ///   （错位已经发生），只能回退旧档；读档时若遇到 `recipeId&lt;0` 会打 warning 说明原因。
    /// - 卸载本 MOD 后：占位符 20xxx 在 LDB 里查不到配方 ⇒ 原版按「无配方」处理（机器/蓝图配方丢失，
    ///   但不崩、不坏档）；重装后重新可解。
    /// - 占位符区间若被别的 MOD 的配方 ID 占用（极小概率），启动校验会顺延基址；历史存档靠「解码试所有候选基址」兼容。
    /// </summary>
    internal static class RecipeIdSerializationCompat
    {
        private const string Tag = "[配方ID兼容]";

        /// <summary>本 MOD 配方 ID 区间（含端点）：46000–46999。</summary>
        internal const int ModRecipeIdMin = 46000;
        internal const int ModRecipeIdMax = 46999;

        /// <summary>每个基址可容纳的占位符个数（= 46000–46999 的宽度）。</summary>
        private const int PlaceholderSpan = 1000;

        /// <summary>
        /// 候选基址。占位符必须落在 short 正区间（&lt; 32768）：
        /// 31000 + 999 = 31999 &lt; 32768，再大的基址就溢出了。区间彼此不重叠，解码时可逐个试。
        /// </summary>
        private static readonly int[] CandidateBases =
        {
            20000, 21000, 22000, 23000, 24000, 25000,
            26000, 27000, 28000, 29000, 30000, 31000
        };

        private static int _base;                 // 0 = 尚未校验
        private static bool _validated;
        private static bool _validatedWithoutLdb; // 校验时 LDB 未就绪，只记录了默认基址，稍后重试
        private static bool _loggedStartup;
        private static bool _warnedNoFreeBase;
        private static bool _warnedOutsideShort;
        private static bool _warnedNegativeRecipeId;
        private static bool _warnedMissingRecipe;
        private static int _mountPointCount;

        // Export 临时交换状态（主线程串行；前缀写、后置恢复；异常路径由下一次前缀「自愈」兜底）
        private static bool _assemblerSwapActive;
        private static int _assemblerSwapRealId;
        private static bool _blueprintSwapActive;
        private static int _blueprintSwapRealId;

        // ---------------------------------------------------------------- 挂载 / 启动

        /// <summary>由 Plugin.Awake 调用（最小接入）。补丁本体已由 `harmony.PatchAll` 统一挂上，这里只做诊断与初始化。</summary>
        internal static void Install()
        {
            try
            {
                _mountPointCount = 0;
                try
                {
                    if (AccessTools.Method(typeof(AssemblerComponent), "Export",
                            new Type[] { typeof(BinaryWriter) }) != null) _mountPointCount++;
                    if (AccessTools.Method(typeof(AssemblerComponent), "Import",
                            new Type[] { typeof(BinaryReader) }) != null) _mountPointCount++;
                    if (AccessTools.Method(typeof(BlueprintBuilding), "Export",
                            new Type[] { typeof(BinaryWriter) }) != null) _mountPointCount++;
                    if (AccessTools.Method(typeof(BlueprintBuilding), "Import",
                            new Type[] { typeof(BinaryReader) }) != null) _mountPointCount++;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning(Tag + " 补丁目标反射核对失败（不影响挂载）：" + e.Message);
                }

                RunArithmeticSelfTest();

                try
                {
                    ProtoRegistry.onLoadingFinished += OnLoadingFinished;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning(Tag + " 订阅 onLoadingFinished 失败，改为首次写盘时懒校验：" + e.Message);
                }

                Plugin.Log.LogInfo(string.Format(
                    "{0} 兼容层已挂载：装配器 Export/Import + 蓝图 Export/Import，挂载点 {1}/4；" +
                    "编码 46000–46999 ↔ short 正区间占位符（基址待 loadingFinished 校验）。",
                    Tag, _mountPointCount));
                if (_mountPointCount < 4)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "{0} 有 {1}/4 个挂载点找不到（游戏版本变更？），对应路径保持原版行为（46xxx 仍会溢出）。",
                        Tag, 4 - _mountPointCount));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " Install 失败（已隔离）：" + e);
            }
        }

        /// <summary>loadingFinished：校验并打印占位符基址（此时 LDB 配方基本就绪）。</summary>
        internal static void OnLoadingFinished()
        {
            try
            {
                bool ok = EnsureValidated("loadingFinished");
                LogStartupOnce(ok);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " loadingFinished 校验失败（已隔离）：" + e);
            }
        }

        // ---------------------------------------------------------------- 编解码

        internal static bool IsModRecipeId(int recipeId)
        {
            return recipeId >= ModRecipeIdMin && recipeId <= ModRecipeIdMax;
        }

        /// <summary>纯函数：给定基址把 46xxx 编码成占位符（与 LDB 无关，自测用）。</summary>
        internal static bool EncodeWithBase(int recipeId, int baseId, out int placeholder)
        {
            placeholder = 0;
            if (!IsModRecipeId(recipeId) || baseId <= 0)
            {
                return false;
            }
            int value = baseId + (recipeId - ModRecipeIdMin);
            if (value < 1 || value > short.MaxValue)
            {
                return false;
            }
            placeholder = value;
            return true;
        }

        /// <summary>纯函数：占位符 → 真实配方 ID（与当前基址无关，逐个候选基址试，区间互不重叠）。</summary>
        internal static bool TryDecodePlaceholder(int storedId, out int recipeId)
        {
            recipeId = 0;
            if (storedId <= 0)
            {
                return false;
            }
            for (int i = 0; i < CandidateBases.Length; i++)
            {
                int baseId = CandidateBases[i];
                if (storedId >= baseId && storedId < baseId + PlaceholderSpan)
                {
                    recipeId = ModRecipeIdMin + (storedId - baseId);
                    return true;
                }
            }
            return false;
        }

        /// <summary>导出前把真实 46xxx 配方 ID 编码成占位符。</summary>
        internal static bool TryEncode(int recipeId, out int placeholder)
        {
            placeholder = 0;
            if (!IsModRecipeId(recipeId))
            {
                return false;
            }
            if (!_validated || _validatedWithoutLdb)
            {
                EnsureValidated("encode");
            }
            if (_base <= 0)
            {
                return false;
            }
            if (!EncodeWithBase(recipeId, _base, out placeholder))
            {
                if (!_warnedOutsideShort)
                {
                    _warnedOutsideShort = true;
                    Plugin.Log.LogError(string.Format(
                        "{0} 配方 {1} 无法编码到 short 占位符（基址 {2}？），该配方存档仍会溢出，请上报。",
                        Tag, recipeId, _base));
                }
                return false;
            }
            return true;
        }

        private static void RunArithmeticSelfTest()
        {
            // 纯算术 round-trip（与 LDB / 基址选择无关）：证明 46001→20001→46001 之类的映射成立。
            int[] samples = { 46000, 46001, 46098, 46163, 46174, 46198, 46999 };
            int defaultBase = CandidateBases[0];
            for (int i = 0; i < samples.Length; i++)
            {
                int realId = samples[i];
                int placeholder;
                int decoded = 0;
                if (!EncodeWithBase(realId, defaultBase, out placeholder)
                    || !TryDecodePlaceholder(placeholder, out decoded)
                    || decoded != realId)
                {
                    Plugin.Log.LogError(string.Format("{0} 编解码自测失败：{1}（占位符 {2} 解出 {3}）",
                        Tag, realId, placeholder, decoded));
                    return;
                }
            }
            int demoPlaceholder;
            int demoOut;
            EncodeWithBase(46001, defaultBase, out demoPlaceholder);
            TryDecodePlaceholder(demoPlaceholder, out demoOut);
            int demoSecond;
            int demoOut2;
            EncodeWithBase(46198, defaultBase, out demoSecond);
            TryDecodePlaceholder(demoSecond, out demoOut2);
            Plugin.Log.LogInfo(string.Format(
                "{0} 编解码 round-trip 自测通过（基址示例 {1}）：46001→{2}→{3}、46198→{4}→{5}；样本 {6} 个覆盖 46000–46999。",
                Tag, defaultBase, demoPlaceholder, demoOut, demoSecond, demoOut2, samples.Length));
        }

        // ---------------------------------------------------------------- 基址校验

        private static bool EnsureValidated(string reason)
        {
            if (_validated && !_validatedWithoutLdb)
            {
                return true;
            }
            if (LDB.recipes == null)
            {
                // LDB 未就绪：先用默认基址保证「写盘能编码」，等下次（loadingFinished / 首次写盘）再真正校验。
                if (_base <= 0)
                {
                    _base = CandidateBases[0];
                }
                if (!_validatedWithoutLdb)
                {
                    _validatedWithoutLdb = true;
                    Plugin.Log.LogWarning(string.Format(
                        "{0} LDB.recipes 尚未就绪（{1}），暂用基址 {2}，稍后重新校验。", Tag, reason, _base));
                }
                return false;
            }

            List<int> occupied = new List<int>();
            int chosen = 0;
            for (int i = 0; i < CandidateBases.Length; i++)
            {
                int candidate = CandidateBases[i];
                if (IsPlaceholderRangeFree(candidate))
                {
                    chosen = candidate;
                    break;
                }
                occupied.Add(candidate);
            }
            if (chosen == 0)
            {
                chosen = CandidateBases[0];
                if (!_warnedNoFreeBase)
                {
                    _warnedNoFreeBase = true;
                    Plugin.Log.LogError(string.Format(
                        "{0} 所有候选基址（20000–31999）都被 LDB 配方占用，回退基址 {1}；" +
                        "占位符可能与其它 MOD 冲突，请上报（解码仍会按真实配方是否存在来判断）。",
                        Tag, chosen));
                }
            }

            int previous = _base;
            _base = chosen;
            _validated = true;
            _validatedWithoutLdb = false;

            if (occupied.Count == 0)
            {
                Plugin.Log.LogInfo(string.Format(
                    "{0} 占位符基址校验通过：{1} 空闲（占位符 {1}–{2}，映射配方 {3}–{4}）。来源：{5}",
                    Tag, chosen, chosen + PlaceholderSpan - 1, ModRecipeIdMin, ModRecipeIdMax, reason));
            }
            else
            {
                Plugin.Log.LogWarning(string.Format(
                    "{0} 占位符基址顺延：{1} 已被 LDB 配方占用，改用 {2}（占位符 {2}–{3}）。来源：{4}",
                    Tag, Join(occupied), chosen, chosen + PlaceholderSpan - 1, reason));
            }
            if (previous > 0 && previous != chosen)
            {
                Plugin.Log.LogWarning(string.Format(
                    "{0} 基址从 {1} 变为 {2}：本次会话新写盘用新基址；旧存档/旧蓝图仍按候选区间解码，可正常读回。",
                    Tag, previous, chosen));
            }
            return true;
        }

        private static bool IsPlaceholderRangeFree(int baseId)
        {
            for (int i = 0; i < PlaceholderSpan; i++)
            {
                if (LDB.recipes.Select(baseId + i) != null)
                {
                    return false;
                }
            }
            return true;
        }

        private static void LogStartupOnce(bool validated)
        {
            if (_loggedStartup)
            {
                return;
            }
            _loggedStartup = true;
            Plugin.Log.LogInfo(string.Format(
                "{0} 启动检查完成：基址={1}（{2}）；校验={3}；挂载点={4}/4；配方区间 {5}–{6}。",
                Tag,
                _base,
                _base + PlaceholderSpan - 1,
                validated ? "通过（整段 1000 个 ID 在 LDB 中为空）" : "未完成（LDB 未就绪，首次写盘时重试）",
                _mountPointCount,
                ModRecipeIdMin,
                ModRecipeIdMax));
        }

        // ---------------------------------------------------------------- 通用工具

        private static bool TryGetExecuteData(int recipeId, out RecipeExecuteData data)
        {
            data = null;
            try
            {
                if (LDB.recipes == null || LDB.recipes.Select(recipeId) == null)
                {
                    return false;
                }
                Dictionary<int, RecipeExecuteData> table = RecipeProto.recipeExecuteData;
                if (table == null)
                {
                    return false;
                }
                return table.TryGetValue(recipeId, out data) && data != null;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsRealRecipe(int recipeId)
        {
            try
            {
                return recipeId > 0 && LDB.recipes != null && LDB.recipes.Select(recipeId) != null;
            }
            catch
            {
                return false;
            }
        }

        private static void WarnMissingRecipeOnce(int realId, string where)
        {
            if (_warnedMissingRecipe)
            {
                return;
            }
            _warnedMissingRecipe = true;
            Plugin.Log.LogWarning(string.Format(
                "{0} {1}发现占位符解出的配方 {2} 在 LDB 里不存在（MOD 被卸载或数据回退？），" +
                "该配方按「无配方」处理（不崩、不坏档；重装 MOD 后重新可解）。",
                Tag, where, realId));
        }

        private static string Join(List<int> values)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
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

        // ---------------------------------------------------------------- 装配器（struct）

        /// <summary>
        /// Export 前缀：46xxx → 占位符（让原方法走 recipeId&gt;0 分支，完整写详情块）。
        /// 先做自愈：若上一次写在异常路径上没恢复，这里把占位符解回真实 ID（占位符区间在原版 LDB 里没有配方，
        /// 所以「解出来且原 ID 查不到配方」即可安全判定）。
        /// </summary>
        private static void AssemblerEncodeForExport(ref AssemblerComponent assembler)
        {
            try
            {
                // 先清掉上一次 Export 的残留交换状态（原方法抛异常时 Postfix 不会执行）。
                // 只清状态、不碰当前组件：否则会把当前机器的 recipeId 误改回上一台机器的 ID。
                if (_assemblerSwapActive)
                {
                    _assemblerSwapActive = false;
                    _assemblerSwapRealId = 0;
                    Plugin.Log.LogWarning(Tag + " 检测到上一次装配器 Export 未恢复（原方法异常？），已清理交换状态；" +
                        "上一台机器会在下次写盘/读档时自愈。");
                }

                AssemblerSelfHeal(ref assembler);

                int realId = assembler.recipeId;
                int placeholder;
                if (!TryEncode(realId, out placeholder))
                {
                    return;
                }
                _assemblerSwapRealId = realId;
                _assemblerSwapActive = true;
                assembler.recipeId = placeholder;
            }
            catch (Exception e)
            {
                // 失败就保证内存里是真实 ID，宁可不编码也不留占位符。
                if (_assemblerSwapActive)
                {
                    try
                    {
                        assembler.recipeId = _assemblerSwapRealId;
                    }
                    catch
                    {
                    }
                    _assemblerSwapActive = false;
                    _assemblerSwapRealId = 0;
                }
                Plugin.Log.LogError(Tag + " 装配器 Export 前缀失败（已隔离，保持原版行为）：" + e);
            }
        }

        /// <summary>Export 后置：恢复真实 ID（无论原方法是否写过什么）。</summary>
        private static void AssemblerRestoreAfterExport(ref AssemblerComponent assembler)
        {
            try
            {
                if (!_assemblerSwapActive)
                {
                    return;
                }
                int realId = _assemblerSwapRealId;
                _assemblerSwapActive = false;
                _assemblerSwapRealId = 0;
                if (assembler.recipeId != realId)
                {
                    assembler.recipeId = realId;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 装配器 Export 后置恢复失败（已隔离）：" + e);
            }
        }

        /// <summary>Import 后置：占位符解回真实 ID，并补 recipeExecuteData / 对齐缓冲数组（不清缓冲）。</summary>
        private static void AssemblerDecodeAfterImport(ref AssemblerComponent assembler)
        {
            try
            {
                int stored = assembler.recipeId;
                if (stored == 0)
                {
                    return;
                }
                if (stored < 0 && !_warnedNegativeRecipeId)
                {
                    _warnedNegativeRecipeId = true;
                    Plugin.Log.LogWarning(string.Format(
                        "{0} 存档里出现负的 recipeId={1}（本补丁安装前的旧档，46xxx 被 short 截断）。" +
                        "该存档的字节流已错位，无法在本层修复，只能回退旧档；本补丁对之后的新存档有效。",
                        Tag, stored));
                    return;
                }

                int realId;
                if (!TryDecodePlaceholder(stored, out realId))
                {
                    return;
                }
                if (IsRealRecipe(stored))
                {
                    // 占位符区间恰好被真实配方占用：原版已经按该配方装好，不能覆盖。
                    return;
                }

                RecipeExecuteData data;
                if (!TryGetExecuteData(realId, out data))
                {
                    WarnMissingRecipeOnce(realId, "装配器读档时");
                    assembler.recipeId = 0;
                    assembler.recipeType = ERecipeType.None;
                    assembler.recipeExecuteData = null;
                    assembler.served = null;
                    assembler.incServed = null;
                    assembler.needs = null;
                    assembler.produced = null;
                    return;
                }

                assembler.recipeId = realId;
                assembler.recipeExecuteData = data;
                AlignAssemblerBuffers(ref assembler, data);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 装配器 Import 后置解码失败（已隔离）：" + e);
            }
        }

        /// <summary>按真实配方对齐缓冲数组长度（Array.Resize 会保留已读出的前 N 个值）。</summary>
        private static void AlignAssemblerBuffers(ref AssemblerComponent assembler, RecipeExecuteData data)
        {
            try
            {
                int requireLength = data.requires == null ? 0 : data.requires.Length;
                int productLength = data.productCounts == null ? 0 : data.productCounts.Length;

                if (requireLength > 0)
                {
                    if (assembler.served == null || assembler.served.Length != requireLength)
                    {
                        Array.Resize(ref assembler.served, requireLength);
                    }
                    if (assembler.incServed == null || assembler.incServed.Length != requireLength)
                    {
                        Array.Resize(ref assembler.incServed, requireLength);
                    }
                }
                if (productLength > 0)
                {
                    if (assembler.produced == null || assembler.produced.Length != productLength)
                    {
                        Array.Resize(ref assembler.produced, productLength);
                    }
                }
                // SetRecipe 里 needs 固定 new int[6]；这里只补足长度，不覆盖原版已算好的值。
                if (assembler.needs == null || assembler.needs.Length < 6)
                {
                    Array.Resize(ref assembler.needs, 6);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 对齐装配器缓冲数组失败（已隔离）：" + e);
            }
        }

        /// <summary>自愈：若内存里的 recipeId 是占位符（上次 Export 异常未恢复），解码回真实 ID。</summary>
        private static void AssemblerSelfHeal(ref AssemblerComponent assembler)
        {
            int stored = assembler.recipeId;
            if (stored <= 0)
            {
                return;
            }
            int realId;
            if (!TryDecodePlaceholder(stored, out realId))
            {
                return;
            }
            if (IsRealRecipe(stored))
            {
                return;
            }
            RecipeExecuteData data;
            if (!TryGetExecuteData(realId, out data))
            {
                WarnMissingRecipeOnce(realId, "装配器自愈时");
                return;
            }
            assembler.recipeId = realId;
            assembler.recipeExecuteData = data;
            AlignAssemblerBuffers(ref assembler, data);
            Plugin.Log.LogWarning(string.Format(
                "{0} 自愈：装配器 entity={1} 的 recipeId 占位符 {2} → 真实配方 {3}（上次写盘异常未恢复）。",
                Tag, assembler.entityId, stored, realId));
        }

        // ---------------------------------------------------------------- 蓝图（class）

        private static void BlueprintEncodeForExport(BlueprintBuilding building)
        {
            try
            {
                if (building == null)
                {
                    return;
                }
                // 先清掉上一次蓝图 Export 的残留交换状态（原方法抛异常时 Postfix 不会执行），避免误改当前建筑。
                if (_blueprintSwapActive)
                {
                    _blueprintSwapActive = false;
                    _blueprintSwapRealId = 0;
                    Plugin.Log.LogWarning(Tag + " 检测到上一次蓝图 Export 未恢复（原方法异常？），已清理交换状态。");
                }
                BlueprintSelfHeal(building);

                int realId = building.recipeId;
                int placeholder;
                if (!TryEncode(realId, out placeholder))
                {
                    return;
                }
                _blueprintSwapRealId = realId;
                _blueprintSwapActive = true;
                building.recipeId = placeholder;
            }
            catch (Exception e)
            {
                if (_blueprintSwapActive)
                {
                    try
                    {
                        building.recipeId = _blueprintSwapRealId;
                    }
                    catch
                    {
                    }
                    _blueprintSwapActive = false;
                    _blueprintSwapRealId = 0;
                }
                Plugin.Log.LogError(Tag + " 蓝图 Export 前缀失败（已隔离，保持原版行为）：" + e);
            }
        }

        private static void BlueprintRestoreAfterExport(BlueprintBuilding building)
        {
            try
            {
                if (!_blueprintSwapActive)
                {
                    return;
                }
                int realId = _blueprintSwapRealId;
                _blueprintSwapActive = false;
                _blueprintSwapRealId = 0;
                if (building != null && building.recipeId != realId)
                {
                    building.recipeId = realId;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 蓝图 Export 后置恢复失败（已隔离）：" + e);
            }
        }

        private static void BlueprintDecodeAfterImport(BlueprintBuilding building)
        {
            try
            {
                if (building == null)
                {
                    return;
                }
                int stored = building.recipeId;
                if (stored == 0)
                {
                    return;
                }
                if (stored < 0)
                {
                    // 旧蓝图（本补丁前导出）：46xxx 被截断成负数，真实 ID 已不可恢复。
                    if (!_warnedNegativeRecipeId)
                    {
                        _warnedNegativeRecipeId = true;
                        Plugin.Log.LogWarning(string.Format(
                            "{0} 蓝图里出现负的 recipeId={1}（本补丁安装前导出的蓝图，46xxx 被 short 截断），" +
                            "该蓝图配方已丢失、无法恢复；请重新导出蓝图。", Tag, stored));
                    }
                    building.recipeId = 0;
                    return;
                }

                int realId;
                if (!TryDecodePlaceholder(stored, out realId))
                {
                    return;
                }
                if (IsRealRecipe(stored))
                {
                    return;
                }
                if (!IsRealRecipe(realId))
                {
                    WarnMissingRecipeOnce(realId, "蓝图导入时");
                    building.recipeId = 0;
                    return;
                }
                building.recipeId = realId;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 蓝图 Import 后置解码失败（已隔离）：" + e);
            }
        }

        private static void BlueprintSelfHeal(BlueprintBuilding building)
        {
            try
            {
                int stored = building.recipeId;
                if (stored <= 0)
                {
                    return;
                }
                int realId;
                if (!TryDecodePlaceholder(stored, out realId))
                {
                    return;
                }
                if (IsRealRecipe(stored) || !IsRealRecipe(realId))
                {
                    return;
                }
                building.recipeId = realId;
            }
            catch
            {
                // 自愈失败不影响导出（占位符照样能写盘、能解码）。
            }
        }

        // ---------------------------------------------------------------- Harmony 补丁

        /// <summary>
        /// 装配器存档：Export 前缀把 46xxx 换成占位符，后置恢复。
        /// Prefix 按优先级**从高到低**执行 ⇒ `Priority.Last`（最低值）表示「最后执行的前缀」（紧贴原方法写入）；
        /// Postfix 按优先级**从低到高**执行 ⇒ `Priority.Last` 表示「最先执行的后缀」（写完立刻恢复真实 ID）。
        /// 这样其它 MOD 的 Export 前缀/后缀看到的始终是真实 ID。
        /// </summary>
        [HarmonyPatch(typeof(AssemblerComponent), "Export", new Type[] { typeof(BinaryWriter) })]
        internal static class AssemblerExportPatch
        {
            [HarmonyPrefix]
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(ref AssemblerComponent __instance)
            {
                try
                {
                    AssemblerEncodeForExport(ref __instance);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(Tag + " AssemblerComponent.Export 前缀异常（已隔离）：" + e);
                }
            }

            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(ref AssemblerComponent __instance)
            {
                try
                {
                    AssemblerRestoreAfterExport(ref __instance);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(Tag + " AssemblerComponent.Export 后置异常（已隔离）：" + e);
                }
            }
        }

        /// <summary>
        /// 装配器读档：Import 后置把占位符解回真实 ID 并补 recipeExecuteData。
        ///
        /// 优先级说明（重要，2026-11-10 实测修正）：HarmonyX 的 Postfix 按优先级数值**升序**执行
        /// （LDBTool 的 600 先于 Priority.Last=800），所以必须用 `Priority.First`(=0) 才能排在 600 之前解码。
        /// 若排在 600 之后，ValidateAndFixRecipeData 会先把「recipeId>0 且 recipeExecuteData==null」的组件清空。
        /// 我们解码 + 补齐 recipeExecuteData / 数组对齐之后，它的长度校验也会顺带通过。
        /// </summary>
        [HarmonyPatch(typeof(AssemblerComponent), "Import", new Type[] { typeof(BinaryReader) })]
        internal static class AssemblerImportPatch
        {
            [HarmonyPostfix]
            [HarmonyPriority(Priority.First)]
            private static void Postfix(ref AssemblerComponent __instance)
            {
                try
                {
                    AssemblerDecodeAfterImport(ref __instance);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(Tag + " AssemblerComponent.Import 后置异常（已隔离）：" + e);
                }
            }
        }

        /// <summary>蓝图：Export 前缀把 46xxx 换成占位符，后置恢复（优先级策略同装配器 Export）。</summary>
        [HarmonyPatch(typeof(BlueprintBuilding), "Export", new Type[] { typeof(BinaryWriter) })]
        internal static class BlueprintExportPatch
        {
            [HarmonyPrefix]
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(BlueprintBuilding __instance)
            {
                try
                {
                    BlueprintEncodeForExport(__instance);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(Tag + " BlueprintBuilding.Export 前缀异常（已隔离）：" + e);
                }
            }

            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(BlueprintBuilding __instance)
            {
                try
                {
                    BlueprintRestoreAfterExport(__instance);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(Tag + " BlueprintBuilding.Export 后置异常（已隔离）：" + e);
                }
            }
        }

        /// <summary>蓝图导入：Import 后置把占位符解回真实 ID（`Priority.First` ⇒ 数值最小，最先执行的后缀，尽早解码）。</summary>
        [HarmonyPatch(typeof(BlueprintBuilding), "Import", new Type[] { typeof(BinaryReader) })]
        internal static class BlueprintImportPatch
        {
            [HarmonyPostfix]
            [HarmonyPriority(Priority.First)]
            private static void Postfix(BlueprintBuilding __instance)
            {
                try
                {
                    BlueprintDecodeAfterImport(__instance);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(Tag + " BlueprintBuilding.Import 后置异常（已隔离）：" + e);
                }
            }
        }
    }
}
