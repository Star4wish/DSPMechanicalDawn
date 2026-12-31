using System;
using System.IO;
using System.Reflection;
using DSPCore;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 2705 物质重组炉独立 UI 控制器（DSPCore 0.3.0 UiWindow）。
    /// 打开 2705 时隐藏原版 UIAssemblerWindow，显示新版 MaterialReformerPanel；
    /// 切换到其它装配器时自动关闭新面板并恢复原版窗口。
    /// </summary>
    internal static class MaterialReformerUI
    {
        private static MaterialReformerPanel _panel;
        private static UIAssemblerWindow _hiddenAssemblerWindow;
        private static PlanetFactory _activeFactory;
        private static int _activeEntityId;
        private static int _activeAssemblerId;
        private static bool _lifecycleHooked;

        internal static void ResetState()
        {
            _activeFactory = null;
            _activeEntityId = 0;
            _activeAssemblerId = 0;
            _hiddenAssemblerWindow = null;
            if (_panel != null)
            {
                try
                {
                    if (_panel.active)
                    {
                        _panel.CloseSilently();
                    }
                }
                catch
                {
                }
            }
        }

        /// <summary>
        /// 切离 2705 时恢复原版窗口：同类型建筑之间切换只改 assemblerId、不会重新 _Open，
        /// 因此隐藏后的 UIAssemblerWindow 需要显式重新激活；仅当游戏仍把它视为打开（active=true）时恢复。
        /// </summary>
        private static void ResetStateAndRestore()
        {
            UIAssemblerWindow win = _hiddenAssemblerWindow;
            ResetState();
            try
            {
                if (win != null && win.gameObject != null && win.active && !win.gameObject.activeSelf)
                {
                    win.gameObject.SetActive(true);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(MaterialReformerConsts.LogTag + " 恢复原版 UIAssemblerWindow 失败（已隔离）：" + ex.Message);
            }
        }

        private static void EnsureLifecycleHooked()
        {
            if (_lifecycleHooked) return;
            _lifecycleHooked = true;
            try
            {
                Harmony h = new Harmony(MechDawnConst.Guid + ".MaterialReformerUI");
                MethodInfo destroy = AccessTools.Method(typeof(GameData), "Destroy", Type.EmptyTypes);
                if (destroy != null) h.Patch(destroy, postfix: new HarmonyMethod(typeof(MaterialReformerUI).GetMethod(nameof(ResetState), BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)));
                MethodInfo shut = AccessTools.Method(typeof(UIGame), "ShutAllFunctionWindow", Type.EmptyTypes);
                if (shut != null) h.Patch(shut, postfix: new HarmonyMethod(typeof(MaterialReformerUI).GetMethod(nameof(ResetState), BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(MaterialReformerConsts.LogTag + " 注册 UI 生命周期钩子失败：" + ex.Message);
            }
        }

        private static MaterialReformerPanel EnsurePanel()
        {
            EnsureLifecycleHooked();
            if (_panel != null) return _panel;
            try
            {
                _panel = Plugin.Mod != null
                    ? Plugin.Mod.CreateWindow<MaterialReformerPanel>("MaterialReformerPanel", UiText.T("物质重组炉", "Material Reformer"))
                    : null;
                if (_panel != null)
                {
                    _panel.Configure(OnPanelUserClosed);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(MaterialReformerConsts.LogTag + " 创建 MaterialReformerPanel 失败：" + ex);
            }
            return _panel;
        }

        private static void OnPanelUserClosed()
        {
            ResetState();
            try
            {
                if (GameMain.mainPlayer != null && GameMain.mainPlayer.controller != null
                    && GameMain.mainPlayer.controller.actionInspect != null)
                {
                    GameMain.mainPlayer.controller.actionInspect.InspectNothing();
                }
            }
            catch
            {
            }
        }

        /// <summary>监听原版 UIAssemblerWindow._OnUpdate：若是 2705 则接管为独立 MaterialReformerPanel。</summary>
        [HarmonyPatch(typeof(UIAssemblerWindow), "_OnUpdate")]
        internal static class PatchAssemblerWindowUpdate
        {
            private static bool Prefix(UIAssemblerWindow __instance)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null || __instance.factory == null || __instance.factorySystem == null)
                    {
                        return true;
                    }
                    int assemblerId = __instance.assemblerId;
                    if (assemblerId <= 0 || assemblerId >= __instance.factorySystem.assemblerCursor)
                    {
                        return true;
                    }
                    if (__instance.factorySystem.assemblerPool[assemblerId].id != assemblerId)
                    {
                        return true;
                    }
                    int entityId = __instance.factorySystem.assemblerPool[assemblerId].entityId;
                    if (!MaterialReformerLogic.IsReformerEntity(__instance.factory, entityId))
                    {
                        // 切到普通制造台：收起 2705 面板并恢复原版制造台窗口
                        if (_panel != null && _panel.active)
                        {
                            ResetStateAndRestore();
                        }
                        else
                        {
                            _hiddenAssemblerWindow = null;
                        }
                        return true;
                    }

                    // 隐藏原版制造台窗口，改由独立 MaterialReformerPanel 呈现
                    _hiddenAssemblerWindow = __instance;
                    if (__instance.gameObject != null && __instance.gameObject.activeSelf)
                    {
                        __instance.gameObject.SetActive(false);
                    }
                    OpenFor(__instance.factory, entityId, assemblerId);
                    return false;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(MaterialReformerConsts.LogTag + " 接管窗口失败（已隔离）：" + e);
                    return true;
                }
            }
        }

        private static void OpenFor(PlanetFactory factory, int entityId, int assemblerId)
        {
            MaterialReformerPanel panel = EnsurePanel();
            if (panel == null) return;
            _activeFactory = factory;
            _activeEntityId = entityId;
            _activeAssemblerId = assemblerId;
            if (!panel.active)
            {
                panel._Open();
            }
            RefreshActive();
        }

        [HarmonyPatch(typeof(UIGame), "_OnUpdate")]
        internal static class PatchUiGameUpdate
        {
            private static void Postfix()
            {
                if (_panel == null || !_panel.active) return;
                RefreshActive();
            }
        }

        private static void RefreshActive()
        {
            try
            {
                if (_panel == null || !_panel.active || _activeFactory == null || _activeFactory.factorySystem == null)
                {
                    return;
                }
                if (GameMain.localPlanet == null || GameMain.localPlanet.factory != _activeFactory)
                {
                    ResetStateAndRestore();
                    return;
                }
                if (_activeEntityId <= 0 || _activeEntityId >= _activeFactory.entityCursor
                    || _activeFactory.entityPool[_activeEntityId].id != _activeEntityId
                    || !MaterialReformerLogic.IsReformerEntity(_activeFactory, _activeEntityId))
                {
                    ResetStateAndRestore();
                    return;
                }
                // 如果玩家已取消选中该实体，自动关闭面板
                if (GameMain.mainPlayer != null && GameMain.mainPlayer.controller != null
                    && GameMain.mainPlayer.controller.actionInspect != null)
                {
                    int inspectId = GameMain.mainPlayer.controller.actionInspect.inspectId;
                    if (inspectId != _activeEntityId)
                    {
                        ResetStateAndRestore();
                        return;
                    }
                }

                ReformerState state;
                if (!MaterialReformerStateStore.TryGet(_activeFactory.factorySystem, _activeEntityId, out state))
                {
                    state = new ReformerState();
                }

                float powerRatio = 1f;
                int pcId = _activeFactory.entityPool[_activeEntityId].powerConId;
                if (pcId > 0 && _activeFactory.powerSystem != null && _activeFactory.powerSystem.consumerPool != null
                    && pcId < _activeFactory.powerSystem.consumerPool.Length)
                {
                    int netId = _activeFactory.powerSystem.consumerPool[pcId].networkId;
                    if (netId > 0 && _activeFactory.powerSystem.networkServes != null
                        && netId < _activeFactory.powerSystem.networkServes.Length)
                    {
                        powerRatio = _activeFactory.powerSystem.networkServes[netId];
                    }
                }
                _panel.Apply(state, powerRatio);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(MaterialReformerConsts.LogTag + " 面板刷新异常：" + ex.Message);
            }
        }

        /// <summary>规格 §21.8：2705 不做配方面板 —— 拦掉"选择配方"入口。</summary>
        [HarmonyPatch(typeof(UIAssemblerWindow), "OnSelectRecipeClick")]
        internal static class PatchOnSelectRecipeClick
        {
            private static bool Prefix(UIAssemblerWindow __instance)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null || __instance.factory == null || __instance.factorySystem == null)
                    {
                        return true;
                    }
                    int assemblerId = __instance.assemblerId;
                    if (assemblerId <= 0 || assemblerId >= __instance.factorySystem.assemblerCursor)
                    {
                        return true;
                    }
                    int entityId = __instance.factorySystem.assemblerPool[assemblerId].entityId;
                    if (!MaterialReformerLogic.IsReformerEntity(__instance.factory, entityId))
                    {
                        return true;
                    }
                    return false;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(MaterialReformerConsts.LogTag + " 拦截配方选择失败（已隔离）：" + e);
                    return true;
                }
            }
        }
    }
}
