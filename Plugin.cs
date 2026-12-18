using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using CommonAPI;
using CommonAPI.Systems;
using CommonAPI.Systems.ModLocalization;
using DSPMechDawn.Features.MassDriver;
using DSPMechDawn.Features.MaterialReformer;
using DSPMechDawn.Features.Editor;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn
{
    [BepInPlugin(MechDawnConst.Guid, MechDawnConst.Name, MechDawnConst.Version)]
    [BepInDependency("dsp.common-api.CommonAPI", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("me.xiaoye97.plugin.Dyson.LDBTool", BepInDependency.DependencyFlags.HardDependency)]
    // v1.12：突破原版「最多 6 原料 / 2 产物」硬上限（§23）。
    // PY 式配方的 3–4 产物与 7+ 原料必须靠它才能在机器里真正投料/产出；
    // 缺它时配方会被静默截断（引擎 UIRecipeEntry 的 `if (num >= 7) break`），
    // 表现为「配方在但机器只吃前几项、多余产物丢失」，因此声明为**硬依赖**而不是软依赖。
    [BepInDependency(RecipeSlotsCompat.Guid, BepInDependency.DependencyFlags.HardDependency)]
    // §22.7：三件前置为软依赖（缺任意一件只降级，不阻断加载）。
    [BepInDependency("org.xcm.dsp.molecularhub", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("dsp.qualitysystem", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.xcm.dsp.stockexchange", BepInDependency.DependencyFlags.SoftDependency)]
    [CommonAPISubmoduleDependency(new string[] { "ProtoRegistry", "LocalizationModule" })]
    public class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance { get; private set; }

        internal static ManualLogSource Log { get; private set; }

        /// <summary>插件所在目录（图标等随附资源从这里读，BepInEx 部署时 DLL 与 Resources 同级）。</summary>
        internal static string ResourcesRoot { get; private set; }

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            string location = "unknown";
            try
            {
                location = Assembly.GetExecutingAssembly().Location;
            }
            catch
            {
            }

            try
            {
                ResourcesRoot = string.IsNullOrEmpty(location) || location == "unknown"
                    ? Paths.PluginPath
                    : System.IO.Path.GetDirectoryName(location);
            }
            catch
            {
                ResourcesRoot = Paths.PluginPath;
            }

            Log.LogInfo(string.Format(
                "{0} {1} loading... | 路径={2} | ID 规划：物品 6100–6197 / 建筑 2701–2713 / 模型 700–708 / 配方 46xxx（运行期映射 8001–8999）/ 科技 19xx",
                MechDawnConst.Name, MechDawnConst.Version, location));

            // 〔0.4.1〕配方 ID 已直接使用 8xxx（不再做通用映射）。
            // 但 LDBTool 会在本插件之前把 CustomID.cfg 读进内存，旧 46xxx 仍会被写回，
            // 所以：① 先删文件里的旧行（下次启动即干净）；② 挂一个只认 46xxx 的窄归一补丁兜住本次会话。
            LDBToolIdCompat.PurgeStaleRecipeConfig(Log);
            try
            {
                Harmony earlyHarmony = new Harmony(MechDawnConst.Guid + ".recipeid");
                LDBToolIdCompat.Install(earlyHarmony);
            }
            catch (Exception idEx)
            {
                Log.LogError("[配方ID] 归一补丁挂载失败（已隔离）：" + idEx);
            }
            using (ProtoRegistry.StartModLoad(MechDawnConst.Guid))
            {
                Injector.RegisterAll();
            }

            try
            {
                Harmony harmony = new Harmony(MechDawnConst.Guid);
                harmony.PatchAll(typeof(Plugin).Assembly);
                // 工厂级私有存档段的唯一容器：先挂补丁，再按固定顺序注册各特性段（MRFN → MDRV）。
                // 必须在任何存档/读档开始前完成；特性开关不影响注册（关闭时该特性写出 0 字节 → 容器跳过该段）。
                // 独立 try/catch：容器失败只降级为「私有段不落盘」，不能影响其它特性加载。
                try
                {
                    FactorySaveSection.Install(harmony);
                    MaterialReformerPatches.RegisterFactorySaveSection();
                    MassDriverPatches.RegisterFactorySaveSection();
                }
                catch (Exception sectionEx)
                {
                    Log.LogError("[工厂存档容器] 初始化失败（已隔离，私有段不落盘；其它功能不受影响）：" + sectionEx);
                }
                Log.LogInfo("Harmony 补丁已应用。");
                FeatureRegistry.InstallAll(harmony);
            }
            catch (Exception ex)
            {
                Log.LogError("Harmony 补丁应用失败：" + ex);
            }

            // 配方 ID 序列化兼容（AssemblerComponent / BlueprintBuilding 的 `(short)recipeId`）：
            // 0.2.1 起配方运行期 ID 已映射到 8001–8999（当前用到 8213，均 <32767），short 截断问题从根上消失，
            // 因此该兼容层**默认停用**（保留源码供旧档读取参考；启用会给 20xxx 号段带来误判风险）。
            // 旧 0.2.0 测试档里的 20xxx 占位符不会被解码，机器配方会置空——0.2.0 档请重开。

            ProtoRegistry.onLoadingFinished += OnLoadingFinished;
            DevAutoLoad.Init(Config);
            DevConsole.Init(Config);
            EditorFeature.Init(Config);
        }

        private static void OnLoadingFinished()
        {
            try
            {
                Injector.OnLoadingFinished();
            }
            catch (Exception ex)
            {
                Log.LogError("数据层收尾失败：" + ex);
            }

            // v1.13：自定义图标。必须放在 Injector 收尾之后——此时物品/配方/科技原型
            // 与 ID 映射都已定型，反射写入的 Sprite 才会落到最终实例上。
            // 独立 try/catch：图标失败只回退原版图标，不能影响游戏可玩性。
            try
            {
                CustomIcons.ApplyAll();
            }
            catch (Exception ex)
            {
                Log.LogError("[图标] 自定义图标应用失败（已隔离，沿用原版图标）：" + ex);
            }

            FeatureRegistry.OnLoadingFinished();

            // 科技的最终字段（含本 MOD 的解锁迁移、停用清理及特性补丁）到此已定型。
            // 统一重建由字段派生的运行期缓存，修复过期解锁配方、陈旧旧父边与重复后继项。
            try
            {
                TechCacheSync.NormalizeAfterLoad();
            }
            catch (Exception ex)
            {
                Log.LogError("[科技缓存] 最终一致性校验失败（已隔离）：" + ex);
            }
        }

        private bool prereqReported;

        /// <summary>
        /// §22.7：打印前置 MOD 的缺失清单。前置缺失不阻断加载，只降级：
        /// 缺 MolecularHub 时遗迹与 1993 改造已在 Features/Relic 内部自动关闭，这里只做提示。
        /// </summary>
        private static void ReportPrerequisites()
        {
            try
            {
                // v1.12：DSP-RecipeSlots 是硬前置（配方容量补丁），单独探测并打印明确结论。
                RecipeSlotsCompat.Detect(Log);

                System.Collections.Generic.List<string> missing = new System.Collections.Generic.List<string>();
                if (!LDB.items.Exist(6007))
                {
                    missing.Add("DSP-MolecularHub（物品 6007 分子装配枢纽）");
                }
                if (!LDB.items.Exist(6008))
                {
                    missing.Add("PhotonStockExchange（物品 6008 能量币）");
                }
                if (!LDB.techs.Exist(1993))
                {
                    missing.Add("DSP-MolecularHub（科技 1993）");
                }
                if (missing.Count == 0)
                {
                    Log.LogInfo("[前置检查] 三件前置齐全：6007/6008/6009 + 科技 1993。");
                }
                else
                {
                    Log.LogWarning("[前置检查] 缺失 " + missing.Count + " 项：" + string.Join("、", missing.ToArray()) + "。相关玩法已自动降级（遗迹/1993 消耗式解锁），其余功能不受影响。");
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning("[前置检查] 检查失败（不影响运行）：" + ex.Message);
            }
        }

        private void Update()
        {
            Injector.TryApplyPostEdits();
            // 〔v1.1〕编辑器覆盖层：等后置编辑链完成后再应用一次 editor-config.json。
            EditorFeature.Tick();
            // 〔0.4.1〕文案看门狗：LDBTool 收尾阶段会重建 proto 实例（名字被打回本地化键），
            // 这里持续盯一小段时间，发现回退立即补刷。
            ProtoLocalization.Tick();
            // 前置检查必须等 LDBTool 把各 MOD 的 proto（含 6007/1993）真正并进 LDB 之后再跑，
            // 否则在 onLoadingFinished 阶段会误报「缺 MolecularHub」。
            if (!prereqReported && Injector.PostEditsApplied)
            {
                prereqReported = true;
                ReportPrerequisites();
            }
            DevAutoLoad.Tick();
            DevConsole.Tick();
        }

        private void OnDestroy()
        {
            ProtoRegistry.onLoadingFinished -= OnLoadingFinished;
        }
    }
}
