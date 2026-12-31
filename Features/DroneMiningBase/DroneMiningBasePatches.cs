using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.DroneMiningBase
{
    /// <summary>无人机采矿基站的 Harmony 补丁：逻辑帧驱动 + 电力双后置。</summary>
    internal static class DroneMiningBasePatches
    {
        internal static void AttachPatches(Harmony harmony)
        {
            TryPatch(harmony, typeof(GameLogic), "LogicFrame", null, nameof(LogicFramePostfix));
            TryPatch(harmony, typeof(BattleBaseComponent), "SetPCState", null, nameof(SetPCStatePostfix));
            TryPatch(harmony, typeof(BattleBaseComponent), "InternalUpdate", null, nameof(InternalUpdatePostfix));
            TryPatchWindow(harmony);

            // 200 格仓储 UI（中心 + 滚动条）：独立文件，由 storage-ui-dev 维护
            try
            {
                DroneMiningBaseUi.Install(harmony);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] UI 模块安装失败（仓储滚动条不可用，逻辑不受影响）：" + e);
            }

            // 可见无人机飞行采矿渲染：独立文件，由 drone-visual-dev 维护
            try
            {
                DroneMiningBaseVisual.Install(harmony);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 视觉模块安装失败（无飞行动画，逻辑不受影响）：" + e);
            }

            // shift 复制落地崩溃守卫（0.18.0 起只留 finalizer；根因已由下方 CopyFix 修复）
            try
            {
                DroneMiningBaseCrashProbe.Install(harmony);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 崩溃探针安装失败：" + e);
            }

            // 200 格仓储 + 过滤模式 shift 复制的参数布局修复（Lead 维护）
            try
            {
                DroneMiningBaseCopyFix.Install(harmony);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 复制参数修复安装失败：" + e);
            }
        }

        /// <summary>
        /// 200 格仓储超出原版 UIBattleBaseWindow 固定 6 行布局（报告 R2）。
        /// P0 采用最小侵入修复：打开本建筑窗口后把 storageGrid 等比缩放到窗口可视区内（交互不受影响）。
        /// </summary>
        private static void TryPatchWindow(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(UIBattleBaseWindow), "_OnOpen");
                if (target == null)
                {
                    Plugin.Log.LogWarning("[DroneMining] 找不到 UIBattleBaseWindow._OnOpen，跳过仓储 UI 缩放");
                    return;
                }
                MethodInfo postfix = typeof(DroneMiningBasePatches).GetMethod(nameof(BattleBaseWindowOpened), BindingFlags.Static | BindingFlags.NonPublic);
                if (postfix == null)
                {
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                Plugin.Log.LogInfo("[DroneMining] 已挂载 UIBattleBaseWindow._OnOpen 后置（200 格仓储缩放）");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 挂载基站窗口补丁失败：" + e.Message);
            }
        }

        private static void BattleBaseWindowOpened(UIBattleBaseWindow __instance)
        {
            DroneMiningBaseCore.OnBattleBaseWindowOpened(__instance);
        }

        private static void TryPatch(Harmony harmony, Type type, string methodName, Type[] args, string postfixName)
        {
            try
            {
                MethodInfo target = args == null
                    ? AccessTools.Method(type, methodName)
                    : AccessTools.Method(type, methodName, args);
                if (target == null)
                {
                    Plugin.Log.LogWarning("[DroneMining] 找不到补丁目标 " + type.Name + "." + methodName + "，跳过（游戏版本漂移？）");
                    return;
                }
                MethodInfo postfix = typeof(DroneMiningBasePatches).GetMethod(postfixName, BindingFlags.Static | BindingFlags.NonPublic);
                if (postfix == null)
                {
                    Plugin.Log.LogWarning("[DroneMining] 找不到后置方法 " + postfixName);
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                Plugin.Log.LogInfo("[DroneMining] 已挂载 " + type.Name + "." + methodName + " 后置");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[DroneMining] 挂载 " + type.Name + "." + methodName + " 失败：" + e.Message);
            }
        }

        /// <summary>每逻辑帧驱动（主线程；与质量驱动器同款入口，已验证在多线程工厂模式下仍会调用）。</summary>
        private static void LogicFramePostfix()
        {
            DroneMiningBaseCore.OnLogicFrame();
        }

        private static void SetPCStatePostfix(BattleBaseComponent __instance, PowerConsumerComponent[] pcPool)
        {
            DroneMiningBaseCore.OnSetPCState(__instance, pcPool);
        }

        private static void InternalUpdatePostfix(BattleBaseComponent __instance, float power)
        {
            DroneMiningBaseCore.OnInternalUpdate(__instance, power);
        }
    }
}
