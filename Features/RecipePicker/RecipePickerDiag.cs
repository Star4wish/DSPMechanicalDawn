using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.RecipePicker
{
    /// <summary>
    /// 配方 UI 诊断（task-5：用户第 2 轮反馈 1/2/3/4/5/9 项）。
    ///
    /// 为什么需要它：配方页/选择器的错位、重复、隐藏全部由「配方 GridIndex → 槽位」推导，
    /// 只有把运行期 `LDB.recipes.dataArray` 与引擎实际填出的 8×14 数组一起 dump 出来，
    /// 才能区分「数据层撞格（两条配方抢同一格）」「我们清页清错」「页号不可达」这三种完全不同的病。
    ///
    /// 命令（DevConsole，写 devcmd.txt）：
    ///   recipepages            → 合成器 第 1/2/3 页逐槽 dump + 期望/实际差异 + 撞格清单 → _dev\recipepages.txt
    ///   auditrecipes           → 全量配方审计：页分布 / GridIndex 撞格（谁赢谁被盖）/ 不可达页配方 → _dev\auditrecipes.txt
    ///   picker                 → 机器配方选择器状态（filter/currentType/数组/该 filter 下不可达配方）
    ///   pickeropen [filter]    → 程序化打开选择器（默认 filter=1 Smelt），用于无人值守取证
    ///   pickerclose
    ///   jumptest &lt;recipeId&gt;  → 复现「点击配方里的物品跳转」路径：SetSelectedRecipe(id) 后看选中/页号/槽位
    ///
    /// 全部只读：不改配方数据、不改 UI 状态（只临时改 currentType 复页，结束复位到 1）。
    /// </summary>
    internal static class RecipePickerDiag
    {
        internal const int Cols = 14;
        internal const int Rows = 8;
        internal const int CellCount = Cols * Rows;

        private static readonly FieldInfo FRepCurrentType = AccessTools.Field(typeof(UIReplicatorWindow), "currentType");
        private static readonly FieldInfo FRepIndex = AccessTools.Field(typeof(UIReplicatorWindow), "recipeIndexArray");
        private static readonly FieldInfo FRepState = AccessTools.Field(typeof(UIReplicatorWindow), "recipeStateArray");
        private static readonly FieldInfo FRepProto = AccessTools.Field(typeof(UIReplicatorWindow), "recipeProtoArray");
        private static readonly FieldInfo FRepSelected = AccessTools.Field(typeof(UIReplicatorWindow), "selectedRecipe");
        private static readonly FieldInfo FRepMouseIndex = AccessTools.Field(typeof(UIReplicatorWindow), "mouseRecipeIndex");
        private static readonly MethodInfo MRepRefresh = AccessTools.Method(typeof(UIReplicatorWindow), "RefreshRecipeIcons");
        private static readonly MethodInfo MRepSetSelected = AccessTools.Method(typeof(UIReplicatorWindow), "SetSelectedRecipe");

        private static readonly FieldInfo FPickFilter = AccessTools.Field(typeof(UIRecipePicker), "filter");
        private static readonly FieldInfo FPickCurrentType = AccessTools.Field(typeof(UIRecipePicker), "currentType");
        private static readonly FieldInfo FPickIndex = AccessTools.Field(typeof(UIRecipePicker), "indexArray");
        private static readonly FieldInfo FPickProto = AccessTools.Field(typeof(UIRecipePicker), "protoArray");

        internal static string RecipePagesFile { get { return Path.Combine(DevConsole.DevDir, "recipepages.txt"); } }

        internal static string AuditFile { get { return Path.Combine(DevConsole.DevDir, "auditrecipes.txt"); } }

        // ==================================================================
        // 工具
        // ==================================================================

        internal static UIReplicatorWindow ResolveReplicator()
        {
            try
            {
                if (UIRoot.instance != null && UIRoot.instance.uiGame != null)
                {
                    return UIRoot.instance.uiGame.replicator;
                }
            }
            catch
            {
            }
            return null;
        }

        private static UIRecipePicker ResolvePicker()
        {
            try
            {
                if (UIRoot.instance != null && UIRoot.instance.uiGame != null)
                {
                    return UIRoot.instance.uiGame.recipePicker;
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>GridIndex → 页/行/列/槽位（与引擎口径完全一致：GameFull.cs:522228-522235）。</summary>
        internal static bool TrySlot(int gridIndex, out int page, out int row, out int col, out int slot)
        {
            page = gridIndex / 1000;
            row = (gridIndex - page * 1000) / 100 - 1;
            col = gridIndex % 100 - 1;
            if (row < 0 || col < 0 || row >= Rows || col >= Cols)
            {
                slot = -1;
                return false;
            }
            slot = row * Cols + col;
            return true;
        }

        internal static string RecipeBrief(RecipeProto r)
        {
            if (r == null)
            {
                return "-";
            }
            string name;
            try
            {
                name = r.Name.Translate();
            }
            catch
            {
                name = r.Name;
            }
            if (string.IsNullOrEmpty(name))
            {
                name = r.name;
            }
            return string.Format("{0}({1},T{2},G{3})", r.ID, name, (byte)r.Type, r.GridIndex);
        }

        internal static string Origin(int recipeId)
        {
            if (recipeId >= 8001 && recipeId <= 8999)
            {
                return "MOD";
            }
            if (recipeId > 0 && recipeId < 1000)
            {
                return "原版";
            }
            return "其它";
        }

        private static bool Unlocked(RecipeProto r)
        {
            GameHistoryData history = GameMain.history;
            return history == null || history.RecipeUnlocked(r.ID);
        }

        private static RecipeProto[] AllRecipes()
        {
            return LDB.recipes != null ? LDB.recipes.dataArray : null;
        }

        // ==================================================================
        // ① 合成器 3 页逐槽 dump（issue 2/3/5 取证）
        // ==================================================================

        internal static void DumpReplicator(StringBuilder output)
        {
            UIReplicatorWindow win = ResolveReplicator();
            if (win == null)
            {
                output.AppendLine("  合成窗口不存在（先 openui replicator）");
                return;
            }
            uint[] indexArray = FRepIndex != null ? FRepIndex.GetValue(win) as uint[] : null;
            RecipeProto[] protoArray = FRepProto != null ? FRepProto.GetValue(win) as RecipeProto[] : null;
            if (indexArray == null || protoArray == null)
            {
                output.AppendLine("  合成窗口私有数组未就绪（等 1–2 秒再执行）");
                return;
            }
            RecipeProto[] all = AllRecipes();
            if (all == null)
            {
                output.AppendLine("  LDB.recipes 未就绪");
                return;
            }
            bool instant = win.isInstantItem;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("===== 合成器配方页 dump " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            sb.AppendLine("recipeIndexArray.Length=" + indexArray.Length + " recipeProtoArray.Length=" + protoArray.Length
                + " isInstantItem=" + instant);

            // ---- 1. 数据层页分布 + 撞格 ----
            Dictionary<int, List<RecipeProto>> byGrid = new Dictionary<int, List<RecipeProto>>();
            int displayable = 0;
            int[] pageCount = new int[16];
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto r = all[i];
                if (r == null || r.GridIndex < 1101)
                {
                    continue;
                }
                displayable++;
                int page = r.GridIndex / 1000;
                if (page >= 0 && page < pageCount.Length)
                {
                    pageCount[page]++;
                }
                List<RecipeProto> list;
                if (!byGrid.TryGetValue(r.GridIndex, out list))
                {
                    list = new List<RecipeProto>(2);
                    byGrid[r.GridIndex] = list;
                }
                list.Add(r);
            }
            sb.AppendLine("可显示配方（GridIndex>=1101）=" + displayable);
            sb.AppendLine("数据层页分布（页号=GridIndex/1000）：");
            for (int p = 0; p < pageCount.Length; p++)
            {
                if (pageCount[p] > 0)
                {
                    sb.AppendLine(string.Format("  页 {0}: {1} 条", p, pageCount[p]));
                }
            }

            sb.AppendLine();
            sb.AppendLine("---- 撞格（同一 GridIndex 有多条配方；引擎按 dataArray 顺序 = 后面的赢）----");
            int collisionGroups = 0;
            int shadowedVanilla = 0;
            List<int> grids = new List<int>(byGrid.Keys);
            grids.Sort();
            foreach (int grid in grids)
            {
                List<RecipeProto> list = byGrid[grid];
                if (list.Count < 2)
                {
                    continue;
                }
                collisionGroups++;
                RecipeProto winner = list[list.Count - 1];
                sb.Append("  G" + grid + " (页" + (grid / 1000) + ") 赢家=" + RecipeBrief(winner) + " | 被盖=");
                for (int i = 0; i < list.Count - 1; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(", ");
                    }
                    sb.Append(RecipeBrief(list[i]));
                    if (Origin(list[i].ID) == "原版" && Unlocked(list[i]))
                    {
                        shadowedVanilla++;
                    }
                }
                sb.AppendLine();
            }
            sb.AppendLine("撞格组数=" + collisionGroups + "，其中「已解锁原版配方被 MOD 配方盖掉」=" + shadowedVanilla + " 条");

            // ---- 2. 逐页 dump（实际数组）----
            int originalType = 1;
            try
            {
                object ct = FRepCurrentType != null ? FRepCurrentType.GetValue(win) : null;
                if (ct is int)
                {
                    originalType = (int)ct;
                }
            }
            catch
            {
            }

            foreach (int page in new int[] { 1, 2, 3 })
            {
                try
                {
                    // 复现「引擎按该页刷新 + 本 MOD 后置修正」后的真实数组
                    if (FRepCurrentType != null)
                    {
                        FRepCurrentType.SetValue(win, page);
                    }
                    if (MRepRefresh != null)
                    {
                        MRepRefresh.Invoke(win, null);
                    }
                    sb.AppendLine();
                    sb.AppendLine("---- 页 " + page + " 实际槽位（row,col → slot: 配方）----");
                    int nonEmpty = 0;
                    for (int slot = 0; slot < CellCount && slot < protoArray.Length; slot++)
                    {
                        RecipeProto r = protoArray[slot];
                        if (r == null || indexArray[slot] == 0u)
                        {
                            continue;
                        }
                        nonEmpty++;
                        sb.AppendLine(string.Format("  ({0},{1}) slot={2}: {3}",
                            slot / Cols, slot % Cols, slot, RecipeBrief(r)));
                    }
                    sb.AppendLine("  页 " + page + " 非空格=" + nonEmpty);
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  页 " + page + " dump 异常：" + ex.GetType().Name + ": " + ex.Message);
                }
            }

            // ---- 3. 缺失/多余 ----
            try
            {
                if (FRepCurrentType != null)
                {
                    FRepCurrentType.SetValue(win, 1);
                }
                if (MRepRefresh != null)
                {
                    MRepRefresh.Invoke(win, null);
                }
                HashSet<int> present = new HashSet<int>();
                for (int slot = 0; slot < CellCount && slot < protoArray.Length; slot++)
                {
                    if (protoArray[slot] != null)
                    {
                        present.Add(protoArray[slot].ID);
                    }
                }
                sb.AppendLine();
                sb.AppendLine("---- 本应显示在第 1 页、实际不在数组里的配方（页1=GridIndex 11xx）----");
                int missing = 0;
                for (int i = 0; i < all.Length; i++)
                {
                    RecipeProto r = all[i];
                    if (r == null || r.GridIndex < 1101 || !Unlocked(r))
                    {
                        continue;
                    }
                    if (r.GridIndex / 1000 != 1)
                    {
                        continue;
                    }
                    if (present.Contains(r.ID))
                    {
                        continue;
                    }
                    missing++;
                    sb.AppendLine("  缺失 " + RecipeBrief(r) + " [" + Origin(r.ID) + "]"
                        + (Features.RecipeTabs.SmeltRecipeClassifier.IsSmelting(r) ? " (熔炼类→应在熔炼页)" : " ←需排查"));
                }
                sb.AppendLine("  缺失合计=" + missing);
            }
            catch (Exception ex)
            {
                sb.AppendLine("  缺失分析异常：" + ex.GetType().Name + ": " + ex.Message);
            }

            try
            {
                if (FRepCurrentType != null)
                {
                    FRepCurrentType.SetValue(win, originalType);
                }
                if (MRepRefresh != null)
                {
                    MRepRefresh.Invoke(win, null);
                }
            }
            catch
            {
            }

            WriteFile(RecipePagesFile, sb.ToString());
            output.AppendLine("  已导出合成器页 dump → " + RecipePagesFile);
            output.AppendLine(string.Format("  摘要：可显示配方 {0} 条，撞格 {1} 组，被盖原版（已解锁）{2} 条（详见文件）",
                displayable, collisionGroups, shadowedVanilla));
        }

        // ==================================================================
        // ② 全量配方审计（issue 9 取证）
        // ==================================================================

        internal static void AuditRecipes(StringBuilder output)
        {
            RecipeProto[] all = AllRecipes();
            if (all == null)
            {
                output.AppendLine("  LDB.recipes 未就绪");
                return;
            }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("===== 配方全量审计 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            sb.AppendLine("dataArray.Length=" + all.Length + "（ID 区间：原版 <1000，本 MOD 8001–8999）");
            sb.AppendLine();
            sb.AppendLine("---- 1. 不可显示配方（GridIndex<1101）：引擎两个配方 UI 都会跳过 ----");
            int below = 0;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto r = all[i];
                if (r == null || r.GridIndex >= 1101)
                {
                    continue;
                }
                below++;
                sb.AppendLine("  " + RecipeBrief(r) + " [" + Origin(r.ID) + "] Handcraft=" + r.Handcraft
                    + " Explicit=" + r.Explicit);
            }
            sb.AppendLine("  合计=" + below);

            sb.AppendLine();
            sb.AppendLine("---- 2. GridIndex 撞格（同格多条；后者覆盖前者）----");
            Dictionary<int, List<RecipeProto>> byGrid = new Dictionary<int, List<RecipeProto>>();
            Dictionary<int, RecipeProto> order = new Dictionary<int, RecipeProto>();
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto r = all[i];
                if (r == null || r.GridIndex < 1101)
                {
                    continue;
                }
                List<RecipeProto> list;
                if (!byGrid.TryGetValue(r.GridIndex, out list))
                {
                    list = new List<RecipeProto>(2);
                    byGrid[r.GridIndex] = list;
                }
                list.Add(r);
            }
            List<int> grids = new List<int>(byGrid.Keys);
            grids.Sort();
            int groups = 0;
            Dictionary<string, int> loserOrigin = new Dictionary<string, int>();
            foreach (int grid in grids)
            {
                List<RecipeProto> list = byGrid[grid];
                if (list.Count < 2)
                {
                    continue;
                }
                groups++;
                sb.AppendLine("  G" + grid + " 页" + (grid / 1000) + "：");
                for (int i = 0; i < list.Count; i++)
                {
                    bool isWinner = i == list.Count - 1;
                    sb.AppendLine(string.Format("    {0} {1} [{2}] unlocked={3}",
                        isWinner ? "赢家" : "被盖", RecipeBrief(list[i]), Origin(list[i].ID), Unlocked(list[i])));
                    if (!isWinner)
                    {
                        string key = Origin(list[i].ID);
                        int c;
                        loserOrigin.TryGetValue(key, out c);
                        loserOrigin[key] = c + 1;
                    }
                }
            }
            sb.AppendLine("  撞格组数=" + groups);
            foreach (KeyValuePair<string, int> kv in loserOrigin)
            {
                sb.AppendLine("  被盖配方来源统计：" + kv.Key + "=" + kv.Value);
            }

            sb.AppendLine();
            sb.AppendLine("---- 3. 页号分布 / 不可达页（合成器只有 1、2 两页）----");
            Dictionary<int, int> pageCount = new Dictionary<int, int>();
            int unreachable = 0;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto r = all[i];
                if (r == null || r.GridIndex < 1101)
                {
                    continue;
                }
                int page = r.GridIndex / 1000;
                int c;
                pageCount.TryGetValue(page, out c);
                pageCount[page] = c + 1;
                if (page != 1 && page != 2)
                {
                    unreachable++;
                }
            }
            List<int> pages = new List<int>(pageCount.Keys);
            pages.Sort();
            foreach (int p in pages)
            {
                sb.AppendLine("  页 " + p + ": " + pageCount[p] + " 条");
            }
            sb.AppendLine("  不可达页配方数=" + unreachable + "（这些配方在合成器里没有页签可进）");
            if (unreachable > 0)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    RecipeProto r = all[i];
                    if (r == null || r.GridIndex < 1101)
                    {
                        continue;
                    }
                    int page = r.GridIndex / 1000;
                    if (page == 1 || page == 2)
                    {
                        continue;
                    }
                    sb.AppendLine("    不可达 " + RecipeBrief(r) + " [" + Origin(r.ID) + "] unlocked=" + Unlocked(r));
                }
            }

            WriteFile(AuditFile, sb.ToString());
            output.AppendLine("  已导出配方全量审计 → " + AuditFile);
            output.AppendLine(string.Format("  摘要：不可显示 {0} 条，撞格 {1} 组，不可达页 {2} 条（详见文件）",
                below, groups, unreachable));
            foreach (KeyValuePair<string, int> kv in loserOrigin)
            {
                output.AppendLine("  被盖配方来源：" + kv.Key + "=" + kv.Value);
            }
        }

        // ==================================================================
        // ③ 机器配方选择器 dump（issue 1/2 取证）
        // ==================================================================

        internal static void DumpPicker(StringBuilder output)
        {
            UIRecipePicker picker = ResolvePicker();
            if (picker == null)
            {
                output.AppendLine("  UIRecipePicker 不存在（先 openui/机器窗口）");
                return;
            }
            RecipeProto[] protoArray = FPickProto != null ? FPickProto.GetValue(picker) as RecipeProto[] : null;
            uint[] indexArray = FPickIndex != null ? FPickIndex.GetValue(picker) as uint[] : null;
            int currentType = -1;
            try
            {
                object ct = FPickCurrentType != null ? FPickCurrentType.GetValue(picker) : null;
                if (ct is int)
                {
                    currentType = (int)ct;
                }
            }
            catch
            {
            }
            int filter = -1;
            try
            {
                object f = FPickFilter != null ? FPickFilter.GetValue(picker) : null;
                if (f is ERecipeType)
                {
                    filter = (int)(ERecipeType)f;
                }
            }
            catch
            {
            }

            output.AppendLine(string.Format("  UIRecipePicker: active={0} inited={1} filter={2} currentType={3}",
                picker.active, picker.inited, filter, currentType));
            if (protoArray == null || indexArray == null)
            {
                output.AppendLine("  私有数组未就绪（选择器未 _OnCreate？）");
                return;
            }
            output.AppendLine("  indexArray.Length=" + indexArray.Length + "（可见格子按 14×8=112 渲染）");

            int nonEmpty = 0;
            StringBuilder ids = new StringBuilder();
            for (int slot = 0; slot < 112 && slot < protoArray.Length; slot++)
            {
                if (protoArray[slot] == null || indexArray[slot] == 0u)
                {
                    continue;
                }
                nonEmpty++;
                if (ids.Length < 4000)
                {
                    ids.Append(RecipeBrief(protoArray[slot])).Append(' ');
                }
            }
            output.AppendLine("  当前页非空格=" + nonEmpty);
            output.AppendLine("  当前页配方：" + ids.ToString().Trim());

            RecipeProto[] all = AllRecipes();
            if (all == null)
            {
                return;
            }
            // 该 filter 下「原版能看到哪些、我们看得到哪些」
            Dictionary<int, int> pageDist = new Dictionary<int, int>();
            List<RecipeProto> unreachable = new List<RecipeProto>();
            int match = 0;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto r = all[i];
                if (r == null || r.GridIndex < 1101 || !Unlocked(r))
                {
                    continue;
                }
                if (filter >= 0 && (byte)r.Type != (byte)filter)
                {
                    continue;
                }
                match++;
                int page = r.GridIndex / 1000;
                int c;
                pageDist.TryGetValue(page, out c);
                pageDist[page] = c + 1;
                if (page != 1 && page != 2)
                {
                    unreachable.Add(r);
                }
            }
            output.AppendLine("  当前 filter 下已解锁可显示配方=" + match);
            List<int> pages = new List<int>(pageDist.Keys);
            pages.Sort();
            foreach (int p in pages)
            {
                output.AppendLine("    页 " + p + ": " + pageDist[p] + " 条");
            }
            output.AppendLine("  其中「页号 1/2 之外 → 原版翻页按钮永远看不到」=" + unreachable.Count + " 条");
            for (int i = 0; i < unreachable.Count && i < 80; i++)
            {
                output.AppendLine("    不可达 " + RecipeBrief(unreachable[i]));
            }
        }

        internal static void OpenPicker(StringBuilder output, int filter)
        {
            UIRecipePicker picker = ResolvePicker();
            if (picker == null)
            {
                output.AppendLine("  UIRecipePicker 不存在（先进入游戏）");
                return;
            }
            if (!picker.inited)
            {
                output.AppendLine("  UIRecipePicker 未 init，无法打开");
                return;
            }
            if (picker.active)
            {
                output.AppendLine("  选择器已打开（filter=" + (int)GetPickerFilter(picker) + "）");
                return;
            }
            try
            {
                Vector2 pos = new Vector2(-300f, -135f);
                if (UIRoot.instance != null && UIRoot.instance.uiGame != null
                    && UIRoot.instance.uiGame.assemblerWindow != null)
                {
                    pos = UIRoot.instance.uiGame.assemblerWindow.windowTrans.anchoredPosition
                        + new Vector2(-300f, -135f);
                }
                UIRecipePicker.Popup(pos, delegate(RecipeProto r) { }, (ERecipeType)(byte)filter);
                output.AppendLine("  已请求打开选择器 filter=" + filter + "（Popup 调用完成）");
            }
            catch (Exception ex)
            {
                output.AppendLine("  打开选择器失败：" + ex.GetType().Name + ": " + ex.Message);
            }
        }

        internal static void ClosePicker(StringBuilder output)
        {
            try
            {
                UIRecipePicker.Close();
                output.AppendLine("  已请求关闭选择器");
            }
            catch (Exception ex)
            {
                output.AppendLine("  关闭选择器失败：" + ex.Message);
            }
        }

        private static ERecipeType GetPickerFilter(UIRecipePicker picker)
        {
            try
            {
                object f = FPickFilter != null ? FPickFilter.GetValue(picker) : null;
                if (f is ERecipeType)
                {
                    return (ERecipeType)f;
                }
            }
            catch
            {
            }
            return ERecipeType.None;
        }

        // ==================================================================
        // ④ 点击配方内物品跳转测试（issue 4 取证）
        // ==================================================================

        internal static void JumpTest(StringBuilder output, int recipeId)
        {
            UIReplicatorWindow win = ResolveReplicator();
            if (win == null)
            {
                output.AppendLine("  合成窗口不存在（先 openui replicator）");
                return;
            }
            RecipeProto recipe = LDB.recipes.Select(recipeId);
            if (recipe == null)
            {
                output.AppendLine("  配方不存在：" + recipeId);
                return;
            }
            if (MRepSetSelected == null)
            {
                output.AppendLine("  找不到 SetSelectedRecipe 方法");
                return;
            }
            output.AppendLine("  目标配方：" + RecipeBrief(recipe) + " [" + Origin(recipe.ID) + "]");
            output.AppendLine("  数据层页号（GridIndex/1000）=" + (recipe.GridIndex / 1000)
                + ((Features.RecipeTabs.SmeltRecipeClassifier.IsSmelting(recipe)) ? "，熔炼类=是" : "，熔炼类=否"));
            try
            {
                MRepSetSelected.Invoke(win, new object[] { recipe, true });
            }
            catch (Exception ex)
            {
                output.AppendLine("  SetSelectedRecipe 抛异常：" + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            int currentType = -1;
            try
            {
                object ct = FRepCurrentType != null ? FRepCurrentType.GetValue(win) : null;
                if (ct is int)
                {
                    currentType = (int)ct;
                }
            }
            catch
            {
            }
            int mouseRecipeIndex = -1;
            try
            {
                object mi = FRepMouseIndex != null ? FRepMouseIndex.GetValue(win) : null;
                if (mi is int)
                {
                    mouseRecipeIndex = (int)mi;
                }
            }
            catch
            {
            }
            RecipeProto selected = null;
            try
            {
                selected = FRepSelected != null ? FRepSelected.GetValue(win) as RecipeProto : null;
            }
            catch
            {
            }
            bool pass = selected != null && selected.ID == recipe.ID;
            output.AppendLine(string.Format("  跳转结果：currentType={0} mouseRecipeIndex={1} selectedRecipe={2} → {3}",
                currentType, mouseRecipeIndex, selected == null ? "null" : selected.ID.ToString(),
                pass ? "PASS（选中了目标配方）" : "FAIL（没有选中目标配方）"));
            if (!pass)
            {
                // 补充：目标配方所在槽位到底被谁占了（便于定位是「撞格」还是「被我们清空」）
                int page;
                int row;
                int col;
                int slot;
                if (TrySlot(recipe.GridIndex, out page, out row, out col, out slot))
                {
                    RecipeProto[] protoArray = FRepProto != null ? FRepProto.GetValue(win) as RecipeProto[] : null;
                    RecipeProto occupying = (protoArray != null && slot >= 0 && slot < protoArray.Length) ? protoArray[slot] : null;
                    output.AppendLine(string.Format("  目标槽位：页{0} ({1},{2}) slot={3} 当前占用={4}",
                        page, row, col, slot, RecipeBrief(occupying)));
                }
                else
                {
                    output.AppendLine("  目标配方 GridIndex 不在 8×14 网格内，原版本来就不会为它算槽位");
                }
            }
        }

        // ==================================================================

        private static void WriteFile(string path, string content)
        {
            try
            {
                File.WriteAllText(path, content, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[配方UI诊断] 写文件失败 " + path + "：" + ex.Message);
            }
        }
    }
}
