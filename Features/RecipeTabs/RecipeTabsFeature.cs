using System;
using HarmonyLib;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 合成窗口 4 页签（物品 / 建筑 / 熔炼 / 制造）的特性入口。
    ///
    /// 设计口径（task-5，Lead 定案）：
    /// - 第 1/2 页 = 原版配方，**引擎原样填充**，本特性不清理/不重排（issue 3 错位、issue 5 重复由此消失）；
    /// - 第 3 页「熔炼」= `Type ∈ {Smelt(1), 元素熔炉(20)}` 且 `GridIndex >= 1101` 的全部配方；
    /// - 第 4 页「制造」= 本 MOD 配方（运行期 ID 8001–8999）里 `Type ∉ {1,20}` 的部分。
    ///
    /// 补丁本体在 RecipeTabsPatches.cs（属性式，`PatchAll` 自动挂载）；页签/填充/跳转在 RecipeTabUi.cs。
    /// </summary>
    internal static class RecipeTabsFeature
    {
        /// <summary>特性总开关（BepInEx：Features/EnableRecipeTabs，默认开）。</summary>
        internal static bool Enabled = true;

        /// <summary>第 3 页文案（BepInEx：RecipeTabs/SmeltTabLabel，默认「熔炼」）。</summary>
        internal static string SmeltTabLabel = "熔炼";

        /// <summary>第 4 页文案（BepInEx：RecipeTabs/CraftTabLabel，默认「制造」）。</summary>
        internal static string CraftTabLabel = "制造";

        /// <summary>兼容旧配置键名（0.3.x 用过 RecipeTabs/TabLabel）。</summary>
        internal static string TabLabel
        {
            get { return SmeltTabLabel; }
        }

        internal static void Install(Harmony harmony)
        {
            try
            {
                var config = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (config != null)
                {
                    Enabled = config.Bind(
                        "Features", "EnableRecipeTabs", true,
                        "在合成窗口新增「熔炼」「制造」两个标签页：熔炼页集中 Type=Smelt/20 的配方，制造页集中本 MOD 的其它配方；原版两页不再改动。").Value;
                    string legacy = config.Bind(
                        "RecipeTabs", "TabLabel", "熔炼",
                        "（旧键，等价于 SmeltTabLabel）第 3 页「熔炼」的显示文案。").Value;
                    string smelt = config.Bind(
                        "RecipeTabs", "SmeltTabLabel", string.IsNullOrEmpty(legacy) ? "熔炼" : legacy,
                        "第 3 页「熔炼」的显示文案。").Value;
                    string craft = config.Bind(
                        "RecipeTabs", "CraftTabLabel", "制造",
                        "第 4 页「制造」的显示文案。").Value;
                    if (!string.IsNullOrEmpty(smelt))
                    {
                        SmeltTabLabel = smelt;
                    }
                    if (!string.IsNullOrEmpty(craft))
                    {
                        CraftTabLabel = craft;
                    }
                }
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 已加载：Enabled={0} 页签=「{1}」「{2}」（克隆原版标签按钮，不新增美术资源；补丁由 PatchAll 挂载）",
                    Enabled, SmeltTabLabel, CraftTabLabel));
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
                System.Collections.Generic.List<RecipeProto> smelt = SmeltRecipeClassifier.CollectSmelt(false);
                System.Collections.Generic.List<RecipeProto> craft = SmeltRecipeClassifier.CollectCraft(false);
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 页清单：熔炼 {0} 条（Type=1/20 且 GridIndex>=1101）/ 制造 {1} 条（MOD 配方中 Type 非 1/20）；上限 {2} 格/页",
                    smelt.Count, craft.Count, RecipeTabUi.MaxSlots));
                if (smelt.Count > RecipeTabUi.MaxSlots || craft.Count > RecipeTabUi.MaxSlots)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[RecipeTabs] 有页签超过单页 {0} 格（熔炼 {1} / 制造 {2}），超出部分不会显示。",
                        RecipeTabUi.MaxSlots, smelt.Count, craft.Count));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] 加载完成统计失败（不影响功能）：" + ex.Message);
            }
        }
    }
}
