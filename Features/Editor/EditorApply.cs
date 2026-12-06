using System;
using System.Reflection;
using System.Text;
using DSPMechDawn.Data;
using UnityEngine;

namespace DSPMechDawn.Features.Editor
{
    /// <summary>
    /// 把 editor-config.json 的应用到 LDB / UI：
    /// 配方数值与 GridIndex、科技位置、建造栏 protos、筛选器 GridIndex、页签配置（暂存）。
    /// 启动期调用一次（Injector 后置编辑完成之后），运行期可用 eapply 强制重放。
    /// </summary>
    internal static class EditorApply
    {
        internal static int AppliedRecipes;
        internal static int AppliedTechs;
        internal static int AppliedBuildBar;
        internal static int AppliedItemGrid;
        internal static int Skipped;
        internal static string LastSummary = "(未应用)";

        /// <summary>
        /// 应用 GeneratedBuildBar.cs 的「随包默认快捷栏」：在 LDB/UI 就绪后一次性写入 UIBuildMenu.protos。
        /// 与 editor-config 的 buildBar 覆盖互不冲突：先写默认值，后由 ApplyBuildBar 覆盖配置项。
        /// </summary>
        internal static void ApplyGeneratedBuildBarDefaults()
        {
            try
            {
                BuildBarSlotDef[] defs = GeneratedBuildBar.BuildBarDefaults;
                if (defs == null || defs.Length == 0)
                {
                    return;
                }
                FieldInfo protosField = typeof(UIBuildMenu).GetField("protos",
                    BindingFlags.Static | BindingFlags.NonPublic);
                ItemProto[,] protos = protosField != null ? protosField.GetValue(null) as ItemProto[,] : null;
                if (protos == null)
                {
                    Plugin.Log.LogWarning("[Editor] 内置快捷栏默认值：UIBuildMenu.protos 不可用，跳过。");
                    return;
                }
                int applied = 0;
                for (int i = 0; i < defs.Length; i++)
                {
                    BuildBarSlotDef d = defs[i];
                    if (d.ItemId <= 0)
                    {
                        continue;
                    }
                    if (d.Category < 0 || d.Category >= protos.GetLength(0) ||
                        d.Slot < 0 || d.Slot >= protos.GetLength(1))
                    {
                        continue;
                    }
                    ItemProto item = LDB.items != null ? LDB.items.Select(d.ItemId) : null;
                    if (item == null)
                    {
                        continue;
                    }
                    protos[d.Category, d.Slot] = d.Visible != 0 ? item : null;
                    applied++;
                }
                if (applied > 0)
                {
                    Plugin.Log.LogInfo("[Editor] 内置快捷栏默认值已应用（" + applied + " 槽，来自 GeneratedBuildBar.cs）");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Editor] 内置快捷栏默认值应用失败（已隔离）：" + ex.Message);
            }
        }

        internal static string Apply(EditorConfigDto dto)
        {
            AppliedRecipes = AppliedTechs = AppliedBuildBar = AppliedItemGrid = Skipped = 0;
            StringBuilder log = new StringBuilder(512);
            log.Append("[Editor] 应用配置：").Append(EditorConfig.Describe(dto));

            if (dto == null)
            {
                LastSummary = "配置为空";
                return LastSummary;
            }

            // 指纹体检（不强制拒绝，先记录；strict 留待后续版本）
            try
            {
                string current = EditorSnapshot.ComputeFingerprint();
                if (!string.IsNullOrEmpty(dto.snapshotFingerprint) &&
                    dto.snapshotFingerprint.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                {
                    string expect = dto.snapshotFingerprint.Substring(7);
                    if (!string.Equals(expect, current, StringComparison.OrdinalIgnoreCase))
                    {
                        log.Append("\n  [warn] 快照指纹不一致：配置基于 ").Append(expect.Substring(0, Math.Min(12, expect.Length)))
                           .Append("… 当前 ").Append(current.Substring(0, Math.Min(12, current.Length))).Append('…');
                    }
                }
            }
            catch
            {
            }

            ApplyRecipes(dto.recipes, log);
            ApplyTechs(dto.techs, log);
            if (EditorConfig.ApplyBuildBar != null && EditorConfig.ApplyBuildBar.Value)
            {
                ApplyBuildBar(dto.buildBar, log);
            }
            if (EditorConfig.ApplyItemGrid != null && EditorConfig.ApplyItemGrid.Value)
            {
                ApplyItemGrid(dto.itemGrid, log);
            }
            EditorFeature.SetConfiguredTabs(dto.tabs);

            try
            {
                RecipeProto.InitRecipeItems();
                log.Append("\n  RecipeProto.InitRecipeItems() 已重建（配方执行数据）");
            }
            catch (Exception ex)
            {
                log.Append("\n  [error] InitRecipeItems 失败：").Append(ex.Message);
            }

            log.Append("\n  汇总：recipe=").Append(AppliedRecipes)
               .Append(" tech=").Append(AppliedTechs)
               .Append(" buildBar=").Append(AppliedBuildBar)
               .Append(" itemGrid=").Append(AppliedItemGrid)
               .Append(" skipped=").Append(Skipped);
            LastSummary = log.ToString();
            Plugin.Log.LogInfo(LastSummary);
            return LastSummary;
        }

        // ------------------------------------------------------------- recipes
        private static void ApplyRecipes(RecipeOverrideDto[] list, StringBuilder log)
        {
            if (list == null)
            {
                return;
            }
            for (int i = 0; i < list.Length; i++)
            {
                RecipeOverrideDto o = list[i];
                if (o == null || o.id <= 0)
                {
                    Skipped++;
                    continue;
                }
                RecipeProto r = LDB.recipes != null ? LDB.recipes.Select(o.id) : null;
                if (r == null)
                {
                    Skipped++;
                    log.Append("\n  [skip] 配方 ").Append(o.id).Append(" 不存在");
                    continue;
                }
                try
                {
                    if (o.timeSpend > 0)
                    {
                        r.TimeSpend = Math.Max(1, Math.Min(36000, o.timeSpend));
                    }
                    if (o.itemCounts != null && r.ItemCounts != null && o.itemCounts.Length == r.ItemCounts.Length)
                    {
                        Array.Copy(o.itemCounts, r.ItemCounts, o.itemCounts.Length);
                    }
                    else if (o.itemCounts != null && o.itemCounts.Length > 0)
                    {
                        Skipped++;
                        log.Append("\n  [skip] 配方 ").Append(o.id).Append(" 原料数量长度不符（配置 ")
                           .Append(o.itemCounts.Length).Append(" / 实际 ").Append(r.ItemCounts != null ? r.ItemCounts.Length : 0).Append("）");
                    }
                    if (o.resultCounts != null && r.ResultCounts != null && o.resultCounts.Length == r.ResultCounts.Length)
                    {
                        Array.Copy(o.resultCounts, r.ResultCounts, o.resultCounts.Length);
                    }
                    if (o.gridIndex > 0)
                    {
                        r.GridIndex = o.gridIndex;
                    }
                    if (o.applyHandcraft == 1)
                    {
                        r.Handcraft = o.handcraft != 0;
                    }
                    if (o.enabled == 2)
                    {
                        r.GridIndex = 0;
                        r.Handcraft = false;
                    }
                    else if (o.enabled == 1 && r.GridIndex <= 0)
                    {
                        log.Append("\n  [warn] 配方 ").Append(o.id).Append(" enabled=1 但 gridIndex 未给出，保持原值");
                    }
                    AppliedRecipes++;
                    if (EditorConfig.Verbose != null && EditorConfig.Verbose.Value)
                    {
                        log.Append("\n  [ok] 配方 ").Append(o.id).Append(" time=").Append(r.TimeSpend)
                           .Append(" grid=").Append(r.GridIndex).Append(" hand=").Append(r.Handcraft);
                    }
                }
                catch (Exception ex)
                {
                    Skipped++;
                    log.Append("\n  [error] 配方 ").Append(o.id).Append("：").Append(ex.Message);
                }
            }
        }

        // --------------------------------------------------------------- techs
        private static void ApplyTechs(TechPositionDto[] list, StringBuilder log)
        {
            if (list == null)
            {
                return;
            }
            for (int i = 0; i < list.Length; i++)
            {
                TechPositionDto o = list[i];
                if (o == null || o.id <= 0)
                {
                    Skipped++;
                    continue;
                }
                TechProto t = LDB.techs != null ? LDB.techs.Select(o.id) : null;
                if (t == null)
                {
                    Skipped++;
                    log.Append("\n  [skip] 科技 ").Append(o.id).Append(" 不存在");
                    continue;
                }
                try
                {
                    t.Position = new Vector2(Mathf.Round(o.x), Mathf.Round(o.y));
                    AppliedTechs++;
                    if (EditorConfig.Verbose != null && EditorConfig.Verbose.Value)
                    {
                        log.Append("\n  [ok] 科技 ").Append(o.id).Append(" pos=(").Append(t.Position.x).Append(',').Append(t.Position.y).Append(')');
                    }
                }
                catch (Exception ex)
                {
                    Skipped++;
                    log.Append("\n  [error] 科技 ").Append(o.id).Append("：").Append(ex.Message);
                }
            }
        }

        // ------------------------------------------------------------ build bar
        private static void ApplyBuildBar(BuildBarAssignmentDto[] list, StringBuilder log)
        {
            if (list == null || list.Length == 0)
            {
                return;
            }
            try
            {
                FieldInfo protosField = typeof(UIBuildMenu).GetField("protos", BindingFlags.Static | BindingFlags.NonPublic);
                ItemProto[,] protos = protosField != null ? protosField.GetValue(null) as ItemProto[,] : null;
                if (protos == null)
                {
                    log.Append("\n  [skip] 取不到 UIBuildMenu.protos（建造栏配置未应用）");
                    return;
                }
                for (int i = 0; i < list.Length; i++)
                {
                    BuildBarAssignmentDto o = list[i];
                    if (o == null || o.itemId <= 0)
                    {
                        Skipped++;
                        continue;
                    }
                    if (o.category < 0 || o.category >= protos.GetLength(0) || o.slot < 0 || o.slot >= protos.GetLength(1))
                    {
                        Skipped++;
                        log.Append("\n  [skip] 建造栏槽位越界：item=").Append(o.itemId)
                           .Append(" cat=").Append(o.category).Append(" slot=").Append(o.slot);
                        continue;
                    }
                    ItemProto proto = o.visible == 0 ? null : LDB.items.Select(o.itemId);
                    protos[o.category, o.slot] = proto;
                    AppliedBuildBar++;
                }
                // 触发一次重绘/重取当前分类（UI 不存在时静默失败）
                try
                {
                    UIBuildMenu menu = UIRoot.instance != null && UIRoot.instance.uiGame != null
                        ? UIRoot.instance.uiGame.buildMenu : null;
                    if (menu != null && menu.currentCategory >= 0 && menu.currentCategory < protos.GetLength(0))
                    {
                        menu.SetCurrentCategory(menu.currentCategory);
                    }
                }
                catch
                {
                }
            }
            catch (Exception ex)
            {
                log.Append("\n  [error] 建造栏应用失败：").Append(ex.Message);
            }
        }

        // ------------------------------------------------------------- item grid
        private static void ApplyItemGrid(ItemGridDto[] list, StringBuilder log)
        {
            if (list == null || list.Length == 0)
            {
                return;
            }
            for (int i = 0; i < list.Length; i++)
            {
                ItemGridDto o = list[i];
                if (o == null || o.itemId <= 0)
                {
                    Skipped++;
                    continue;
                }
                ItemProto item = LDB.items != null ? LDB.items.Select(o.itemId) : null;
                if (item == null)
                {
                    Skipped++;
                    log.Append("\n  [skip] 物品 ").Append(o.itemId).Append(" 不存在");
                    continue;
                }
                if (o.visible == 0)
                {
                    item.GridIndex = 0;
                    AppliedItemGrid++;
                    continue;
                }
                if (o.page < 0 || o.row < 0 || o.row >= 8 || o.col < 0 || o.col >= 14)
                {
                    Skipped++;
                    log.Append("\n  [skip] 筛选器格位越界：item=").Append(o.itemId)
                       .Append(" page=").Append(o.page).Append(" row=").Append(o.row).Append(" col=").Append(o.col);
                    continue;
                }
                item.GridIndex = o.page * 1000 + (o.row + 1) * 100 + (o.col + 1);
                AppliedItemGrid++;
            }
            // 尝试刷新选择器（UI 未创建时无副作用）
            try
            {
                UIItemPicker picker = UIRoot.instance != null && UIRoot.instance.uiGame != null
                    ? UIRoot.instance.uiGame.itemPicker : null;
                if (picker != null)
                {
                    MethodInfo refresh = typeof(UIItemPicker).GetMethod("RefreshIcons",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (refresh != null)
                    {
                        refresh.Invoke(picker, null);
                    }
                }
            }
            catch
            {
            }
        }
    }
}
