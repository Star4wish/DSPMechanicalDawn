using System;
using HarmonyLib;

namespace DSPMechDawn.Features.InteractionReach
{
    /// <summary>
    /// 交互距离翻倍（默认 + 建筑）。
    ///
    /// 默认 35m → 70m，并统一覆盖所有建筑（物流塔、预建、矿脉、制造台等）：
    /// 直接在 <see cref="PlayerAction_Inspect.GetObjectSelectDistance"/> 的返回值上 ×2，
    /// 只影响玩家鼠标拾取/打开建筑的距离，不改变任何玩法数值。
    /// </summary>
    internal static class InteractionReachFeature
    {
        private const string Tag = "[InteractionReach]";

        private static bool _enabled = true;

        internal static void Install(Harmony harmony)
        {
            try
            {
                if (Plugin.Instance != null && Plugin.Instance.Config != null)
                {
                    _enabled = Plugin.Instance.Config.Bind(
                        "Features",
                        "EnableDoubleInteractRange",
                        true,
                        "把默认/建筑交互距离翻倍（默认 35m → 70m；各建筑按其原值 ×2）。").Value;
                }
                if (!_enabled)
                {
                    Plugin.Log.LogInfo(Tag + " 已禁用（Features/EnableDoubleInteractRange = false）。");
                    return;
                }
                if (harmony == null)
                {
                    Plugin.Log.LogWarning(Tag + " 收到空 Harmony 实例，交互距离翻倍未挂载。");
                    return;
                }
                var target = AccessTools.Method(typeof(PlayerAction_Inspect), "GetObjectSelectDistance",
                    new[] { typeof(EObjectType), typeof(int) });
                if (target == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 PlayerAction_Inspect.GetObjectSelectDistance，交互距离翻倍未挂载。");
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(
                    typeof(InteractionReachFeature), nameof(GetObjectSelectDistancePostfix)));
                Plugin.Log.LogInfo(Tag + " 已挂载：PlayerAction_Inspect.GetObjectSelectDistance ×2（默认 35m→70m，建筑同步翻倍）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 安装失败（已隔离）：" + ex);
            }
        }

        private static void GetObjectSelectDistancePostfix(EObjectType objType, int objid, ref float __result)
        {
            try
            {
                if (!_enabled || __result <= 0f)
                {
                    return;
                }
                if (DSPGame.IsMenuDemo)
                {
                    return;
                }
                __result *= 2f;
            }
            catch
            {
                // 补丁内部异常绝不影响原版拾取逻辑。
            }
        }
    }
}
