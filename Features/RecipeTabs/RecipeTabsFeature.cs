using System;
using HarmonyLib;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 合成窗口 4 页签（0.5.0，用户第 3 轮 #4）的特性入口：
    /// 物品 = 制造台配方（排除建筑）/ 建筑 = 只留建筑 / 熔炼 = Type 1+20 / 化工 = Type 2/3/5/8。
    ///
    /// 分类、排序、分页实现见 <see cref="RecipeCategoryLayout"/> 与 <see cref="RecipeTabUi"/>；
    /// 补丁挂载在 RecipeTabsPatches.cs（属性式，`PatchAll` 自动）。
    /// </summary>
    internal static class RecipeTabsFeature
    {
        /// <summary>特性总开关（BepInEx：Features/EnableRecipeTabs，默认开）。</summary>
        internal static bool Enabled = true;

        /// <summary>第 3 页文案（BepInEx：RecipeTabs/SmeltTabLabel，默认「熔炼」；实际显示走本地化 key）。</summary>
        internal static string SmeltTabLabel = "熔炼";

        /// <summary>7 页文案（BepInEx：RecipeTabs/ChemicalTabLabel，默认「化工」）。</summary>
        internal static string ChemicalTabLabel = "化工";

        /// <summary>旧键兼容（0.4.1 的「制造」页已撤销，此值仅用于旧配置不被丢弃）。</summary>
        internal static string CraftTabLabel = "制造";

        internal static void Install(Harmony harmony)
        {
            try
            {
                var config = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (config != null)
                {
                    Enabled = config.Bind(
                        "Features", "EnableRecipeTabs", true,
                        "合成窗口 4 页签（物品/建筑/熔炼/化工）：按配方类型与产物性质分页，同物品多配方上下相邻。").Value;
                    string smelt = config.Bind(
                        "RecipeTabs", "SmeltTabLabel", "熔炼",
                        "第 3 页「熔炼」的显示文案（仅在本地化缺失时作兜底）。").Value;
                    string chemical = config.Bind(
                        "RecipeTabs", "ChemicalTabLabel", "化工",
                        "第 4 页「化工」的显示文案（仅在本地化缺失时作兜底）。").Value;
                    config.Bind(
                        "RecipeTabs", "CraftTabLabel", "制造",
                        "（已废弃）0.4.x 的「制造」页；0.5.0 起制造配方合并进物品/建筑页，此键仅保留兼容。");
                    if (!string.IsNullOrEmpty(smelt))
                    {
                        SmeltTabLabel = smelt;
                    }
                    if (!string.IsNullOrEmpty(chemical))
                    {
                        ChemicalTabLabel = chemical;
                    }
                }
                RecipeCategoryLayout.RegisterText();
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 已加载（0.5.0 四页签）：Enabled={0} 熔炼=\"{1}\" 化工=\"{2}\"",
                    Enabled, SmeltTabLabel, ChemicalTabLabel));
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
                RecipeCategoryLayout.RegisterText();
                RecipeCategoryLayout.LogClassificationsOnce(true);
                System.Collections.Generic.List<RecipeProto> items =
                    RecipeCategoryLayout.Collect(RecipeCategory.Items, false);
                System.Collections.Generic.List<RecipeProto> buildings =
                    RecipeCategoryLayout.Collect(RecipeCategory.Buildings, false);
                System.Collections.Generic.List<RecipeProto> smelt =
                    RecipeCategoryLayout.Collect(RecipeCategory.Smelt, false);
                System.Collections.Generic.List<RecipeProto> chemical =
                    RecipeCategoryLayout.Collect(RecipeCategory.Chemical, false);
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 加载时快照（当前进度，未解锁全量见上方「分类统计」）：物品 {0} / 建筑 {1} / 熔炼 {2} / 化工 {3}（单页 {4} 格，超出自动页内分页）",
                    items.Count, buildings.Count, smelt.Count, chemical.Count, RecipeCategoryLayout.PageSize));
                if (items.Count > RecipeCategoryLayout.PageSize || buildings.Count > RecipeCategoryLayout.PageSize
                    || smelt.Count > RecipeCategoryLayout.PageSize || chemical.Count > RecipeCategoryLayout.PageSize)
                {
                    Plugin.Log.LogInfo("[RecipeTabs] 有页签超过单页容量：已启用页内分页（◀ ▶ + 第 X/Y 页）。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] 加载完成统计失败（不影响功能）：" + ex.Message);
            }
        }
    }
}
