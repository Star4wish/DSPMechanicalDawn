using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn
{
    /// <summary>
    /// 特性自动注册：扫描程序集里 DSPMechDawn.Features.* 下的静态类，
    /// 每个类可提供 `internal static void Install(Harmony)` 与 `internal static void OnLoadingFinished()`。
    /// 这样新增机器/世界系统只需要往 Features/ 下加文件，不用改这份共享代码，多人并行也不会冲突。
    /// 每个特性的异常都被隔离，绝不影响数据层注入与其它特性。
    /// </summary>
    internal static class FeatureRegistry
    {
        private const string FeatureNamespacePrefix = "DSPMechDawn.Features.";

        internal static void InstallAll(Harmony harmony)
        {
            foreach (Type type in Assembly.GetExecutingAssembly().GetTypes())
            {
                if (!type.IsClass || !type.IsAbstract || !type.IsSealed)
                {
                    continue;
                }
                if (type.Namespace == null || !type.Namespace.StartsWith(FeatureNamespacePrefix, StringComparison.Ordinal))
                {
                    continue;
                }
                MethodInfo install = type.GetMethod("Install", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (install == null)
                {
                    continue;
                }
                ParameterInfo[] parameters = install.GetParameters();
                if (parameters.Length != 1 || parameters[0].ParameterType != typeof(Harmony))
                {
                    Plugin.Log.LogWarning(string.Format("[特性] {0} 的 Install 签名不对，已跳过。", type.FullName));
                    continue;
                }
                try
                {
                    install.Invoke(null, new object[] { harmony });
                    Plugin.Log.LogInfo("[特性] 已安装：" + type.FullName);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("[特性] {0} 安装失败（已隔离）：{1}", type.FullName, ex));
                }
            }
        }

        internal static void OnLoadingFinished()
        {
            foreach (Type type in Assembly.GetExecutingAssembly().GetTypes())
            {
                if (!type.IsClass || !type.IsAbstract || !type.IsSealed)
                {
                    continue;
                }
                if (type.Namespace == null || !type.Namespace.StartsWith(FeatureNamespacePrefix, StringComparison.Ordinal))
                {
                    continue;
                }
                MethodInfo callback = type.GetMethod("OnLoadingFinished", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (callback == null || callback.GetParameters().Length != 0)
                {
                    continue;
                }
                try
                {
                    callback.Invoke(null, null);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("[特性] {0} 的 OnLoadingFinished 失败（已隔离）：{1}", type.FullName, ex));
                }
            }
        }
    }
}
