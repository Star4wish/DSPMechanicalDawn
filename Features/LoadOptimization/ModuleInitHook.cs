using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

// 说明：net472 的引用程序集里没有 ModuleInitializerAttribute，这里自带一份同名定义，
// Roslyn 按「全名匹配」识别模块初始化器，会在本程序集的 <Module>..cctor 里调用被标注的方法。
// 因此该 hook **早于 Plugin.Awake 执行** —— 这是跳过 LDBTool 绑定所必需的时序窗口
// （我们的 proto 在 Plugin.Awake → Injector.RegisterAll 阶段就被 LDBTool 绑定了）。
namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    internal sealed class ModuleInitializerAttribute : Attribute
    {
    }
}

namespace DSPMechDawn.Features.LoadOptimization
{
    /// <summary>
    /// 加载优化（0.5.0 #1）的极早期入口。
    ///
    /// 为什么需要它：本 MOD 的 proto 在 `Plugin.Awake → Injector.RegisterAll → ProtoRegistry.RegisterItem`
    /// 里就会调 `LDBTool.PreAddProto → Bind → IdBind/GridIndexBind`（每个 proto 两次 ConfigFile.Bind）。
    /// FeatureRegistry 的 Install 在这之后才执行，**来不及**拦截。模块初始化器在 Awake 之前运行，
    /// 因此在这里安装 Harmony 前缀即可让本 MOD 的绑定全部走「跳过」分支。
    ///
    /// 失败降级：若此刻 Harmony/LDBTool 尚未就绪，则挂 AssemblyLoad 事件等 LDBTool 加载后重试；
    /// 再失败就在 Feature Install（较晚）里重试并打警告——最坏情况只是启动优化不生效，不影响功能。
    /// </summary>
    internal static class ModuleInitHook
    {
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        internal static bool ModuleInitializerRan;
        internal static string ModuleInitError;
        internal static DateTime ModuleInitLocalTime = DateTime.MinValue;

        /// <summary>模块初始化发生在进程启动后多久（ms）；取不到进程启动时间时为 -1。</summary>
        internal static long ModuleInitAfterProcessStartMs = -1;

        [ModuleInitializer]
        internal static void OnModuleInitialized()
        {
            ModuleInitializerRan = true;
            ModuleInitLocalTime = DateTime.Now;
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    ModuleInitAfterProcessStartMs = (long)(DateTime.Now - p.StartTime).TotalMilliseconds;
                }
            }
            catch
            {
                ModuleInitAfterProcessStartMs = -1;
            }

            // A/B 取证用：设置 MECHDAWN_DISABLE_BIND_SKIP=1 可让绑定跳过不生效（正式运行勿设）。
            try
            {
                string disable = Environment.GetEnvironmentVariable("MECHDAWN_DISABLE_BIND_SKIP");
                if (!string.IsNullOrEmpty(disable) && (disable == "1" || disable.Equals("true", StringComparison.OrdinalIgnoreCase)))
                {
                    LdbToolBindSkip.InstallError = "MECHDAWN_DISABLE_BIND_SKIP=1（A/B 对照模式，跳过优化已禁用）";
                }
                else
                {
                    LdbToolBindSkip.TryInstallEarly();
                }
            }
            catch (Exception ex)
            {
                ModuleInitError = ex.GetType().Name + ": " + ex.Message;
            }

            // 启动计时埋点（只读）：必须也在注册前装好，才能量到 Injector.RegisterAll 的耗时。
            try
            {
                HarmonyLib.Harmony harmony = new HarmonyLib.Harmony(MechDawnConst.Guid + ".loadopt.perf");
                PerfTrace.InstallEarlyEarly(harmony);
            }
            catch (Exception ex)
            {
                PerfTrace.PatchError = "module-init: " + ex.GetType().Name + ": " + ex.Message;
            }
        }

        /// <summary>进程启动至今的毫秒数（失败时退化为模块初始化至今）。</summary>
        internal static long SinceProcessStartMs()
        {
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    return (long)(DateTime.Now - p.StartTime).TotalMilliseconds;
                }
            }
            catch
            {
                return Clock.ElapsedMilliseconds + Math.Max(0, ModuleInitAfterProcessStartMs);
            }
        }

        internal static long SinceModuleInitMs()
        {
            return Clock.ElapsedMilliseconds;
        }
    }
}
