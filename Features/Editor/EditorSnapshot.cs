using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DSPMechDawn.Data;
using DSPMechDawn.Features.ItemPicker;
using DSPMechDawn.Features.RecipeTabs;
using UnityEngine;

namespace DSPMechDawn.Features.Editor
{
    /// <summary>
    /// 运行期 LDB → editor-snapshot.json（只读快照）。
    /// 覆盖：物品 / 配方 / 科技 / 建造栏分配 / 筛选器格位 / 页签现状。
    /// 手写 JSON（游戏进程内无 Newtonsoft），UTF-8 无 BOM。
    /// </summary>
    internal static class EditorSnapshot
    {
        internal const int SchemaVersion = 1;

        internal static string Export(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                path = EditorConfig.ResolveSnapshotPath();
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string fingerprint = ComputeFingerprint();
            StringBuilder sb = new StringBuilder(512 * 1024);
            sb.Append("{\n");
            sb.Append("  \"schemaVersion\": ").Append(SchemaVersion).Append(",\n");
            AppendStringField(sb, "gameVersion", Application.version, "  ");
            AppendStringField(sb, "modVersion", MechDawnConst.Version, "  ");
            AppendStringField(sb, "exportedAt", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"), "  ");
            AppendStringField(sb, "fingerprint", "sha256:" + fingerprint, "  ");
            sb.Append("  \"counts\": { ");
            sb.Append("\"items\": ").Append(CountItems()).Append(", ");
            sb.Append("\"recipes\": ").Append(CountRecipes()).Append(", ");
            sb.Append("\"techs\": ").Append(CountTechs());
            sb.Append(" },\n");
            AppendItems(sb);
            sb.Append(",\n");
            AppendRecipes(sb);
            sb.Append(",\n");
            AppendTechs(sb);
            sb.Append(",\n");
            AppendBuildBar(sb);
            sb.Append(",\n");
            AppendItemGrid(sb);
            sb.Append(",\n");
            AppendReplicatorLayout(sb);
            sb.Append(",\n");
            AppendItemPickerLayout(sb);
            sb.Append(",\n");
            AppendTabs(sb);
            sb.Append("\n}\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Plugin.Log.LogInfo("[Editor] 已导出快照：" + path + "（" + sb.Length + " chars，指纹 " + fingerprint + "）");
            return path;
        }

        // ---------------------------------------------------------------- items
        private static void AppendItems(StringBuilder sb)
        {
            sb.Append("  \"items\": [");
            ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
            bool first = true;
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    ItemProto it = all[i];
                    if (it == null)
                    {
                        continue;
                    }
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append("\n    { \"id\": ").Append(it.ID);
                    AppendStringFieldInline(sb, "name", it.name);
                    AppendStringFieldInline(sb, "iconPath", it.IconPath ?? string.Empty);
                    sb.Append(", \"isFluid\": ").Append(it.IsFluid ? "true" : "false");
                    sb.Append(", \"stackSize\": ").Append(it.StackSize);
                    sb.Append(", \"type\": ").Append((int)it.Type);
                    sb.Append(", \"gridIndex\": ").Append(it.GridIndex);
                    sb.Append(", \"buildIndex\": ").Append(it.BuildIndex);
                    sb.Append(", \"isMod\": ").Append(IsModItem(it.ID) ? "true" : "false");
                    sb.Append(" }");
                }
            }
            sb.Append("\n  ]");
        }

        // -------------------------------------------------------------- recipes
        private static void AppendRecipes(StringBuilder sb)
        {
            sb.Append("  \"recipes\": [");
            RecipeProto[] all = LDB.recipes != null ? LDB.recipes.dataArray : null;
            bool first = true;
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    RecipeProto r = all[i];
                    if (r == null)
                    {
                        continue;
                    }
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append("\n    { \"id\": ").Append(r.ID);
                    AppendStringFieldInline(sb, "name", r.name);
                    sb.Append(", \"type\": ").Append((int)r.Type);
                    AppendStringFieldInline(sb, "typeName", r.Type.ToString());
                    sb.Append(", \"timeSpend\": ").Append(r.TimeSpend);
                    sb.Append(", \"handcraft\": ").Append(r.Handcraft ? "true" : "false");
                    sb.Append(", \"gridIndex\": ").Append(r.GridIndex);
                    sb.Append(", \"preTechId\": ").Append(r.preTech != null ? r.preTech.ID : 0);
                    AppendIntArrayField(sb, "items", r.Items);
                    AppendIntArrayField(sb, "itemCounts", r.ItemCounts);
                    AppendIntArrayField(sb, "results", r.Results);
                    AppendIntArrayField(sb, "resultCounts", r.ResultCounts);
                    sb.Append(", \"isMod\": ").Append(IsModRecipe(r.ID) ? "true" : "false");
                    sb.Append(", \"enabled\": ").Append(r.GridIndex > 0 ? "true" : "false");
                    sb.Append(" }");
                }
            }
            sb.Append("\n  ]");
        }

        // ---------------------------------------------------------------- techs
        private static void AppendTechs(StringBuilder sb)
        {
            sb.Append("  \"techs\": [");
            TechProto[] all = LDB.techs != null ? LDB.techs.dataArray : null;
            bool first = true;
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    TechProto t = all[i];
                    if (t == null)
                    {
                        continue;
                    }
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append("\n    { \"id\": ").Append(t.ID);
                    AppendStringFieldInline(sb, "name", t.name);
                    sb.Append(", \"page\": ").Append(t.page);
                    sb.Append(", \"x\": ").Append(F(t.Position.x));
                    sb.Append(", \"y\": ").Append(F(t.Position.y));
                    AppendIntArrayField(sb, "preTechs", t.PreTechs);
                    AppendIntArrayField(sb, "preTechsImplicit", t.PreTechsImplicit);
                    AppendIntArrayField(sb, "unlockRecipes", t.UnlockRecipes);
                    sb.Append(", \"hashNeeded\": ").Append(t.HashNeeded);
                    sb.Append(", \"isHidden\": ").Append(t.IsHiddenTech ? "true" : "false");
                    sb.Append(", \"isLabTech\": ").Append(t.IsLabTech ? "true" : "false");
                    sb.Append(", \"isMod\": ").Append(IsModTech(t.ID) ? "true" : "false");
                    sb.Append(" }");
                }
            }
            sb.Append("\n  ]");
        }

        // -------------------------------------------------------------- build bar
        private static void AppendBuildBar(StringBuilder sb)
        {
            sb.Append("  \"buildBar\": {");
            sb.Append("\n    \"assignments\": [");
            bool first = true;
            // 运行期真值是 UIBuildMenu.protos（0.8.4 起 BuildIndex 只是新档种子），优先导出 protos。
            bool usedProtos = false;
            try
            {
                System.Reflection.FieldInfo protosField = typeof(UIBuildMenu).GetField(
                    "protos", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                ItemProto[,] protos = protosField != null ? protosField.GetValue(null) as ItemProto[,] : null;
                if (protos != null)
                {
                    usedProtos = true;
                    for (int cat = 0; cat < protos.GetLength(0); cat++)
                    {
                        for (int slot = 0; slot < protos.GetLength(1); slot++)
                        {
                            ItemProto it = protos[cat, slot];
                            if (it == null)
                            {
                                continue;
                            }
                            if (!first)
                            {
                                sb.Append(',');
                            }
                            first = false;
                            sb.Append("\n      { \"itemId\": ").Append(it.ID);
                            AppendStringFieldInline(sb, "itemName", it.name);
                            sb.Append(", \"category\": ").Append(cat);
                            sb.Append(", \"slot\": ").Append(slot);
                            sb.Append(", \"buildIndex\": ").Append(it.BuildIndex);
                            sb.Append(", \"isMod\": ").Append(IsModItem(it.ID) ? "true" : "false");
                            sb.Append(", \"visible\": true }");
                        }
                    }
                }
            }
            catch
            {
                usedProtos = false;
            }
            if (!usedProtos)
            {
                ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        ItemProto it = all[i];
                        if (it == null || it.BuildIndex <= 0)
                        {
                            continue;
                        }
                        int bi = it.BuildIndex;
                        int cat = bi / 100;
                        int slot = bi % 100;
                        if (!first)
                        {
                            sb.Append(',');
                        }
                        first = false;
                        sb.Append("\n      { \"itemId\": ").Append(it.ID);
                        AppendStringFieldInline(sb, "itemName", it.name);
                        sb.Append(", \"category\": ").Append(cat);
                        sb.Append(", \"slot\": ").Append(slot);
                        sb.Append(", \"buildIndex\": ").Append(bi);
                        sb.Append(", \"isMod\": ").Append(IsModItem(it.ID) ? "true" : "false");
                        sb.Append(", \"visible\": true }");
                    }
                }
            }
            sb.Append("\n    ],");
            sb.Append("\n    \"categories\": [");
            bool firstCat = true;
            try
            {
                UIBuildMenu menu = UIRoot.instance != null && UIRoot.instance.uiGame != null
                    ? UIRoot.instance.uiGame.buildMenu : null;
                if (menu != null && menu.categoryTips != null)
                {
                    for (int i = 0; i < menu.categoryTips.Length; i++)
                    {
                        UnityEngine.UI.Text t = menu.categoryTips[i];
                        if (t == null)
                        {
                            continue;
                        }
                        if (!firstCat)
                        {
                            sb.Append(',');
                        }
                        firstCat = false;
                        sb.Append("\n      { \"index\": ").Append(i);
                        AppendStringFieldInline(sb, "name", string.IsNullOrEmpty(t.text) ? ("分类" + i) : t.text);
                        sb.Append(" }");
                    }
                }
            }
            catch
            {
            }
            sb.Append("\n    ]");
            sb.Append("\n  }");
        }

        // -------------------------------------------------------------- itemGrid
        private static void AppendItemGrid(StringBuilder sb)
        {
            sb.Append("  \"itemGrid\": [");
            ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
            bool first = true;
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    ItemProto it = all[i];
                    if (it == null || it.GridIndex < 1101)
                    {
                        continue;
                    }
                    int gi = it.GridIndex;
                    int page = gi / 1000;
                    int row = (gi - page * 1000) / 100 - 1;
                    int col = gi % 100 - 1;
                    if (row < 0 || row >= 8 || col < 0 || col >= 14)
                    {
                        continue;
                    }
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append("\n    { \"itemId\": ").Append(it.ID);
                    AppendStringFieldInline(sb, "name", it.name);
                    sb.Append(", \"page\": ").Append(page);
                    sb.Append(", \"row\": ").Append(row);
                    sb.Append(", \"col\": ").Append(col);
                    sb.Append(", \"gridIndex\": ").Append(gi);
                    sb.Append(", \"isMod\": ").Append(IsModItem(it.ID) ? "true" : "false");
                    sb.Append(" }");
                }
            }
            sb.Append("\n  ]");
        }

        // --------------------------------------------- replicator actual layout
        /// <summary>
        /// 合成器 4 页的「实际显示槽位」：全部由 GridIndex 千位决定页、row/col 决定格。
        /// </summary>
        private static void AppendReplicatorLayout(StringBuilder sb)
        {
            sb.Append("  \"replicatorLayout\": [");
            bool firstPage = true;
            for (int page = 1; page <= 4; page++)
            {
                if (!firstPage)
                {
                    sb.Append(',');
                }
                firstPage = false;
                int[] slots = new int[112];
                try
                {
                    RecipeCategory category = page == 1 ? RecipeCategory.Items
                        : (page == 2 ? RecipeCategory.Buildings
                        : (page == 3 ? RecipeCategory.Smelt : RecipeCategory.Chemical));
                    List<List<RecipeProto>> pages = RecipeCategoryLayout.BuildGridPages(category, false);
                    if (pages != null && pages.Count > 0 && pages[0] != null)
                    {
                        List<RecipeProto> pageData = pages[0];
                        int n = Math.Min(pageData.Count, 112);
                        for (int i = 0; i < n; i++)
                        {
                            if (pageData[i] != null)
                            {
                                slots[i] = pageData[i].ID;
                            }
                        }
                    }
                }
                catch
                {
                }
                sb.Append("\n    { \"page\": ").Append(page).Append(", \"slots\": [");
                for (int i = 0; i < slots.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(", ");
                    }
                    sb.Append(slots[i]);
                }
                sb.Append("] }");
            }
            sb.Append("\n  ]");
        }

        // ------------------------------------------- item picker actual layout
        /// <summary>筛选器「机械黎明」页（内部页号 9）的实际顺序：MOD 物品按 (GridIndex, ID) 排序后顺序填充。</summary>
        private static void AppendItemPickerLayout(StringBuilder sb)
        {
            sb.Append("  \"itemPickerLayout\": [");
            bool first = true;
            try
            {
                List<ItemProto> list = new List<ItemProto>();
                ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        ItemProto it = all[i];
                        if (it == null || it.GridIndex < 1101)
                        {
                            continue;
                        }
                        int id = it.ID;
                        bool isMod = (id >= 6100 && id <= 6199) || (id >= 2701 && id <= 2713);
                        if (!isMod)
                        {
                            continue;
                        }
                        list.Add(it);
                    }
                }
                list.Sort(delegate (ItemProto a, ItemProto b)
                {
                    if (a.GridIndex != b.GridIndex)
                    {
                        return a.GridIndex.CompareTo(b.GridIndex);
                    }
                    return a.ID.CompareTo(b.ID);
                });
                for (int i = 0; i < list.Count; i++)
                {
                    if (!first)
                    {
                        sb.Append(", ");
                    }
                    first = false;
                    sb.Append(list[i].ID);
                }
            }
            catch
            {
            }
            sb.Append("]");
        }

        // ------------------------------------------------------------ tabs (现状)
        private static void AppendTabs(StringBuilder sb)
        {
            sb.Append("  \"tabs\": {");

            // 合成器：名称/图标优先取实际 UI（若窗口已创建），否则用配置/默认值。
            sb.Append("\n    \"replicator\": [");
            UiTabDef[] repTabs = EditorTabs.ReplicatorTabs;
            bool firstRep = true;
            for (int i = 0; i < repTabs.Length; i++)
            {
                if (!firstRep)
                {
                    sb.Append(',');
                }
                firstRep = false;
                int page = repTabs[i].PageIndex > 0 ? repTabs[i].PageIndex : i + 1;
                UIButton btn = RecipeTabUi.GetTabButton(page);
                string name = FirstNonEmpty(RecipeTabUi.GetTabText(btn), repTabs[i].Name, "页签" + page);
                string uiIcon = RecipeTabUi.GetTabIconName(btn);
                string icon = FirstNonEmpty(IsRoundTripIconKey(uiIcon) ? uiIcon : null,
                    FirstNonEmpty(repTabs[i].Icon, RecipeTabUi.GetDefaultIconName(page), string.Empty), string.Empty);
                sb.Append("\n      ");
                AppendTab(sb, name, icon, page, 0, repTabs[i].Visible != 0);
            }
            sb.Append("\n    ],");

            // 物品筛选器：同上。
            sb.Append("\n    \"itemPicker\": [");
            UiTabDef[] ipTabs = EditorTabs.ItemPickerTabs;
            bool firstIp = true;
            for (int i = 0; i < ipTabs.Length; i++)
            {
                if (!firstIp)
                {
                    sb.Append(',');
                }
                firstIp = false;
                int page = ipTabs[i].PageIndex > 0 ? ipTabs[i].PageIndex : i + 1;
                UIButton btn = ItemPickerPageUi.GetTabButton(page);
                string name = FirstNonEmpty(RecipeTabUi.GetTabText(btn), ipTabs[i].Name, "页签" + page);
                string uiIcon = RecipeTabUi.GetTabIconName(btn);
                string icon = FirstNonEmpty(IsRoundTripIconKey(uiIcon) ? uiIcon : null,
                    FirstNonEmpty(ipTabs[i].Icon, ItemPickerPageUi.GetDefaultIconName(page), string.Empty), string.Empty);
                sb.Append("\n      ");
                AppendTab(sb, name, icon, page, 0, ipTabs[i].Visible != 0);
            }
            sb.Append("\n    ],");

            sb.Append("\n    \"machinePickers\": [");
            bool first = true;
            try
            {
                ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
                Dictionary<int, List<int>> groups = new Dictionary<int, List<int>>();
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        ItemProto it = all[i];
                        if (it == null || it.prefabDesc == null || !it.prefabDesc.isAssembler)
                        {
                            continue;
                        }
                        int key = (int)it.prefabDesc.assemblerRecipeType;
                        List<int> list;
                        if (!groups.TryGetValue(key, out list))
                        {
                            list = new List<int>();
                            groups[key] = list;
                        }
                        list.Add(it.ID);
                    }
                }
                foreach (KeyValuePair<int, List<int>> kv in groups)
                {
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append("\n      { \"key\": ");
                    AppendJsonString(sb, ((ERecipeType)kv.Key).ToString());
                    sb.Append(", \"buildingIds\": [");
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        if (i > 0)
                        {
                            sb.Append(", ");
                        }
                        sb.Append(kv.Value[i]);
                    }
                    sb.Append("], \"tabs\": [ ");
                    AppendTab(sb, "全部", string.Empty, 0, kv.Key, true);
                    sb.Append(" ] }");
                }
            }
            catch
            {
            }
            sb.Append("\n    ]");
            sb.Append("\n  }");
        }

        /// <summary>只有数字/物品名/Icons 路径能通过 ResolveSprite 回填，通用 sprite 名（factory-icon 等）导出无意义。</summary>
        private static bool IsRoundTripIconKey(string icon)
        {
            if (string.IsNullOrWhiteSpace(icon))
            {
                return false;
            }
            string key = icon.Trim();
            int itemId;
            if (int.TryParse(key, out itemId))
            {
                return true;
            }
            return key.StartsWith("item_", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("Icons/", StringComparison.OrdinalIgnoreCase);
        }

        private static string FirstNonEmpty(string a, string b, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(a))
            {
                return a;
            }
            if (!string.IsNullOrWhiteSpace(b))
            {
                return b;
            }
            return fallback ?? string.Empty;
        }

        private static void AppendTab(StringBuilder sb, string name, string icon, int pageIndex, int filter, bool visible)
        {
            sb.Append("{ \"name\": ");
            AppendJsonString(sb, name);
            sb.Append(", \"icon\": ");
            AppendJsonString(sb, icon ?? string.Empty);
            sb.Append(", \"pageIndex\": ").Append(pageIndex);
            sb.Append(", \"filter\": ").Append(filter);
            sb.Append(", \"visible\": ").Append(visible ? "true" : "false");
            sb.Append(" }");
        }

        // ------------------------------------------------------------- utilities
        internal static string ComputeFingerprint()
        {
            try
            {
                List<int> ids = new List<int>(1024);
                if (LDB.items != null)
                {
                    foreach (ItemProto p in LDB.items.dataArray)
                    {
                        if (p != null) ids.Add(p.ID);
                    }
                }
                if (LDB.recipes != null)
                {
                    foreach (RecipeProto p in LDB.recipes.dataArray)
                    {
                        if (p != null) ids.Add(p.ID + 1000000);
                    }
                }
                if (LDB.techs != null)
                {
                    foreach (TechProto p in LDB.techs.dataArray)
                    {
                        if (p != null) ids.Add(p.ID + 2000000);
                    }
                }
                ids.Sort();
                StringBuilder s = new StringBuilder();
                s.Append(Application.version).Append('|').Append(MechDawnConst.Version).Append('|');
                for (int i = 0; i < ids.Count; i++)
                {
                    s.Append(ids[i]).Append(',');
                }
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(s.ToString()));
                    StringBuilder hex = new StringBuilder(hash.Length * 2);
                    for (int i = 0; i < hash.Length; i++)
                    {
                        hex.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                    }
                    return hex.ToString();
                }
            }
            catch
            {
                return "unavailable";
            }
        }

        internal static int CountItems()
        {
            int n = 0;
            if (LDB.items != null)
            {
                foreach (ItemProto p in LDB.items.dataArray)
                {
                    if (p != null) n++;
                }
            }
            return n;
        }

        internal static int CountRecipes()
        {
            int n = 0;
            if (LDB.recipes != null)
            {
                foreach (RecipeProto p in LDB.recipes.dataArray)
                {
                    if (p != null) n++;
                }
            }
            return n;
        }

        internal static int CountTechs()
        {
            int n = 0;
            if (LDB.techs != null)
            {
                foreach (TechProto p in LDB.techs.dataArray)
                {
                    if (p != null) n++;
                }
            }
            return n;
        }

        internal static bool IsModItem(int id)
        {
            return (id >= 6100 && id <= 6199) || (id >= 2701 && id <= 2714);
        }

        internal static bool IsModRecipe(int id)
        {
            return id >= 8001 && id <= 8999;
        }

        internal static bool IsModTech(int id)
        {
            return id >= 1905 && id <= 1999;
        }

        private static string F(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static void AppendStringField(StringBuilder sb, string key, string value, string indent)
        {
            sb.Append(indent).Append('"').Append(key).Append("\": ");
            AppendJsonString(sb, value ?? string.Empty);
            sb.Append(",\n");
        }

        private static void AppendStringFieldInline(StringBuilder sb, string key, string value)
        {
            sb.Append(", \"").Append(key).Append("\": ");
            AppendJsonString(sb, value ?? string.Empty);
        }

        private static void AppendIntArrayField(StringBuilder sb, string key, int[] arr)
        {
            sb.Append(", \"").Append(key).Append("\": [");
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(arr[i]);
                }
            }
            sb.Append(']');
        }

        internal static void AppendJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (s != null)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < ' ')
                            {
                                sb.Append("\\u").Append(((int)c).ToString("x4"));
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }
}
