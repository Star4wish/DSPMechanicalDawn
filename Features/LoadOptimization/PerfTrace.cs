using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.LoadOptimization
{
    /// <summary>
    /// 启动阶段计时埋点（0.5.0 #1 证据链）。
    ///
    /// 覆盖三段：
    ///   1. 模块初始化（本插件程序集被加载）→ 进程启动后多久；
    ///   2. `Injector.RegisterAll`（本 MOD 全部 proto 注册 + LDBTool 绑定写盘发生在这里）；
    ///   3. `onLoadingFinished`（数据收尾 + 图标阶段结束）→ 进程启动后多久。
    ///
    /// 只读埋点，不改变任何行为；补丁安装失败只少一条计时日志。
    /// </summary>
    internal static class PerfTrace
    {
        internal static bool RegisterAllPatched;
        internal static string PatchError;
        internal static long RegisterAllStartMs = -1;
        internal static long RegisterAllEndMs = -1;

        internal static void InstallEarlyEarly(Harmony harmony)
        {
            if (harmony == null || RegisterAllPatched)
            {
                return;
            }
            try
            {
                MethodInfo registerAll = AccessTools.Method(typeof(Injector), "RegisterAll", Type.EmptyTypes);
                if (registerAll == null)
                {
                    PatchError = "找不到 Injector.RegisterAll()";
                    return;
                }
                harmony.Patch(
                    registerAll,
                    prefix: new HarmonyMethod(typeof(PerfTrace).GetMethod("RegisterAllPrefix", BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(PerfTrace).GetMethod("RegisterAllPostfix", BindingFlags.Static | BindingFlags.NonPublic)));
                RegisterAllPatched = true;
            }
            catch (Exception ex)
            {
                PatchError = ex.GetType().Name + ": " + ex.Message;
            }
        }

        private static void RegisterAllPrefix()
        {
            RegisterAllStartMs = ModuleInitHook.SinceProcessStartMs();
        }

        private static void RegisterAllPostfix()
        {
            RegisterAllEndMs = ModuleInitHook.SinceProcessStartMs();
        }

        internal static long RegisterAllDurationMs
        {
            get
            {
                if (RegisterAllStartMs < 0 || RegisterAllEndMs < 0)
                {
                    return -1;
                }
                return RegisterAllEndMs - RegisterAllStartMs;
            }
        }
    }
}
