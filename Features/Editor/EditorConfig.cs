using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

#pragma warning disable 0649 // JsonUtility DTO：字段由反序列化填充，编译器看不到赋值

namespace DSPMechDawn.Features.Editor
{
    // ==================================================================
    // 编辑器 JSON 契约（v1.1 §4.2）。只使用 [Serializable] 类 + 数组，
    // 以兼容游戏进程内的 UnityEngine.JsonUtility（不支持 List/Dictionary）。
    // ==================================================================

    [Serializable]
    public class EditorConfigDto
    {
        public int schemaVersion;
        public string snapshotFingerprint;
        public string gameVersion;
        public string modVersion;
        public RecipeOverrideDto[] recipes;
        public TechPositionDto[] techs;
        public BuildBarAssignmentDto[] buildBar;
        public ItemGridDto[] itemGrid;
        public EditorTabsDto tabs;
        public EditorExportDto export;
        public EditorSourceWriteDto sourceWrite;
    }

    [Serializable]
    public class RecipeOverrideDto
    {
        public int id;
        public int timeSpend;          // >0 = 覆盖
        public int[] itemCounts;       // null/长度不符 = 不覆盖
        public int[] resultCounts;
        public int gridIndex;          // >0 = 覆盖；0 = 不覆盖（停用请用 enabled=2）
        public int applyHandcraft;     // 0 = 不覆盖；1 = 覆盖
        public int handcraft;          // applyHandcraft=1 时生效：0/1
        public int enabled;            // 0 = 不覆盖；1 = 启用；2 = 停用（GridIndex=0 + Handcraft=false）
    }

    [Serializable]
    public class TechPositionDto
    {
        public int id;
        public float x;
        public float y;
    }

    [Serializable]
    public class BuildBarAssignmentDto
    {
        public int itemId;
        public int category;
        public int slot;
        public int visible;            // 0 = 从栏位移除；其它 = 显示
    }

    [Serializable]
    public class ItemGridDto
    {
        public int itemId;
        public int page;
        public int row;
        public int col;
        public int visible;            // 0 = 隐藏（GridIndex=0）；缺省/1 = 放到指定格
    }

    [Serializable]
    public class EditorTabsDto
    {
        public EditorTabDto[] replicator;
        public EditorTabDto[] itemPicker;
        public EditorMachineTabDto[] machinePickers;
    }

    [Serializable]
    public class EditorTabDto
    {
        public string name;
        public string icon;
        public int pageIndex;
        public int filter;
        public int visible;            // -1/缺省 = true
    }

    [Serializable]
    public class EditorMachineTabDto
    {
        public string key;
        public int[] buildingIds;
        public EditorTabDto[] tabs;
    }

    [Serializable]
    public class EditorExportDto
    {
        public string[] formats;
        public string dir;
    }

    [Serializable]
    public class EditorSourceWriteDto
    {
        public int enabled;
        public string[] scope;
        public string projectDir;
    }

    /// <summary>配置读取 + 路径解析 + 摘要。</summary>
    internal static class EditorConfig
    {
        internal const string Version = "0.1.0";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> ConfigPath;
        internal static ConfigEntry<string> SnapshotPath;
        internal static ConfigEntry<bool> AutoSnapshotOnStart;
        internal static ConfigEntry<bool> ApplyBuildBar;
        internal static ConfigEntry<bool> ApplyItemGrid;
        internal static ConfigEntry<bool> Verbose;

        internal static string DefaultDir
        {
            get { return Path.Combine(Paths.ConfigPath, "MechDawn", "editor"); }
        }

        internal static string DefaultConfigPath
        {
            get { return Path.Combine(DefaultDir, "editor-config.json"); }
        }

        internal static string DefaultSnapshotPath
        {
            get { return Path.Combine(DefaultDir, "editor-snapshot.json"); }
        }

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind("Editor", "Enable", false,
                "编辑器覆盖层总开关（开发工具，默认关；发布包不含可视化编辑器）。要用外部可视化编辑器时改为 true；配置文件不存在时无任何效果。");
            ConfigPath = config.Bind("Editor", "ConfigPath", string.Empty,
                "editor-config.json 路径；空 = BepInEx\\config\\MechDawn\\editor\\editor-config.json。");
            SnapshotPath = config.Bind("Editor", "SnapshotPath", string.Empty,
                "editor-snapshot.json 导出路径；空 = 同目录 editor-snapshot.json。");
            AutoSnapshotOnStart = config.Bind("Editor", "AutoSnapshotOnStart", false,
                "启动并应用配置后自动导出一次快照（编辑器工作流用）。");
            ApplyBuildBar = config.Bind("Editor", "ApplyBuildBar", true,
                "是否应用 buildBar 配置（写 UIBuildMenu.protos）。");
            ApplyItemGrid = config.Bind("Editor", "ApplyItemGrid", true,
                "是否应用 itemGrid 配置（写 ItemProto.GridIndex）。");
            Verbose = config.Bind("Editor", "Verbose", false,
                "逐条打印应用日志。");
        }

        internal static string ResolveConfigPath()
        {
            string p = ConfigPath != null ? (ConfigPath.Value ?? string.Empty).Trim() : string.Empty;
            return p.Length > 0 ? p : DefaultConfigPath;
        }

        internal static string ResolveSnapshotPath()
        {
            string p = SnapshotPath != null ? (SnapshotPath.Value ?? string.Empty).Trim() : string.Empty;
            return p.Length > 0 ? p : DefaultSnapshotPath;
        }

        /// <summary>读取并解析配置；不存在/为空/解析失败返回 null。</summary>
        internal static EditorConfigDto Load()
        {
            string path = ResolveConfigPath();
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                string text = File.ReadAllText(path, new UTF8Encoding(false)).TrimStart('\uFEFF');
                if (string.IsNullOrWhiteSpace(text))
                {
                    return null;
                }
                JsonValue root = Json.Parse(text);
                if (root == null || root.IsNull)
                {
                    Plugin.Log.LogWarning("[Editor] 配置解析结果为空：" + path);
                    return null;
                }
                return MapConfig(root);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Editor] 配置解析失败（跳过覆盖层）：" + ex);
                return null;
            }
        }

        // ---------------------------------------------------------- JSON -> DTO
        // 说明：游戏进程内的 UnityEngine.JsonUtility 不填充「自定义类数组」，
        // 因此改用 Editor/Json.cs 的递归下降解析器逐字段映射（v0.1.1 实测）。
        private static EditorConfigDto MapConfig(JsonValue r)
        {
            EditorConfigDto d = new EditorConfigDto();
            d.schemaVersion = r["schemaVersion"].AsInt();
            d.snapshotFingerprint = r["snapshotFingerprint"].AsString();
            d.gameVersion = r["gameVersion"].AsString();
            d.modVersion = r["modVersion"].AsString();
            d.recipes = MapArray(r["recipes"], MapRecipe);
            d.techs = MapArray(r["techs"], MapTech);
            d.buildBar = MapArray(r["buildBar"], MapBuildBar);
            d.itemGrid = MapArray(r["itemGrid"], MapItemGrid);
            d.tabs = MapTabs(r["tabs"]);
            JsonValue ex = r["export"];
            if (!ex.IsNull)
            {
                d.export = new EditorExportDto();
                d.export.formats = MapArray(ex["formats"], v => v.AsString());
                d.export.dir = ex["dir"].AsString();
            }
            JsonValue sw = r["sourceWrite"];
            if (!sw.IsNull)
            {
                d.sourceWrite = new EditorSourceWriteDto();
                d.sourceWrite.enabled = sw["enabled"].AsInt();
                d.sourceWrite.scope = MapArray(sw["scope"], v => v.AsString());
                d.sourceWrite.projectDir = sw["projectDir"].AsString();
            }
            return d;
        }

        private static RecipeOverrideDto MapRecipe(JsonValue v)
        {
            RecipeOverrideDto o = new RecipeOverrideDto();
            o.id = v["id"].AsInt();
            o.timeSpend = v["timeSpend"].AsInt();
            o.itemCounts = MapIntArray(v["itemCounts"]);
            o.resultCounts = MapIntArray(v["resultCounts"]);
            o.gridIndex = v["gridIndex"].AsInt();
            o.applyHandcraft = v["applyHandcraft"].AsInt();
            o.handcraft = v["handcraft"].AsInt();
            o.enabled = v["enabled"].AsInt();
            return o;
        }

        private static TechPositionDto MapTech(JsonValue v)
        {
            TechPositionDto o = new TechPositionDto();
            o.id = v["id"].AsInt();
            o.x = (float)v["x"].AsDouble();
            o.y = (float)v["y"].AsDouble();
            return o;
        }

        private static BuildBarAssignmentDto MapBuildBar(JsonValue v)
        {
            BuildBarAssignmentDto o = new BuildBarAssignmentDto();
            o.itemId = v["itemId"].AsInt();
            o.category = v["category"].AsInt();
            o.slot = v["slot"].AsInt();
            o.visible = v["visible"].AsInt(1);
            return o;
        }

        private static ItemGridDto MapItemGrid(JsonValue v)
        {
            ItemGridDto o = new ItemGridDto();
            o.itemId = v["itemId"].AsInt();
            o.page = v["page"].AsInt();
            o.row = v["row"].AsInt();
            o.col = v["col"].AsInt();
            o.visible = v["visible"].AsInt(1);
            return o;
        }

        private static EditorTabsDto MapTabs(JsonValue v)
        {
            if (v.IsNull)
            {
                return null;
            }
            EditorTabsDto t = new EditorTabsDto();
            t.replicator = MapArray(v["replicator"], MapTab);
            t.itemPicker = MapArray(v["itemPicker"], MapTab);
            t.machinePickers = MapArray(v["machinePickers"], m =>
            {
                EditorMachineTabDto o = new EditorMachineTabDto();
                o.key = m["key"].AsString();
                o.buildingIds = MapIntArray(m["buildingIds"]);
                o.tabs = MapArray(m["tabs"], MapTab);
                return o;
            });
            return t;
        }

        private static EditorTabDto MapTab(JsonValue v)
        {
            EditorTabDto o = new EditorTabDto();
            o.name = v["name"].AsString();
            o.icon = v["icon"].AsString();
            o.pageIndex = v["pageIndex"].AsInt();
            o.filter = v["filter"].AsInt();
            o.visible = v["visible"].AsInt(1);
            return o;
        }

        private static int[] MapIntArray(JsonValue v)
        {
            List<int> list = new List<int>();
            foreach (JsonValue item in v.Items)
            {
                list.Add(item.AsInt());
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        private static T[] MapArray<T>(JsonValue v, Func<JsonValue, T> map)
        {
            List<T> list = new List<T>();
            foreach (JsonValue item in v.Items)
            {
                if (item != null && !item.IsNull)
                {
                    list.Add(map(item));
                }
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        internal static string Describe(EditorConfigDto dto)
        {
            if (dto == null)
            {
                return "(null)";
            }
            return string.Format(
                "schema={0} recipes={1} techs={2} buildBar={3} itemGrid={4} tabs={5}",
                dto.schemaVersion, Count(dto.recipes), Count(dto.techs),
                Count(dto.buildBar), Count(dto.itemGrid), dto.tabs != null ? "yes" : "no");
        }

        private static int Count(Array a)
        {
            return a == null ? 0 : a.Length;
        }
    }
}

#pragma warning restore 0649
