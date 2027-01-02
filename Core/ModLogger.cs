using BepInEx.Configuration;
using BepInEx.Logging;

namespace DSPMechDawn
{
    /// <summary>
    /// 轻量日志包装：默认关闭 Info/Debug 详细输出（仅保留启动摘要与 Warning/Error/Fatal），
    /// 排障时可在 BepInEx 配置 [Logging] VerboseLog = true 重新开启全量日志。
    /// </summary>
    internal sealed class ModLogger
    {
        private readonly ManualLogSource inner;
        private readonly ConfigEntry<bool> verboseEntry;

        internal ModLogger(ManualLogSource inner, ConfigFile config)
        {
            this.inner = inner;
            verboseEntry = config.Bind(
                "Logging",
                "VerboseLog",
                false,
                "开启详细运行日志（排障用）；默认 false 仅输出启动摘要与警告/错误。");
        }

        internal bool Verbose
        {
            get { return verboseEntry != null && verboseEntry.Value; }
        }

        internal void LogBanner(object data)
        {
            if (inner != null) inner.LogInfo(data);
        }

        internal void LogInfo(object data)
        {
            if (Verbose && inner != null) inner.LogInfo(data);
        }

        internal void LogDebug(object data)
        {
            if (Verbose && inner != null) inner.LogDebug(data);
        }

        internal void LogMessage(object data)
        {
            if (inner != null) inner.LogMessage(data);
        }

        internal void LogWarning(object data)
        {
            if (inner != null) inner.LogWarning(data);
        }

        internal void LogError(object data)
        {
            if (inner != null) inner.LogError(data);
        }

        internal void LogFatal(object data)
        {
            if (inner != null) inner.LogFatal(data);
        }
    }
}
