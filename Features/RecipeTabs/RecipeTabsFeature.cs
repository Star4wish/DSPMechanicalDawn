using System;
using System.IO;
using DSPCore;
using DSPMechDawn.Data;
using HarmonyLib;

namespace DSPMechDawn.Features.RecipeTabs
{
    /// <summary>
    /// 机械黎明的 DSPCore 原生页签注册表。
    ///
    /// 启动时（Awake）一次性调用 mod.RegisterTab 并保存返回的 <see cref="TabSlot"/>；
    /// 后续配方/物品排布、合成器刷新、机器选择器都只使用这里的 TabSlot / 实际 Value，
    /// 不再保存或传递裸页号。TabSlot 是本次进程运行期分配结果，不能写入静态数据表。
    /// </summary>
    internal static class RecipeTabsFeature
    {
        /// <summary>特性总开关（BepInEx：Features/EnableRecipeTabs）。只控制本 MOD 的 UI 填充，不影响页签注册与数据归属。</summary>
        internal static bool Enabled = true;

        internal static string SmeltTabLabel = "熔炼";
        internal static string ChemicalTabLabel = "化工";
        internal static string CraftTabLabel = "制造";

        // ------------------------------------------------------------------
        // 稳定页签本地 Id（DSPCore 0.3.0 要求不含冒号；归属由已绑定的 mod 自动提供，不是标题也不是数字页号）
        // ------------------------------------------------------------------
        internal const string TabIdSmelt = "mechdawn.recipe.smelt";
        internal const string TabIdChemical = "mechdawn.recipe.chemical";
        internal const string TabIdItemPicker = "mechdawn.item-picker.items";
        internal const string TabIdRecipeItems = "mechdawn.recipe.items";
        internal const string TabIdRecipeBuildings = "mechdawn.recipe.buildings";

        // 页签图标：原版路径直接给 RegisterTab；自有 PNG 走 Plugin 已挂载的 mechdawn/ 虚拟前缀。
        private const string TabIconSmeltPath = "Icons/ItemRecipe/smelter";
        private const string TabIconChemicalPath = "Icons/ItemRecipe/chemical-plant";
        private const string TabIconItemsFile = "item_6100.png";
        private const string TabIconRecipeItemsFile = "item_2710.png";
        private const string TabIconRecipeBuildingsFile = "item_2705.png";

        // 保存 RegisterTab 的原始返回值（不是 int 常量）。默认值 Value=0 仅表示尚未注册。
        internal static TabSlot SmeltTab { get; private set; }
        internal static TabSlot ChemicalTab { get; private set; }
        internal static TabSlot ItemPickerTab { get; private set; }
        internal static TabSlot RecipeItemsTab { get; private set; }
        internal static TabSlot RecipeBuildingsTab { get; private set; }

        internal static bool TabsRegistered
        {
            get
            {
                return SmeltTab.Value > 0 && ChemicalTab.Value > 0 && ItemPickerTab.Value > 0
                    && RecipeItemsTab.Value > 0 && RecipeBuildingsTab.Value > 0;
            }
        }

        /// <summary>语义类别 → 该页签注册时得到的 TabSlot。未注册即抛异常，不回退到硬编码页号。</summary>
        internal static TabSlot RecipeTabFor(RecipeCategory category)
        {
            switch (category)
            {
                case RecipeCategory.Items:
                    return Require(RecipeItemsTab, TabIdRecipeItems);
                case RecipeCategory.Buildings:
                    return Require(RecipeBuildingsTab, TabIdRecipeBuildings);
                case RecipeCategory.Smelt:
                    return Require(SmeltTab, TabIdSmelt);
                case RecipeCategory.Chemical:
                    return Require(ChemicalTab, TabIdChemical);
                default:
                    throw new InvalidOperationException("页签类别 " + category + " 没有注册的 DSPCore TabSlot。");
            }
        }

        internal static TabSlot RecipeTabFor(RecipePlacement placement)
        {
            switch (placement)
            {
                case RecipePlacement.Items:
                    return RecipeTabFor(RecipeCategory.Items);
                case RecipePlacement.Buildings:
                    return RecipeTabFor(RecipeCategory.Buildings);
                case RecipePlacement.Smelt:
                    return RecipeTabFor(RecipeCategory.Smelt);
                case RecipePlacement.Chemical:
                    return RecipeTabFor(RecipeCategory.Chemical);
                default:
                    throw new InvalidOperationException("配方 placement=" + placement + " 不属于任何自定义页签。");
            }
        }

        internal static TabSlot RequireItemPickerTab()
        {
            return Require(ItemPickerTab, TabIdItemPicker);
        }

        private static TabSlot Require(TabSlot slot, string id)
        {
            if (slot.Value <= 0)
            {
                throw new InvalidOperationException("DSPCore 页签 '" + id + "' 尚未在启动阶段注册；拒绝使用裸页号回退。");
            }
            return slot;
        }

        /// <summary>运行期 currentType / GridIndex 高位 → 本 MOD 的配方语义类别；其它页返回 false。</summary>
        internal static bool TryGetRecipeCategory(int runtimeSlot, out RecipeCategory category)
        {
            if (SmeltTab.Value > 0 && runtimeSlot == SmeltTab.Value) { category = RecipeCategory.Smelt; return true; }
            if (ChemicalTab.Value > 0 && runtimeSlot == ChemicalTab.Value) { category = RecipeCategory.Chemical; return true; }
            if (RecipeItemsTab.Value > 0 && runtimeSlot == RecipeItemsTab.Value) { category = RecipeCategory.Items; return true; }
            if (RecipeBuildingsTab.Value > 0 && runtimeSlot == RecipeBuildingsTab.Value) { category = RecipeCategory.Buildings; return true; }
            category = RecipeCategory.All;
            return false;
        }

        internal static bool TryGetRecipeCategory(TabSlot slot, out RecipeCategory category)
        {
            return TryGetRecipeCategory(slot.Value, out category);
        }

        internal static string TabIdFor(RecipeCategory category)
        {
            switch (category)
            {
                case RecipeCategory.Items: return TabIdRecipeItems;
                case RecipeCategory.Buildings: return TabIdRecipeBuildings;
                case RecipeCategory.Smelt: return TabIdSmelt;
                case RecipeCategory.Chemical: return TabIdChemical;
                default: return "(none)";
            }
        }

        /// <summary>Plugin 已把 Resources/icons 挂载到虚拟前缀 mechdawn/；文件存在返回虚拟路径，否则空串（只保留标题）。</summary>
        private static string OwnIconPath(string fileName)
        {
            string path = Path.Combine(Plugin.ResourcesRoot ?? string.Empty, "Resources", "icons", fileName);
            if (File.Exists(path))
            {
                return "mechdawn/" + Path.GetFileNameWithoutExtension(fileName);
            }
            Plugin.Log.LogWarning("[RecipeTabs] 找不到页签图标 " + path + "，页签只保留标题（DSPCore 将保留模板按钮图标）。");
            return string.Empty;
        }

        /// <summary>
        /// 启动阶段一次性注册五个页签。调用顺序只影响本次运行 TabRegistry 分配，绝不写入源码/静态表。
        /// </summary>
        private static void RegisterDspCoreTabs()
        {
            if (TabsRegistered || Plugin.Mod == null)
            {
                return;
            }
            try
            {
                // DSPCore 0.3.0 的显示顺序 = 首次注册顺序（无 order 参数）：
                // 熔炼 → 化工 → 配方·机械物品 → 配方·机械建筑 → 物品筛选器（在合成器/机器选择器由 DspCoreTabPolicy 隐藏）。
                TabSlot smelt = Plugin.Mod.RegisterTab(TabIdSmelt, "MechDawn_Tab_Smelt", TabIconSmeltPath);
                TabSlot chemical = Plugin.Mod.RegisterTab(TabIdChemical, "MechDawn_Tab_Chemical", TabIconChemicalPath);
                TabSlot recipeItems = Plugin.Mod.RegisterTab(TabIdRecipeItems, "MechDawn_Tab_Items", OwnIconPath(TabIconRecipeItemsFile));
                TabSlot recipeBuildings = Plugin.Mod.RegisterTab(TabIdRecipeBuildings, "MechDawn_Tab_Buildings", OwnIconPath(TabIconRecipeBuildingsFile));
                TabSlot itemPicker = Plugin.Mod.RegisterTab(TabIdItemPicker, "MechDawn_ItemPickerTab", OwnIconPath(TabIconItemsFile));

                SmeltTab = smelt;
                ChemicalTab = chemical;
                ItemPickerTab = itemPicker;
                RecipeItemsTab = recipeItems;
                RecipeBuildingsTab = recipeBuildings;

                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] DSPCore RegisterTab 注册完成（返回值均为 TabSlot）：{0}=slot {1}（熔炼） / {2}=slot {3}（化工） / {4}=slot {5}（配方·机械物品） / {6}=slot {7}（配方·机械建筑） / {8}=slot {9}（物品筛选器）",
                    TabIdSmelt, SmeltTab.Value,
                    TabIdChemical, ChemicalTab.Value,
                    TabIdRecipeItems, RecipeItemsTab.Value,
                    TabIdRecipeBuildings, RecipeBuildingsTab.Value,
                    TabIdItemPicker, ItemPickerTab.Value));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] DSPCore RegisterTab 注册失败（拒绝回退裸页号）：" + ex);
            }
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
                        "启用机械黎明自定义配方/物品页签的原生填充（页签归属与 GridIndex 始终由 DSPCore TabSlot 决定）。").Value;
                    string smelt = config.Bind(
                        "RecipeTabs", "SmeltTabLabel", "熔炼",
                        "「熔炼」显示文案兜底（正常走 DSPCore 本地化 key）。").Value;
                    string chemical = config.Bind(
                        "RecipeTabs", "ChemicalTabLabel", "化工",
                        "「化工」显示文案兜底（正常走 DSPCore 本地化 key）。").Value;
                    config.Bind(
                        "RecipeTabs", "CraftTabLabel", "制造",
                        "（已废弃）旧制造页文案；现由 mechdawn.recipe.items「机械物品」与 mechdawn.recipe.buildings「机械建筑」承担。");
                    if (!string.IsNullOrEmpty(smelt)) SmeltTabLabel = smelt;
                    if (!string.IsNullOrEmpty(chemical)) ChemicalTabLabel = chemical;
                }
                RecipeCategoryLayout.RegisterText();
                // 不论 EnableRecipeTabs 开关如何，数据归属所需的页签都必须在任何窗口创建前注册。
                RegisterDspCoreTabs();
                Plugin.Log.LogInfo(string.Format(
                    "[RecipeTabs] 已加载（DSPCore 原生页签）：Enabled={0} 熔炼=\"{1}\" 化工=\"{2}\" Registered={3}",
                    Enabled, SmeltTabLabel, ChemicalTabLabel, TabsRegistered));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[RecipeTabs] Install 失败（已隔离）：" + ex);
            }
        }

        internal static void OnLoadingFinished()
        {
            if (!Enabled || !TabsRegistered)
            {
                return;
            }
            try
            {
                RecipeCategoryLayout.LogPlacedSummary();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[RecipeTabs] 加载完成统计失败（不影响功能）：" + ex.Message);
            }
        }
    }
}
