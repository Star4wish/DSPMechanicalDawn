using System;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.PowerPlants
{
    /// <summary>
    /// 〔0.6.0 #10/#11〕**2711 黎明之光**建造时把预览落点吸附到最近的极点格点（点下鼠标前生效）。
    ///
    /// 【背景 / 变更】
    /// - 0.4.1–0.5.1：这段逻辑错误地作用在 **2710 黎明引擎** 上（把引擎吸到极点），违背设计
    ///   「2710 无位置限制、材料即限制」（设计文档 2.0 §8.2）。0.6.0 起 2710 **不再有任何吸附/位置限制**。
    /// - 0.6.0：改为 2711 黎明之光的**放置预览锁定**，对标 OrbitalRing 太空电梯：玩家还没点下去时，
    ///   预览就已经显示在极点格点上（不是点完再强行移动），因此条件文案/合法性判断也都按极点位置算。
    ///
    /// 【实现位置】
    /// `BuildTool_Click.UpdateRaycast()`（GameFull.cs:153232 起）是手持建造每次算落点的入口，末尾写
    /// `castGroundPosSnapped = actionBuild.planetAux.Snap(castGroundPos, castTerrain)`；随后同一帧的
    /// `DeterminePreviews()` 用这些字段生成预览（含 `bp.lpos` 与条件判定）。本后置在两者之间改写：
    ///   1. 取当前落点方向，保留半径，方向压到最近极点 ±(0,1,0)；
    ///   2. 用 `PlanetAuxData.Snap(pos, onTerrain)` 吸到该星球的格点（与手动放置同一套吸附）；
    ///   3. 同步 `controller.cmd.test/target`，保证条件检查用的是极点坐标。
    /// 于是预览与最终点击都落在极点，PoleBuildGuardPatch 的「不在极点」分支不会误伤合法放置。
    ///
    /// 【安全】
    /// - 只对 2711 生效；2710 与其它物品零影响；
    /// - 字段均为 public（反编译核对：`castGroundPos` / `castGroundPosSnapped` / `castTerrain` /
    ///   `handItem` / `controller` / `actionBuild`），不依赖反射；
    /// - 异常只告警前 3 次，不阻断建造流程。
    /// </summary>
    internal static class PoleSnapPatch
    {
        /// <summary>特性开关（BepInEx：Features/PowerPlants.PoleSnapLight，默认开）。</summary>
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
                    Enabled = cfg.Bind("Features", "PowerPlants.PoleSnapLight", true,
                        "2711 黎明之光放置预览时自动吸附到最近的极点格点（点下鼠标前即显示在极点）。").Value;
                }
                Plugin.Log.LogInfo("[PowerPlants] 2711 极点预览吸附：" + (Enabled ? "启用" : "关闭") + "（2710 不再吸附/不限位置）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[PowerPlants] 极点预览吸附配置读取失败（按默认启用）：" + ex.Message);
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
                    SnapPreviewToPole(__instance);
                }
                catch (Exception ex)
                {
                    if (warnings++ < 3)
                    {
                        Plugin.Log.LogWarning("[PowerPlants] 2711 极点预览吸附失败（已隔离）：" + ex.Message);
                    }
                }
            }
        }

        private static void SnapPreviewToPole(BuildTool_Click tool)
        {
            if (tool == null)
            {
                return;
            }
            ItemProto hand = tool.handItem;
            if (hand == null || hand.ID != PowerPlantIds.ItemLight)
            {
                return; // 2710 及其它物品：不做任何位置干预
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
                    "[PowerPlants] 2711 预览吸附极点：落点 dir.y={0:F5} 半径={1:F1}（极区阈值 |dir.y|>={2:F5}，预览已显示在极点）",
                    dir.y, onGrid.magnitude, PoleBuildGuardPatch.CosThreshold));
            }
            tool.castGroundPos = pole;
            tool.castGroundPosSnapped = onGrid;
            // 关键：DeterminePreviews 用的是 cursorTarget（`dotsSnapped[0] = cursorTarget`），
            // 只改 castGroundPos* 会让「预览/条件判定」仍停在鼠标落点（实测拦截日志 dir.y=0.069），
            // 必须一并把 cursorTarget 指到极点格点，预览与点击才会真正落在极点。
            tool.cursorTarget = onGrid;
            if (tool.controller != null)
            {
                // CommandState 是结构体（不能判空），直接写世界坐标即可。
                tool.controller.cmd.test = onGrid;
                tool.controller.cmd.target = onGrid;
            }
        }
    }
}
