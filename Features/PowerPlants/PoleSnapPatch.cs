using System;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.PowerPlants
{
    /// <summary>
    /// 〔0.4.1〕2710 黎明引擎建造时**自动吸附到最近的极点格点**（用户第 10 项）。
    ///
    /// 【实现位置】
    /// `BuildTool_Click.UpdateRaycast()`（GameFull.cs:153232）是手持建造每次算落点的入口，末尾会写
    /// `castGroundPosSnapped = actionBuild.planetAux.Snap(castGroundPos, castTerrain)`。
    /// 在其后置里，当手持物品是 2710 时把两个字段改写到极点：
    ///   1. 取当前落点方向，保留半径，方向压到 ±(0,1,0)；
    ///   2. 用 `PlanetAuxData.Snap(pos, onTerrain)` 吸到该星球的格点（与手动放置同一套吸附）；
    ///   3. 同步 `controller.cmd.test/target`，避免条件检查用的是旧落点。
    /// 之后 `DeterminePreviews()`（同一帧随后执行）就会把预览摆到极点，确认建造也落在极点。
    ///
    /// 【安全】
    /// - 只对 2710 生效，其它物品零影响；
    /// - 字段全为 public（实机反编译核对：`castGroundPos:133856` / `castGroundPosSnapped` / `castTerrain:133848` /
    ///   `handItem:142839` / `controller:129753` / `actionBuild:140914`），不需要反射；
    /// - 异常只告警前 3 次，不阻断建造。
    /// </summary>
    internal static class PoleSnapPatch
    {
        /// <summary>特性开关（BepInEx：Features/PowerPlants.PoleSnapEngine，默认开）。</summary>
        internal static bool Enabled = true;

        private static int warnings;
        private static int logCount;

        internal static void Init()
        {
            try
            {
                var cfg = Plugin.Instance != null ? Plugin.Instance.Config : null;
                if (cfg != null)
                {
                    Enabled = cfg.Bind("Features", "PowerPlants.PoleSnapEngine", true,
                        "2710 黎明引擎建造时自动吸附到最近的极点格点。").Value;
                }
                Plugin.Log.LogInfo("[PowerPlants] 2710 极点吸附：" + (Enabled ? "启用" : "关闭"));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PowerPlants] 极点吸附配置读取失败（按默认启用）：" + ex.Message);
            }
        }

        [HarmonyPatch(typeof(BuildTool_Click), "UpdateRaycast")]
        internal static class UpdateRaycastPatch
        {
            [HarmonyPostfix]
            private static void Postfix(BuildTool_Click __instance)
            {
                if (!Enabled)
                {
                    return;
                }
                try
                {
                    SnapToPole(__instance);
                }
                catch (Exception ex)
                {
                    if (warnings++ < 3)
                    {
                        Plugin.Log.LogWarning("[PowerPlants] 2710 极点吸附失败（已隔离）：" + ex.Message);
                    }
                }
            }
        }

        private static void SnapToPole(BuildTool_Click tool)
        {
            if (tool == null)
            {
                return;
            }
            ItemProto hand = tool.handItem;
            if (hand == null || hand.ID != PowerPlantIds.ItemEngine)
            {
                return;
            }
            PlayerAction_Build build = tool.actionBuild;
            if (build == null || build.planetAux == null)
            {
                return;
            }
            Vector3 snapped = tool.castGroundPosSnapped;
            if (snapped.sqrMagnitude < 0.01f)
            {
                return; // 光标不在星球上
            }
            float radius = snapped.magnitude;
            float sign = snapped.y >= 0f ? 1f : -1f;
            Vector3 pole = new Vector3(0f, sign * radius, 0f);
            Vector3 onGrid = build.planetAux.Snap(pole, tool.castTerrain);
            if (onGrid.sqrMagnitude < 0.01f)
            {
                onGrid = pole;
            }
            if (logCount < 5)
            {
                logCount++;
                Vector3 dir = onGrid.normalized;
                Plugin.Log.LogInfo(string.Format(
                    "[PowerPlants] 2710 极点吸附：落点 dir.y={0:F5} 半径={1:F1}（极区阈值 |dir.y|>={2:F5}）",
                    dir.y, onGrid.magnitude, 0.9993908f));
            }
            tool.castGroundPos = pole;
            tool.castGroundPosSnapped = onGrid;
            if (tool.controller != null)
            {
                // CommandState 是结构体（不能判空），直接写世界坐标即可。
                tool.controller.cmd.test = onGrid;
                tool.controller.cmd.target = onGrid;
            }
        }
    }
}
