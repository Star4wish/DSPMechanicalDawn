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

        private const string BridgePluginGuid = "org.xcm.dsp.editor.runtime";
        private static bool loggedBridge;

        /// <summary>安装独立运行时桥时，由桥统一应用配置，避免双重应用。</summary>
        private static bool BridgePluginPresent()
        {
            try
            {
                foreach (string guid in BepInEx.Bootstrap.Chainloader.PluginInfos.Keys)
                {
                    if (string.Equals(guid, BridgePluginGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        internal static void Tick()
        {
            if (BridgePluginPresent())
            {
                if (!loggedBridge)
                {
                    loggedBridge = true;
                    Plugin.Log.LogInfo("[Editor] 检测到独立运行时桥（DSP Editor Runtime），本 MOD 覆盖层让出，由桥统一应用配置。");
                }
                return;
            }
            if (!Injector.PostEditsApplied)
            {
                return;
            }
            // 0.18.0 起不再调用 EditorApply.ApplyGeneratedBuildBarDefaults()：
            // 建造栏默认布局改由 Core/BuildBarPlacement.cs 通过 DSPCore 作者默认绑定声明，
            // 本 MOD 不再直接改写 UIBuildMenu.protos，玩家在建造栏上的重绑/清空不会被启动时覆盖。
            if (applied || EditorConfig.Enabled == null || !EditorConfig.Enabled.Value)
            {
                return;
            }
            ApplyOnce(false);
        }

        internal static void Reapply()
        {
            if (BridgePluginPresent())
            {
                Plugin.Log.LogWarning("[Editor] 已安装独立运行时桥，eapply 请由桥处理（本 MOD 覆盖层已让出）。");
                return;
            }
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
                // 〔0.14.0〕原先这里会在编辑器覆盖层之后再调一次 Injector.ApplyRecipeGridIndexDocument()，
                // 用 recipes.csv 固化表把编辑器的 GridIndex 改回去。固化表已整体迁入
                // EditorCarrier/GeneratedEditorOverrides.cs（由 CarrierLoader 收尾后落格），此处不再回写。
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
