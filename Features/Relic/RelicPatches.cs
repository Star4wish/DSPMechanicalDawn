using System;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// 遗迹与前置 MOD 集成的全部 Harmony 补丁点。
    ///
    /// 一律**显式安装**（不用 [HarmonyPatch] 属性）：属性会被 Plugin.cs 的 PatchAll(Assembly)
    /// 无条件应用，配置开关就关不掉了。这与 Features/Worldgen/WorldgenPatches.cs 的做法一致。
    ///
    /// 5 个目标（反射证据见 NOTES.md 第 4 节）：
    ///   1. PlanetData.NotifyFactoryLoaded()            Postfix  工厂首次加载完成 → 注入遗迹
    ///   2. GameData.Export(BinaryWriter)               Postfix  存档尾部追加标志位
    ///   3. GameData.Import(BinaryReader)               Postfix  读回标志位（旧档无此段则跳过）
    ///   4. TechProto.Preload()                         Prefix   把 1993 改成消耗 1×6007 的手搓研究
    ///   5. TechProto.GenPropertyOverrideItems(TechProto) Postfix 生成买断/替代材料清单
    /// </summary>
    internal static class RelicPatches
    {
        internal static void Apply(Harmony harmony)
        {
            PatchNotifyFactoryLoaded(harmony);
            PatchNotifyLoaded(harmony);
            PatchSaveIo(harmony);
            PatchTech1993(harmony);
        }

        // ---------- 1. 工厂加载完成 → 注入遗迹 ----------

        private static void PatchNotifyFactoryLoaded(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(PlanetData), "NotifyFactoryLoaded", new Type[0]);
                if (target == null)
                {
                    Plugin.Log.LogError("[Relic] 找不到 PlanetData.NotifyFactoryLoaded()，遗迹注入补丁未安装。");
                    return;
                }

                harmony.Patch(target, postfix: new HarmonyMethod(
                    typeof(RelicPatches).GetMethod(nameof(NotifyFactoryLoadedPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Plugin.Log.LogInfo("[Relic] 补丁已装：PlanetData.NotifyFactoryLoaded Postfix。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Relic] 安装 NotifyFactoryLoaded 补丁失败（已隔离）：" + ex);
            }
        }

        /// <summary>
        /// v0.3.5：星球建模完成回调，只服务于 DevConsole `relicgoto` 的传送状态机
        /// （本机鼠标注入无效，无法手动飞到 105/106 拍遗迹截图）。
        /// </summary>
        private static void PatchNotifyLoaded(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(PlanetData), "NotifyLoaded", new Type[0]);
                if (target == null)
                {
                    Plugin.Log.LogWarning("[Relic] 找不到 PlanetData.NotifyLoaded()，遗迹传送诊断不可用（不影响遗迹注入）。");
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(
                    typeof(RelicPatches).GetMethod(nameof(NotifyLoadedPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Plugin.Log.LogInfo("[Relic] 补丁已装：PlanetData.NotifyLoaded Postfix（传送诊断）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Relic] 安装 NotifyLoaded 补丁失败（已隔离）：" + ex);
            }
        }

        private static void NotifyLoadedPostfix(PlanetData __instance)
        {
            try
            {
                RelicDiagnostics.OnPlanetLoaded(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] NotifyLoaded 后置诊断失败（已隔离）：" + ex.Message);
            }
        }

        private static void NotifyFactoryLoadedPostfix(PlanetData __instance)
        {
            try
            {
                RelicFeature.OnFactoryLoaded(__instance);
            }
            catch (Exception ex)
            {
                // 注入失败绝不能让工厂加载失败。
                Plugin.Log.LogError("[Relic] 工厂加载后注入遗迹失败（已隔离，游戏继续）：" + ex);
            }

            try
            {
                // v0.3.5：传送诊断的收尾（在注入/自愈之后执行，此时实体与显示端都已就绪）。
                RelicDiagnostics.OnPlanetFactoryLoaded(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 工厂加载后置诊断失败（已隔离）：" + ex.Message);
            }
        }

        // ---------- 2/3. 存档尾段 ----------

        private static void PatchSaveIo(Harmony harmony)
        {
            try
            {
                MethodInfo export = AccessTools.Method(typeof(GameData), "Export", new Type[] { typeof(BinaryWriter) });
                if (export == null)
                {
                    Plugin.Log.LogError("[Relic] 找不到 GameData.Export(BinaryWriter)，存档标志位不会写入。");
                }
                else
                {
                    harmony.Patch(export, postfix: new HarmonyMethod(
                        typeof(RelicPatches).GetMethod(nameof(GameDataExportPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[Relic] 补丁已装：GameData.Export Postfix（存档尾段写入）。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Relic] 安装 GameData.Export 补丁失败（已隔离）：" + ex);
            }

            try
            {
                MethodInfo import = AccessTools.Method(typeof(GameData), "Import", new Type[] { typeof(BinaryReader) });
                if (import == null)
                {
                    Plugin.Log.LogError("[Relic] 找不到 GameData.Import(BinaryReader)，存档标志位不会读取。");
                }
                else
                {
                    harmony.Patch(import, postfix: new HarmonyMethod(
                        typeof(RelicPatches).GetMethod(nameof(GameDataImportPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[Relic] 补丁已装：GameData.Import Postfix（存档尾段读取）。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Relic] 安装 GameData.Import 补丁失败（已隔离）：" + ex);
            }
        }

        private static void GameDataExportPostfix(BinaryWriter w)
        {
            try
            {
                if (!RelicFeature.SaveFlagsActive)
                {
                    return;
                }
                RelicSaveFlags.Write(w);
                if (RelicFeature.Verbose)
                {
                    Plugin.Log.LogInfo("[Relic] 存档尾段已写入标志位：" + RelicSaveFlags.Describe());
                }
            }
            catch (Exception ex)
            {
                // 写失败不能让存档失败（宁可丢标志位，也不要坏档）。
                Plugin.Log.LogError("[Relic] 写入存档标志位失败（已隔离，存档继续）：" + ex);
            }
        }

        private static void GameDataImportPostfix(BinaryReader r)
        {
            try
            {
                // 先清空：上一份存档的标志位绝不能泄漏到这次读档。
                RelicSaveFlags.Clear();
                if (!RelicFeature.SaveFlagsActive)
                {
                    return;
                }
                RelicSaveFlags.TryRead(r);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Relic] 读取存档标志位失败（已隔离，按未注入处理）：" + ex);
            }
        }

        // ---------- 4/5. 科技 1993 ----------

        private static void PatchTech1993(Harmony harmony)
        {
            try
            {
                MethodInfo preload = AccessTools.Method(typeof(TechProto), "Preload", new Type[0]);
                if (preload == null)
                {
                    Plugin.Log.LogError("[MolecularHub] 找不到 TechProto.Preload()，1993 消耗式改造未安装。");
                }
                else
                {
                    harmony.Patch(preload, prefix: new HarmonyMethod(
                        typeof(RelicPatches).GetMethod(nameof(TechProtoPreloadPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[MolecularHub] 补丁已装：TechProto.Preload Prefix（1993 消耗式材料）。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MolecularHub] 安装 TechProto.Preload 补丁失败（已隔离）：" + ex);
            }

            try
            {
                MethodInfo gen = AccessTools.Method(typeof(TechProto), "GenPropertyOverrideItems", new Type[] { typeof(TechProto) });
                if (gen == null)
                {
                    Plugin.Log.LogError("[MolecularHub] 找不到 TechProto.GenPropertyOverrideItems(TechProto)，买断清单不会生成。");
                }
                else
                {
                    harmony.Patch(gen, postfix: new HarmonyMethod(
                        typeof(RelicPatches).GetMethod(nameof(GenPropertyOverrideItemsPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[MolecularHub] 补丁已装：TechProto.GenPropertyOverrideItems Postfix。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MolecularHub] 安装 GenPropertyOverrideItems 补丁失败（已隔离）：" + ex);
            }
        }

        private static void TechProtoPreloadPrefix(TechProto __instance)
        {
            try
            {
                RelicTech1993.ApplyMechaCost(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MolecularHub] TechProto.Preload Prefix 失败（已隔离）：" + ex);
            }
        }

        private static void GenPropertyOverrideItemsPostfix(TechProto proto)
        {
            try
            {
                RelicTech1993.ApplyPropertyOverride(proto);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MolecularHub] GenPropertyOverrideItems Postfix 失败（已隔离）：" + ex);
            }
        }
    }
}
