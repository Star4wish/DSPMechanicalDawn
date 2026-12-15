using System;
using UnityEngine;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕航行转向锁（0.9.1）。
    ///
    /// 问题：弹射/巡航期间玩家仍然可以拖动鼠标改变视角与朝向（SailPoser 接管相机与 uRotation），
    ///       飞行方向虽然被位置覆写强行钉住，但玩家自己会看到机甲/镜头转向别处，
    ///       感觉"飞行时偏离了目的地"；到达段还会带着偏转的相机交还原版。
    ///
    /// 解法（不改原版逻辑，纯逐 tick 压制）：
    ///   1) 清零 PlayerController.input0 / input1：屏蔽 WASD、Q/E、空格、鼠标产生的转向/油门输入；
    ///   2) SailPoser.disableRot = true：屏蔽 SailPoser.Calculate 对 targetURot 的鼠标增量；
    ///   3) targetURot / targetURotWanted 每 tick 钉在"玩家 → 目标星球"方向上，
    ///      相机与机甲朝向因此始终指向目的地，不再能转偏。
    ///
    /// 结束（FinishVoyage）/中止（Abort）时 Release()：disableRot=false 并让 poser 目标对齐当前姿态，
    /// 避免交还原版时镜头突然弹跳。
    /// </summary>
    internal static class SlingshotSteeringLock
    {
        /// <summary>当前是否处于锁定向状态（诊断/日志用）。</summary>
        internal static bool Locked { get; private set; }

        /// <summary>锁定时长（tick），诊断用。</summary>
        internal static long LockedTicks { get; private set; }

        private static long _lockStartTick = -1L;
        private static long _lastLogTick = -1L;

        /// <summary>每 tick 调用：清零转向输入并把镜头/机甲朝向钉在 <paramref name="direction"/>（世界系，无需预先归一化）。</summary>
        internal static void Apply(Player player, VectorLF3 direction)
        {
            if (player == null)
            {
                return;
            }
            try
            {
                PlayerController controller = player.controller;
                if (controller == null)
                {
                    return;
                }
                // 1) 转向/油门输入清零（GetInput 已在本 tick 早些时候写入，这里覆盖）
                controller.input0 = Vector4.zero;
                controller.input1 = Vector4.zero;

                SailPoser poser = SailPoserOf(controller);
                if (direction.sqrMagnitude > 1e-12)
                {
                    Vector3 fwd = new Vector3((float)direction.x, (float)direction.y, (float)direction.z).normalized;
                    Quaternion rot = LookRotationSafe(fwd);
                    if (poser != null)
                    {
                        // 2) 屏蔽鼠标增量；3) 目标姿态钉死在飞行方向
                        poser.disableRot = true;
                        poser.targetURot = rot;
                        poser.targetURotWanted = rot;
                    }
                    // 机甲本体朝向立即对齐（原版 UpdateRotation 在同一个 tick 后段还会再 Slerp 一次）
                    player.uRotation = rot;
                }
                else if (poser != null)
                {
                    poser.disableRot = true;
                }

                long tick = SlingshotBuildingCore.CurrentTick;
                if (!Locked)
                {
                    Locked = true;
                    _lockStartTick = tick;
                    Plugin.Log.LogInfo("[Slingshot] 转向锁已启用（航行期间禁用鼠标/键盘转向，视线锁定目的地）");
                }
                LockedTicks = _lockStartTick >= 0 ? tick - _lockStartTick : 0;
                if (tick - _lastLogTick > 600 && _lockStartTick >= 0 && tick - _lockStartTick == 600)
                {
                    _lastLogTick = tick;
                    Plugin.Log.LogInfo("[Slingshot] 转向锁持续 " + LockedTicks + " ticks（10s）仍生效");
                }
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "SteeringLock.Apply", ex);
            }
        }

        /// <summary>结束/中止航行时释放转向锁，把镜头目标对齐到当前姿态，避免弹跳。</summary>
        internal static void Release(Player player)
        {
            try
            {
                SailPoser poser = player != null && player.controller != null ? SailPoserOf(player.controller) : null;
                if (poser != null)
                {
                    poser.disableRot = false;
                    if (player != null)
                    {
                        poser.targetURot = player.uRotation;
                        poser.targetURotWanted = player.uRotation;
                    }
                }
            }
            catch (Exception ex)
            {
                SlingshotVoyage.LogErrorThrottled(SlingshotBuildingCore.CurrentTick, "SteeringLock.Release", ex);
            }
            if (Locked)
            {
                Plugin.Log.LogInfo("[Slingshot] 转向锁已释放（持续 " + LockedTicks + " ticks）");
            }
            Locked = false;
            LockedTicks = 0L;
            _lockStartTick = -1L;
        }

        /// <summary>取 SailPoser：优先 actionSail 实例（PlayerMove_Sail 构造时即指向 GameCamera.instance.sailPoser）。</summary>
        private static SailPoser SailPoserOf(PlayerController controller)
        {
            try
            {
                if (controller.actionSail != null && controller.actionSail.sailPoser != null)
                {
                    return controller.actionSail.sailPoser;
                }
            }
            catch
            {
            }
            try
            {
                return GameCamera.instance != null ? GameCamera.instance.sailPoser : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>LookRotation 的安全版本：方向与世界上方向平行时换一个辅助轴，避免返回恒等/NaN 姿态。</summary>
        private static Quaternion LookRotationSafe(Vector3 forward)
        {
            Vector3 up = Vector3.up;
            if (Mathf.Abs(Vector3.Dot(forward, up)) > 0.995f)
            {
                up = Vector3.right;
            }
            return Quaternion.LookRotation(forward, up);
        }
    }
}
