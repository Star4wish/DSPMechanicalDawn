using System;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using DSPCore;
using DSPMechDawn.Features.Editor;
using DSPMechDawn.Features.MassDriver;
using DSPMechDawn.Features.MaterialReformer;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn
{
    /// <summary>
    /// 机械黎明 0.15.0 · DSPCore 0.3.0 原生版。
    /// DSPCore 是数据/本地化/图标/存档/配置的底层框架；其 0.3.0 发行版自身运行在固定
    /// BepInEx 5.4.17 上，因此这里只保留 DSPCore 所要求的插件宿主入口，不再依赖 CommonAPI / LDBTool / RecipeSlots。
    /// </summary>
    [BepInPlugin(MechDawnConst.Guid, MechDawnConst.Name, MechDawnConst.Version)]
    [BepInDependency(DSPCorePlugin.PluginGuid)]
    public class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance { get; private set; }
        internal static ModLogger Log { get; private set; }
        internal static ModContext Mod { get; private set; }
        internal static string ResourcesRoot { get; private set; }

        private Harmony harmony;
        private bool prereqReported;

        private void Awake()
        {
            Instance = this;
            Log = new ModLogger(Logger, Config);

            try
            {
                Mod = DspCore.Bind(this);
                ResourcesRoot = Mod.RootPath;
                Mod.Localization.SetDefaultLanguage("zh-CN");
            }
            catch (Exception ex)
            {
                Log.LogError("[DSPCore] 绑定模组上下文失败：" + ex);
                ResourcesRoot = Paths.PluginPath;
                return;
            }

            Log.LogBanner(string.Format(
                "{0} {1} loading on DSPCore {2}...",
                MechDawnConst.Name, MechDawnConst.Version, DspCore.Version));
            Log.LogInfo("路径=" + ResourcesRoot);

            // ---- DSPCore 本地化：显示名与全部生成文案 ----
            Mod.Localization.SetText("MechDawn.DisplayName", "zh-CN", "机械黎明");
            Mod.Localization.SetText("MechDawn.DisplayName", "en-US", "Mechanical Dawn");
            Mod.SetDisplayName("MechDawn.DisplayName");
            Injector.RegisterLocalization(Mod);

            // ---- DSPCore 虚拟图标目录：Resources/icons/*.png → mechdawn/<stem> ----
            try
            {
                string iconDir = Path.Combine(ResourcesRoot, "Resources", "icons");
                if (Directory.Exists(iconDir))
                {
                    Mod.Resources.MountIconDirectory(iconDir, "mechdawn/");
                    Log.LogInfo("[DSPCore/图标] 已挂载虚拟图标目录 Resources/icons → mechdawn/（DSPCore 自动按需管理图集）");
                }
                else
                {
                    Log.LogWarning("[DSPCore/图标] 未找到 Resources/icons：" + iconDir + "（沿用原版/回退图标）");
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning("[DSPCore/图标] 挂载失败（回退到传统图标加载）：" + ex);
            }

            // ---- DSPCore 原型阶段：Data 注册、FinalFixes 旧数据改造/玩法收尾、PostLoad 图标落地 ----
            // 研究矩阵必须在 Data 阶段之前登记（此时只需已知物品 ID，ItemProto 随后在 Data 阶段由 CloneItem(6003) 注册）。
            // 橙色化工矩阵 6011：在实验室数组中占自定义槽 6（原版 6001–6006 之后）。
            try
            {
                Mod.RegisterMatrix(Injector.ChemicalMatrixItemId, new Color32(255, 153, 0, 255));
                int matrixIndex;
                if (Matrices.TryGetIndex(Injector.ChemicalMatrixItemId, out matrixIndex))
                {
                    Log.LogInfo(string.Format("[DSPCore/矩阵] 6011 化工矩阵已登记：矩阵槽 {0}，矩阵总数 {1}。", matrixIndex, Matrices.Count));
                }
            }
            catch (Exception ex)
            {
                Log.LogError("[DSPCore/矩阵] 登记 6011 化工矩阵失败：" + ex);
            }

            Mod.Data(Injector.RegisterAll, o =>
            {
                o.Priority = 0;
                o.Purpose = "Mechanical Dawn items/buildings/recipes/techs";
            });
            Mod.DataFinalFixes(Injector.FinalizeData, o =>
            {
                o.Priority = 0;
                o.Purpose = "Mechanical Dawn vanilla edits, technology graph and features";
            });
            Mod.DataPostLoad(Injector.PostLoad, o =>
            {
                o.Priority = 0;
                o.Purpose = "Mechanical Dawn icon/maincraft post load";
            });

            // ---- 游戏底层玩法补丁仍由本程序集的自有 Harmony 补丁完成（DSPCore 不替代具体玩法补丁） ----
            try
            {
                harmony = new Harmony(MechDawnConst.Guid);
                harmony.PatchAll(typeof(Plugin).Assembly);
                try
                {
                    FactorySaveSection.Install(harmony);
                    MaterialReformerPatches.RegisterFactorySaveSection();
                    MassDriverPatches.RegisterFactorySaveSection();
                }
                catch (Exception sectionEx)
                {
                    Log.LogError("[工厂存档容器] 初始化失败（已隔离，私有段不落盘）：" + sectionEx);
                }
                Log.LogInfo("Harmony 玩法补丁已应用。");
                FeatureRegistry.InstallAll(harmony);
            }
            catch (Exception ex)
            {
                Log.LogError("Harmony 补丁应用失败：" + ex);
            }

#if MECHDAWN_DEV
            DevAutoLoad.Init(Config);
            DevConsole.Init(Config);
            DevConsole.InstallProbes(harmony);
#endif
            EditorFeature.Init(Config);
        }

        private void ReportPrerequisites()
        {
            try
            {
                System.Collections.Generic.List<string> missing = new System.Collections.Generic.List<string>();
                if (!LDB.items.Exist(6007)) missing.Add("可选的 DSP-MolecularHub（物品 6007 分子装配枢纽）");
                if (!LDB.items.Exist(6008)) missing.Add("可选的 PhotonStockExchange（物品 6008 能量币）");
                if (!LDB.techs.Exist(1993)) missing.Add("可选的 DSP-MolecularHub（科技 1993）");
                if (missing.Count == 0)
                {
                    Log.LogInfo("[DSPCore/前置] 运行期仅硬依赖 DSPCore（发布清单另把 PhotonStockExchange / DSP-MolecularHub 声明为前置）；检测到 6007/6008/6009 + 1993，联动齐全。");
                }
                else
                {
                    Log.LogInfo("[DSPCore/前置] 运行期仅硬依赖 DSPCore；以下联动未安装（对应玩法自动降级）：" + string.Join("、", missing.ToArray()));
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning("[DSPCore/前置] 检查失败（不影响运行）：" + ex.Message);
            }
        }

        private void Update()
        {
            EditorFeature.Tick();
            if (!prereqReported && Injector.PostEditsApplied)
            {
                prereqReported = true;
                ReportPrerequisites();
                Log.LogBanner(string.Format("{0} {1} ready (VerboseLog={2}).", MechDawnConst.Name, MechDawnConst.Version, Log.Verbose));
            }
#if MECHDAWN_DEV
            DevAutoLoad.Tick();
            DevConsole.Tick();
#endif
        }

        private void OnDestroy()
        {
            if (harmony != null)
            {
                try { harmony.UnpatchSelf(); } catch { }
                harmony = null;
            }
        }
    }
}
