using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using CommonAPI;
using CommonAPI.Systems;
using CommonAPI.Systems.ModLocalization;
using DSPMechDawn.Features.MassDriver;
using DSPMechDawn.Features.MaterialReformer;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn
{
    [BepInPlugin(MechDawnConst.Guid, MechDawnConst.Name, MechDawnConst.Version)]
    [BepInDependency("dsp.common-api.CommonAPI", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("me.xiaoye97.plugin.Dyson.LDBTool", BepInDependency.DependencyFlags.HardDependency)]
    // §22.7：三件前置为软依赖（缺任意一件只降级，不阻断加载）。
    [BepInDependency("org.xcm.dsp.molecularhub", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("dsp.qualitysystem", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.xcm.dsp.stockexchange", BepInDependency.DependencyFlags.SoftDependency)]
    [CommonAPISubmoduleDependency(new string[] { "ProtoRegistry", "LocalizationModule" })]
    public class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance { get; private set; }

        internal static ManualLogSource Log { get; private set; }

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

            Log.LogInfo(string.Format(
                "{0} {1} loading... | 路径={2} | ID 规划：物品 6100–6197 / 建筑 2701–2713 / 模型 700–708 / 配方 46xxx（运行期映射 8001–8198）/ 科技 19xx",
                MechDawnConst.Name, MechDawnConst.Version, location));

            // 必须在注册原型之前挂 LDBTool.IdBind 自愈补丁：LDBTool 会用
            // LDBTool.CustomID.cfg 里持久化的旧 ID（0.2.0 遗留 46xxx）覆盖我们传入的运行期映射 ID。
            // 独立 Harmony 实例 + 独立 try/catch：失败只降级为「旧配置可能回退」，不影响加载。
            try
            {
                Harmony earlyHarmony = new Harmony(MechDawnConst.Guid + ".ldbtoolid");
                LDBToolIdCompat.Install(earlyHarmony);
            }
            catch (Exception idEx)
            {
                Log.LogError("[LDBToolID兼容] 早期挂载失败（已隔离）：" + idEx);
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
            // 0.2.1 起配方运行期 ID 已映射到 8001–8198（<32767），short 截断问题从根上消失，
            // 因此该兼容层**默认停用**（保留源码供旧档读取参考；启用会给 20xxx 号段带来误判风险）。
            // 旧 0.2.0 测试档里的 20xxx 占位符不会被解码，机器配方会置空——0.2.0 档请重开。
            // try { RecipeIdSerializationCompat.Install(); } catch (Exception ex) { Log.LogError("[配方ID兼容] 挂载失败（已隔离）：" + ex); }

            ProtoRegistry.onLoadingFinished += OnLoadingFinished;
            DevAutoLoad.Init(Config);
            DevConsole.Init(Config);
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
            FeatureRegistry.OnLoadingFinished();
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
