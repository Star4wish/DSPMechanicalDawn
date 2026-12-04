using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace DSPMechDawn.Features.LoadOptimization
{
    /// <summary>
    /// 跳过 LDBTool 3.0.3 对**本 MOD proto** 的 ID / GridIndex 配置绑定（0.5.0 #1，对标 PyPort 同名修复）。
    ///
    /// 根因（已对 LDBTool 3.0.3 反编译核实）：
    ///   `LDBTool.PreAddProto/PostAddProto → Bind → IdBind + GridIndexBind`；
    ///   `IdBind` 调 `CustomID.Bind&lt;int&gt;(...)`、`GridIndexBind` 调 `CustomGridIndex.Bind&lt;int&gt;(...)`，
    ///   两个 ConfigFile 都是 `saveOnConfigSet: true`：**每新增一个 key 就整文件 Save 一次**。
    ///   本 MOD 有 82 物品 + 146 配方 + 41 科技 + 9 模型 ≈ 278 个 proto → 最多 ~556 次整文件写。
    ///
    /// 处理：Harmony 前缀在 `IdBind(Proto)` / `GridIndexBind(Proto)` 上，识别属于本 MOD 的 proto 直接 return false；
    ///   其它 MOD 的 proto 一律放行（计数里 Allowed* 就是它们的量，用于证明未受影响）。
    ///   本 MOD 的 ID / GridIndex 全部由 Data/* 内容数据写死，不依赖 LDBTool 缓存。
    ///
    /// 时序：必须在 Plugin.Awake → Injector.RegisterAll 之前安装，因此入口是 ModuleInitHook（模块初始化器）。
    /// </summary>
    internal static class LdbToolBindSkip
    {
        private const string NamePrefix = "MechDawn_";

        internal static bool Installed;
        internal static bool EarlyAttempted;
        internal static bool ViaAssemblyLoadHook;
        internal static string InstallError;
        internal static long InstallAtSinceProcessStartMs = -1;

        internal static long SkippedIdBinds;
        internal static long SkippedGridBinds;
        internal static long AllowedIdBinds;
        internal static long AllowedGridBinds;

        private static readonly List<string> PendingLog = new List<string>();
        private static Harmony _harmony;
        private static bool _hookedAssemblyLoad;

        /// <summary>模块初始化期调用：尽早安装前缀。</summary>
        internal static void TryInstallEarly()
        {
            if (Installed)
            {
                return;
            }
            EarlyAttempted = true;
            try
            {
                Type ldbTool = ResolveLdbToolType();
                if (ldbTool == null)
                {
                    HookAssemblyLoad();
                    return;
                }
                MethodInfo idBind = AccessTools.Method(ldbTool, "IdBind", new Type[] { typeof(Proto) });
                MethodInfo gridBind = AccessTools.Method(ldbTool, "GridIndexBind", new Type[] { typeof(Proto) });
                if (idBind == null || gridBind == null)
                {
                    PendingLog.Add("[LoadOpt][绑定] 找不到 LDBTool.IdBind/GridIndexBind（版本不匹配？），跳过绑定优化未生效");
                    return;
                }
                _harmony = new Harmony(MechDawnConst.Guid + ".loadopt.bindskip");
                _harmony.Patch(idBind, prefix: new HarmonyMethod(typeof(LdbToolBindSkip).GetMethod("IdBindPrefix", BindingFlags.Static | BindingFlags.NonPublic)));
                _harmony.Patch(gridBind, prefix: new HarmonyMethod(typeof(LdbToolBindSkip).GetMethod("GridIndexBindPrefix", BindingFlags.Static | BindingFlags.NonPublic)));
                Installed = true;
                InstallAtSinceProcessStartMs = ModuleInitHook.SinceProcessStartMs();
                PendingLog.Add(string.Format(
                    "[LoadOpt][绑定] 已在模块初始化期安装 LDBTool.IdBind/GridIndexBind 前缀（进程启动后 {0}ms，早于 Injector 注册）",
                    InstallAtSinceProcessStartMs));
            }
            catch (Exception ex)
            {
                InstallError = ex.GetType().Name + ": " + ex.Message;
                HookAssemblyLoad();
            }
        }

        /// <summary>Feature Install 期兜底：早期安装失败时再试一次（本轮我们的 proto 已注册完，只能保证后续不再写）。</summary>
        internal static void TryInstallLate()
        {
            if (Installed)
            {
                return;
            }
            TryInstallEarly();
        }

        private static void HookAssemblyLoad()
        {
            if (_hookedAssemblyLoad)
            {
                return;
            }
            _hookedAssemblyLoad = true;
            try
            {
                AppDomain.CurrentDomain.AssemblyLoad += delegate (object sender, AssemblyLoadEventArgs args)
                {
                    try
                    {
                        Assembly asm = args.LoadedAssembly;
                        if (asm != null && asm.GetName().Name.IndexOf("LDBTool", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            ViaAssemblyLoadHook = true;
                            TryInstallEarly();
                        }
                    }
                    catch
                    {
                    }
                };
            }
            catch (Exception ex)
            {
                InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + "AssemblyLoad hook: " + ex.Message;
            }
        }

        private static Type ResolveLdbToolType()
        {
            try
            {
                Type t = Type.GetType("xiaoye97.LDBTool, LDBTool", false);
                if (t != null)
                {
                    return t;
                }
            }
            catch
            {
            }
            try
            {
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        Type t = asm.GetType("xiaoye97.LDBTool", false);
                        if (t != null)
                        {
                            return t;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static bool IdBindPrefix(Proto proto)
        {
            if (!IsOwned(proto))
            {
                AllowedIdBinds++;
                return true;
            }
            SkippedIdBinds++;
            return false;
        }

        private static bool GridIndexBindPrefix(Proto proto)
        {
            if (!IsOwned(proto))
            {
                AllowedGridBinds++;
                return true;
            }
            SkippedGridBinds++;
            return false;
        }

        /// <summary>
        /// 本 MOD proto 识别（口径来自 0.5.0 规格 §F）：
        /// 名称前缀 `MechDawn_`，或运行期 ID 落在 物品 6100–6197 / 建筑 2701–2713 / 配方 8001–8999 / 模型 700–708。
        /// 名称前缀是主判据（科技 1905–1981 不在 ID 号段里，靠它命中）。
        /// </summary>
        internal static bool IsOwned(Proto proto)
        {
            if (proto == null)
            {
                return false;
            }
            try
            {
                string name = proto.Name;
                if (!string.IsNullOrEmpty(name) && name.StartsWith(NamePrefix, StringComparison.Ordinal))
                {
                    return true;
                }
                int id = proto.ID;
                if (proto is ItemProto)
                {
                    return (id >= 6100 && id <= 6197) || (id >= 2701 && id <= 2713);
                }
                if (proto is RecipeProto)
                {
                    return id >= 8001 && id <= 8999;
                }
                if (proto is ModelProto)
                {
                    return id >= 700 && id <= 708;
                }
            }
            catch
            {
            }
            return false;
        }

        internal static void LogStartupSummary(ManualLogSource log)
        {
            if (log == null)
            {
                return;
            }
            for (int i = 0; i < PendingLog.Count; i++)
            {
                log.LogInfo(PendingLog[i]);
            }
            PendingLog.Clear();
            if (!Installed)
            {
                log.LogWarning("[LoadOpt][绑定] LDBTool 绑定跳过未安装（早期尝试=" + EarlyAttempted + "，错误=" + (InstallError == null ? "(无)" : InstallError) + "）；启动写盘优化不生效，功能不受影响");
                return;
            }
            log.LogInfo(string.Format(
                "[LoadOpt][绑定] 本 MOD 跳过 IdBind {0} / GridIndexBind {1}；其它 MOD 放行 IdBind {2} / GridIndexBind {3}（仅跳过名称前缀 MechDawn_ 或自有 ID 号段）",
                SkippedIdBinds, SkippedGridBinds, AllowedIdBinds, AllowedGridBinds));
            log.LogInfo("[LoadOpt][绑定][自检] 判定探针（真实 LDB 原型）：" + DescribeProbe());
        }

        /// <summary>
        /// 放行验证：直接对「其它 MOD / 原版」的真实 proto 跑 IsOwned()，证明只有本 MOD 会被跳过。
        /// 同时对本 MOD proto 做正例，证明前缀/号段识别没有失效。
        /// （其它 MOD 的绑定发生在各自 Awake；本机它们均早于本插件，因此 AllowedIdBinds 计数为 0，
        ///   用这个探针给出「判定层面确实放行」的运行时证据。）
        /// </summary>
        private static string DescribeProbe()
        {
            return "其它MOD/原版样本=" + ProbeSample("6007分子装配枢纽", 6007, false)
                + " " + ProbeSample("6008能量币", 6008, false)
                + " " + ProbeSample("1993科技(MolecularHub)", 1993, true)
                + " " + ProbeSample("1001铁矿(原版)", 1001, false)
                + " | 本MOD样本=" + ProbeSample("6100铁粗矿", 6100, false)
                + " " + ProbeSample("2701破碎机", 2701, false)
                + " " + ProbeSample("8001配方", 8001, true)
                + " " + ProbeSample("1905科技", 1905, true);
        }

        private static string ProbeSample(string label, int id, bool isTech)
        {
            try
            {
                Proto proto = null;
                if (isTech)
                {
                    proto = LDB.techs.Select(id);
                }
                else if (id >= 8000 && id <= 8999)
                {
                    proto = LDB.recipes.Select(id);
                }
                else
                {
                    proto = LDB.items.Select(id);
                }
                if (proto == null)
                {
                    return label + "(不存在)";
                }
                return label + "→IsOwned=" + (IsOwned(proto) ? "true(跳过)" : "false(放行)");
            }
            catch (Exception ex)
            {
                return label + "(探针异常:" + ex.GetType().Name + ")";
            }
        }
    }
}
