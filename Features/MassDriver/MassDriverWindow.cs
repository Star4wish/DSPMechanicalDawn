using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using DSPCore;
using DSPMechDawn.Features.Slingshot.Ui;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 2706 质量驱动器窗口控制器（DSPCore 0.3.0 通用 UI 重制）。
    ///
    /// 业务数据流保持不变：MassDriverCore 的 DriverState 仍是唯一事实源；本类只读状态，
    /// 负责把原版 UIEjectorWindow 的打开/更新/关闭生命周期桥接到 DSPCore <see cref="MassDriverPanel"/>。
    ///
    /// 与旧实现的关键差异：
    /// - 不再隐藏几个原版控件后叠加三行自绘灰下拉；打开 2706 时隐藏整个原版 UIEjectorWindow，
    ///   显示独立 DSPCore UiWindow「质量驱动器 · 物流调度」；切回 2311 弹射器时恢复原版窗口。
    /// - 目标行星/物流塔使用 DSPCore UiComboBox；主操作/全部取回使用 UiFlatButton；
    ///   状态卡/供电按引力弹弓的层级排布，全部进入 DSPCore 窗口管理与语义色板。
    /// - 货物操作：金色「装填货物」经 DSPCore 0.3.0 的 mod.PickItem() 从玩家背包选择货物并真实转移；
    ///   「全部取回」把货舱退回玩家背包（背包满按原版掉落在机器旁）。分拣器自动输入路径未改动。
    /// - 动态文本只在模型签名变化时刷新，不在 Update 重建控件。
    /// </summary>
    internal static class MassDriverWindow
    {
        private const int DriverProtoId = 2706;
        private const string UiTag = "[MassDriver/UI]";
        private const string PanelObjectName = "mechdawn-mass-driver-panel";
        private static string PanelTitle => UiText.T("质量驱动器 · 物流调度", "Mass Driver · Logistics Dispatch");

        private static MassDriverPanel _panel;
        private static UIEjectorWindow _boundWindow;
        private static int _boundEntityId;
        private static bool _controllerClosing;
        private static bool _building;
        private static bool _warnedPanel;
        private static FieldInfo _servingStorageField;
        private static string _lastViewKey;
        private static readonly StringBuilder ViewKeyBuffer = new StringBuilder(192);
        private static string _lastHint;
        private static List<PlanetData> _planets = new List<PlanetData>();
        private static List<StationComponent> _stations = new List<StationComponent>();
        private static string _lastSignature;

        private struct goCache
        {
            public UIEjectorWindow window;
            public int entityId;
        }

        private static goCache _cache;

        [HarmonyPatch(typeof(UIEjectorWindow), "_OnUpdate")]
        internal static class OnUpdatePatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIEjectorWindow __instance)
            {
                try
                {
                    Refresh(__instance);
                }
                catch (Exception ex)
                {
                    if (_cache.window == null)
                    {
                        Plugin.Log.LogWarning("[MassDriver] 窗口补丁异常（已隔离）：" + ex.Message);
                    }
                }
            }
        }

        /// <summary>
        /// 〔0.5.0 · 诊断/兜底〕DevConsole 的 `ejector` 命令（`OpenFirstMassDriver`）在本存档抛
        /// IndexOutOfRangeException，导致自动化拿不到窗口截图。这里加一个 finalizer：
        ///   ① 打印**完整堆栈**（定位到底是谁越界）；
        ///   ② 用自己的安全路径把窗口再打开一次（逐步 try/catch + 池长度保护），
        ///      这样即使原版命令路径有坑，`ejector` 命令也能用。
        /// 只在本特性自己的文件里打补丁，没有修改 Core/DevConsole.cs。
        /// </summary>
        [HarmonyPatch(typeof(DevConsole), "OpenFirstMassDriver")]

        /// <summary>
        /// 〔0.5.0 · #11〕原版 `UIEjectorWindow._OnOpen` 在「本星系没有戴森云/太阳帆轨道」时会抛
        /// IndexOutOfRangeException（例如还没建戴森球的存档），窗口直接开不出来。
        /// 质量驱动器已经**不依赖太阳帆/戴森云**了，所以这里兜底：记录一次异常堆栈，然后吞掉，
        /// 让窗口继续打开（原版 2311 弹射器如果真缺轨道，行为只是少了轨道选择区的刷新）。
        /// </summary>
        [HarmonyPatch(typeof(UIEjectorWindow), "_OnOpen")]
        internal static class OnOpenResiliencePatch
        {
            [HarmonyFinalizer]
            private static Exception Finalizer(Exception __exception)
            {
                if (__exception != null)
                {
                    Plugin.Log.LogWarning("[MassDriver] UIEjectorWindow._OnOpen 异常（已兜底，窗口继续打开）：" + __exception);
                }
                return null;
            }
        }

        /// <summary>
        /// 〔0.5.0 · #11〕玩家的「货舱」操作（拖入 / 快速填充 filler / 取出）→ 同步到我们的货物状态。
        /// 原版这个方法把格子的 count/inc 写进 ejector.bulletCount/bulletInc；2706 的货舱语义由我们接管，
        /// 所以在这里把顺序反转：以格子内容为准登记货物。
        /// </summary>
        [HarmonyPatch(typeof(UIEjectorWindow), "OnManualServingContentChange")]
        internal static class OnManualServingChangePatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIEjectorWindow __instance)
            {
                try
                {
                    int entityId;
                    DriverState st;
                    if (!Resolve(__instance, out entityId, out st) || st == null)
                    {
                        return;
                    }
                    PlanetData planet = GameMain.localPlanet;
                    if (planet == null || planet.factory == null || planet.factory.factorySystem == null)
                    {
                        return;
                    }
                    int ejectorId = __instance.ejectorId;
                    EjectorComponent[] pool = planet.factory.factorySystem.ejectorPool;
                    if (pool == null || ejectorId <= 0 || ejectorId >= pool.Length || pool[ejectorId].id != ejectorId)
                    {
                        return;
                    }
                    EjectorComponent ej = pool[ejectorId];
                    // 原版会把格子写进 ejector.bulletCount，但我们恒清零；以 servingStorage 格子为准同步自定义货舱。
                    if (_servingStorageField == null)
                    {
                        _servingStorageField = AccessTools.Field(typeof(UIEjectorWindow), "servingStorage");
                    }
                    StorageComponent serving = _servingStorageField != null
                        ? _servingStorageField.GetValue(__instance) as StorageComponent : null;
                    if (serving != null && serving.grids != null && serving.grids.Length > 0)
                    {
                        MassDriverCore.ApplyServingBox(planet.factory, entityId,
                            serving.grids[0].itemId, serving.grids[0].count, serving.grids[0].inc);
                    }
                    else
                    {
                        MassDriverCore.ApplyServingBox(planet.factory, entityId, ej.bulletId, ej.bulletCount, ej.bulletInc);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[MassDriver] 货舱同步异常（已隔离）：" + ex.Message);
                }
            }
        }

        /// <summary>〔#2〕打开 2706 时在 _OnOpen 后置立即接管，消除首帧闪出原版窗口及等待扫描的 1 秒延迟。</summary>
        [HarmonyPatch(typeof(UIEjectorWindow), "_OnOpen")]
        internal static class OnOpenInstantBindPatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIEjectorWindow __instance)
            {
                try
                {
                    Refresh(__instance);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(UiTag + " _OnOpen 即时接管异常（已隔离）：" + ex.Message);
                }
            }
        }

        /// <summary>原版弹射器窗口无论由谁关闭（游戏 ShutAllFunctionWindow / DevConsole closeui / 切到2311再关），同步收起 DSPCore 面板。</summary>
        [HarmonyPatch(typeof(UIEjectorWindow), "_OnClose")]
        internal static class OnClosePatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIEjectorWindow __instance)
            {
                try { OnVanillaClosed(__instance); }
                catch (Exception ex) { Plugin.Log.LogWarning(UiTag + " 窗口关闭同步异常（已隔离）：" + ex.Message); }
            }
        }

        // ------------------------------------------------------------------ DSPCore 面板生命周期

        private static void Refresh(UIEjectorWindow win)
        {
            int entityId;
            DriverState st;
            if (!Resolve(win, out entityId, out st))
            {
                OnNotOurDriver(win);
                return;
            }
            bool rebind = _boundWindow != win || _boundEntityId != entityId;
            if (rebind)
            {
                _lastViewKey = null;
                _lastHint = null;
                _lastSignature = null;
            }
            _cache = new goCache { window = win, entityId = entityId };
            _boundWindow = win;
            _boundEntityId = entityId;
            HideVanillaWindow(win);
            if (!EnsurePanel(win, entityId))
            {
                // 创建失败兜底：把原版窗口还给玩家，不让界面消失且不可操作。
                RestoreVanillaWindow(win);
                return;
            }
            if (!_building) RebuildLists(st);
            RefreshView(win, st);
        }

        private static void HideVanillaWindow(UIEjectorWindow win)
        {
            if (win == null || win.gameObject == null) return;
            if (win.gameObject.activeSelf)
            {
                win.gameObject.SetActive(false);
                Plugin.Log.LogInfo(UiTag + " 已隐藏原版 UIEjectorWindow；2706 界面由 DSPCore UiWindow（MassDriverPanel）独立呈现。");
            }
        }

        private static void RestoreVanillaWindow(UIEjectorWindow win)
        {
            if (win == null || win.gameObject == null) return;
            if (win.active && !win.gameObject.activeSelf)
            {
                win.gameObject.SetActive(true);
                Plugin.Log.LogInfo(UiTag + " 已恢复原版 UIEjectorWindow（标准弹射器界面）。");
            }
        }

        private static bool EnsurePanel(UIEjectorWindow win, int entityId)
        {
            if (_panel != null && _panel.destroyed) _panel = null;
            if (_panel == null)
            {
                _panel = Plugin.Mod.CreateWindow<MassDriverPanel>(PanelObjectName, PanelTitle);
                if (_panel == null)
                {
                    if (!_warnedPanel)
                    {
                        _warnedPanel = true;
                        Plugin.Log.LogWarning(UiTag + " DSPCore mod.CreateWindow<MassDriverPanel> 返回 null，保留原版窗口兜底。");
                    }
                    return false;
                }
                _panel.Configure(OnPlanetSelectedFromPanel, OnStationSelectedFromPanel, OnLoadCargoRequested, OnLoadNetRequested, OnReturnCargoRequested, OnPanelUserClosed);
                Plugin.Log.LogInfo(UiTag + " 已创建 DSPCore 0.3.0 通用 UI 面板：UiWindow + GridDsl + UiComboBox + UiFlatButton + FeRoundedSprite（580x472）。");
            }
            if (_panel.gameObject == null || !_panel.gameObject.activeSelf)
            {
                _panel.Open();
                _panel.AlignToVanilla(win != null ? win.windowTrans : null);
                _lastViewKey = null;
                Plugin.Log.LogInfo(UiTag + " 已打开质量驱动器 DSPCore 面板（entity=" + entityId + "）。");
            }
            return true;
        }

        /// <summary>〔#2〕进档后预创建并隐藏面板单例，避免首次点击时产生建表/UI 构造延迟。</summary>
        internal static void PrewarmPanel()
        {
            try
            {
                if (_panel != null && !_panel.destroyed) return;
                if (Plugin.Mod == null) return;
                _panel = Plugin.Mod.CreateWindow<MassDriverPanel>(PanelObjectName, PanelTitle);
                if (_panel != null)
                {
                    _panel.Configure(OnPlanetSelectedFromPanel, OnStationSelectedFromPanel, OnLoadCargoRequested, OnLoadNetRequested, OnReturnCargoRequested, OnPanelUserClosed);
                    _panel.CloseFromController();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(UiTag + " 预创建面板失败（已隔离，首次点击将按懒创建兜底）：" + ex.Message);
            }
        }

        /// <summary>2311 普通弹射器/窗口已关闭/状态失效：收起面板并恢复原版窗口可见性。</summary>
        private static void OnNotOurDriver(UIEjectorWindow win)
        {
            if (_boundWindow != null || _panel != null)
            {
                ClosePanelFromController();
            }
            _cache = default(goCache);
            RestoreVanillaWindow(win);
        }

        private static void ClosePanelFromController()
        {
            if (_controllerClosing) return;
            _controllerClosing = true;
            try
            {
                if (_panel != null && !_panel.destroyed) _panel.CloseFromController();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(UiTag + " 收起 DSPCore 面板异常（已隔离）：" + ex.Message);
            }
            finally
            {
                _controllerClosing = false;
                _boundWindow = null;
                _boundEntityId = 0;
                _lastViewKey = null;
                _lastHint = null;
                _lastSignature = null;
                _cache = default(goCache);
            }
        }

        private static void OnVanillaClosed(UIEjectorWindow win)
        {
            if (_boundWindow == null) return;
            if (win != null && _boundWindow != win) return;
            if (_controllerClosing)
            {
                _boundWindow = null;
                _boundEntityId = 0;
                _lastViewKey = null;
                _lastHint = null;
                _lastSignature = null;
                _cache = default(goCache);
                return;
            }
            ClosePanelFromController();
        }

        /// <summary>DSPCore UiWindow 自身关闭（右上角 X / IsWindowFunctional / ShutAllFunctionWindow）→ 同步关原版并清查看状态。</summary>
        private static void OnPanelUserClosed()
        {
            if (_controllerClosing) return;
            _controllerClosing = true;
            try
            {
                try
                {
                    Player player = GameMain.mainPlayer;
                    if (player != null && player.controller != null && player.controller.actionInspect != null)
                        player.controller.actionInspect.InspectNothing();
                }
                catch (Exception ex) { Plugin.Log.LogWarning(UiTag + " 关闭时清理查看目标失败（已隔离）：" + ex.Message); }
                UIRoot root = UIRoot.instance;
                if (root != null && root.uiGame != null && _boundWindow != null && _boundWindow.active)
                {
                    root.uiGame.ShutEjectorWindow();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(UiTag + " 面板关闭联动原版窗口失败（已隔离）：" + ex.Message);
            }
            finally
            {
                _controllerClosing = false;
                _boundWindow = null;
                _boundEntityId = 0;
                _lastViewKey = null;
                _lastHint = null;
                _lastSignature = null;
                _cache = default(goCache);
            }
        }

        // ------------------------------------------------------------------ 视图模型（只读 DriverState）

        private static void RefreshView(UIEjectorWindow win, DriverState st)
        {
            int powerPercent = ReadPowerPercent(win, st);
            long totalTicks = Math.Max(1L, MassDriverConsts.GetEffectiveIntervalTicks());
            long remainTicks = Math.Max(0L, st.ReadyTick - MassDriverCore.CurrentTick);
            if (remainTicks > totalTicks) remainTicks = totalTicks;
            long remainTenth = (remainTicks + 5L) / 6L;
            string hint = !string.IsNullOrEmpty(_lastHint) ? _lastHint : BuildDefaultHint(st);
            ViewKeyBuffer.Length = 0;
            ViewKeyBuffer.Append((int)st.Status).Append('|').Append(st.CargoItemId).Append('|').Append(st.CargoCount).Append('|').Append(st.CargoInc)
                .Append('|').Append(st.BrakeNetCount).Append('|').Append(remainTenth).Append('|').Append(totalTicks)
                .Append('|').Append(st.TargetStationId).Append('|').Append(st.TargetPlanetId)
                .Append('|').Append(st.LastResolvedStationId).Append('|').Append(st.LastResolvedPlanetId)
                .Append('|').Append(st.LaunchPending ? 1 : 0).Append('|').Append(powerPercent).Append('|').Append(hint);
            string key = ViewKeyBuffer.ToString();
            if (string.Equals(key, _lastViewKey, StringComparison.Ordinal)) return;
            _lastViewKey = key;
            if (_panel != null) _panel.Apply(BuildModel(st, powerPercent, hint, remainTicks, totalTicks));
        }

        private static MassDriverUiModel BuildModel(DriverState st, int powerPercent, string hint, long remainTicks, long totalTicks)
        {
            MassDriverUiModel model = new MassDriverUiModel();
            switch (st.Status)
            {
                case MassDriverStatus.Idle:
                    model.PhaseText = st.CargoCount > 0
                        ? UiText.T("空闲 · 已装填", "Idle · Loaded")
                        : UiText.T("空闲 · 待装填", "Idle · Awaiting cargo");
                    model.PhaseTone = st.CargoCount > 0 ? FeTextTone.Accent : FeTextTone.Body;
                    break;
                case MassDriverStatus.WaitCargo:
                    model.PhaseText = st.CargoCount > 0
                        ? UiText.T("货物不足一堆叠", "Cargo below one stack")
                        : UiText.T("空闲 · 待装填", "Idle · Awaiting cargo");
                    model.PhaseTone = st.CargoCount > 0 ? FeTextTone.Accent : FeTextTone.Body;
                    break;
                case MassDriverStatus.WaitSail:
                    model.PhaseText = UiText.T("等待太阳帆", "Waiting for solar sails");
                    model.PhaseTone = FeTextTone.Warning;
                    break;
                case MassDriverStatus.WaitWindow:
                    model.PhaseText = UiText.T("等待投送", "Waiting to deliver");
                    model.PhaseTone = FeTextTone.Accent;
                    break;
                case MassDriverStatus.Launching:
                    model.PhaseText = UiText.T("发射中…", "Launching…");
                    model.PhaseTone = FeTextTone.Accent;
                    break;
                case MassDriverStatus.TargetMissing:
                    model.PhaseText = UiText.T("无可用目标物流塔", "No target station available");
                    model.PhaseTone = FeTextTone.Warning;
                    break;
                case MassDriverStatus.NoSlot:
                    model.PhaseText = UiText.T("目标塔槽位不足", "Target station has no free capacity");
                    model.PhaseTone = FeTextTone.Warning;
                    break;
                case MassDriverStatus.LaunchTimeout:
                    model.PhaseText = UiText.T("发射超时取消", "Launch cancelled (timeout)");
                    model.PhaseTone = FeTextTone.Warning;
                    break;
                case MassDriverStatus.NoNet:
                    model.PhaseText = UiText.T("缺少货物减速网", "Missing Cargo Braking Net");
                    model.PhaseTone = FeTextTone.Warning;
                    break;
                case MassDriverStatus.LaunchBlocked:
                    model.PhaseText = UiText.T("发射受阻 · 等待窗口", "Launch blocked · waiting for window");
                    model.PhaseTone = FeTextTone.Warning;
                    break;
                default:
                    model.PhaseText = StatusText(st.Status);
                    model.PhaseTone = FeTextTone.Body;
                    break;
            }

            if (st.TargetStationId > 0)
            {
                model.TargetText = StationLabel(st.TargetStationId, st.TargetPlanetId) + " @ " + PlanetName(st.TargetPlanetId)
                    + UiText.T("（手选）", " (manual)");
                model.TargetTone = FeTextTone.Body;
            }
            else if (st.LastResolvedStationId > 0)
            {
                model.TargetText = UiText.T("自动 → ", "Auto → ")
                    + StationLabel(st.LastResolvedStationId, st.LastResolvedPlanetId) + " @ " + PlanetName(st.LastResolvedPlanetId);
                model.TargetTone = FeTextTone.Body;
            }
            else if (st.CargoItemId > 0)
            {
                model.TargetText = UiText.T("自动选择 · 暂无可用目标塔", "Auto · no target station available");
                model.TargetTone = FeTextTone.Warning;
            }
            else
            {
                model.TargetText = UiText.T("自动选择 · 装填后匹配目标行星内最近可用物流塔",
                    "Auto · matches the nearest usable station on the target planet after loading");
                model.TargetTone = FeTextTone.Muted;
            }

            if (st.CargoItemId > 0 && st.CargoCount > 0)
            {
                int cap = MassDriverConsts.CargoCapacity(st.CargoItemId);
                int perShot = MassDriverConsts.ShotStackSize(st.CargoItemId);
                model.CargoText = MassDriverConsts.ItemDisplayName(st.CargoItemId) + " ×" + st.CargoCount + " / " + cap
                    + UiText.T("（每发 " + perShot + "）", " (per shot " + perShot + ")");
                model.CargoTone = st.CargoCount >= cap ? FeTextTone.Gold : FeTextTone.Body;
                model.CanReturn = !st.LaunchPending;
                model.CanLoad = !st.LaunchPending && st.CargoCount < cap;
                model.LoadButtonText = st.LaunchPending
                    ? UiText.T("发射中…", "Launching…")
                    : (st.CargoCount >= cap ? UiText.T("货舱已满", "Cargo hold full") : UiText.T("继续装填", "Load more"));
            }
            else
            {
                model.CargoText = UiText.T("（空）· 点击主按钮从背包装填", "(empty) · Click the main button to load from inventory");
                model.CargoTone = FeTextTone.Muted;
                model.CanReturn = false;
                model.CanLoad = !st.LaunchPending;
                model.LoadButtonText = st.LaunchPending
                    ? UiText.T("发射中…", "Launching…")
                    : UiText.T("装填货物", "Load cargo");
            }

            int netCap = MassDriverConsts.BrakeNetBufferMax;
            if (MassDriverConfig.EnableBrakeNet && MassDriverConsts.BrakeNetItemId > 0)
            {
                model.BrakeNetText = st.BrakeNetCount + " / " + netCap + UiText.T("（每发消耗 1）", " (1 per launch)");
                model.BrakeNetTone = st.BrakeNetCount <= 0 ? FeTextTone.Warning : (st.BrakeNetCount >= netCap ? FeTextTone.Gold : FeTextTone.Body);
                model.CanLoadNet = st.BrakeNetCount < netCap;
            }
            else
            {
                model.BrakeNetText = UiText.T("已禁用", "Disabled");
                model.BrakeNetTone = FeTextTone.Muted;
                model.CanLoadNet = false;
            }

            float safeTotal = Math.Max(1f, (float)totalTicks);
            model.CooldownProgress = remainTicks <= 0L ? 1f : Mathf.Clamp01(1f - (float)remainTicks / safeTotal);
            double totalSec = totalTicks / (double)MassDriverConsts.TicksPerSecond;
            double remainSec = remainTicks / (double)MassDriverConsts.TicksPerSecond;
            model.CooldownText = remainTicks <= 0L
                ? UiText.T("已就绪（间隔 " + totalSec.ToString("0.#") + "s）", "Ready (" + totalSec.ToString("0.#") + "s)")
                : UiText.T("冷却 " + remainSec.ToString("0.0") + "s / " + totalSec.ToString("0.#") + "s",
                    "CD " + remainSec.ToString("0.0") + "s / " + totalSec.ToString("0.#") + "s");

            model.HintText = hint;
            if (powerPercent < 0)
            {
                model.PowerText = UiText.T("无法读取电网", "Power grid unreadable");
                model.PowerTone = FeTextTone.Warning;
            }
            else if (powerPercent < 10)
            {
                model.PowerText = UiText.T("未供电", "No power");
                model.PowerTone = FeTextTone.Warning;
            }
            else if (powerPercent < 100)
            {
                model.PowerText = UiText.T("供电不足 " + powerPercent + "%", "Low power " + powerPercent + "%");
                model.PowerTone = FeTextTone.Warning;
            }
            else
            {
                model.PowerText = (st.LaunchPending || st.Status == MassDriverStatus.Launching)
                    ? UiText.T("发射供电中 100%", "Launch power 100%")
                    : UiText.T("供电正常 100%", "Power OK 100%");
                model.PowerTone = FeTextTone.Positive;
            }
            return model;
        }

        private static string StatusText(MassDriverStatus status)
        {
            switch (status)
            {
                case MassDriverStatus.Idle: return UiText.T("空闲", "Idle");
                case MassDriverStatus.WaitCargo: return UiText.T("待料", "Awaiting cargo");
                case MassDriverStatus.WaitSail: return UiText.T("等待太阳帆", "Waiting for solar sails");
                case MassDriverStatus.WaitWindow: return UiText.T("待发", "Ready to launch");
                case MassDriverStatus.Launching: return UiText.T("发射中", "Launching");
                case MassDriverStatus.TargetMissing: return UiText.T("无可用目标塔", "No target station");
                case MassDriverStatus.NoSlot: return UiText.T("目标塔无空槽", "No free station capacity");
                case MassDriverStatus.NoNet: return UiText.T("缺少货物减速网", "Missing braking net");
                case MassDriverStatus.LaunchTimeout: return UiText.T("超时取消", "Cancelled (timeout)");
                case MassDriverStatus.LaunchBlocked: return UiText.T("发射受阻", "Launch blocked");
                default: return status.ToString();
            }
        }

        private static string BuildDefaultHint(DriverState st)
        {
            switch (st.Status)
            {
                case MassDriverStatus.Idle:
                case MassDriverStatus.WaitCargo:
                    return st.CargoItemId > 0 && st.CargoCount > 0
                        ? UiText.T("货舱已有货物：攒够一个堆叠时自动投送；可继续装填或全部取回。",
                            "Cargo loaded: it is delivered automatically once a full stack is ready; keep loading or return it all.")
                        : UiText.T("点击「装填货物」从背包装填；分拣器输入仍会自动进入货舱。",
                            "Click \"Load cargo\" to load from your inventory; inserter input still enters the hold automatically.");
                case MassDriverStatus.TargetMissing:
                    return st.TargetStationId > 0
                        ? UiText.T("手选目标塔不可用；可在「目标物流塔」改回自动或改选其它塔。",
                            "The manually selected station is unavailable; switch \"Target station\" back to Auto or pick another station.")
                        : UiText.T("目标行星暂无可用物流塔；请先建造物流塔并保留收取该货物的槽位。",
                            "No usable logistics station on the target planet; build one and keep a slot set to receive this cargo.");
                case MassDriverStatus.NoSlot:
                    return UiText.T("目标物流塔没有足够空槽；请清空容量，或在「目标物流塔」改选其它塔。",
                        "The target station has not enough free capacity; free some space or choose another station in \"Target station\".");
                case MassDriverStatus.NoNet:
                    return UiText.T("缺少货物减速网（6188）；请点击「装填减速网」或用分拣器送入（上限 20，每发消耗 1）。",
                        "Missing Cargo Braking Net (6188); click \"Load nets\" or feed via inserter (cap 20, 1 per launch).");
                case MassDriverStatus.WaitWindow:
                case MassDriverStatus.LaunchBlocked:
                    return UiText.T("冷却结束且货物攒够一个堆叠时会自动投送；请保持供电。",
                        "Once the cooldown ends and a full stack is loaded, delivery happens automatically; keep power supplied.");
                case MassDriverStatus.LaunchTimeout:
                    return UiText.T("上次发射已取消；请检查供电与目标物流塔后重试。",
                        "The last launch was cancelled; check the power supply and target station, then try again.");
                case MassDriverStatus.Launching:
                    return UiText.T("正在发射并投递到目标物流塔，请稍候。",
                        "Launching and delivering to the target station, please wait.");
                default:
                    return UiText.T("目标选择仅影响后续发射；自动模式每发在目标行星内重新匹配最近可用塔。",
                        "Target selection only affects subsequent launches; Auto re-matches the nearest usable station on the target planet for each shot.");
            }
        }

        private static int ReadPowerPercent(UIEjectorWindow win, DriverState st)
        {
            try
            {
                if (win == null || st == null || win.factorySystem == null || win.powerSystem == null) return -1;
                EjectorComponent[] ejectorPool = win.factorySystem.ejectorPool;
                if (ejectorPool == null || st.EjectorId <= 0 || st.EjectorId >= ejectorPool.Length) return -1;
                EjectorComponent ejector = ejectorPool[st.EjectorId];
                PowerSystem powerSystem = win.powerSystem;
                PowerConsumerComponent[] consumers = powerSystem.consumerPool;
                if (consumers == null || ejector.pcId <= 0 || ejector.pcId >= consumers.Length) return -1;
                int networkId = consumers[ejector.pcId].networkId;
                PowerNetwork[] networks = powerSystem.netPool;
                if (networks == null || networkId <= 0 || networkId >= networks.Length || networks[networkId] == null) return 0;
                return Math.Max(0, Math.Min(100, (int)Math.Round(networks[networkId].consumerRatio * 100.0)));
            }
            catch
            {
                return -1;
            }
        }

        // ------------------------------------------------------------------ DSPCore 控件回调 → 业务状态

        private static void OnPlanetSelectedFromPanel(int index)
        {
            OnPlanetChanged(index);
            if (index >= 0 && index < _planets.Count)
            {
                _lastHint = UiText.T("已切换目标行星：" + PlanetName(_planets[index].id) + "；目标塔已回到自动选择。",
                    "Target planet switched to " + PlanetName(_planets[index].id) + "; target station reset to Auto.");
                _lastViewKey = null;
            }
        }

        private static void OnStationSelectedFromPanel(int index)
        {
            OnStationChanged(index);
            if (index <= 0)
            {
                _lastHint = UiText.T("目标物流塔已设为「自动选择」：每发在目标行星内匹配最近可用塔。",
                    "Target station set to \"Auto\": each shot matches the nearest usable station on the target planet.");
            }
            else if (index - 1 < _stations.Count)
            {
                StationComponent station = _stations[index - 1];
                _lastHint = UiText.T("已手选目标物流塔：" + StationLabel(station.id, station.planetId) + " @ " + PlanetName(station.planetId) + "。",
                    "Target station set manually: " + StationLabel(station.id, station.planetId) + " @ " + PlanetName(station.planetId) + ".");
            }
            _lastViewKey = null;
        }

        private static void OnLoadCargoRequested()
        {
            try
            {
                DriverState st = CurrentState();
                if (st == null)
                {
                    _lastHint = UiText.T("找不到质量驱动器状态，无法装填。", "Cannot find the mass driver state; loading failed.");
                    _lastViewKey = null;
                    return;
                }
                if (st.LaunchPending)
                {
                    _lastHint = UiText.T("正在发射，请等待本次完成后再装填。", "Launch in progress; wait for it to finish before loading.");
                    _lastViewKey = null;
                    return;
                }
                int cap = st.CargoItemId > 0 ? MassDriverConsts.CargoCapacity(st.CargoItemId) : int.MaxValue;
                if (st.CargoItemId > 0 && st.CargoCount >= cap)
                {
                    _lastHint = UiText.T("货舱已满（" + st.CargoCount + "/" + cap + "），可先全部取回。",
                        "Cargo hold full (" + st.CargoCount + "/" + cap + "); return cargo first.");
                    _lastViewKey = null;
                    return;
                }
            Plugin.Log.LogInfo(UiTag + " 玩家点击「装填货物」：打开 DSPCore mod.PickItem()（仅显示背包中可用货物，当前货舱="
                + (st.CargoItemId > 0 ? MassDriverConsts.ItemName(st.CargoItemId) + "×" + st.CargoCount : "空") + "）。");
            Plugin.Mod.PickItem()
                .Position(new Vector2(-300f, 220f))
                .Filter(IsCargoSelectable)
                .OnSelected(OnCargoItemPicked)
                .Open();
            }
            catch (Exception ex)
            {
                _lastHint = UiText.T("打开货物选择器失败：", "Failed to open the item picker: ") + ex.Message;
                _lastViewKey = null;
                Plugin.Log.LogWarning(UiTag + " 打开货物选择器异常（已隔离）：" + ex);
            }
        }

        private static bool IsCargoSelectable(ItemProto item)
        {
            try
            {
                if (item == null || item.ID <= 0) return false;
                DriverState st = CurrentState();
                if (st == null || st.LaunchPending) return false;
                if (st.CargoItemId > 0 && item.ID != st.CargoItemId) return false;
                if (st.CargoItemId == item.ID && st.CargoCount >= MassDriverConsts.CargoCapacity(item.ID)) return false;
                Player player = GameMain.mainPlayer;
                return player != null && player.package != null && player.package.GetItemCount(item.ID) > 0;
            }
            catch
            {
                return false;
            }
        }

        private static void OnCargoItemPicked(ItemProto item)
        {
            try
            {
                if (item == null) return; // 取消选择
                DriverState st = CurrentState();
                PlanetData planet = GameMain.localPlanet;
                if (st == null || planet == null || planet.factory == null) return;
                int moved;
                string message;
                bool ok = MassDriverCore.TryLoadCargoFromPlayer(planet.factory, _cache.entityId, item.ID, out moved, out message);
                _lastHint = message;
                _lastViewKey = null;
                if (!string.IsNullOrEmpty(message))
                {
                    try { UIRealtimeTip.PopupAhead(message); } catch { }
                }
                Plugin.Log.LogInfo(UiTag + " 货物选择返回 item=" + item.ID + "(" + item.name + ") ok=" + ok + " moved=" + moved + " message=" + message);
            }
            catch (Exception ex)
            {
                _lastHint = UiText.T("装填货物异常：", "Loading cargo failed: ") + ex.Message;
                _lastViewKey = null;
                Plugin.Log.LogWarning(UiTag + " 装填货物回调异常（已隔离）：" + ex);
            }
        }

        private static void OnLoadNetRequested()
        {
            try
            {
                DriverState st = CurrentState();
                PlanetData planet = GameMain.localPlanet;
                if (st == null || planet == null || planet.factory == null)
                {
                    _lastHint = UiText.T("找不到质量驱动器状态，无法装填减速网。", "Cannot find the mass driver state; failed to load nets.");
                    _lastViewKey = null;
                    return;
                }
                int moved;
                string message;
                bool ok = MassDriverCore.TryLoadBrakeNetFromPlayer(planet.factory, _cache.entityId, out moved, out message);
                _lastHint = message;
                _lastViewKey = null;
                if (!string.IsNullOrEmpty(message))
                {
                    try { UIRealtimeTip.PopupAhead(message); } catch { }
                }
                Plugin.Log.LogInfo(UiTag + " 「装填减速网」ok=" + ok + " moved=" + moved + " message=" + message);
            }
            catch (Exception ex)
            {
                _lastHint = UiText.T("装填减速网异常：", "Loading nets failed: ") + ex.Message;
                _lastViewKey = null;
                Plugin.Log.LogWarning(UiTag + " 装填减速网回调异常（已隔离）：" + ex);
            }
        }

        private static void OnReturnCargoRequested()
        {
            try
            {
                DriverState st = CurrentState();
                PlanetData planet = GameMain.localPlanet;
                if (st == null || planet == null || planet.factory == null)
                {
                    _lastHint = UiText.T("找不到质量驱动器状态，无法取回货物。", "Cannot find the mass driver state; returning cargo failed.");
                    _lastViewKey = null;
                    return;
                }
                int returned;
                string message;
                bool ok = MassDriverCore.TryReturnCargoToPlayer(planet.factory, _cache.entityId, out returned, out message);
                _lastHint = message;
                _lastViewKey = null;
                if (!string.IsNullOrEmpty(message))
                {
                    try { UIRealtimeTip.PopupAhead(message); } catch { }
                }
                Plugin.Log.LogInfo(UiTag + " 「全部取回」ok=" + ok + " returned=" + returned + " message=" + message);
            }
            catch (Exception ex)
            {
                _lastHint = UiText.T("取回货物异常：", "Returning cargo failed: ") + ex.Message;
                _lastViewKey = null;
                Plugin.Log.LogWarning(UiTag + " 取回货物回调异常（已隔离）：" + ex);
            }
        }

        internal static string DumpUIState()
        {
            StringBuilder sb = new StringBuilder(512);
            sb.AppendLine("  [质量驱动器 DSPCore UI]");
            if (_panel == null) sb.AppendLine("    panel=(尚未创建/已销毁)");
            else sb.AppendLine("    " + _panel.Describe());
            sb.AppendLine("    boundWindow=" + (_boundWindow != null ? _boundWindow.GetInstanceID().ToString() : "-")
                + " boundEntity=" + _boundEntityId + " vanillaActiveSelf=" + (_boundWindow != null && _boundWindow.gameObject != null ? _boundWindow.gameObject.activeSelf.ToString() : "-")
                + " controllerClosing=" + _controllerClosing);
            sb.AppendLine("    viewKey=" + (_lastViewKey ?? "(null)"));
            return sb.ToString();
        }

        /// <summary>由激活中的 DSPCore UiWindow 每帧回调；只做缓存签名比较与文本刷新。</summary>
        internal static void OnPanelUpdate(MassDriverPanel source)
        {
            if (source == null || source != _panel || _boundWindow == null) return;
            try
            {
                Refresh(_boundWindow);
            }
            catch (Exception ex)
            {
                if (!_warnedPanel)
                {
                    _warnedPanel = true;
                    Plugin.Log.LogWarning(UiTag + " 面板帧刷新异常（已隔离）：" + ex);
                }
            }
        }

        // ------------------------------------------------------------------ 列表构建（查询保持原逻辑；仅末端改为更新 DSPCore 控件）

        private static void RebuildLists(DriverState st)
        {
            _building = true;
            try
            {
                StarData star = CurrentStar();
                PlanetData driverPlanet = GameMain.localPlanet;
                PlanetFactory factory = driverPlanet != null ? driverPlanet.factory : null;

                // ---- 行1：本星系（锁定）
                List<string> starLabels = new List<string>(1);
                starLabels.Add(star == null ? UiText.T("（未知星系）", "(unknown system)")
                    : ((string.IsNullOrEmpty(star.displayName) ? (UiText.T("星系#", "System #") + star.id) : star.displayName)
                        + UiText.T("（本星系）", " (this system)")));

                // ---- 行2：本星系行星
                List<PlanetData> planets = new List<PlanetData>(8);
                if (star != null && star.planets != null)
                {
                    for (int i = 0; i < star.planetCount && i < star.planets.Length; i++)
                    {
                        if (star.planets[i] != null)
                        {
                            planets.Add(star.planets[i]);
                        }
                    }
                }
                int planetIndex = 0;
                for (int i = 0; i < planets.Count; i++)
                {
                    if (planets[i].id == st.TargetPlanetId)
                    {
                        planetIndex = i;
                        break;
                    }
                }
                if (st.TargetPlanetId <= 0 && driverPlanet != null)
                {
                    for (int i = 0; i < planets.Count; i++)
                    {
                        if (planets[i].id == driverPlanet.id)
                        {
                            planetIndex = i;
                            break;
                        }
                    }
                    if (planets.Count > 0)
                    {
                        st.TargetPlanetId = planets[planetIndex].id;
                    }
                }

                // ---- 行3：自动选择 + 所选星球上的全部物流塔（行星/星际都算，按距驱动器所在星球由近到远）
                List<StationComponent> stations = SameStarStations(star, driverPlanet, st.TargetPlanetId);
                int perShot = MassDriverConsts.ShotStackSize(st.CargoItemId);
                string autoReason = string.Empty;
                StationComponent autoTarget = null;
                if (factory != null && st.CargoItemId > 0 && perShot > 0)
                {
                    autoTarget = MassDriverCore.ResolveAutoTarget(factory, st.TargetPlanetId, st.CargoItemId, perShot, out autoReason);
                }
                List<string> stationLabels = new List<string>(stations.Count + 1);
                if (autoTarget != null)
                {
                    stationLabels.Add(UiText.T("自动选择 → ", "Auto → ") + StationLabel(autoTarget.id, autoTarget.planetId));
                }
                else
                {
                    stationLabels.Add(st.CargoItemId > 0
                        ? UiText.T("自动选择（无可用目标）", "Auto (no target available)")
                        : UiText.T("自动选择", "Auto"));
                }
                int stationIndex = 0;
                for (int i = 0; i < stations.Count; i++)
                {
                    stationLabels.Add(StationLabel(stations[i].id, stations[i].planetId)
                        + " @" + PlanetName(stations[i].planetId));
                    if (stations[i].id == st.TargetStationId)
                    {
                        stationIndex = i + 1;
                    }
                }

                string sig = Signature(starLabels, planets, planetIndex, stationLabels, stationIndex, st);
                if (sig == _lastSignature)
                {
                    return;
                }
                _lastSignature = sig;
                // 原生 UiComboBox 回调只带索引；必须先发布当前候选列表，再刷新控件/接收用户选择。
                _planets = planets;
                _stations = stations;

                if (_panel != null)
                {
                    _panel.SetSelections(
                        starLabels.Count > 0 ? starLabels[0] : UiText.T("（未知星系）", "(unknown system)"),
                        PlanetLabels(planets).ToArray(), planetIndex,
                        stationLabels.ToArray(), stationIndex);
                }
                // 实机验收/排障：目标列表只在内容变化时打一次，确认选星后塔列表确实被过滤。
                StringBuilder log = new StringBuilder(256);
                log.Append("[MassDriver] 目标列表：星球=").Append(st.TargetPlanetId)
                   .Append(" planetIndex=").Append(planetIndex)
                   .Append(" 塔数=").Append(stations.Count).Append("：");
                for (int i = 0; i < stationLabels.Count; i++)
                {
                    if (i > 0)
                    {
                        log.Append(" | ");
                    }
                    log.Append(stationLabels[i]);
                }
                Plugin.Log.LogInfo(log.ToString());
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 下拉列表构建异常（已隔离）：" + ex.Message);
            }
            finally
            {
                _building = false;
            }
        }

        private static string Signature(List<string> starLabels, List<PlanetData> planets, int planetIndex,
            List<string> stations, int stationIndex, DriverState st)
        {
            StringBuilder sb = new StringBuilder(256);
            sb.Append(st.CargoItemId).Append('/').Append(st.CargoCount).Append('/')
              .Append(st.TargetStationId).Append('/').Append(st.TargetPlanetId).Append('|');
            sb.Append(starLabels.Count > 0 ? starLabels[0] : string.Empty).Append('|');
            sb.Append(planetIndex).Append('|');
            for (int i = 0; i < planets.Count; i++)
            {
                sb.Append(planets[i].id).Append(',');
            }
            sb.Append('|').Append(stationIndex).Append('|');
            for (int i = 0; i < stations.Count && i < 64; i++)
            {
                sb.Append(stations[i]).Append(',');
            }
            return sb.ToString();
        }

        private static List<string> PlanetLabels(List<PlanetData> planets)
        {
            List<string> labels = new List<string>(planets.Count);
            for (int i = 0; i < planets.Count; i++)
            {
                PlanetData p = planets[i];
                string n = string.IsNullOrEmpty(p.displayName) ? (UiText.T("星球#", "Planet #") + p.id) : p.displayName;
                labels.Add(n + (p.typeString != null
                    ? UiText.T("（" + p.typeString + "）", " (" + p.typeString + ")")
                    : string.Empty));
            }
            return labels;
        }

        private static StarData CurrentStar()
        {
            try
            {
                if (GameMain.localPlanet != null && GameMain.localPlanet.star != null)
                {
                    return GameMain.localPlanet.star;
                }
                return GameMain.localStar;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>所选星球上的全部物流塔（行星物流站 2103 + 星际物流站 2104，排除轨道采集器/大矿机），按距驱动器所在星球由近到远排序。</summary>
        private static List<StationComponent> SameStarStations(StarData star, PlanetData origin, int planetId)
        {
            List<StationComponent> list = new List<StationComponent>(8);
            if (star == null || GameMain.data == null || planetId <= 0)
            {
                return list;
            }
            List<StationComponent> raw = new List<StationComponent>(16);
            MassDriverCore.CollectSameStarStations(star, planetId, raw);
            List<KeyValuePair<double, StationComponent>> tmp = new List<KeyValuePair<double, StationComponent>>(raw.Count);
            VectorLF3 o = origin != null ? origin.uPosition : new VectorLF3(0, 0, 0);
            for (int i = 0; i < raw.Count; i++)
            {
                StationComponent s = raw[i];
                PlanetData p = PlanetById(s.planetId);
                if (p == null || p.star == null || p.star.id != star.id || p.id != planetId)
                {
                    continue;
                }
                VectorLF3 d = p.uPosition - o;
                double dist = Math.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
                tmp.Add(new KeyValuePair<double, StationComponent>(dist, s));
            }
            tmp.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < tmp.Count; i++)
            {
                list.Add(tmp[i].Value);
            }
            return list;
        }

        // ------------------------------------------------------------------ 下拉回调
        private static void OnStarChanged(int index)
        {
            // 行1 已锁定：不允许改星系（保留回调以兼容控件信号）
        }

        private static void OnPlanetChanged(int index)
        {
            if (_building || index < 0 || index >= _planets.Count)
            {
                return;
            }
            DriverState st = CurrentState();
            if (st == null)
            {
                return;
            }
            st.TargetPlanetId = _planets[index].id;
            st.TargetStationId = 0; // 换星球后目标回到「自动选择」
            _lastSignature = null;
            RebuildLists(st);
        }

        private static void OnStationChanged(int index)
        {
            if (_building)
            {
                return;
            }
            DriverState st = CurrentState();
            if (st == null)
            {
                return;
            }
            if (index <= 0)
            {
                st.TargetStationId = 0; // 自动选择
                _lastSignature = null;
                return;
            }
            int i = index - 1;
            if (i < 0 || i >= _stations.Count)
            {
                return;
            }
            st.TargetStationId = _stations[i].id;
            st.TargetPlanetId = _stations[i].planetId;
            Plugin.Log.LogInfo("[MassDriver] 玩家手选目标塔 station=" + _stations[i].id
                + " planet=" + _stations[i].planetId + "（" + StationLabel(_stations[i].id, _stations[i].planetId) + "）");
            _lastSignature = null;
        }

        // ------------------------------------------------------------------ 数据查询

        /// <summary>
        /// 「已访问过的星系」（用户 #10 要求隐藏未访问星系）。引擎没有直接的 visited 标记，
        /// 因此按以下任一条件判定（任一满足即视为访问过，且都不会把真正可达的目标漏掉）：
        ///   1) 当前所在星系 / 母星系；
        ///   2) 星系下任一行星有工厂（= 去过或建过）；或星系本身 loaded/scanned；
        ///   3) 该星系下有任意星际物流塔（能选做目标的前提，必然去过）；
        ///   4) 玩家在图钉里标记过该星系的星球。
        /// 判定结果调试日志见 DumpVisitedStars()。
        /// </summary>
        private static bool IsStarVisited(StarData star)
        {
            if (star == null)
            {
                return false;
            }
            try
            {
                if (GameMain.localStar != null && GameMain.localStar.id == star.id)
                {
                    return true;
                }
                GalaxyData galaxy = GameMain.data != null ? GameMain.data.galaxy : null;
                if (galaxy != null && star.id == galaxy.birthStarId)
                {
                    return true;
                }
                if (star.loaded || star.scanned)
                {
                    return true;
                }
                if (star.planets != null)
                {
                    for (int i = 0; i < star.planetCount && i < star.planets.Length; i++)
                    {
                        PlanetData p = star.planets[i];
                        if (p == null)
                        {
                            continue;
                        }
                        if (p.factory != null || p.factoryIndex >= 0 || p.factingCompletedStage >= 0)
                        {
                            return true;
                        }
                        if (GameMain.history != null && GameMain.history.pinnedPlanets != null
                            && GameMain.history.pinnedPlanets.ContainsKey(p.id))
                        {
                            return true;
                        }
                    }
                }
                if (HasStationInStar(star))
                {
                    return true;
                }
            }
            catch
            {
                // 任何异常都当作「可显示」，宁可多显示也不要误隐藏用户要去的地方
                return true;
            }
            return false;
        }

        private static bool HasStationInStar(StarData star)
        {
            GalacticTransport gt = GameMain.data != null ? GameMain.data.galacticTransport : null;
            if (gt == null || gt.stationPool == null || star.planets == null)
            {
                return false;
            }
            for (int i = 1; i < gt.stationCursor && i < gt.stationPool.Length; i++)
            {
                StationComponent s = gt.stationPool[i];
                if (s == null || s.id != i || s.isCollector || s.isVeinCollector)
                {
                    continue;
                }
                PlanetData p = PlanetById(s.planetId);
                if (p == null)
                {
                    continue;
                }
                if (p.factory != null && s.entityId > 0 && s.entityId < p.factory.entityCursor
                    && p.factory.entityPool[s.entityId].protoId == 2716)
                {
                    continue;
                }
                if (p.star != null && p.star.id == star.id)
                {
                    return true;
                }
            }
            return false;
        }

        private static List<StarData> VisitedStars()
        {
            List<StarData> list = new List<StarData>(32);
            GalaxyData galaxy = GameMain.data != null ? GameMain.data.galaxy : null;
            if (galaxy == null || galaxy.stars == null)
            {
                return list;
            }
            for (int i = 0; i < galaxy.starCount && i < galaxy.stars.Length; i++)
            {
                StarData s = galaxy.stars[i];
                if (s != null && IsStarVisited(s))
                {
                    list.Add(s);
                }
            }
            if (list.Count == 0 && GameMain.localStar != null)
            {
                list.Add(GameMain.localStar);
            }
            return list;
        }

        private static List<StationComponent> StationsOnPlanet(int planetId)
        {
            List<StationComponent> list = new List<StationComponent>(8);
            if (planetId <= 0 || GameMain.data == null || GameMain.data.galacticTransport == null)
            {
                return list;
            }
            GalacticTransport gt = GameMain.data.galacticTransport;
            if (gt.stationPool == null)
            {
                return list;
            }
            for (int i = 1; i < gt.stationCursor && i < gt.stationPool.Length; i++)
            {
                StationComponent s = gt.stationPool[i];
                if (s == null || s.id != i || s.isCollector || s.isVeinCollector || s.planetId != planetId)
                {
                    continue;
                }
                PlanetData p = PlanetById(s.planetId);
                if (p != null && p.factory != null && s.entityId > 0 && s.entityId < p.factory.entityCursor
                    && p.factory.entityPool[s.entityId].protoId == 2716)
                {
                    continue;
                }
                // 行星物流站(2103)与星际物流站(2104)均可作为质量驱动器的投送目标。
                list.Add(s);
            }
            return list;
        }

        /// <summary>物流塔显示名：明确区分行星物流塔/PLS 与星际物流塔/ILS；原版改名走 <see cref="PlanetFactory.ReadExtraInfoOnEntity"/>。</summary>
        internal static string StationLabel(int stationId, int planetId)
        {
            try
            {
                StationComponent s = MassDriverCore.FindStationById(planetId, stationId);
                if (s != null)
                {
                    string prefix = s.isStellar
                        ? UiText.T("星际物流塔# ", "ILS# ")
                        : UiText.T("行星物流塔# ", "PLS# ");
                    PlanetData p = PlanetById(s.planetId);
                    string custom = null;
                    if (p != null && p.factory != null)
                    {
                        custom = p.factory.ReadExtraInfoOnEntity(s.entityId);
                    }
                    if (!string.IsNullOrEmpty(custom))
                    {
                        return prefix + custom;
                    }
                    return prefix + stationId;
                }
            }
            catch
            {
            }
            return UiText.T("物流塔# ", "Station # ") + stationId;
        }

        internal static PlanetData PlanetById(int planetId)
        {
            try
            {
                if (planetId > 0 && GameMain.data != null && GameMain.data.galaxy != null)
                {
                    return GameMain.data.galaxy.PlanetById(planetId);
                }
            }
            catch
            {
            }
            return null;
        }

        internal static string PlanetName(int planetId)
        {
            PlanetData p = PlanetById(planetId);
            if (p != null)
            {
                return string.IsNullOrEmpty(p.displayName) ? (UiText.T("星球#", "Planet #") + p.id) : p.displayName;
            }
            return planetId > 0 ? (UiText.T("星球#", "Planet #") + planetId) : UiText.T("自动", "Auto");
        }

        private static bool Resolve(UIEjectorWindow win, out int entityId, out DriverState st)
        {
            entityId = 0;
            st = null;
            if (win == null || !win.active)
            {
                return false;
            }
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                return false;
            }
            int ejectorId = win.ejectorId;
            PlanetFactory factory = planet.factory;
            if (ejectorId <= 0 || factory.factorySystem == null || factory.factorySystem.ejectorPool == null
                || ejectorId >= factory.factorySystem.ejectorPool.Length)
            {
                return false;
            }
            EjectorComponent ej = factory.factorySystem.ejectorPool[ejectorId];
            if (ej.id != ejectorId || ej.entityId <= 0)
            {
                return false;
            }
            entityId = ej.entityId;
            if (factory.entityPool == null || entityId >= factory.entityPool.Length
                || factory.entityPool[entityId].protoId != DriverProtoId)
            {
                return false;
            }
            return MassDriverCore.TryRegister(factory, entityId) != null && MassDriverCore.TryGetState(factory, entityId, out st) && st != null;
        }

        private static DriverState CurrentState()
        {
            if (_cache.window == null || _cache.entityId <= 0)
            {
                return null;
            }
            DriverState st;
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                return null;
            }
            return MassDriverCore.TryGetState(planet.factory, _cache.entityId, out st) ? st : null;
        }
    }
}
