using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DSPMechDawn.Features.DroneMiningBase
{
    /// <summary>
    /// 无人机采矿基站（2714）200 格仓储 UI：居中显示 + 竖向滚动条。
    ///
    /// 背景（反编译 0.10.35.x）：
    ///   - 该建筑用原版 UIBattleBaseWindow（克隆源 3009「战场分析基站」），其 storageGrid 是 UIStorageGrid；
    ///   - 原版窗口 storage-group 高 304，storage 根节点 504×304（10 列×6 行），底中锚点、y=+70；
    ///   - 本建筑 20 行 → UIStorageGrid.SetRectSize() 把根节点撑成 504×1004，溢出固定尺寸窗口；
    ///   - 旧方案（DroneMiningBaseCore.OnBattleBaseWindowOpened，保留不动）把根节点缩到 0.30 钉在左上角。
    ///
    /// 本文件方案（只在 2714 生效，其它建筑/关闭时完整还原原版布局）：
    ///   1) 打开窗口/切换基站后（_OnOpen / OnBattleBaseIdChange 后置，晚于 Core 的旧后置）重建布局；
    ///   2) 在 storageGrid 原父节点（storage-group）下建 ScrollRect：
    ///        storage-group
    ///          └ scroll-root (ScrollRect, 与 storage 原位置同锚点同 y)
    ///              └ viewport (RectMask2D 只用于拦截视口外射线；Image 用 stencil 材质写遮罩)
    ///                  └ content (504 × rowCount*50+4)
    ///                      └ storage (原 UIStorageGrid 根，整体搬进来)
    ///          └ vertical-scrollbar
    ///   3) 视口高度运行时取 storage-group.rect.height（原可视区），读不到用基线值兜底；
    ///   4) 裁剪：格子绘制用的自定义 shader 没有 _ClipRect（RectMask2D 视觉裁剪无效），但带完整
    ///      stencil 属性（_Stencil/_StencilComp/_StencilOp/_ColorMask），因此：
    ///        - viewport 上一个透明 Image 的材质写 stencil=StencilId（ColorMask=0，不画颜色）；
    ///        - storage 子树所有 Graphic 的材质改成 stencil 测试（Equal StencilId）；
    ///        - UIStorageGrid 自己 Instantiate 的 bgImage/iconImage 材质是「就地在用」的实例材质，
    ///          直接改属性即可，不克隆（否则会丢 ComputeBuffer：_StateBuffer/_IndexBuffer，
    ///          图标/仓储变化就再也不刷新）；
    ///        - 其余共享材质（Text/边框等）按源材质缓存克隆一份再打 stencil。
    ///   5) ScrollRect 用子类禁用拖拽（避免和仓储格子拖拽/取出物品冲突），保留滚轮 + 滚动条拖拽；
    ///   6) 关闭/切到 3009：材质 stencil 复位、storage 根节点还原父节点/兄弟序/锚点/尺寸/旋转缩放，
    ///      销毁 ScrollRect/滚动条。窗口实例复用、重复打开、分辨率变化均走同一条幂等路径。
    /// </summary>
    internal static class DroneMiningBaseUi
    {
        // ---------------------------------------------------------------- 常量

        /// <summary>stencil 参考值；用高位避免和原版其它 Mask（通常 1/3/7…）撞车。</summary>
        private const int StencilId = 128;

        private const float ScrollbarWidth = 12f;
        private const float ScrollbarGap = 4f;
        private const float MinViewportHeight = 40f;

        /// <summary>默认 UI shader（带 _Stencil/_ClipRect 等标准属性）。</summary>
        private const string DefaultUiShaderName = "UI/Default";

        private const string LogTag = "[DroneMining] ";

        // ---------------------------------------------------------------- 状态

        private static readonly Dictionary<int, WindowUiState> States = new Dictionary<int, WindowUiState>();

        /// <summary>已经警告过的 shader 名，避免每帧刷日志。</summary>
        private static readonly HashSet<string> WarnedShaders = new HashSet<string>();

        // ---- 运行模式（BepInEx [DroneMiningBase] 配置；改动后需重启游戏）----
        private const string ModeScroll = "scroll";              // 居中滚动 + stencil 裁剪（默认）
        private const string ModeScrollNoClip = "scroll-noclip"; // 诊断：滚动但不裁剪（行会溢出）
        private const string ModeFit = "fit";                    // 兜底：整网格等比缩放居中（不滚动）

        private static string _uiMode = ModeScroll;
        private static bool _debugMaskVisible;

        /// <summary>窗口级 UI 状态（每个 UIBattleBaseWindow 实例一份；按 GetInstanceID 索引）。</summary>
        private sealed class WindowUiState
        {
            internal UIBattleBaseWindow Window;

            // ---- 原版布局基线（_OnCreate 时采集，早于任何 _OnOpen / Core 旧后置）----
            internal bool BaselineCaptured;
            internal RectTransform BaselineParent;
            internal int BaselineSiblingIndex;
            internal Vector2 BaselineAnchorMin;
            internal Vector2 BaselineAnchorMax;
            internal Vector2 BaselinePivot;
            internal Vector2 BaselineAnchoredPosition;
            internal Vector2 BaselineSizeDelta;
            internal Vector3 BaselineLocalScale;
            internal Quaternion BaselineLocalRotation;

            // ---- 布局形态 ----
            internal bool LayoutActive;
            internal LayoutMode Mode;
            internal float FitScale = 1f;
            internal float FitCenterY;

            // ---- 滚动骨架 ----
            internal GameObject ScrollRootGo;
            internal RectTransform ViewportRt;
            internal RectTransform ContentRt;
            internal StorageScrollRect ScrollRect;
            internal GameObject ScrollbarGo;

            // ---- 材质 / 裁剪 ----
            internal Material MaskWriteMaterial;
            internal string MaskShaderName;
            internal Material BgInPlaceMaterial;
            internal Material IconInPlaceMaterial;
            internal readonly List<ReplacedGraphic> ReplacedGraphics = new List<ReplacedGraphic>();
            internal readonly Dictionary<Material, Material> MaterialClones = new Dictionary<Material, Material>();

            internal int PendingScrollTopFrames;
        }

        private sealed class ReplacedGraphic
        {
            internal Graphic Graphic;
            internal Material Original;
        }

        private enum LayoutMode
        {
            None = 0,
            Scroll = 1,
            Fit = 2,
        }

        // ---------------------------------------------------------------- 安装

        internal static void Install(Harmony harmony)
        {
            LoadUiConfig();

            // 基线：窗口创建时（早于任何打开）采集 storageGrid 的原版 RectTransform
            TryPatch(harmony, typeof(UIBattleBaseWindow), "_OnCreate", nameof(OnCreatePostfix));
            // 打开/切换基站：_OnOpen 的旧后置（Core 缩放）先跑，我们后跑覆盖掉
            TryPatch(harmony, typeof(UIBattleBaseWindow), "_OnOpen", nameof(OnOpenPostfix));
            TryPatch(harmony, typeof(UIBattleBaseWindow), "OnBattleBaseIdChange", nameof(OnBattleBaseIdChangePostfix));
            // 每帧兜底修正 + 视口外强制结束仓储悬停
            TryPatch(harmony, typeof(UIBattleBaseWindow), "_OnUpdate", nameof(OnUpdatePostfix));
            // 关闭 / 销毁：还原原版布局
            TryPatch(harmony, typeof(UIBattleBaseWindow), "_OnClose", nameof(OnClosePostfix));
            TryPatch(harmony, typeof(UIBattleBaseWindow), "_OnDestroy", nameof(OnDestroyPostfix));

            Plugin.Log.LogInfo(LogTag + "仓储 UI 模块已安装（2714 时 200 格居中 + 竖向滚动条；其它建筑保持原版）");
        }

        /// <summary>
        /// 读取仓储 UI 运行模式。放在本文件里是为了在实机验证阶段不改其它文件就能切换：
        ///   StorageUiMode = scroll（默认）/ scroll-noclip（诊断：滚动不裁剪）/ fit（整网格缩放居中兜底）
        ///   StorageUiDebugMask = true 时把视口遮罩画成红色半透明，用于确认遮罩确实渲染 + stencil 链路通。
        /// </summary>
        private static void LoadUiConfig()
        {
            try
            {
                BepInEx.Configuration.ConfigFile cfg = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (cfg == null)
                {
                    return;
                }
                string mode = cfg.Bind("DroneMiningBase", "StorageUiMode", ModeScroll,
                    "仓储 UI 模式：scroll=居中滚动+stencil裁剪（默认）；scroll-noclip=滚动但不裁剪（诊断）；fit=整网格等比缩放居中（不滚动，兜底）").Value;
                mode = mode == null ? "" : mode.Trim().ToLowerInvariant();
                if (mode == ModeFit)
                {
                    _uiMode = ModeFit;
                }
                else if (mode == ModeScrollNoClip)
                {
                    _uiMode = ModeScrollNoClip;
                }
                else
                {
                    _uiMode = ModeScroll;
                }
                _debugMaskVisible = cfg.Bind("DroneMiningBase", "StorageUiDebugMask", false,
                    "调试：把滚动视口遮罩画成红色半透明（确认遮罩渲染与 stencil 写入链路）").Value;
                Plugin.Log.LogInfo(LogTag + "仓储 UI 配置：mode=" + _uiMode + " debugMask=" + _debugMaskVisible);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 配置读取失败（用默认 scroll）：" + e.Message);
            }
        }

        private static void TryPatch(Harmony harmony, Type type, string methodName, string postfixName)
        {
            try
            {
                System.Reflection.MethodInfo target = AccessTools.Method(type, methodName);
                if (target == null)
                {
                    Plugin.Log.LogWarning(LogTag + "找不到 UI 补丁目标 " + type.Name + "." + methodName + "（游戏版本漂移？跳过）");
                    return;
                }
                System.Reflection.MethodInfo postfix = typeof(DroneMiningBaseUi).GetMethod(
                    postfixName, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                if (postfix == null)
                {
                    Plugin.Log.LogWarning(LogTag + "找不到 UI 后置方法 " + postfixName);
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "挂载 " + type.Name + "." + methodName + " 后置失败：" + e.Message);
            }
        }

        // ---------------------------------------------------------------- Harmony 后置

        private static void OnCreatePostfix(UIBattleBaseWindow __instance)
        {
            try
            {
                CaptureBaseline(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 基线采集异常：" + e.Message);
            }
        }

        private static void OnOpenPostfix(UIBattleBaseWindow __instance)
        {
            try
            {
                EnsureLayout(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 打开后置异常（已隔离，窗口仍可用）：" + e);
            }
        }

        private static void OnBattleBaseIdChangePostfix(UIBattleBaseWindow __instance)
        {
            try
            {
                EnsureLayout(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 切换基站后置异常（已隔离）：" + e);
            }
        }

        private static void OnUpdatePostfix(UIBattleBaseWindow __instance)
        {
            try
            {
                WindowUiState st;
                if (!States.TryGetValue(__instance.GetInstanceID(), out st) || st == null || !st.LayoutActive)
                {
                    return;
                }
                if (st.Mode == LayoutMode.Fit)
                {
                    EnsureFitStillApplied(__instance, st);
                    return;
                }
                UIStorageGrid grid = __instance.storageGrid;
                if (grid == null || grid.rectTrans == null || st.ContentRt == null)
                {
                    RestoreLayout(__instance, st);
                    return;
                }
                RectTransform gridRt = grid.rectTrans;

                // Core 旧后置若在我们的后置之后执行（或外部改了 transform），这里拉回滚动布局
                if (gridRt.parent != st.ContentRt)
                {
                    ReparentGridIntoContent(gridRt, st);
                }
                else if (gridRt.localScale != Vector3.one)
                {
                    gridRt.localScale = Vector3.one;
                }

                // 仓储格数变化时同步 content 高度（2714 固定 20 行，仅兜底）
                float wantedContentHeight = gridRt.sizeDelta.y;
                if (wantedContentHeight > 1f && !Mathf.Approximately(st.ContentRt.sizeDelta.y, wantedContentHeight))
                {
                    st.ContentRt.sizeDelta = new Vector2(st.ContentRt.sizeDelta.x, wantedContentHeight);
                }

                if (st.PendingScrollTopFrames > 0 && st.ScrollRect != null)
                {
                    st.PendingScrollTopFrames--;
                    st.ScrollRect.verticalNormalizedPosition = 1f;
                }

                // 滚轮：不依赖 uGUI 事件冒泡（storage 的 content-trigger 上挂了 EventTrigger 类组件，
                // 可能把 Scroll 事件吞掉），直接读输入；只在鼠标位于视口内时生效。
                if (st.ScrollRect != null && st.ViewportRt != null && st.ContentRt != null)
                {
                    float wheel = Input.mouseScrollDelta.y;
                    if (Mathf.Abs(wheel) > 0.01f && IsPointerInside(st.ViewportRt))
                    {
                        float scrollable = st.ContentRt.rect.height - st.ViewportRt.rect.height;
                        if (scrollable > 1f)
                        {
                            float next = st.ScrollRect.verticalNormalizedPosition + wheel * 50f / scrollable;
                            st.ScrollRect.verticalNormalizedPosition = Mathf.Clamp01(next);
                        }
                    }
                }

                // 视口外的“仓储悬停”状态强制清掉：视口上方/下方显示的是模块区，
                // 但 storage 的 contentRect 随滚动会超出视口，不清会误判格子悬停。
                if (VFInput.mouseInStorage == grid && st.ViewportRt != null && !IsPointerInside(st.ViewportRt))
                {
                    grid.OnContentMouseExit(null);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 每帧修正异常（已隔离）：" + e.Message);
            }
        }

        /// <summary>fit 兜底布局：Core 旧后置若在我们之后改了 transform，这里按需重新居中缩放。</summary>
        private static void EnsureFitStillApplied(UIBattleBaseWindow window, WindowUiState st)
        {
            UIStorageGrid grid = window.storageGrid;
            if (grid == null || grid.rectTrans == null)
            {
                RestoreLayout(window, st);
                return;
            }
            RectTransform gridRt = grid.rectTrans;
            bool need = gridRt.parent != st.BaselineParent
                || Mathf.Abs(gridRt.localScale.x - st.FitScale) > 0.001f
                || !Mathf.Approximately(gridRt.anchoredPosition.y, st.FitCenterY);
            if (need)
            {
                ApplyFitTransform(window, st, gridRt);
            }
        }

        private static void OnClosePostfix(UIBattleBaseWindow __instance)
        {
            try
            {
                WindowUiState st;
                if (States.TryGetValue(__instance.GetInstanceID(), out st) && st != null)
                {
                    RestoreLayout(__instance, st);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 关闭还原异常（已隔离）：" + e.Message);
            }
        }

        private static void OnDestroyPostfix(UIBattleBaseWindow __instance)
        {
            try
            {
                int id = __instance.GetInstanceID();
                WindowUiState st;
                if (States.TryGetValue(id, out st) && st != null)
                {
                    RestoreLayout(__instance, st);
                    States.Remove(id);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 销毁清理异常（已隔离）：" + e.Message);
            }
        }

        // ---------------------------------------------------------------- 布局：判断 / 应用 / 还原

        private static WindowUiState GetOrCreateState(UIBattleBaseWindow window)
        {
            int id = window.GetInstanceID();
            WindowUiState st;
            if (!States.TryGetValue(id, out st) || st == null)
            {
                st = new WindowUiState { Window = window };
                States[id] = st;
            }
            st.Window = window;
            return st;
        }

        private static void CaptureBaseline(UIBattleBaseWindow window)
        {
            if (window == null || window.storageGrid == null)
            {
                return;
            }
            RectTransform rt = window.storageGrid.rectTrans;
            if (rt == null)
            {
                return;
            }
            WindowUiState st = GetOrCreateState(window);
            if (st.BaselineCaptured)
            {
                return;
            }
            RectTransform parent = rt.parent as RectTransform;
            if (parent == null)
            {
                return;
            }
            st.BaselineParent = parent;
            st.BaselineSiblingIndex = rt.GetSiblingIndex();
            st.BaselineAnchorMin = rt.anchorMin;
            st.BaselineAnchorMax = rt.anchorMax;
            st.BaselinePivot = rt.pivot;
            st.BaselineAnchoredPosition = rt.anchoredPosition;
            st.BaselineSizeDelta = rt.sizeDelta;
            st.BaselineLocalScale = rt.localScale;
            st.BaselineLocalRotation = rt.localRotation;
            st.BaselineCaptured = true;
            Plugin.Log.LogInfo(string.Format(
                "{0}仓储 UI 基线：parent={1} size={2}×{3} anchorMin={4} anchorMax={5} pivot={6} pos={7} 兄弟序={8}",
                LogTag, parent.name, st.BaselineSizeDelta.x, st.BaselineSizeDelta.y,
                st.BaselineAnchorMin, st.BaselineAnchorMax, st.BaselinePivot,
                st.BaselineAnchoredPosition, st.BaselineSiblingIndex));
        }

        /// <summary>确保当前窗口的仓储 UI 处于正确形态：2714 → 滚动布局；其它 → 原版布局。</summary>
        private static void EnsureLayout(UIBattleBaseWindow window)
        {
            if (window == null)
            {
                return;
            }
            WindowUiState st = GetOrCreateState(window);
            bool wantScroll = DroneMiningBaseCore.Enabled && IsDroneMiningBase(window);
            if (wantScroll)
            {
                ApplyLayout(window, st);
            }
            else if (st.LayoutActive)
            {
                Plugin.Log.LogInfo(LogTag + "仓储 UI：当前不是 2714（或特性关闭），还原原版布局");
                RestoreLayout(window, st);
            }
        }

        /// <summary>当前窗口展示的是否为无人机采矿基站（2714）。</summary>
        private static bool IsDroneMiningBase(UIBattleBaseWindow window)
        {
            try
            {
                if (window.battleBaseId <= 0 || window.battleBase == null || window.factory == null)
                {
                    return false;
                }
                BattleBaseComponent baseComp = window.battleBase;
                if (baseComp.entityId <= 0 || window.factory.entityPool == null)
                {
                    return false;
                }
                EntityData entity = window.factory.entityPool[baseComp.entityId];
                return entity.id == baseComp.entityId && entity.protoId == (short)DroneMiningBaseConsts.ItemId;
            }
            catch
            {
                return false;
            }
        }

        private static void ApplyLayout(UIBattleBaseWindow window, WindowUiState st)
        {
            UIStorageGrid grid = window.storageGrid;
            if (grid == null || grid.rectTrans == null)
            {
                return;
            }
            RectTransform gridRt = grid.rectTrans;

            if (st.LayoutActive)
            {
                // 已建好：只做幂等校正（重复打开 / 切换回 2714 / 旧后置改过 transform）
                if (st.Mode == LayoutMode.Fit)
                {
                    ApplyFitTransform(window, st, gridRt);
                }
                else
                {
                    ReparentGridIntoContent(gridRt, st);
                }
                return;
            }

            if (!st.BaselineCaptured)
            {
                CaptureBaselineFallback(window, st, gridRt);
            }
            if (st.BaselineParent == null)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI：拿不到 storageGrid 父节点，跳过滚动布局（保持原版）");
                return;
            }

            bool wantScroll = _uiMode != ModeFit;
            if (wantScroll && _uiMode == ModeScroll && ResolveMaskShader(window) == null)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI：找不到可用的 stencil 遮罩 shader，自动降级 fit（缩放到可视区、居中）");
                wantScroll = false;
            }

            try
            {
                // 先置位：万一构建中途异常，回滚也会走完整还原（材质/节点/骨架）
                st.LayoutActive = true;
                if (wantScroll)
                {
                    st.Mode = LayoutMode.Scroll;
                    BuildScaffold(window, st, grid, gridRt);
                    st.PendingScrollTopFrames = 5;
                }
                else
                {
                    st.Mode = LayoutMode.Fit;
                    ApplyFitTransform(window, st, gridRt);
                    Plugin.Log.LogInfo(string.Format(
                        "{0}仓储 UI 已布局（fit 兜底，不滚动）：网格 {1}×{2} 缩放={3:0.000} 居中 y={4}（父节点 {5}）",
                        LogTag, gridRt.sizeDelta.x, gridRt.sizeDelta.y, st.FitScale, st.FitCenterY,
                        st.BaselineParent != null ? st.BaselineParent.name : "?"));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 构建失败，回退原版布局：" + e);
                try
                {
                    RestoreLayout(window, st);
                }
                catch (Exception inner)
                {
                    Plugin.Log.LogWarning(LogTag + "仓储 UI 回退还原也失败（忽略）：" + inner.Message);
                }
            }
        }

        /// <summary>
        /// fit 兜底：整网格等比缩放到原可视区高度（304/1004≈0.303），以原 storage 区域中心居中。
        /// 只在 StorageUiMode=fit 或 stencil 不可用时使用；不创建 ScrollRect，不做裁剪。
        /// </summary>
        private static void ApplyFitTransform(UIBattleBaseWindow window, WindowUiState st, RectTransform gridRt)
        {
            RectTransform parent = st.BaselineParent;
            if (gridRt == null || parent == null)
            {
                return;
            }
            if (gridRt.parent != parent)
            {
                gridRt.SetParent(parent, false);
            }
            float gridW = gridRt.sizeDelta.x > 1f ? gridRt.sizeDelta.x : (st.BaselineSizeDelta.x > 1f ? st.BaselineSizeDelta.x : 504f);
            float gridH = gridRt.sizeDelta.y > 1f ? gridRt.sizeDelta.y : (st.BaselineSizeDelta.y > 1f ? st.BaselineSizeDelta.y : 304f);
            float viewportHeight = parent.rect.height;
            if (viewportHeight < MinViewportHeight)
            {
                viewportHeight = st.BaselineSizeDelta.y > 1f ? st.BaselineSizeDelta.y : 304f;
            }
            float scale = Mathf.Clamp(Mathf.Min(1f, viewportHeight / Mathf.Max(1f, gridH)), 0.05f, 1f);
            // 居中位置 = 原版 storage 区域中心（底中锚点 + 原 y + 原高/2）
            float centerY = st.BaselineAnchoredPosition.y + st.BaselineSizeDelta.y * 0.5f;
            st.FitScale = scale;
            st.FitCenterY = centerY;
            gridRt.anchorMin = new Vector2(0.5f, 0f);
            gridRt.anchorMax = new Vector2(0.5f, 0f);
            gridRt.pivot = new Vector2(0.5f, 0.5f);
            gridRt.anchoredPosition = new Vector2(0f, centerY);
            gridRt.sizeDelta = new Vector2(gridW, gridH);
            gridRt.localScale = new Vector3(scale, scale, 1f);
            gridRt.localRotation = Quaternion.identity;
            int index = Mathf.Clamp(st.BaselineSiblingIndex, 0, Mathf.Max(0, parent.childCount - 1));
            gridRt.SetSiblingIndex(index);
        }

        /// <summary>_OnCreate 后置没赶上（例如窗口先于本模块创建）时的兜底基线（0.10.35.x 窗口布局常量）。</summary>
        private static void CaptureBaselineFallback(UIBattleBaseWindow window, WindowUiState st, RectTransform gridRt)
        {
            RectTransform parent = gridRt.parent as RectTransform;
            if (parent == null)
            {
                return;
            }
            st.BaselineParent = parent;
            st.BaselineSiblingIndex = gridRt.GetSiblingIndex();
            st.BaselineAnchorMin = new Vector2(0.5f, 0f);
            st.BaselineAnchorMax = new Vector2(0.5f, 0f);
            st.BaselinePivot = new Vector2(0.5f, 0f);
            st.BaselineAnchoredPosition = new Vector2(0f, 70f);
            st.BaselineSizeDelta = new Vector2(504f, 304f);
            st.BaselineLocalScale = Vector3.one;
            st.BaselineLocalRotation = Quaternion.identity;
            st.BaselineCaptured = true;
            Plugin.Log.LogWarning(LogTag + "仓储 UI：未采集到 _OnCreate 基线，使用 0.10.35.x 窗口布局常量兜底（504×304 / y=70）");
        }

        /// <summary>把原 UIStorageGrid 根节点放回 scroll content 的顶部（幂等）。</summary>
        private static void ReparentGridIntoContent(RectTransform gridRt, WindowUiState st)
        {
            if (gridRt == null || st == null || st.ContentRt == null)
            {
                return;
            }
            float contentHeight = gridRt.sizeDelta.y;
            if (gridRt.parent != st.ContentRt)
            {
                gridRt.SetParent(st.ContentRt, false);
            }
            gridRt.anchorMin = new Vector2(0.5f, 1f);
            gridRt.anchorMax = new Vector2(0.5f, 1f);
            gridRt.pivot = new Vector2(0.5f, 1f);
            gridRt.anchoredPosition = Vector2.zero;
            gridRt.localScale = Vector3.one;
            gridRt.localRotation = Quaternion.identity;
            gridRt.sizeDelta = new Vector2(gridRt.sizeDelta.x, contentHeight);
            if (st.ContentRt.sizeDelta.y < 1f && contentHeight > 1f)
            {
                st.ContentRt.sizeDelta = new Vector2(0f, contentHeight);
            }
        }

        private static void BuildScaffold(UIBattleBaseWindow window, WindowUiState st, UIStorageGrid grid, RectTransform gridRt)
        {
            RectTransform parent = st.BaselineParent;
            float gridWidth = gridRt.sizeDelta.x;
            if (gridWidth < 1f)
            {
                gridWidth = st.BaselineSizeDelta.x > 1f ? st.BaselineSizeDelta.x : 504f;
            }
            float contentHeight = gridRt.sizeDelta.y;
            if (contentHeight < 1f)
            {
                contentHeight = st.BaselineSizeDelta.y > 1f ? st.BaselineSizeDelta.y : 304f;
            }
            // 视口高度 = 原可视区高度：storage-group 的运行时高度（= 原版 6 行 304），
            // 拿不到（布局尚未刷新）时退回基线 prefab 尺寸。
            float viewportHeight = parent.rect.height;
            string heightSource = "parent.rect";
            if (viewportHeight < MinViewportHeight)
            {
                viewportHeight = st.BaselineSizeDelta.y;
                heightSource = "baseline";
            }
            if (viewportHeight < MinViewportHeight)
            {
                viewportHeight = 304f;
                heightSource = "fallback304";
            }
            float bottomOffset = st.BaselineAnchoredPosition.y;

            // ---- scroll-root（ScrollRect 宿主，占原 storage 的位置）----
            GameObject rootGo = new GameObject("DroneMiningStorageScroll", typeof(RectTransform));
            st.ScrollRootGo = rootGo;
            RectTransform rootRt = (RectTransform)rootGo.transform;
            rootRt.SetParent(parent, false);
            rootRt.anchorMin = new Vector2(0.5f, 0f);
            rootRt.anchorMax = new Vector2(0.5f, 0f);
            rootRt.pivot = new Vector2(0.5f, 0f);
            rootRt.anchoredPosition = new Vector2(0f, bottomOffset);
            rootRt.sizeDelta = new Vector2(gridWidth, viewportHeight);
            rootRt.localScale = Vector3.one;
            rootRt.localRotation = Quaternion.identity;

            // ---- viewport（裁剪/射线视口；Image 写 stencil，RectMask2D 拦射线）----
            GameObject viewportGo = new GameObject("Viewport", typeof(RectTransform));
            RectTransform viewportRt = (RectTransform)viewportGo.transform;
            st.ViewportRt = viewportRt;
            viewportRt.SetParent(rootRt, false);
            viewportRt.anchorMin = Vector2.zero;
            viewportRt.anchorMax = Vector2.one;
            viewportRt.pivot = new Vector2(0.5f, 0.5f);
            viewportRt.offsetMin = Vector2.zero;
            viewportRt.offsetMax = Vector2.zero;
            viewportRt.localScale = Vector3.one;

            // 遮罩写入器：必须是「会真正产生 draw call」的图形，stencil 才有机会被写入。
            // 实机 run7 教训：颜色 alpha=0 时 CanvasRenderer.cullTransparentMesh 会把整块网格剔除，
            // fragment 不执行 → stencil 不写入 → 所有测试 Equal 的格子被裁掉（整块仓储区全空）。
            // 所以这里用 RawImage + whiteTexture、颜色 alpha=1、显式关 cullTransparentMesh，
            // 再用材质 _ColorMask=0 保证它本身不可见（调试时改为 15 可直接看到红色视口）。
            Material maskMat = CreateMaskWriteMaterial(window);
            st.MaskWriteMaterial = maskMat;
            st.MaskShaderName = maskMat != null && maskMat.shader != null ? maskMat.shader.name : null;
            // 遮罩写入器必须是「会真正产生 draw call」的图形，stencil 才有机会被写入。
            // 实机 run7 教训：颜色 alpha=0 时 CanvasRenderer.cullTransparentMesh 会把整块网格剔除，
            // fragment 不执行 → stencil 不写入 → 所有测试 Equal 的格子被裁掉（仓储区整块全空）。
            // 所以：真的裁剪时用颜色 alpha=1 + 显式关 cull，靠材质 _ColorMask=0 保持不可见；
            // 不裁剪（fit / scroll-noclip / 无遮罩材质）时保持 alpha=0 + 默认 cull，避免白块。
            bool maskWriting = _uiMode == ModeScroll && maskMat != null;
            RawImage maskImage = viewportGo.AddComponent<RawImage>();
            maskImage.texture = Texture2D.whiteTexture;
            if (!maskWriting)
            {
                maskImage.color = new Color(0f, 0f, 0f, 0f);
            }
            else
            {
                maskImage.color = _debugMaskVisible ? new Color(1f, 0f, 0f, 0.25f) : Color.white;
            }
            maskImage.raycastTarget = true;
            if (maskImage.canvasRenderer != null)
            {
                maskImage.canvasRenderer.cullTransparentMesh = !maskWriting;
            }
            if (maskMat != null)
            {
                maskImage.material = maskMat;
            }
            RectMask2D rectMask = viewportGo.AddComponent<RectMask2D>();
            rectMask.padding = Vector4.zero;

            // ---- content（可滚动内容；高度 = 格子实际高度 rowCount*50+4）----
            GameObject contentGo = new GameObject("Content", typeof(RectTransform));
            RectTransform contentRt = (RectTransform)contentGo.transform;
            st.ContentRt = contentRt;
            contentRt.SetParent(viewportRt, false);
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = new Vector2(0f, contentHeight);
            contentRt.localScale = Vector3.one;

            // ---- ScrollRect（禁用拖拽，仅滚轮 + 滚动条）----
            StorageScrollRect scroll = rootGo.AddComponent<StorageScrollRect>();
            scroll.viewport = viewportRt;
            scroll.content = contentRt;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.decelerationRate = 0.135f;
            // 滚轮统一由我们的 _OnUpdate 手动处理（只认视口内悬停），ScrollRect 自身不再吃滚轮
            scroll.scrollSensitivity = 0f;
            scroll.horizontalScrollbar = null;
            scroll.verticalScrollbar = null;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            scroll.verticalScrollbarSpacing = 0f;

            // ---- storageGrid 根节点搬进 content（内部结构不动，父子相对关系保持）----
            gridRt.SetParent(contentRt, false);
            gridRt.anchorMin = new Vector2(0.5f, 1f);
            gridRt.anchorMax = new Vector2(0.5f, 1f);
            gridRt.pivot = new Vector2(0.5f, 1f);
            gridRt.anchoredPosition = Vector2.zero;
            gridRt.sizeDelta = new Vector2(gridWidth, contentHeight);
            gridRt.localScale = Vector3.one;
            gridRt.localRotation = Quaternion.identity;

            // ---- 竖向滚动条（视口右侧，落在窗口右留白内）----
            float barCenterX = gridWidth * 0.5f + ScrollbarGap + ScrollbarWidth * 0.5f;
            GameObject barGo = new GameObject("DroneMiningStorageScrollbar", typeof(RectTransform));
            st.ScrollbarGo = barGo;
            RectTransform barRt = (RectTransform)barGo.transform;
            barRt.SetParent(parent, false);
            barRt.anchorMin = new Vector2(0.5f, 0f);
            barRt.anchorMax = new Vector2(0.5f, 0f);
            barRt.pivot = new Vector2(0.5f, 0f);
            barRt.anchoredPosition = new Vector2(barCenterX, bottomOffset);
            barRt.sizeDelta = new Vector2(ScrollbarWidth, viewportHeight);
            barRt.localScale = Vector3.one;
            barRt.localRotation = Quaternion.identity;
            Image barBg = barGo.AddComponent<Image>();
            barBg.color = new Color(0.08f, 0.11f, 0.15f, 0.85f);
            barBg.raycastTarget = true;

            GameObject slidingGo = new GameObject("Sliding Area", typeof(RectTransform));
            RectTransform slidingRt = (RectTransform)slidingGo.transform;
            slidingRt.SetParent(barRt, false);
            slidingRt.anchorMin = Vector2.zero;
            slidingRt.anchorMax = Vector2.one;
            slidingRt.offsetMin = Vector2.zero;
            slidingRt.offsetMax = Vector2.zero;

            GameObject handleGo = new GameObject("Handle", typeof(RectTransform));
            RectTransform handleRt = (RectTransform)handleGo.transform;
            handleRt.SetParent(slidingRt, false);
            handleRt.anchorMin = Vector2.zero;
            handleRt.anchorMax = Vector2.one;
            handleRt.offsetMin = Vector2.zero;
            handleRt.offsetMax = Vector2.zero;
            Image handleImage = handleGo.AddComponent<Image>();
            handleImage.color = new Color(0.55f, 0.63f, 0.72f, 0.95f);
            handleImage.raycastTarget = true;

            Scrollbar bar = barGo.AddComponent<Scrollbar>();
            bar.handleRect = handleRt;
            bar.targetGraphic = handleImage;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.transition = Selectable.Transition.None;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };
            bar.size = Mathf.Clamp01(viewportHeight / Mathf.Max(1f, contentHeight));
            bar.value = 1f;

            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            st.ScrollRect = scroll;

            // ---- 裁剪：stencil 遮罩 ----
            bool clip = _uiMode == ModeScroll && st.MaskWriteMaterial != null;
            int stenciled = clip ? ApplyStencilToGrid(grid, gridRt, st) : 0;
            if (!clip)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI：裁剪关闭（mode=" + _uiMode + "，或遮罩材质不可用），滚动时超出行会溢出视口");
            }
            int bgRef = -1;
            try
            {
                if (st.BgInPlaceMaterial != null && st.BgInPlaceMaterial.HasProperty("_Stencil"))
                {
                    bgRef = Mathf.RoundToInt(st.BgInPlaceMaterial.GetFloat("_Stencil"));
                }
            }
            catch
            {
                bgRef = -2; // 读取失败（仅诊断字段，不影响布局）
            }

            Plugin.Log.LogInfo(string.Format(
                "{0}仓储 UI 已布局：视口={1}×{2}（高来源 {3}） content={4}×{5} 位置=(0,{6}) 居中={7} 滚动条 x={8} " +
                "mode={9} 裁剪={10} 遮罩shader={11} 遮罩stencil={12} 网格bg_stencil={13} graphics={14} debugMask={15}",
                LogTag, gridWidth, viewportHeight, heightSource, gridWidth, contentHeight, bottomOffset,
                "(0.5,0)", barCenterX, _uiMode, clip ? "stencil" : "off",
                st.MaskShaderName == null ? "(none)" : st.MaskShaderName, StencilId, bgRef, stenciled, _debugMaskVisible));
        }

        // ---------------------------------------------------------------- 裁剪（stencil）

        /// <summary>解析一个能写 stencil 的 UI shader（默认 UI/Default；找不到再扫窗口内材质的 shader）。</summary>
        private static Shader ResolveMaskShader(UIBattleBaseWindow window)
        {
            Shader shader = null;
            try
            {
                shader = Shader.Find(DefaultUiShaderName);
            }
            catch
            {
                shader = null;
            }
            if (IsStencilCapable(shader))
            {
                return shader;
            }
            // 例如 UI/Default 变体被裁剪掉属性：继续找窗口里别的标准 UI 材质
            shader = FindStencilShader(window);
            if (shader != null)
            {
                return shader;
            }
            return null;
        }

        /// <summary>Shader 没有 HasProperty（该 Unity 版本 API 缺），用临时 Material 探测属性后销毁。</summary>
        private static bool IsStencilCapable(Shader shader)
        {
            if (shader == null)
            {
                return false;
            }
            Material probe = null;
            try
            {
                probe = new Material(shader);
                return probe.HasProperty("_Stencil") && probe.HasProperty("_StencilComp") && probe.HasProperty("_ColorMask");
            }
            catch
            {
                return false;
            }
            finally
            {
                if (probe != null)
                {
                    UnityEngine.Object.Destroy(probe);
                }
            }
        }

        private static Material CreateMaskWriteMaterial(UIBattleBaseWindow window)
        {
            Shader shader = ResolveMaskShader(window);
            if (shader == null)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI：找不到带 _Stencil/_ColorMask 的 UI shader，滚动区不做裁剪（行会溢出视口）");
                return null;
            }
            Material mat = new Material(shader);
            mat.name = "DroneMiningStorageMask";
            mat.hideFlags = HideFlags.DontSave;
            mat.SetInt("_Stencil", StencilId);
            mat.SetInt("_StencilComp", 8); // Always
            mat.SetInt("_StencilOp", 2);   // Replace
            mat.SetInt("_StencilReadMask", 255);
            mat.SetInt("_StencilWriteMask", 255);
            // ColorMask=0 只写 stencil 不画颜色；调试时给 15 让视口显示红色半透明以确认链路
            mat.SetInt("_ColorMask", _debugMaskVisible ? 15 : 0);
            return mat;
        }

        private static Shader FindStencilShader(UIBattleBaseWindow window)
        {
            try
            {
                Graphic[] graphics = window.GetComponentsInChildren<Graphic>(true);
                for (int i = 0; i < graphics.Length; i++)
                {
                    Graphic g = graphics[i];
                    if (g == null || g.material == null || g.material.shader == null)
                    {
                        continue;
                    }
                    Material mat = g.material;
                    if (mat.HasProperty("_Stencil") && mat.HasProperty("_StencilComp") && mat.HasProperty("_ColorMask"))
                    {
                        return mat.shader;
                    }
                }
            }
            catch
            {
                // 忽略；返回 null 由调用方兜底
            }
            return null;
        }

        /// <summary>
        /// 给 storage 子树所有 Graphic 打 stencil 测试。
        /// bgImage/iconImage 的材质是 UIStorageGrid 自己 Instantiate 出来的实例材质且被它持续
        /// SetBuffer/SetVector/SetInt 更新，必须「就地在用」直接改属性；其它共享材质克隆一份再改。
        /// </summary>
        private static int ApplyStencilToGrid(UIStorageGrid grid, RectTransform gridRt, WindowUiState st)
        {
            int count = 0;
            st.ReplacedGraphics.Clear();
            st.MaterialClones.Clear();

            st.BgInPlaceMaterial = grid.bgImage != null ? grid.bgImage.material : null;
            st.IconInPlaceMaterial = grid.iconImage != null ? grid.iconImage.material : null;
            if (BindStencilInPlace(st.BgInPlaceMaterial))
            {
                count++;
            }
            if (!ReferenceEquals(st.IconInPlaceMaterial, st.BgInPlaceMaterial) && BindStencilInPlace(st.IconInPlaceMaterial))
            {
                count++;
            }

            Graphic[] graphics = gridRt.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                Graphic g = graphics[i];
                if (g == null || g == grid.bgImage || g == grid.iconImage)
                {
                    continue;
                }
                if (ApplyStencilClone(g, st))
                {
                    count++;
                }
            }
            return count;
        }

        private static bool BindStencilInPlace(Material mat)
        {
            if (mat == null || !mat.HasProperty("_Stencil"))
            {
                return false;
            }
            mat.SetInt("_Stencil", StencilId);
            mat.SetInt("_StencilComp", 3); // Equal
            mat.SetInt("_StencilOp", 0);   // Keep
            mat.SetInt("_StencilReadMask", 255);
            mat.SetInt("_StencilWriteMask", 255);
            mat.SetInt("_ColorMask", 15);
            return true;
        }

        private static bool ApplyStencilClone(Graphic g, WindowUiState st)
        {
            Material src = g.material;
            if (src == null)
            {
                return false;
            }
            Material clone;
            if (!st.MaterialClones.TryGetValue(src, out clone) || clone == null)
            {
                if (!src.HasProperty("_Stencil"))
                {
                    WarnShaderOnce(src);
                    return false;
                }
                clone = new Material(src);
                clone.name = src.name + " (DroneMiningStencil)";
                clone.hideFlags = HideFlags.DontSave;
                clone.SetInt("_Stencil", StencilId);
                clone.SetInt("_StencilComp", 3); // Equal
                clone.SetInt("_StencilOp", 0);   // Keep
                clone.SetInt("_StencilReadMask", 255);
                clone.SetInt("_StencilWriteMask", 255);
                clone.SetInt("_ColorMask", 15);
                st.MaterialClones[src] = clone;
            }
            if (!ReferenceEquals(g.material, clone))
            {
                st.ReplacedGraphics.Add(new ReplacedGraphic { Graphic = g, Original = src });
                g.material = clone;
            }
            return true;
        }

        private static void WarnShaderOnce(Material mat)
        {
            string key = mat.shader != null ? mat.shader.name : "(null)";
            if (WarnedShaders.Add(key))
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI：shader 无 _Stencil，无法裁剪该图形（" + key + "，可能溢出一两个像素的装饰）");
            }
        }

        private static void ResetStencil(Material mat)
        {
            if (mat == null || !mat.HasProperty("_Stencil"))
            {
                return;
            }
            mat.SetInt("_Stencil", 0);
            mat.SetInt("_StencilComp", 8); // Always
            mat.SetInt("_StencilOp", 0);   // Keep
            mat.SetInt("_StencilReadMask", 255);
            mat.SetInt("_StencilWriteMask", 255);
            mat.SetInt("_ColorMask", 15);
        }

        // ---------------------------------------------------------------- 还原

        private static void RestoreLayout(UIBattleBaseWindow window, WindowUiState st)
        {
            if (st == null || !st.LayoutActive)
            {
                return;
            }
            // 1) 材质先复位（无论节点是否还在）
            try
            {
                ResetStencil(st.BgInPlaceMaterial);
                ResetStencil(st.IconInPlaceMaterial);
                for (int i = 0; i < st.ReplacedGraphics.Count; i++)
                {
                    ReplacedGraphic rg = st.ReplacedGraphics[i];
                    if (rg != null && rg.Graphic != null)
                    {
                        rg.Graphic.material = rg.Original;
                    }
                }
                st.ReplacedGraphics.Clear();
                foreach (KeyValuePair<Material, Material> kv in st.MaterialClones)
                {
                    if (kv.Value != null)
                    {
                        UnityEngine.Object.Destroy(kv.Value);
                    }
                }
                st.MaterialClones.Clear();
                if (st.MaskWriteMaterial != null)
                {
                    UnityEngine.Object.Destroy(st.MaskWriteMaterial);
                    st.MaskWriteMaterial = null;
                }
                st.BgInPlaceMaterial = null;
                st.IconInPlaceMaterial = null;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 材质还原异常（已隔离）：" + e.Message);
            }

            // 2) storageGrid 根节点还原到原父节点/原位置
            try
            {
                UIStorageGrid grid = window != null ? window.storageGrid : null;
                RectTransform gridRt = grid != null ? grid.rectTrans : null;
                if (gridRt != null)
                {
                    RectTransform targetParent = st.BaselineParent;
                    if (targetParent == null && window != null)
                    {
                        targetParent = window.windowTrans;
                    }
                    if (targetParent != null)
                    {
                        if (gridRt.parent != targetParent)
                        {
                            gridRt.SetParent(targetParent, false);
                        }
                        gridRt.anchorMin = st.BaselineAnchorMin;
                        gridRt.anchorMax = st.BaselineAnchorMax;
                        gridRt.pivot = st.BaselinePivot;
                        gridRt.anchoredPosition = st.BaselineAnchoredPosition;
                        gridRt.sizeDelta = st.BaselineSizeDelta;
                        gridRt.localScale = st.BaselineLocalScale;
                        gridRt.localRotation = st.BaselineLocalRotation;
                        int index = Mathf.Clamp(st.BaselineSiblingIndex, 0, Mathf.Max(0, targetParent.childCount - 1));
                        gridRt.SetSiblingIndex(index);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 节点还原异常（已隔离）：" + e.Message);
            }

            // 3) 销毁滚动骨架（此时 content 已空；万一 grid 还挂在里面先摘出来）
            try
            {
                if (st.ContentRt != null && window != null && window.storageGrid != null && window.storageGrid.rectTrans != null
                    && window.storageGrid.rectTrans.parent == st.ContentRt)
                {
                    RectTransform targetParent = st.BaselineParent != null ? st.BaselineParent : window.windowTrans;
                    if (targetParent != null)
                    {
                        window.storageGrid.rectTrans.SetParent(targetParent, false);
                    }
                }
                if (st.ScrollRootGo != null)
                {
                    UnityEngine.Object.Destroy(st.ScrollRootGo);
                }
                if (st.ScrollbarGo != null)
                {
                    UnityEngine.Object.Destroy(st.ScrollbarGo);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(LogTag + "仓储 UI 骨架销毁异常（已隔离）：" + e.Message);
            }
            finally
            {
                st.ScrollRootGo = null;
                st.ViewportRt = null;
                st.ContentRt = null;
                st.ScrollRect = null;
                st.ScrollbarGo = null;
                st.MaskShaderName = null;
                st.Mode = LayoutMode.None;
                st.FitScale = 1f;
                st.FitCenterY = 0f;
                st.LayoutActive = false;
                st.PendingScrollTopFrames = 0;
            }
        }

        private static bool IsPointerInside(RectTransform rt)
        {
            if (rt == null)
            {
                return false;
            }
            try
            {
                Canvas canvas = rt.GetComponentInParent<Canvas>();
                Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                return RectTransformUtility.RectangleContainsScreenPoint(rt, Input.mousePosition, cam);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 仓储滚动用的 ScrollRect：保留定位/滚动条联动，但禁用鼠标拖拽与自带滚轮
    /// （拖拽避免和 UIStorageGrid 的格子点击/拖出物品抢事件；滚轮由 DroneMiningBaseUi
    ///  在窗口 _OnUpdate 里直接处理，避免被格子上的 EventTrigger 吞掉）。
    /// </summary>
    public sealed class StorageScrollRect : ScrollRect
    {
        public override void OnBeginDrag(PointerEventData eventData)
        {
        }

        public override void OnDrag(PointerEventData eventData)
        {
        }

        public override void OnEndDrag(PointerEventData eventData)
        {
        }

        public override void OnScroll(PointerEventData eventData)
        {
        }
    }
}
