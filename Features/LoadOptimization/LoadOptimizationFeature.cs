using System;
using BepInEx.Configuration;
using HarmonyLib;

namespace DSPMechDawn.Features.LoadOptimization
{
    /// <summary>
    /// 0.5.0 #1「加载黑屏优化」特性入口（FeatureRegistry 自动扫描到本类）。
    ///
    /// 两件事：
    ///   A. LDBTool 绑定跳过（对本 MOD 的 proto 不写 LDBTool.CustomID/CustomGridIndex 配置）：
    ///      必须在 `Plugin.Awake → Injector.RegisterAll` 之前安装，因此真正的安装在 ModuleInitHook
    ///      （模块初始化器）里完成；这里只做兜底重试与日志汇总。
    ///   B. 图标懒加载：把 `CustomIcons.ApplyAll` 的启动批量解码改成首次访问 iconSprite 时按需加载。
    ///      图标补丁在 Awake 的 FeatureRegistry 阶段安装（早于 onLoadingFinished 的 ApplyAll 调用）。
    ///
    /// 开关：`[LoadOptimization] EnableLazyIcons`（默认 true；false = 走旧批量加载，用于 A/B）。
    /// 环境变量 `MECHDAWN_DISABLE_BIND_SKIP=1` 可让绑定跳过失效（仅用于 A/B 取证，正式运行勿设）。
    /// </summary>
    internal static class LoadOptimizationFeature
    {
        internal static bool EnableLazyIcons = true;

        internal static void Install(Harmony harmony)
        {
            try
            {
                ConfigFile config = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (config != null)
                {
                    EnableLazyIcons = config.Bind(
                        "LoadOptimization", "EnableLazyIcons", true,
                        "0.5.0 #1：图标改为首次访问 iconSprite 时懒加载（关闭则回退启动时批量加载，仅用于对比测试）。").Value;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[LoadOpt] 配置读取失败，按默认值（懒加载开）继续：" + ex.Message);
            }

            // 交给 PerfTrace 的早期补丁（模块初始化期已装）；这里仅确认状态。
            if (!PerfTrace.RegisterAllPatched)
            {
                PerfTrace.InstallEarlyEarly(harmony);
            }

            if (EnableLazyIcons)
            {
                bool ok = LazyIconLoader.InstallPatches(harmony);
                if (!ok)
                {
                    Plugin.Log.LogWarning("[LoadOpt][图标] 懒加载安装失败，已回退旧批量加载：" + (LazyIconLoader.InstallError ?? "(未知)"));
                }
            }
            else
            {
                Plugin.Log.LogInfo("[LoadOpt][图标] EnableLazyIcons=false：保留启动时批量加载（A/B 对照模式）");
            }

            // 兜底：若模块初始化期的绑定跳过安装失败（LDBTool 尚未加载等），这里再试一次。
            LdbToolBindSkip.TryInstallLate();

            Plugin.Log.LogInfo(string.Format(
                "[Perf] 本 MOD：模块初始化于进程启动后 {0}ms；特性安装于 {1}ms（注册已先完成：{2}ms）",
                ModuleInitHook.ModuleInitAfterProcessStartMs,
                ModuleInitHook.SinceProcessStartMs(),
                PerfTrace.RegisterAllDurationMs));
        }

        internal static void OnLoadingFinished()
        {
            try
            {
                LdbToolBindSkip.LogStartupSummary(Plugin.Log);
                LazyIconLoader.LogStartupSummary(Plugin.Log);

                long now = ModuleInitHook.SinceProcessStartMs();
                long register = PerfTrace.RegisterAllDurationMs;
                Plugin.Log.LogInfo(string.Format(
                    "[Perf] 启动总览（0.5.0 加载优化）：进程启动→onLoadingFinished = {0}ms；本MOD 注册(Injector.RegisterAll) = {1}ms；图标启动探针 = {2}ms（跳过批量解码 {3} 张）；LDBTool 绑定跳过 Id={4}/Grid={5}，其它MOD放行 Id={6}/Grid={7}",
                    now, register, LazyIconLoader.FileProbeMs, LazyIconLoader.StartupSkipCount,
                    LdbToolBindSkip.SkippedIdBinds, LdbToolBindSkip.SkippedGridBinds,
                    LdbToolBindSkip.AllowedIdBinds, LdbToolBindSkip.AllowedGridBinds));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Perf] 启动总览日志失败（不影响运行）：" + ex.Message);
            }
        }
    }
}
