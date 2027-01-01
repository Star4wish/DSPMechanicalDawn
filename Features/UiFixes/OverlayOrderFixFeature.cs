using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.UiFixes
{
    /// <summary>
    /// 【临时改动 · 待 DSPCore 更新后回滚】
    /// 修复 DSPCore 0.3.0 OverlayPortalRuntime.BringTooltipToTop 将 In Game / Top Windows
    /// 整个容器 SetAsLastSibling() 导致的 UI 层级错乱问题：
    /// 触发过任意游戏内提示框（Item Tips / Button Tips）后，In Game 会被抬到 Top Windows 之上，
    /// 导致 ESC 菜单点击「保存游戏」时保存窗口被 Esc Menu 遮挡，点击「继续」后主界面与保存窗口重叠。
    /// 待官方 DSPCore 修复 OverlayPortalRuntime.BringTooltipToTop（不再对 Overlay Canvas 根容器
    /// In Game / Top Windows 调 SetAsLastSibling()）后，直接删除本文件及 Features/UiFixes/ 目录即可
    /// （由 FeatureRegistry 自动发现，无任何外部代码引用）。
    /// </summary>
    internal static class OverlayOrderFixFeature
    {
        private const string LogTag = "[UiFixes]";

        private static int _initialInGameIndex = -1;
        private static int _initialTopWindowsIndex = -1;
        private static bool _restoredLogged;

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }

            // Patch A：根因拦截 DSPCore.OverlayPortalRuntime.BringTooltipToTop(Component)
            try
            {
                Type portalType = AccessTools.TypeByName("DSPCore.OverlayPortalRuntime");
                MethodInfo bringToTop = portalType != null
                    ? AccessTools.Method(portalType, "BringTooltipToTop", new Type[] { typeof(Component) })
                    : null;
                if (bringToTop != null)
                {
                    harmony.Patch(bringToTop, prefix: new HarmonyMethod(typeof(OverlayOrderFixFeature), nameof(BringTooltipToTopPrefix)));
                    Plugin.Log.LogInfo(LogTag + " 已拦截 DSPCore.OverlayPortalRuntime.BringTooltipToTop，防止提升 In Game/Top Windows 根容器。");
                }
                else
                {
                    Plugin.Log.LogWarning(LogTag + " 未找到 DSPCore.OverlayPortalRuntime.BringTooltipToTop，仅保留层级自愈兜底。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(LogTag + " 拦截 BringTooltipToTop 失败（保留层级自愈兜底）：" + ex.Message);
            }

            // Patch B：防御性层级自愈
            try
            {
                HarmonyMethod capturePost = new HarmonyMethod(typeof(OverlayOrderFixFeature), nameof(CaptureInitialOrderPostfix));
                HarmonyMethod ensurePre = new HarmonyMethod(typeof(OverlayOrderFixFeature), nameof(EnsureOverlayLayerOrder));
                HarmonyMethod ensurePost = new HarmonyMethod(typeof(OverlayOrderFixFeature), nameof(EnsureOverlayLayerOrder));

                PatchIfFound(harmony, AccessTools.Method(typeof(UIRoot), "_OnOpen", Type.EmptyTypes), null, capturePost);
                PatchIfFound(harmony, AccessTools.Method(typeof(UIRoot), "OpenSaveGameWindow", Type.EmptyTypes), ensurePre, null);
                PatchIfFound(harmony, AccessTools.Method(typeof(UIRoot), "OpenLoadGameWindow", Type.EmptyTypes), ensurePre, null);
                PatchIfFound(harmony, AccessTools.Method(typeof(UIRoot), "OpenOptionWindow", Type.EmptyTypes), ensurePre, null);
                PatchIfFound(harmony, AccessTools.Method(typeof(UISaveGameWindow), "_OnOpen", Type.EmptyTypes), ensurePre, null);
                PatchIfFound(harmony, AccessTools.Method(typeof(UILoadGameWindow), "_OnOpen", Type.EmptyTypes), ensurePre, null);
                PatchIfFound(harmony, AccessTools.Method(typeof(UIOptionWindow), "_OnOpen", Type.EmptyTypes), ensurePre, null);
                PatchIfFound(harmony, AccessTools.Method(typeof(UIEscMenu), "_OnOpen", Type.EmptyTypes), null, ensurePost);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(LogTag + " 注册层级自愈补丁失败（已隔离）：" + ex.Message);
            }
        }

        private static void PatchIfFound(Harmony harmony, MethodInfo target, HarmonyMethod prefix, HarmonyMethod postfix)
        {
            if (target != null)
            {
                harmony.Patch(target, prefix: prefix, postfix: postfix);
            }
        }

        private static bool BringTooltipToTopPrefix(Component tip)
        {
            try
            {
                if (tip == null || tip.transform == null)
                {
                    return false;
                }
                UIRoot root = UIRoot.instance;
                Transform overlay = root != null && root.overlayCanvas != null ? root.overlayCanvas.transform : null;
                if (overlay == null)
                {
                    return true;
                }

                Transform canvasChild = tip.transform;
                while (canvasChild.parent != null && canvasChild.parent.GetComponent<Canvas>() == null)
                {
                    canvasChild = canvasChild.parent;
                }

                if (canvasChild.parent == overlay && canvasChild != tip.transform)
                {
                    // 仅在自身容器内把提示框及提示容器置顶，绝不对 In Game / Top Windows / Main Menu 调 SetAsLastSibling()
                    tip.transform.SetAsLastSibling();
                    Transform parent = tip.transform.parent;
                    if (parent != null && parent != canvasChild)
                    {
                        parent.SetAsLastSibling();
                        Transform grandParent = parent.parent;
                        if (grandParent != null && grandParent != canvasChild && grandParent.parent == canvasChild)
                        {
                            grandParent.SetAsLastSibling();
                        }
                    }
                    return false;
                }

                return true;
            }
            catch
            {
                return true;
            }
        }

        private static void CaptureInitialOrderPostfix()
        {
            try
            {
                CaptureInitialOrder();
            }
            catch
            {
            }
        }

        private static void CaptureInitialOrder()
        {
            UIRoot root = UIRoot.instance;
            if (root == null || root.overlayCanvas == null || root.uiGame == null || root.saveGameWindow == null)
            {
                return;
            }
            Transform overlay = root.overlayCanvas.transform;
            Transform inGame = root.uiGame.transform;
            Transform topWindows = root.saveGameWindow.transform.parent;
            if (inGame == null || topWindows == null || inGame.parent != overlay || topWindows.parent != overlay)
            {
                return;
            }
            int igIdx = inGame.GetSiblingIndex();
            int twIdx = topWindows.GetSiblingIndex();
            if (_initialInGameIndex < 0 && _initialTopWindowsIndex < 0 && igIdx < twIdx)
            {
                _initialInGameIndex = igIdx;
                _initialTopWindowsIndex = twIdx;
            }
        }

        private static void EnsureOverlayLayerOrder()
        {
            try
            {
                UIRoot root = UIRoot.instance;
                if (root == null)
                {
                    return;
                }
                Transform overlay = root.overlayCanvas != null ? root.overlayCanvas.transform : null;
                Transform inGame = root.uiGame != null ? root.uiGame.transform : null;
                Transform topWindows = root.saveGameWindow != null ? root.saveGameWindow.transform.parent : null;
                if (overlay == null || inGame == null || topWindows == null)
                {
                    return;
                }

                CaptureInitialOrder();

                if (inGame.parent == overlay && topWindows.parent == overlay)
                {
                    int igIdx = inGame.GetSiblingIndex();
                    int twIdx = topWindows.GetSiblingIndex();
                    if (igIdx >= twIdx)
                    {
                        int target = (_initialInGameIndex >= 0 && _initialInGameIndex <= twIdx)
                            ? _initialInGameIndex
                            : twIdx;
                        inGame.SetSiblingIndex(target);
                        if (!_restoredLogged)
                        {
                            _restoredLogged = true;
                            Plugin.Log.LogInfo(LogTag + " 已恢复 In Game 层级位于 Top Windows 之下，防止遮挡保存/读档/设置窗口。");
                        }
                    }
                }

                Transform dialogGroup = overlay.Find("DialogGroup");
                if (dialogGroup != null && topWindows.parent == overlay && dialogGroup.parent == overlay)
                {
                    int twIdx = topWindows.GetSiblingIndex();
                    int dgIdx = dialogGroup.GetSiblingIndex();
                    if (twIdx >= dgIdx)
                    {
                        topWindows.SetSiblingIndex(dgIdx);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(LogTag + " 恢复 Overlay 层级失败（已隔离）：" + ex.Message);
            }
        }
    }
}
