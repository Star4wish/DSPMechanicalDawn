using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.PowerPlants
{
    /// <summary>
    /// 2711 黎明之光建造限制：只能在南北极点格点上建、**每个极点最多 1 座（全星球最多 2 座）**。
    ///
    /// 〔0.8.0 恢复设计 §11.5〕
    /// - 唯一性口径从 0.6.0 的「每星球 1 座」恢复为「南北极各至多 1 座、全星球至多 2 座」；
    /// - 极点位置在**预览阶段**就由 PoleSnapPatch 吸附（点下鼠标前预览已显示在极点），本文件负责
    ///   「不在极点 → 拒绝」「该极点已有 1 座 → 拒绝」两类拦截与文案；
    /// - 2710 黎明引擎自 0.6.0 起**没有任何位置/数量限制**，本文件不处理 2710。
    ///
    /// 设计要求的全部拦截点（基类 BuildTool 没有该虚方法，各子类各自实现，所以必须逐个 patch）：
    ///   1. BuildTool_Click.CheckBuildConditions            —— 手持建筑放置 / 系列放置
    ///   2. BuildTool_Path.CheckBuildConditions             —— 传送带
    ///   3. BuildTool_Inserter.CheckBuildConditions         —— 分拣器
    ///   4. BuildTool_Addon.CheckBuildConditions            —— 附加件
    ///   5. BuildTool_BlueprintPaste.CheckBuildConditions   —— 蓝图粘贴（返回值 gate CreatePrebuilds）
    ///   6. BuildTool_BlueprintPaste.CheckBuildConditionsPrestage —— 蓝图预检（给文案 + 日志，不静默）
    ///
    /// 返回 false 时上层不会 CreatePrebuilds，因此不消耗物品、不需要回滚逻辑。
    ///
    /// 文案两条通路都要覆盖（都只对 2711 生效，不动原版「采集器只能在赤道上搭建」）：
    ///   - BuildPreview.conditionText 属性 getter：逐预览精确（手持放置的提示、预览图标）。
    ///   - BuildPreview.GetConditionText 静态方法：蓝图粘贴提示面板 / 蓝图检查器按 EBuildCondition 取文案，
    ///     只拿到枚举、拿不到预览对象，所以必须单独覆盖（用帧级标记区分，见 PoleRules.TryGetStaticText）。
    ///
    /// 安全降级：每个挂载点单独 try/catch，方法/字段找不到只 LogWarning 跳过，不阻断其它特性。
    /// 本文件不碰 power/fuel 逻辑（那部分在 PowerPlantsFeature / EngineFuelTierPatch）。
    /// </summary>
    internal static class PoleBuildGuardPatch
    {
        internal static bool Enabled;

        /// <summary>|dir.y| 阈值，默认 cos(2°) ≈ 0.9993908（配置 PowerPlants.PoleMaxLatitudeDeg）。</summary>
        internal static float CosThreshold = 0.9993908f;

        /// <summary>阈值角度（度），仅用于日志。</summary>
        internal static float MaxLatitudeDeg = 2.0f;

        /// <summary>非极点拒绝文案（按当前语言动态生成）。</summary>
        internal static string TextNotPole =>
            UiText.T("黎明之光只能建造在南北极点格点上",
                "Dawnlight can only be built on the North/South Pole lattice points");

        /// <summary>该极点已有 2711 的拒绝文案（0.8.0：南北极各限 1 座、全星球最多 2 座；按当前语言动态生成）。</summary>
        internal static string TextPoleTaken =>
            UiText.T("该极点已建有黎明之光（南北极各限 1 座，全星球最多 2 座）",
                "This pole already has a Dawnlight (max 1 per pole, 2 per planet)");

        internal static void Apply(Harmony harmony)
        {
            Enabled = PowerPlantsFeature.PoleBuildGuard;

            try
            {
                float deg = Plugin.Instance.Config.Bind("Features", "PowerPlants.PoleMaxLatitudeDeg", 2.0f,
                    "2711 离极点的最大纬度偏差（度）。默认 2°，对应 |dir.y| >= 0.99939。\n"
                    + "Maximum latitude offset from the pole for the 2711, in degrees. Default 2° (|dir.y| >= 0.99939).").Value;
                if (deg < 0.1f) deg = 0.1f;
                if (deg > 30f) deg = 30f;
                MaxLatitudeDeg = deg;
                CosThreshold = Mathf.Cos(deg * Mathf.Deg2Rad);
                Plugin.Log.LogInfo(string.Format(
                    "[PowerPlants] 极点判定阈值 |dir.y| >= {0:F6}（{1:F2}°）", CosThreshold, deg));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[PowerPlants] 读取极点阈值配置失败，用默认 2°：" + ex);
                CosThreshold = 0.9993908f;
                MaxLatitudeDeg = 2.0f;
            }

            if (!Enabled)
            {
                Plugin.Log.LogInfo("[PowerPlants] PoleBuildGuard=false，跳过极点建造补丁。");
                return;
            }

            List<string> mounted = new List<string>();
            List<string> skipped = new List<string>();

            // 1) 手持建筑放置 / 系列放置（原有挂点，语义不变）
            TryMountPostfix(harmony, typeof(BuildTool_Click), "CheckBuildConditions",
                "BuildTool_Click.CheckBuildConditions",
                typeof(BatchGuardPostfix), "Postfix", mounted, skipped);

            // 2) 传送带：设计 §11.5.3 要求逐个 patch（不能因为「放不了 2711」就不挂，否则版本变化后会漏）
            TryMountPostfix(harmony, typeof(BuildTool_Path), "CheckBuildConditions",
                "BuildTool_Path.CheckBuildConditions",
                typeof(BatchGuardPostfix), "Postfix", mounted, skipped);

            // 3) 分拣器
            TryMountPostfix(harmony, typeof(BuildTool_Inserter), "CheckBuildConditions",
                "BuildTool_Inserter.CheckBuildConditions",
                typeof(BatchGuardPostfix), "Postfix", mounted, skipped);

            // 4) 附加件
            TryMountPostfix(harmony, typeof(BuildTool_Addon), "CheckBuildConditions",
                "BuildTool_Addon.CheckBuildConditions",
                typeof(BatchGuardPostfix), "Postfix", mounted, skipped);

            // 5) 蓝图粘贴（原有挂点，语义不变；额外把拒绝原因写进粘贴提示面板，不再静默）
            TryMountPostfix(harmony, typeof(BuildTool_BlueprintPaste), "CheckBuildConditions",
                "BuildTool_BlueprintPaste.CheckBuildConditions",
                typeof(BlueprintPasteGuardPostfix), "Postfix", mounted, skipped);

            // 6) 蓝图预检（新增：stage 0 就拦，并给条件文案 + 日志）
            TryMountPostfix(harmony, typeof(BuildTool_BlueprintPaste), "CheckBuildConditionsPrestage",
                "BuildTool_BlueprintPaste.CheckBuildConditionsPrestage",
                typeof(BlueprintPrestageGuardPostfix), "Postfix", mounted, skipped);

            // 文案通路 1：逐预览 conditionText 属性（原有挂点，语义不变）
            try
            {
                MethodInfo textGetter = AccessTools.PropertyGetter(typeof(BuildPreview), "conditionText");
                MethodInfo host = AccessTools.Method(typeof(ConditionTextPostfix), "Postfix");
                if (textGetter == null || host == null)
                {
                    skipped.Add("BuildPreview.conditionText");
                    Plugin.Log.LogWarning("[PowerPlants] 极点文案点缺失，跳过：BuildPreview.conditionText");
                }
                else
                {
                    harmony.Patch(textGetter, null, new HarmonyMethod(host));
                    mounted.Add("BuildPreview.conditionText");
                }
            }
            catch (Exception ex)
            {
                skipped.Add("BuildPreview.conditionText");
                Plugin.Log.LogWarning("[PowerPlants] 极点文案点挂载失败，跳过：BuildPreview.conditionText → " + ex.Message);
            }

            // 文案通路 2：静态 BuildPreview.GetConditionText(EBuildCondition)（蓝图粘贴面板按枚举取文案）
            TryMountPrefix(harmony, typeof(BuildPreview), "GetConditionText",
                "BuildPreview.GetConditionText(EBuildCondition)",
                typeof(StaticConditionTextPrefix), "Prefix", mounted, skipped);

            Plugin.Log.LogInfo(string.Format(
                "[PowerPlants] 2711 极点建造拦截已挂载 {0} 个补丁点：{1}",
                mounted.Count, string.Join(" / ", mounted.ToArray())));
            if (skipped.Count > 0)
            {
                Plugin.Log.LogWarning(string.Format(
                    "[PowerPlants] 2711 极点建造拦截有 {0} 个点跳过：{1}（其余点仍生效，最坏结果只是该路径不做极点限制）。",
                    skipped.Count, string.Join(" / ", skipped.ToArray())));
            }
        }

        // —— 挂载辅助：单个点失败只记 warning，不抛、不影响其它点 ——

        private static bool TryMountPostfix(Harmony harmony, Type toolType, string methodName, string label,
            Type hostType, string hostMethod, List<string> mounted, List<string> skipped)
        {
            return TryMount(harmony, toolType, methodName, label, hostType, hostMethod, false, mounted, skipped);
        }

        private static bool TryMountPrefix(Harmony harmony, Type toolType, string methodName, string label,
            Type hostType, string hostMethod, List<string> mounted, List<string> skipped)
        {
            return TryMount(harmony, toolType, methodName, label, hostType, hostMethod, true, mounted, skipped);
        }

        private static bool TryMount(Harmony harmony, Type toolType, string methodName, string label,
            Type hostType, string hostMethod, bool asPrefix, List<string> mounted, List<string> skipped)
        {
            try
            {
                MethodInfo target = (toolType == null || string.IsNullOrEmpty(methodName))
                    ? null : AccessTools.Method(toolType, methodName);
                MethodInfo host = hostType == null ? null : AccessTools.Method(hostType, hostMethod);
                if (target == null || host == null)
                {
                    skipped.Add(label);
                    Plugin.Log.LogWarning(string.Format(
                        "[PowerPlants] 极点补丁目标缺失，跳过：{0}（target={1} host={2}）。游戏版本可能变了。",
                        label, target != null, host != null));
                    return false;
                }

                HarmonyMethod hm = new HarmonyMethod(host);
                harmony.Patch(target, asPrefix ? hm : null, asPrefix ? null : hm);
                mounted.Add(label);
                return true;
            }
            catch (Exception ex)
            {
                skipped.Add(label);
                Plugin.Log.LogWarning("[PowerPlants] 极点补丁挂载失败，跳过：" + label + " → " + ex.Message);
                return false;
            }
        }

        // ================= 补丁宿主 =================
        // 不加 [HarmonyPatch] 特性：由 Apply() 显式安装，避免被 Plugin.cs 的 PatchAll(Assembly) 重复打一次。

        /// <summary>Click / Path / Inserter / Addon 共用：都走基类 List&lt;BuildPreview&gt; buildPreviews。</summary>
        private static class BatchGuardPostfix
        {
            private static void Postfix(object __instance, ref bool __result)
            {
                try
                {
                    if (!Enabled) return;
                    BuildTool tool = __instance as BuildTool;
                    if (tool == null) return;
                    if (PoleRules.EvaluateBatch(tool.buildPreviews, tool.factory, PoleRules.ContextOf(tool), null))
                    {
                        __result = false;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] 极点建造后处理异常（批次工具）：" + ex);
                }
            }
        }

        private static class BlueprintPasteGuardPostfix
        {
            private static void Postfix(object __instance, ref bool __result)
            {
                try
                {
                    if (!Enabled) return;
                    BuildTool_BlueprintPaste tool = __instance as BuildTool_BlueprintPaste;
                    if (tool == null) return;
                    // pasteReporter 传 tool：命中时把 EBuildCondition 塞进粘贴提示面板的 _tmp_error_types，
                    // 面板才会显示中文文案（原版只在它自己的循环里 AddErrorMessage，后置补丁必须自己补）。
                    if (PoleRules.EvaluateBatch(tool.bpPool, tool.bpCursor, tool.factory, "蓝图粘贴", tool))
                    {
                        __result = false;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] 极点建造后处理异常（蓝图粘贴）：" + ex);
                }
            }
        }

        private static class BlueprintPrestageGuardPostfix
        {
            private static void Postfix(object __instance, ref bool __result)
            {
                try
                {
                    if (!Enabled) return;
                    BuildTool_BlueprintPaste tool = __instance as BuildTool_BlueprintPaste;
                    if (tool == null) return;
                    if (PoleRules.EvaluatePrestage(tool))
                    {
                        __result = false;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] 极点建造后处理异常（蓝图预检）：" + ex);
                }
            }
        }

        private static class ConditionTextPostfix
        {
            private static void Postfix(BuildPreview __instance, ref string __result)
            {
                try
                {
                    if (!Enabled || __instance == null || !PoleRules.IsOurLight(__instance)) return;
                    switch (__instance.condition)
                    {
                        case EBuildCondition.BuildInEquator:
                            __result = TextNotPole;
                            PoleRules.MarkStaticText(EBuildCondition.BuildInEquator);
                            break;
                        case EBuildCondition.ExceededMaximum:
                            __result = TextPoleTaken;
                            PoleRules.MarkStaticText(EBuildCondition.ExceededMaximum);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] conditionText 后处理异常：" + ex);
                }
            }
        }

        /// <summary>
        /// 静态 BuildPreview.GetConditionText(EBuildCondition) 的前缀：
        /// 原版把 BuildInEquator 硬编码成「采集器只能在赤道上搭建」、ExceededMaximum 是「超过建筑数量最大上限」，
        /// 都不能用于 2711。只在「刚刚确实拦下了一座 2711」的帧级窗口内覆盖，其它时候原样返回。
        /// </summary>
        private static class StaticConditionTextPrefix
        {
            private static bool Prefix(EBuildCondition __0, ref string __result)
            {
                try
                {
                    if (!Enabled) return true;
                    string text;
                    if (!PoleRules.TryGetStaticText(__0, out text)) return true;
                    __result = text;
                    return false;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("[PowerPlants] GetConditionText 前缀异常（回退原版文案）：" + ex);
                    return true;
                }
            }
        }
    }

    /// <summary>极点判定与批量预检（只读 entityPool/prebuildPool 与预览，不改发电机/燃料状态）。</summary>
    internal static class PoleRules
    {
        /// <summary>同一条日志的最小间隔（秒），避免每帧刷屏。</summary>
        private const float LogIntervalSeconds = 3f;

        private static readonly Dictionary<string, float> _lastLogTime = new Dictionary<string, float>();

        // 哨兵值必须与 Time.frameCount 相减不溢出（用 int.MinValue 会回绕成负数，导致「从未拦截」也判成命中）。
        private const int NeverMarkedFrame = -100000;
        private static int _notPoleTextFrame = NeverMarkedFrame;
        private static int _poleTakenTextFrame = NeverMarkedFrame;

        // ---------- 日志（限频） ----------

        internal static void LogThrottled(string key, string message, bool warning)
        {
            try
            {
                float now = Time.realtimeSinceStartup;
                float last;
                if (_lastLogTime.TryGetValue(key, out last) && now - last < LogIntervalSeconds)
                {
                    return;
                }
                _lastLogTime[key] = now;
                if (warning)
                {
                    Plugin.Log.LogWarning(message);
                }
                else
                {
                    Plugin.Log.LogInfo(message);
                }
            }
            catch (Exception)
            {
                // 日志本身不能影响建造流程
            }
        }

        // ---------- 静态文案的帧级窗口 ----------

        internal static void MarkStaticText(EBuildCondition condition)
        {
            try
            {
                int frame = Time.frameCount;
                if (condition == EBuildCondition.BuildInEquator)
                {
                    _notPoleTextFrame = frame;
                }
                else if (condition == EBuildCondition.ExceededMaximum)
                {
                    _poleTakenTextFrame = frame;
                }
            }
            catch (Exception)
            {
            }
        }

        /// <summary>只有「本帧或上一帧刚刚拦下 2711」时才返回 true，避免把原版采集器的赤道文案改错。</summary>
        internal static bool TryGetStaticText(EBuildCondition condition, out string text)
        {
            text = null;
            int frame = Time.frameCount;
            if (condition == EBuildCondition.BuildInEquator && IsRecentFrame(frame, _notPoleTextFrame))
            {
                text = PoleBuildGuardPatch.TextNotPole;
                return true;
            }
            if (condition == EBuildCondition.ExceededMaximum && IsRecentFrame(frame, _poleTakenTextFrame))
            {
                text = PoleBuildGuardPatch.TextPoleTaken;
                return true;
            }
            return false;
        }

        private static bool IsRecentFrame(int frame, int markedFrame)
        {
            int diff = frame - markedFrame;
            return diff >= 0 && diff <= 1;
        }

        // ---------- 基础判定 ----------

        /// <summary>按工具类型给出日志里的中文场景名。</summary>
        internal static string ContextOf(BuildTool tool)
        {
            if (tool == null)
            {
                return "未知工具";
            }
            if (tool is BuildTool_Click) return "手持放置";
            if (tool is BuildTool_BlueprintPaste) return "蓝图粘贴";
            if (tool is BuildTool_Path) return "传送带";
            if (tool is BuildTool_Inserter) return "分拣器";
            if (tool is BuildTool_Addon) return "附加件";
            return tool.GetType().Name;
        }

        internal static bool IsOurLight(BuildPreview bp)
        {
            if (bp == null)
            {
                return false;
            }
            if (bp.desc != null && bp.desc.modelIndex == PowerPlantIds.ResolveLightModelId())
            {
                return true;
            }
            return bp.item != null && bp.item.ID == PowerPlantIds.ItemLight;
        }

        /// <summary>1 = 北极，-1 = 南极，0 = 不在极点格点。</summary>
        internal static int PoleOf(Vector3 lpos)
        {
            float m = lpos.magnitude;
            if (m < 1e-3f)
            {
                return 0;
            }
            float y = lpos.y / m;
            if (y >= PoleBuildGuardPatch.CosThreshold)
            {
                return 1;
            }
            if (y <= -PoleBuildGuardPatch.CosThreshold)
            {
                return -1;
            }
            return 0;
        }

        private static float DirY(Vector3 lpos)
        {
            float m = lpos.magnitude;
            if (m < 1e-3f)
            {
                return 0f;
            }
            return lpos.y / m;
        }

        /// <summary>
        /// 唯一性（0.8.0：**南北极各 1 座、全星球 ≤2**）：扫描 entityPool（已建成）与 prebuildPool（正在建造/刚下单）。
        /// 只扫 entityPool 会被「同帧连点两次、第一座还在预建造池」绕过，所以两个池都要算。
        /// 按极点分别计数：北极（dir.y ≥ 阈值）与南极（dir.y ≤ −阈值）。
        /// </summary>
        internal static void CountExistingByPole(PlanetFactory factory, out int north, out int south)
        {
            north = 0;
            south = 0;
            if (factory == null)
            {
                return;
            }

            EntityData[] entities = factory.entityPool;
            if (entities != null)
            {
                int cursor = factory.entityCursor;
                if (cursor > entities.Length) cursor = entities.Length;
                for (int i = 1; i < cursor; i++)
                {
                    if (entities[i].id != i)
                    {
                        continue;
                    }
                    if (!IsOurLightId(entities[i].protoId, entities[i].modelIndex))
                    {
                        continue;
                    }
                    CountPole(entities[i].pos, ref north, ref south);
                }
            }

            PrebuildData[] prebuilds = factory.prebuildPool;
            if (prebuilds != null)
            {
                int cursor = factory.prebuildCursor;
                if (cursor > prebuilds.Length) cursor = prebuilds.Length;
                for (int i = 1; i < cursor; i++)
                {
                    if (prebuilds[i].id != i)
                    {
                        continue;
                    }
                    if (!IsOurLightId(prebuilds[i].protoId, prebuilds[i].modelIndex))
                    {
                        continue;
                    }
                    CountPole(prebuilds[i].pos, ref north, ref south);
                }
            }
        }

        private static void CountPole(Vector3 pos, ref int north, ref int south)
        {
            int pole = PoleOf(pos);
            if (pole > 0)
            {
                north++;
            }
            else if (pole < 0)
            {
                south++;
            }
        }

        private static bool IsOurLightId(int protoId, int modelIndex)
        {
            // 0.6.0：模型 2710↔2711 互换由 data 侧完成，这里用「运行期解析的 2711 模型」而不是硬编码 707。
            return protoId == PowerPlantIds.ItemLight || modelIndex == PowerPlantIds.ResolveLightModelId();
        }

        // ---------- 批量判定（Click / Path / Inserter / Addon / BlueprintPaste.CheckBuildConditions） ----------

        internal static bool EvaluateBatch(List<BuildPreview> previews, PlanetFactory factory, string context,
            BuildTool_BlueprintPaste pasteReporter)
        {
            if (previews == null || previews.Count == 0)
            {
                return false;
            }
            return EvaluateBatch(previews, previews.Count, factory, context, pasteReporter);
        }

        internal static bool EvaluateBatch(BuildPreview[] pool, int count, PlanetFactory factory, string context,
            BuildTool_BlueprintPaste pasteReporter)
        {
            if (pool == null || count <= 0)
            {
                return false;
            }
            if (count > pool.Length)
            {
                count = pool.Length;
            }
            return EvaluateBatch((IList<BuildPreview>)pool, count, factory, context, pasteReporter);
        }

        private static bool EvaluateBatch(IList<BuildPreview> previews, int count, PlanetFactory factory,
            string context, BuildTool_BlueprintPaste pasteReporter)
        {
            // 先便宜地判断这批预览里到底有没有 2711（condition 仍为 Ok 的才算）；没有就完全不动，
            // 避免每帧扫实体池（传送带/分拣器工具绝大多数情况下都在这里直接返回）。
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                BuildPreview p = previews[i];
                if (p != null && p.condition == EBuildCondition.Ok && IsOurLight(p))
                {
                    any = true;
                    break;
                }
            }
            if (!any)
            {
                return false;
            }

            int existNorth, existSouth;
            CountExistingByPole(factory, out existNorth, out existSouth);

            bool blocked = false;
            bool notPole = false;
            bool poleTaken = false;
            int batchNorth = 0;
            int batchSouth = 0;
            float worstDirY = 1f;

            for (int i = 0; i < count; i++)
            {
                BuildPreview bp = previews[i];
                if (bp == null || bp.condition != EBuildCondition.Ok || !IsOurLight(bp))
                {
                    continue;
                }

                int pole = PoleOf(bp.lpos);
                if (pole == 0)
                {
                    bp.condition = EBuildCondition.BuildInEquator;
                    notPole = true;
                    blocked = true;
                    float y = DirY(bp.lpos);
                    if (Mathf.Abs(y) < Mathf.Abs(worstDirY))
                    {
                        worstDirY = y;
                    }
                    continue;
                }

                // 0.8.0：南北极各 1 座、全星球 ≤2。按预览所在极点分别判定；
                // 已建成/预建造池 + 同一批预览都要计入。
                bool taken = pole > 0
                    ? (existNorth + batchNorth) >= 1
                    : (existSouth + batchSouth) >= 1;
                if (taken)
                {
                    bp.condition = EBuildCondition.ExceededMaximum;
                    poleTaken = true;
                    blocked = true;
                    continue;
                }
                if (pole > 0)
                {
                    batchNorth++;
                }
                else
                {
                    batchSouth++;
                }
            }

            if (!blocked)
            {
                return false;
            }

            if (notPole)
            {
                MarkStaticText(EBuildCondition.BuildInEquator);
                LogThrottled("pole:notpole:" + context, string.Format(
                    "[PowerPlants] 2711 建造拦截（{0}）：建造点不在极点，|dir.y|={1:F5} < 阈值 {2:F5}（{3:F2}° 极区）。",
                    context, Mathf.Abs(worstDirY), PoleBuildGuardPatch.CosThreshold,
                    PoleBuildGuardPatch.MaxLatitudeDeg), false);
            }
            if (poleTaken)
            {
                MarkStaticText(EBuildCondition.ExceededMaximum);
                LogThrottled("pole:taken:" + context, string.Format(
                    "[PowerPlants] 2711 建造拦截（{0}）：该极点已建有黎明之光（南北极各限 1 座，全星球最多 2 座）。", context), false);
            }
            if (pasteReporter != null)
            {
                AddPasteError(pasteReporter, EBuildCondition.BuildInEquator, notPole);
                AddPasteError(pasteReporter, EBuildCondition.ExceededMaximum, poleTaken);
            }
            return true;
        }

        // ---------- 蓝图预检（stage 0） ----------

        /// <summary>
        /// 蓝图复制粘贴的预检：设计要求「蓝图粘贴被拦」，且预检阶段不能静默。
        /// 主路径：stage 0 时 DeterminePreviewsPrestage 已经把预览写进 bpPool（lpos 精确），
        ///         直接复用同一套逐座判定；命中就把条件写进粘贴提示面板并打日志。
        /// 兜底：光标未落定/预览还没生成时，只做不需要坐标的确定性判定。
        /// </summary>
        internal static bool EvaluatePrestage(BuildTool_BlueprintPaste tool)
        {
            if (tool == null)
            {
                return false;
            }

            // 1) 有预览就用精确坐标判定（同时把文案塞进提示面板）
            try
            {
                if (EvaluateBatch(tool.bpPool, tool.bpCursor, tool.factory, "蓝图预检", tool))
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                // 精确路径异常时退回兜底判定，绝不让异常冒泡到建造流程
                LogThrottled("pole:prestage:preview-error",
                    "[PowerPlants] 蓝图预检逐座判定异常（退回蓝图级判定）：" + ex.Message, true);
            }

            // 2) 兜底：只做「不需要坐标」的确定性判定
            BlueprintData data = tool.blueprint;
            if (data == null || data.buildings == null || data.buildings.Length == 0)
            {
                return false;
            }

            int lightCount = 0;
            for (int i = 0; i < data.buildings.Length; i++)
            {
                BlueprintBuilding b = data.buildings[i];
                // index < 0 是蓝图编辑器里删掉、但条目仍留在数组里的建筑（原版 RefreshBuildPreview 也这样跳过）。
                if (b == null || b.index < 0)
                {
                    continue;
                }
                if (b.itemId == PowerPlantIds.ItemLight || b.modelIndex == PowerPlantIds.ResolveLightModelId())
                {
                    lightCount++;
                }
            }
            if (lightCount == 0)
            {
                return false;
            }

            int existNorth, existSouth;
            CountExistingByPole(tool.factory, out existNorth, out existSouth);
            int existing = existNorth + existSouth;

            if (lightCount + existing > 2)
            {
                // 0.8.0：全星球最多 2 座（南北极各 1）⇒ 蓝图数量 + 已有数量超过 2 必然违反。
                MarkStaticText(EBuildCondition.ExceededMaximum);
                LogThrottled("pole:prestage:multi", string.Format(
                    "[PowerPlants] 2711 蓝图预检拦截：蓝图含 {0} 座黎明之光、本星球已有 {1} 座，超过南北极各 1 座（全星球最多 2 座）。",
                    lightCount, existing), false);
                AddPasteError(tool, EBuildCondition.ExceededMaximum, true);
                return true;
            }

            if (existing >= 2)
            {
                MarkStaticText(EBuildCondition.ExceededMaximum);
                LogThrottled("pole:prestage:occupied",
                    "[PowerPlants] 2711 蓝图预检拦截：本星球南北极都已有黎明之光（全星球最多 2 座），蓝图中的 2711 无处可放。", false);
                AddPasteError(tool, EBuildCondition.ExceededMaximum, true);
                return true;
            }

            return false;
        }

        private static void AddPasteError(BuildTool_BlueprintPaste tool, EBuildCondition condition, bool wanted)
        {
            if (!wanted || tool == null)
            {
                return;
            }
            try
            {
                // AddErrorMessage(EBuildCondition) 会去重、最多 8 条；提示面板逐条用
                // BuildPreview.GetConditionText(condition) 渲染，配合上面的帧级标记显示我们的中文文案。
                // stage 0 每帧 _OnTick 开头都会 ClearErrorMessage()，所以这里每帧重加不会堆积。
                tool.AddErrorMessage(condition);
            }
            catch (Exception ex)
            {
                LogThrottled("pole:add-error", "[PowerPlants] 蓝图提示写入失败（不影响拦截）：" + ex.Message, true);
            }
        }
    }
}
