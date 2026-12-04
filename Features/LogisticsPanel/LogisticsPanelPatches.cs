using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.LogisticsPanel
{
    /// <summary>
    /// 〔0.6.0 / #6〕物流总控面板补丁（全部显式挂载、可整体关闭；类上不带 [HarmonyPatch]）。
    ///
    /// 与 0.5.x 的差异：**不再**克隆主分页、不再改 `GetCurrentMainTabId`/`filter.typeFilter`；
    /// 只做两件事：① 配送器分页注入质量驱动器伪条目并接管其显示/点击；② 清理 0.5.x 遗留的非法 filter 位。
    /// </summary>
    internal static class LogisticsPanelPatches
    {
        internal static void Apply(Harmony harmony)
        {
            int mounted = 0;
            mounted += Mount(harmony, typeof(UIControlPanelWindow), "DetermineFilterResults", null, "WindowDeterminePostfix");
            mounted += Mount(harmony, typeof(UIControlPanelWindow), "_OnOpen", "WindowOpenPrefix", null);
            mounted += Mount(harmony, typeof(UIControlPanelDispenserEntry), "OnSetTarget", "EntrySetTargetPrefix", null);
            mounted += Mount(harmony, typeof(UIControlPanelDispenserEntry), "OnUnsetTarget", "EntryUnsetTargetPrefix", null);
            mounted += Mount(harmony, typeof(UIControlPanelDispenserEntry), "_OnUpdate", "EntryUpdatePrefix", null);
            mounted += Mount(harmony, typeof(UIControlPanelDispenserEntry), "OnViewToTargetButtonClick", "EntryViewPrefix", null);
            mounted += Mount(harmony, typeof(UIControlPanelDispenserEntry), "OnFillNecessaryButtonClick", "EntryFillPrefix", null);

            // 基类点击：命中我们的条目则定位并吞掉（不进入原版 dispenser inspector）。
            mounted += Mount(harmony, typeof(UIControlPanelObjectEntry), "OnSelectButtonClick", "EntrySelectPrefix", null);

            // isTargetDataValid 是属性 getter（原版判断 dispenser.id>0）。
            try
            {
                MethodInfo getter = AccessTools.PropertyGetter(typeof(UIControlPanelDispenserEntry), "isTargetDataValid");
                MethodInfo postfix = AccessTools.Method(typeof(LogisticsPanelPatches), "EntryValidPostfix");
                if (getter == null || postfix == null)
                {
                    Plugin.Log.LogWarning("[物流面板] 找不到 UIControlPanelDispenserEntry.isTargetDataValid，条目有效性判定未挂载。");
                }
                else
                {
                    harmony.Patch(getter, null, new HarmonyMethod(postfix));
                    mounted++;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[物流面板] 挂载 isTargetDataValid 失败：" + ex.Message);
            }

            // 仅测试钩子用（默认关；未开时函数体立即返回）。
            mounted += Mount(harmony, typeof(GameMain), "FixedUpdate", null, "GameFixedUpdatePostfix");

            Plugin.Log.LogInfo("[物流面板] 0.6.0 补丁已挂载 " + mounted + " 处（DetermineFilterResults 1 + _OnOpen 1 + 条目 4 + 点击 3 + 每帧 1）。");
        }

        private static int Mount(Harmony harmony, Type targetType, string methodName, string prefixName, string postfixName)
        {
            try
            {
                MethodInfo target = AccessTools.Method(targetType, methodName);
                if (target == null)
                {
                    Plugin.Log.LogWarning("[物流面板] 目标缺失，跳过：" + targetType.Name + "." + methodName);
                    return 0;
                }
                HarmonyMethod prefix = null;
                HarmonyMethod postfix = null;
                if (!string.IsNullOrEmpty(prefixName))
                {
                    MethodInfo p = AccessTools.Method(typeof(LogisticsPanelPatches), prefixName);
                    if (p == null) { Plugin.Log.LogWarning("[物流面板] 宿主缺失：" + prefixName); return 0; }
                    prefix = new HarmonyMethod(p);
                }
                if (!string.IsNullOrEmpty(postfixName))
                {
                    MethodInfo p = AccessTools.Method(typeof(LogisticsPanelPatches), postfixName);
                    if (p == null) { Plugin.Log.LogWarning("[物流面板] 宿主缺失：" + postfixName); return 0; }
                    postfix = new HarmonyMethod(p);
                }
                harmony.Patch(target, prefix, postfix);
                return 1;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[物流面板] 挂载 " + targetType.Name + "." + methodName + " 失败：" + ex.Message);
                return 0;
            }
        }

        // ------------------------------------------------------------------ 宿主方法

        private static void WindowDeterminePostfix(UIControlPanelWindow __instance)
        {
            try
            {
                DispenserBridge.InjectDriverEntries(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] DetermineFilterResults 后置失败（原版列表不受影响）：" + ex);
            }
        }

        private static void WindowOpenPrefix(UIControlPanelWindow __instance)
        {
            try
            {
                DispenserBridge.SanitizeFilter(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] _OnOpen 前缀清理失败：" + ex);
            }
        }

        private static bool EntrySetTargetPrefix(UIControlPanelDispenserEntry __instance)
        {
            try
            {
                return DispenserBridge.OnSetTarget(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] OnSetTarget 前置换失败（交回原版）：" + ex);
                return true;
            }
        }

        private static bool EntryUnsetTargetPrefix(UIControlPanelDispenserEntry __instance)
        {
            try
            {
                return DispenserBridge.OnUnsetTarget(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] OnUnsetTarget 前缀失败（交回原版）：" + ex);
                return true;
            }
        }

        private static bool EntryUpdatePrefix(UIControlPanelDispenserEntry __instance)
        {
            try
            {
                return DispenserBridge.OnUpdate(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] _OnUpdate 前缀失败（交回原版）：" + ex);
                return true;
            }
        }

        private static bool EntryViewPrefix(UIControlPanelDispenserEntry __instance)
        {
            try
            {
                return DispenserBridge.OnViewToTarget(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] OnViewToTargetButtonClick 前缀失败（交回原版）：" + ex);
                return true;
            }
        }

        private static bool EntryFillPrefix(UIControlPanelDispenserEntry __instance)
        {
            try
            {
                return DispenserBridge.OnViewToTarget(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] OnFillNecessaryButtonClick 前缀失败（交回原版）：" + ex);
                return true;
            }
        }

        private static bool EntrySelectPrefix(UIControlPanelObjectEntry __instance)
        {
            try
            {
                return DispenserBridge.OnSelectButtonClick(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] OnSelectButtonClick 前缀失败（交回原版）：" + ex);
                return true;
            }
        }

        private static void EntryValidPostfix(UIControlPanelDispenserEntry __instance, ref bool __result)
        {
            try
            {
                __result = DispenserBridge.IsTargetDataValid(__instance, __result);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] isTargetDataValid 后置失败：" + ex);
            }
        }

        private static void GameFixedUpdatePostfix()
        {
            try
            {
                DispenserBridge.OnGameFixedUpdate();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] 每帧驱动失败（已隔离）：" + ex);
            }
        }
    }
}
