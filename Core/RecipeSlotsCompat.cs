using System;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;

namespace DSPMechDawn
{
    /// <summary>
    /// DSP-RecipeSlots 兼容层（v1.12 起为**硬前置**）。
    ///
    /// 背景：原版把配方容量写死在两处——
    ///   ① 输入链：`needs` 只广告 6 项、分拣器按 6 项匹配、`PlanetFactory.InsertInto` 装配器分支只认 `requires[0..5]`；
    ///   ② 产物/UI：装配台产物槽 2 个、`UIRecipeEntry` 的图标循环 `if (num >= 7) break` 静默丢弃第 7 个起。
    /// PY 式冶金链（多级分选 / 多产物 / 浆料阶）天然是 3–4 产物、7+ 原料，
    /// 不装 RecipeSlots 就会出现「配方存在但机器只吃前 6 项、多余产物消失」的静默错误，比直接报错更难排查。
    ///
    /// 本类只做三件事，**不改 RecipeSlots 的行为**：
    ///   1. 启动时探测 RecipeSlots 是否真的加载、版本是多少，打一条明确日志；
    ///   2. 提供 `SupportsWideRecipes` 供内容层决定「是否注册 >6/>2 的配方」；
    ///   3. 探测失败时打 error 并给出修复指引（装哪个包、放哪个目录），不抛异常、不阻断其它特性。
    /// </summary>
    internal static class RecipeSlotsCompat
    {
        /// <summary>DSP-RecipeSlots 的 BepInEx GUID（见其 manifest/Plugin.cs）。</summary>
        internal const string Guid = "star4wish.dsp.recipeslots";

        /// <summary>建议的最低版本（1.2.0 起 `needs` 全循环化，无轮转占空比损失）。</summary>
        internal const string MinVersion = "1.2.0";

        /// <summary>运行期是否可用（启动探测后置位）。</summary>
        internal static bool Available { get; private set; }

        /// <summary>探测到的版本字符串（不可用时为空）。</summary>
        internal static string DetectedVersion { get; private set; }

        /// <summary>是否支持 &gt;6 原料 / &gt;2 产物。内容层注册宽配方前应先查它。</summary>
        internal static bool SupportsWideRecipes
        {
            get { return Available; }
        }

        internal static void Detect(ManualLogSource log)
        {
            DetectedVersion = string.Empty;
            Available = false;
            try
            {
                Type pluginType = AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(SafeGetTypes)
                    .FirstOrDefault(t => IsTargetPlugin(t));

                if (pluginType == null)
                {
                    log.LogError(string.Format(
                        "[前置检查] 未找到 DSP-RecipeSlots（GUID={0}）。本 MOD v1.12 的 PY 式配方需要它来突破「6 原料 / 2 产物」上限；" +
                        "请安装 DSP_RecipeSlots {1}+ 到 BepInEx\\plugins\\DSP-RecipeSlots\\，否则宽配方会被静默截断。",
                        Guid, MinVersion));
                    return;
                }

                DetectedVersion = ReadVersion(pluginType);
                Available = true;
                if (CompareVersion(DetectedVersion, MinVersion) >= 0)
                {
                    log.LogInfo(string.Format(
                        "[前置检查] DSP-RecipeSlots 已就绪：v{0}（GUID={1}）→ 支持 >6 原料 / >2 产物，宽配方启用。",
                        DetectedVersion, Guid));
                }
                else
                {
                    log.LogWarning(string.Format(
                        "[前置检查] DSP-RecipeSlots 版本 v{0} 低于建议的 v{1}：1.1.x 用 6 格轮转（有占空比损失），" +
                        "建议升级到 {1}+ 以获得 needs 全循环。功能仍可用。",
                        DetectedVersion, MinVersion));
                }
            }
            catch (Exception ex)
            {
                log.LogWarning("[前置检查] DSP-RecipeSlots 探测失败（不影响加载，按不支持的保守假设处理）：" + ex.Message);
            }
        }

        private static bool IsTargetPlugin(Type type)
        {
            try
            {
                object[] attrs = type.GetCustomAttributes(typeof(BepInEx.BepInPlugin), false);
                for (int i = 0; i < attrs.Length; i++)
                {
                    BepInEx.BepInPlugin attr = attrs[i] as BepInEx.BepInPlugin;
                    if (attr != null && string.Equals(attr.GUID, Guid, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static string ReadVersion(Type pluginType)
        {
            try
            {
                object[] attrs = pluginType.GetCustomAttributes(typeof(BepInEx.BepInPlugin), false);
                if (attrs.Length > 0)
                {
                    BepInEx.BepInPlugin attr = attrs[0] as BepInEx.BepInPlugin;
                    if (attr != null && attr.Version != null)
                    {
                        // 注意：BepInEx 5.4.21 的 BepInPlugin.Version 是 System.Version（不是 string）。
                        string text = attr.Version.ToString();
                        if (!string.IsNullOrEmpty(text))
                        {
                            return text.Trim();
                        }
                    }
                }
            }
            catch
            {
            }
            try
            {
                AssemblyName asmName = pluginType.Assembly.GetName();
                if (asmName != null && asmName.Version != null)
                {
                    return asmName.Version.ToString();
                }
            }
            catch
            {
            }
            return "0.0.0";
        }

        private static Type[] SafeGetTypes(Assembly asm)
        {
            try
            {
                return asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.Where(t => t != null).ToArray();
            }
            catch
            {
                return new Type[0];
            }
        }

        /// <summary>按「主.次.修订」三段逐段比数字，忽略后缀（如 1.2.0-beta）。</summary>
        private static int CompareVersion(string a, string b)
        {
            int[] va = ParseVersion(a);
            int[] vb = ParseVersion(b);
            for (int i = 0; i < 3; i++)
            {
                if (va[i] != vb[i])
                {
                    return va[i] < vb[i] ? -1 : 1;
                }
            }
            return 0;
        }

        private static int[] ParseVersion(string v)
        {
            int[] parts = new int[3];
            if (string.IsNullOrEmpty(v))
            {
                return parts;
            }
            string cleaned = v.Trim();
            int cut = cleaned.IndexOfAny(new char[] { '-', '+', ' ' });
            if (cut >= 0)
            {
                cleaned = cleaned.Substring(0, cut);
            }
            string[] fields = cleaned.Split('.');
            for (int i = 0; i < 3 && i < fields.Length; i++)
            {
                int value;
                if (int.TryParse(fields[i], out value) && value >= 0)
                {
                    parts[i] = value;
                }
            }
            return parts;
        }
    }
}
