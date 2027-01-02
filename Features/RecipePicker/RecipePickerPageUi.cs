using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using DSPMechDawn.Data;
using DSPMechDawn.Features.RecipeTabs;

namespace DSPMechDawn.Features.RecipePicker
{
    /// <summary>
    /// 旧版机器配方选择器接管层（0.8.x 自建按钮/自建分格）已退役。
    ///
    /// 现在 UIRecipePicker 的页签按钮全部由启动时 AddTab 注册的 DSPCore TabRuntime 创建；
    /// RefreshIcons / 行列布局 / 鼠标命中和机器类型兼容由 DSPCore.PickerRuntime 原生完成。
    /// 本类仅保留 DevConsole 诊断入口的只读兼容方法，不挂任何 Harmony 补丁、不克隆按钮、不写 GridIndex。
    /// </summary>
    internal static class RecipePickerPageUi
    {
        internal const int CellCount = 8 * 14;
        internal static bool TakeoverActive { get { return false; } }
        internal static int CurrentTab { get { return -1; } }
        internal static int CurrentSubPage { get { return 1; } }

        internal static void ReapplyLayout()
        {
            // 布局归 DSPCore；无可重刷的自建按钮。
        }

        private static string PageLabel(int runtimeSlot)
        {
            if (runtimeSlot == 1) return RecipeCategoryLayout.Translate("物品", "物品");
            if (runtimeSlot == 2) return RecipeCategoryLayout.Translate("建筑", "建筑");
            RecipeCategory category;
            if (RecipeTabsFeature.TryGetRecipeCategory(runtimeSlot, out category))
                return RecipeCategoryLayout.Label(category);
            return "其它页签#" + runtimeSlot;
        }

        private static string TabIdOf(int runtimeSlot)
        {
            RecipeCategory category;
            if (RecipeTabsFeature.TryGetRecipeCategory(runtimeSlot, out category))
                return RecipeTabsFeature.TabIdFor(category);
            if (runtimeSlot == 1) return "vanilla:items";
            if (runtimeSlot == 2) return "vanilla:buildings";
            return "(third-party)";
        }

        internal static string Describe()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("  [选择器页签] 旧自建接管已退役；使用 DSPCore.TabRuntime 原生按钮 + PickerRuntime 动态布局。");
            try
            {
                UIRecipePicker picker = UIRoot.instance != null && UIRoot.instance.uiGame != null ? UIRoot.instance.uiGame.recipePicker : null;
                if (picker == null) { sb.AppendLine("  UIRecipePicker 尚未创建。"); return sb.ToString(); }
                FieldInfo ft = typeof(UIRecipePicker).GetField("currentType", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                FieldInfo ff = typeof(UIRecipePicker).GetField("filter", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                object t = ft != null ? ft.GetValue(picker) : null;
                object f = ff != null ? ff.GetValue(picker) : null;
                sb.AppendLine("  UIRecipePicker: active=" + picker.active + " inited=" + picker.inited
                    + " currentType=" + (t ?? "?") + "（" + PageLabel(t is int ? (int)t : -1) + "） filter=" + (f ?? "?"));
            }
            catch (Exception ex)
            {
                sb.AppendLine("  查询原生选择器失败：" + ex.Message);
            }
            return sb.ToString();
        }

        internal static string DumpPlan(int filter)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("===== pickerplan filter=" + RecipePickerPageUi.FilterName(filter) + "（DSPCore 原生 PickerRuntime 实际页签，不再由旧层预测） =====");
            if (LDB.recipes == null || LDB.recipes.dataArray == null)
            {
                sb.AppendLine("  LDB.recipes 未就绪");
                return sb.ToString();
            }
            SortedDictionary<int, int> counts = new SortedDictionary<int, int>();
            foreach (RecipeProto recipe in LDB.recipes.dataArray)
            {
                if (recipe == null || recipe.GridIndex < 1101 || (byte)recipe.Type != filter) continue;
                int page = recipe.GridIndex / 1000;
                if (!counts.ContainsKey(page)) counts[page] = 0;
                counts[page]++;
            }
            foreach (KeyValuePair<int, int> pair in counts)
            {
                sb.AppendLine("  GridIndex页=" + pair.Key + " 标签「" + PageLabel(pair.Key) + "」 tab=" + TabIdOf(pair.Key) + " 同Type配方=" + pair.Value);
            }
            return sb.ToString();
        }

        internal static string FilterName(int filter)
        {
            switch (filter)
            {
                case 0: return "None/通用";
                case 1: return "Smelt/熔炉类";
                case 2: return "Chemical/化工";
                case 3: return "Refine/精炼";
                case 4: return "Assemble/制造台";
                case 5: return "Particle/对撞机";
                case 8: return "Fractionate/分馏";
                case 20: return "元素熔炉专属";
                case 27: return "SuperCollider/超导对撞机专属";
                default: return "Type" + filter;
            }
        }

        internal static string SelectTab(int tabNumber)
        {
            return "  旧自建选择器页签已退役；请直接点击 DSPCore 原生页签或使用界面自动化验收。";
        }

        internal static string SelectSubPage(int subPage)
        {
            return "  机器配方选择器无页内分页：布局由 DSPCore.PickerRuntime 从各原型最终 GridIndex 原生生成。";
        }

        internal static string DumpMachines()
        {
            return "  旧自建机器页签诊断已退役；请用 `describe` / DSPCore TabRegistry 日志与实机界面验证。";
        }
    }
}
