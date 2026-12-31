using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕全部 Harmony 补丁的挂载点（手动 Patch，不用 attribute 自动 PatchAll）。
    ///
    /// 为什么手动：本特性需要"补丁目标缺失时优雅降级并打日志"；attribute 方式一旦某个目标方法不存在，
    /// 会让 PatchAll 记录错误，排查困难。这里逐个 AccessTools.Method 解析 + try/catch，
    /// 缺哪个只降级哪一项，绝不影响其它特性。
    ///
    /// 补丁清单（对应报告 §4.2 / §4.4）：
    ///   P1/P2 `PlayerMove_Sail.GameTick` Prefix      → 阶段推进（蓄能）、记录帧起点、锁 warpCommand/warpSpeedControl
    ///   P2′  `PlayerController.GameTick`  Postfix    → 位置/速度确定性覆写、E1 能量注资、到达判定（在 UpdatePhysicsDirect 之后）
    ///   P5   `PlayerController.UpdateEnvironment` Postfix → 锁 warpState=1（否则 warpCommand=false 时每帧衰减归零）
    ///   P4   `VFInput.get__warpKey` Prefix           → 航行期禁用曲速快捷键（不可退出）
    ///   E1   `EjectorComponent.InternalUpdate` Prefix → 2715 永不发射太阳帆 + 蓄能动画（见 SlingshotEjectorGuard）
    ///   UI   `UIEjectorWindow._OnUpdate/_OnOpen`     → 目标选择 UI（见 SlingshotWindow）
    /// </summary>
    internal static class SlingshotPatches
    {
        internal static void Attach(Harmony harmony)
        {
            if (harmony == null)
            {
                Plugin.Log.LogError("[Slingshot] Harmony 为空，补丁未挂载");
                return;
            }

            // P1/P2：PlayerMove_Sail.GameTick(long)
            Patch(harmony, typeof(PlayerMove_Sail), "GameTick", new Type[] { typeof(long) },
                new HarmonyMethod(typeof(SlingshotPatches).GetMethod(nameof(SailPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                null, "P1/P2 PlayerMove_Sail.GameTick.Prefix");

            // P2′：PlayerController.GameTick(long) 的 Postfix（整帧最后，位置覆写最稳）
            Patch(harmony, typeof(PlayerController), "GameTick", new Type[] { typeof(long) },
                null,
                new HarmonyMethod(typeof(SlingshotPatches).GetMethod(nameof(ControllerPostfix), BindingFlags.Static | BindingFlags.NonPublic)),
                "P2 PlayerController.GameTick.Postfix");

            // P5：PlayerController.UpdateEnvironment() 的 Postfix（锁 warpState）
            Patch(harmony, typeof(PlayerController), "UpdateEnvironment", Type.EmptyTypes,
                null,
                new HarmonyMethod(typeof(SlingshotPatches).GetMethod(nameof(EnvironmentPostfix), BindingFlags.Static | BindingFlags.NonPublic)),
                "P5 PlayerController.UpdateEnvironment.Postfix");

            // P4：VFInput.get__warpKey 的 Prefix（航行期禁用曲速快捷键）
            Patch(harmony, typeof(VFInput), "get__warpKey", Type.EmptyTypes,
                new HarmonyMethod(typeof(SlingshotPatches).GetMethod(nameof(WarpKeyPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                null, "P4 VFInput.get__warpKey.Prefix");

            // 帧级守卫：2715 的 EjectorComponent 永不发射太阳帆 + 蓄能动画
            SlingshotEjectorGuard.Attach(harmony);

            // 〔0.12.x〕待命齿轮抑制：LogicFrame 后缀 + EntitySignRenderer.Draw 前缀双钩子
            // （FactorySystem 在 InternalUpdate 之后才写 signType=5，单靠组件后缀无效）。
            Patch(harmony, typeof(GameLogic), "LogicFrame", Type.EmptyTypes,
                null,
                new HarmonyMethod(typeof(SlingshotPatches).GetMethod(nameof(LogicFramePostfix), BindingFlags.Static | BindingFlags.NonPublic)),
                "E2 GameLogic.LogicFrame.Postfix（清理 2715 待命齿轮）");
            Patch(harmony, typeof(EntitySignRenderer), "Draw", Type.EmptyTypes,
                new HarmonyMethod(typeof(SlingshotPatches).GetMethod(nameof(EntitySignDrawPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                null, "E2 EntitySignRenderer.Draw.Prefix（清理 2715 待命齿轮）");

            // UI：目标星系/行星下拉 + 「弹射」按钮
            SlingshotWindow.Attach(harmony);

            // 〔0.12.0 · issue#2 回滚〕侧车快照/读档复位已移除；仅保留跨档守卫
            // （LoadCurrentGame Prefix / NewGame Postfix 清静态状态 + 每帧会话实例校验）。
            SlingshotSessionGuard.Attach(harmony);
        }

        /// <summary>通用挂载：解析不到目标只 warning 降级。</summary>
        internal static void Patch(Harmony harmony, Type type, string methodName, Type[] parameters,
            HarmonyMethod prefix, HarmonyMethod postfix, string label)
        {
            try
            {
                if (harmony == null || type == null || string.IsNullOrEmpty(methodName))
                {
                    Plugin.Log.LogWarning("[Slingshot] 补丁挂载参数为空：" + label);
                    return;
                }
                MethodInfo target = parameters != null
                    ? AccessTools.Method(type, methodName, parameters)
                    : AccessTools.Method(type, methodName);
                if (target == null)
                {
                    Plugin.Log.LogWarning("[Slingshot] 找不到补丁目标 " + type.Name + "." + methodName
                        + "（" + label + " 降级；游戏版本可能不匹配）");
                    return;
                }
                harmony.Patch(target, prefix: prefix, postfix: postfix);
                Plugin.Log.LogInfo("[Slingshot] 已挂载补丁 " + label + " → " + type.Name + "." + methodName);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 挂载补丁失败 " + label + "（已降级，不影响其它功能）：" + ex);
            }
        }

        // ------------------------------------------------------------------ 补丁方法

        private static void SailPrefix(PlayerMove_Sail __instance)
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                SlingshotVoyage.OnSailPrefix(__instance);
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "SailPrefix", ex);
            }
        }

        private static void ControllerPostfix(PlayerController __instance)
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                SlingshotVoyage.OnControllerPostfix(__instance);
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "ControllerPostfix", ex);
            }
        }

        private static void EnvironmentPostfix(PlayerController __instance)
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                SlingshotVoyage.OnEnvironmentPostfix(__instance);
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "EnvironmentPostfix", ex);
            }
        }

        /// <summary>〔0.12.x〕每逻辑帧末尾清 2715 已锁定目标后残留的待命齿轮（signType=5）。</summary>
        private static void LogicFramePostfix()
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                SlingshotBuildingCore.SuppressStandbySigns();
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "LogicFramePostfix", ex);
            }
        }

        /// <summary>〔0.12.x〕UI 绘制前再清一次，避免 FactorySystem 写入 5 后到帧末之间闪烁。</summary>
        private static void EntitySignDrawPrefix()
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                SlingshotBuildingCore.SuppressStandbySigns();
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "EntitySignDrawPrefix", ex);
            }
        }

        /// <summary>航行期把曲速快捷键的 getter 直接判为 false（报告 §4.4 #1）。</summary>
        private static bool WarpKeyPrefix(ref bool __result)
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return true;
                }
                if (SlingshotVoyage.WarpKeyBlocked)
                {
                    __result = false;
                    return false;
                }
            }
            catch
            {
            }
            return true;
        }
    }
}
