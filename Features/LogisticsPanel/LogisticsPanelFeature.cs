using System;
using HarmonyLib;

namespace DSPMechDawn.Features.LogisticsPanel
{
    /// <summary>
    /// 〔0.6.0 / #6〕物流总控面板：把质量驱动器（2706）以「原版物流配送器条目」的形态
    /// 并入总控面板的「配送器」分页，并修复 0.5.x 自建第 5 分页遗留的 filter 污染回归。
    ///
    /// 设计（不新增 UI、不改其它 MOD/Features）：
    ///  - 0.5.x 自建的「质量驱动器」第 5 主分页**全部删除**（不再克隆页签、不再改 filter/GetCurrentMainTabId）；
    ///  - `UIControlPanelWindow.DetermineFilterResults` 后置：当当前 filter 是配送器分页（`typeFilter & Dispenser`）时，
    ///    把每台 2706 作为 `ControlPanelTarget(entryType=Dispenser, objId=entityId, astroId=planetId)` 追加进结果列表
    ///    （复用原版 `UIControlPanelDispenserEntry` 预制体，见 `DispenserBridge.InjectDriverEntries`）；
    ///  - 对「我们的目标」做 6 个只读补丁：OnSetTarget/OnUnsetTarget/_OnUpdate/isTargetDataValid 改装载数据源，
    ///    OnSelectButtonClick 改为定位驱动器（不进入原版 dispenser inspector，避免 2706 无 dispenser 组件导致 NPE）；
    ///  - 回归修复：`_OnOpen` 前缀清掉 0.5.x 写入的非法 `typeFilter=0x80`，并兜底把非法位复位成原版默认（星际物流）。
    ///
    /// 数据仅读 `Features/MassDriver/MassDriverQuery`（不改 MassDriver 文件）。
    /// 所有补丁体 try/catch，失败只记日志。
    /// </summary>
    internal static class LogisticsPanelFeature
    {
        internal static bool Enabled = true;
        internal static bool Verbose = false;

        // 仅测试/无人值守验收用（默认全关）。
        internal static bool AutoOpen = false;
        internal static bool AutoSelectDispenserTab = false;
        internal static bool AutoClickFirstDriver = false;
        internal static int AutoStartDelayFrames = 60;

        internal static void Install(Harmony harmony)
        {
            try
            {
                if (Plugin.Instance != null && Plugin.Instance.Config != null)
                {
                    Enabled = Plugin.Instance.Config.Bind(
                        "Features", "EnableLogisticsPanel", true,
                        "把质量驱动器（2706）并入物流总控面板「物流配送器」分页（物品格显示驱动器当前货物，点击定位）；并清理 0.5.x 自建分页遗留的 filter 污染。").Value;
                    Verbose = Plugin.Instance.Config.Bind(
                        "Features", "LogisticsPanelVerbose", false,
                        "物流总控面板配送器桥接的详细诊断日志（注入/刷新/定位）。").Value;
                    AutoOpen = Plugin.Instance.Config.Bind(
                        "LogisticsPanel", "AutoOpen", false,
                        "【测试用】进游戏且当前星球就绪后自动打开物流总控面板（默认关）。").Value;
                    AutoSelectDispenserTab = Plugin.Instance.Config.Bind(
                        "LogisticsPanel", "AutoSelectDispenserTab", false,
                        "【测试用】面板打开后自动切到「配送器」分页（真实点击事件，默认关）。").Value;
                    AutoClickFirstDriver = Plugin.Instance.Config.Bind(
                        "LogisticsPanel", "AutoClickFirstDriver", false,
                        "【测试用】配送器列表出现质量驱动器条目后，自动点击第一条验证定位（默认关）。").Value;
                    AutoStartDelayFrames = Plugin.Instance.Config.Bind(
                        "LogisticsPanel", "AutoStartDelayFrames", 60,
                        "【测试用】AutoOpen 的启动延迟（FixedUpdate 帧数，60≈1–2 秒）。").Value;
                }
                if (!Enabled)
                {
                    Plugin.Log.LogInfo("[物流面板] 已禁用（Features/EnableLogisticsPanel=false），不挂载任何补丁（原版面板 100% 原样）。");
                    return;
                }
                LogisticsPanelPatches.Apply(harmony);
                Plugin.Log.LogInfo("[物流面板] 0.6.0 配送器桥接已安装：质量驱动器并入「物流配送器」分页；自建第 5 分页已删除；filter 污染清理已启用。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[物流面板] Install 失败（已隔离，面板保持原版）：" + ex);
            }
        }

        internal static void OnLoadingFinished()
        {
            if (!Enabled)
            {
                return;
            }
            try
            {
                Plugin.Log.LogInfo("[物流面板] 就绪：当前登记质量驱动器 " + DSPMechDawn.Features.MassDriver.MassDriverQuery.Count
                    + " 台（打开物流总控面板 →「物流配送器」分页可见）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[物流面板] 就绪检查失败（不影响功能）：" + ex.Message);
            }
        }
    }
}
