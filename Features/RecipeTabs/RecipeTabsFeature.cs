using System;
using HarmonyLib;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 「熔炼」独立配方标签页（原型）。
    ///
    /// 需求：把「矿物熔炼性质」的配方（Type=Smelt 原版冶炼 + 本 MOD Type=20 元素熔炉专属）
    /// 从合成窗口的原配方页移出，集中到新开的第 3 个标签页。
    ///
    /// 可行性结论与证据见 NOTES.md；本文件只负责开关与生命周期日志。
    /// 补丁本体在 RecipeTabsPatches.cs（属性式，`PatchAll` 自动挂载）。
    /// </summary>
    internal static class RecipeTabsFeature
    {
        /// <summary>特性总开关（BepInEx：Features/EnableRecipeTabs，默认开）。</summary>
        internal static bool Enabled = true;

        /// <summary>标签文案（BepInEx：RecipeTabs/TabLabel，默认「熔炼」）。</summary>
        internal static string TabLabel = "熔炼";

        internal static void Install(Harmony harmony)
        {
            try
            {
                var config = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (config != null)
                {
                    Enabled = config.Bind(
                        "Features", "EnableRecipeTabs", true,
                        "实验性：在合成窗口新增「熔炼」标签页，并把 Type=Smelt / Type=20 的配方从原配方页移入该页。").Value;
                    string label = config.Bind(
                        "RecipeTabs", "TabLabel", "熔炼",
                        "「熔炼」标签页的显示文案（留空则用默认值）。").Value;
                    if (!string.IsNullOrEmpty(label))
                    {
                        TabLabel = label;
                    }
                }
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 已加载：Enabled={0} TabLabel=\"{1}\"（克隆原版标签按钮，不新增美术资源；补丁由 PatchAll 挂载）",
                    Enabled, TabLabel));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] Install 失败（已隔离）：" + ex);
            }
        }

        internal static void OnLoadingFinished()
        {
            if (!Enabled)
            {
                return;
            }
            try
            {
                System.Collections.Generic.List<RecipeProto> recipes =
                    SmeltRecipeClassifier.Collect(false);
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 熔炼配方清单：{0} 条（Type=1 或 20，GridIndex>=1101；已解锁的可显示，上限 {1} 格/页）",
                    recipes.Count, SmeltTabUi.MaxSlots));
                if (recipes.Count > SmeltTabUi.MaxSlots)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[RecipeTabs] 配方数 {0} 超过单页 {1} 格，超出部分不会显示（需后续加分页）。",
                        recipes.Count, SmeltTabUi.MaxSlots));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] 加载完成统计失败（不影响功能）：" + ex.Message);
            }
        }
    }
}
