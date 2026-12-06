using System;
using System.Text;
using BepInEx.Configuration;

namespace DSPMechDawn.Features.Editor
{
    /// <summary>
    /// 编辑器覆盖层入口：
    ///  - Init 在 Plugin.Awake 里绑定配置；
    ///  - Tick 在 Injector.TryApplyPostEdits 成功之后应用一次 editor-config.json；
    ///  - 运行期可用 DevConsole `eapply` 强制重放（只影响 LDB/新建设备，已建机器需重启）。
    /// </summary>
    internal static class EditorFeature
    {
        private static bool applied;
        private static bool defaultsApplied;
        private static bool loggedNoConfig;
        private static EditorTabsDto configuredTabs;

        internal static bool Applied
        {
            get { return applied; }
        }

        internal static EditorTabsDto ConfiguredTabs
        {
            get { return configuredTabs; }
        }

        internal static void Init(ConfigFile config)
        {
            EditorConfig.Init(config);
            Plugin.Log.LogInfo("[Editor] 覆盖层已初始化；配置=" + EditorConfig.ResolveConfigPath()
                + "；快照=" + EditorConfig.ResolveSnapshotPath());
        }

        internal static void Tick()
        {
            if (!Injector.PostEditsApplied)
            {
                return;
            }
            if (!defaultsApplied)
            {
                defaultsApplied = true;
                EditorApply.ApplyGeneratedBuildBarDefaults();
            }
            if (applied || EditorConfig.Enabled == null || !EditorConfig.Enabled.Value)
            {
                return;
            }
            ApplyOnce(false);
        }

        internal static void Reapply()
        {
            if (!Injector.PostEditsApplied)
            {
                Plugin.Log.LogWarning("[Editor] LDB 后置编辑尚未完成，无法重放配置。");
                return;
            }
            ApplyOnce(true);
        }

        private static void ApplyOnce(bool force)
        {
            EditorConfigDto dto = EditorConfig.Load();
            if (dto == null)
            {
                applied = true;
                if (!loggedNoConfig)
                {
                    loggedNoConfig = true;
                    Plugin.Log.LogInfo("[Editor] 未找到配置（" + EditorConfig.ResolveConfigPath() + "），覆盖层跳过。");
                }
                if (force)
                {
                    Plugin.Log.LogWarning("[Editor] 强制重放：仍无配置，跳过。");
                }
                return;
            }
            try
            {
                EditorApply.Apply(dto);
                // 用户要求 recipes.csv 是 GridIndex 的唯一权威：编辑器覆盖层之后再应用一次，
                // 避免 editor-config.json 里的旧 GridIndex 把文档值改回去。
                Injector.ApplyRecipeGridIndexDocument();
                applied = true;
                // UI 可能早于本覆盖层创建；配置生效后对已存在的三套 UI 做一次幂等重刷。
                EditorTabs.ReapplyToUi();
            }
            catch (Exception ex)
            {
                applied = true;
                Plugin.Log.LogError("[Editor] 应用配置异常（已隔离，游戏继续）：" + ex);
                return;
            }

            if (force)
            {
                Plugin.Log.LogInfo("[Editor] 已按请求重放配置（已建机器/已生成 UI 需重启才完全生效）。");
            }

            try
            {
                if (EditorConfig.AutoSnapshotOnStart != null && EditorConfig.AutoSnapshotOnStart.Value)
                {
                    EditorSnapshot.Export(EditorConfig.ResolveSnapshotPath());
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Editor] 自动导出快照失败：" + ex.Message);
            }
        }

        internal static void SetConfiguredTabs(EditorTabsDto tabs)
        {
            configuredTabs = tabs;
            EditorTabs.SetOverride(tabs);
            if (tabs != null)
            {
                int n = 0;
                if (tabs.replicator != null) n += tabs.replicator.Length;
                if (tabs.itemPicker != null) n += tabs.itemPicker.Length;
                if (tabs.machinePickers != null) n += tabs.machinePickers.Length;
                Plugin.Log.LogInfo("[Editor] 页签配置已载入（" + n + " 项），UI 创建时应用。");
            }
        }

        internal static void Status(StringBuilder output)
        {
            output.AppendLine("  启用=" + (EditorConfig.Enabled != null && EditorConfig.Enabled.Value)
                + " 已应用=" + applied);
            output.AppendLine("  配置=" + EditorConfig.ResolveConfigPath());
            output.AppendLine("  快照=" + EditorConfig.ResolveSnapshotPath());
            output.AppendLine("  指纹=" + EditorSnapshot.ComputeFingerprint());
            output.AppendLine("  计数：items=" + EditorSnapshot.CountItems()
                + " recipes=" + EditorSnapshot.CountRecipes()
                + " techs=" + EditorSnapshot.CountTechs());
            if (!string.IsNullOrEmpty(EditorApply.LastSummary))
            {
                foreach (string line in EditorApply.LastSummary.Split('\n'))
                {
                    output.AppendLine("  " + line.TrimEnd('\r'));
                }
            }
        }
    }
}
