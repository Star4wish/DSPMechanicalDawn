using System;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔0.12.0 · issue#2 回滚 + 跨档守卫〕会话/跨档守卫。
    ///
    /// 用户澄清（2026-12-13）：**飞行中不保存、直接读取其它存档，读档后不应被弹弓曲速带走**；
    /// 只有"在弹弓曲速过程中存档 → 读档"才应自然继承曲速状态（原版 Player 存档本来就会恢复
    /// uPosition/uVelocity/warpState，不需要 MOD 额外写快照/复位）。常规曲速更不应受我们影响。
    ///
    /// 0.11.0 的"玩家级航行快照侧车（`.dsv.sling`）+ 读档安全复位"已**整套回滚**：
    ///   · 不再读写任何侧车文件、不再注册 SaveCurrentGame/AutoSave 补丁；
    ///   · 不再在读档后清零速度/曲速、不再把玩家传回地面（自然继承语义）。
    ///
    /// 本类保留两项必要机制：
    ///   ① **跨档守卫**：发射时捕获 `GameData`/`Player` 实例；每帧入口（SailPrefix/ControllerPostfix/
    ///      EnvironmentPostfix）校验 `GameMain.data == CapturedData && GameMain.mainPlayer == CapturedPlayer`。
    ///      不一致 → 说明会话内读入了其它存档/新游戏，**静默清空本 MOD 的航行状态**，
    ///      **绝不触碰新玩家的位置/速度/曲速**（这是 issue#2 的真凶：静态 Phase/源信息残留，
    ///      新存档里旧 `GameData` 引用失效后每帧仍尝试覆写）。
    ///   ② **读档/新游戏清状态**：`GameSave.LoadCurrentGame` Prefix 与 `GameData.NewGame` Postfix
    ///      调用 <see cref="SlingshotVoyage.PrepareForLoad"/> 彻底清静态状态
    ///      （Phase/目标/源/蓄能 tick/转向锁/能耗计划），避免旧会话状态跨档残留。
    ///
    /// 说明：本轮**不做**"读档后继续按弹弓巡航"（需要持久化目标等，属后续增强）；
    /// 弹弓曲速中存档 → 读档 = 原版状态自然继承（warpState 随原版 UpdateEnvironment 衰减、速度自然滑行）。
    /// </summary>
    internal static class SlingshotSessionGuard
    {
        /// <summary>发射时捕获的 GameData 实例（用于识别会话内跨档）。</summary>
        internal static GameData CapturedData { get; private set; }

        /// <summary>发射时捕获的 Player 实例。</summary>
        internal static Player CapturedPlayer { get; private set; }

        private static long _lastStaleLogTick = -100000L;

        internal static bool HasCapture
        {
            get { return CapturedData != null || CapturedPlayer != null; }
        }

        /// <summary>发射开始时捕获当前会话实例。</summary>
        internal static void Capture()
        {
            try
            {
                CapturedData = GameMain.data;
                CapturedPlayer = GameMain.mainPlayer;
                if (CapturedData != null && CapturedPlayer != null)
                {
                    Plugin.Log.LogInfo("[Slingshot] 跨档守卫已捕获会话：GameData=" + CapturedData.GetHashCode()
                        + " Player=" + CapturedPlayer.GetHashCode());
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 捕获会话实例失败（跨档守卫降级）：" + ex.Message);
            }
        }

        /// <summary>结束/中止时清空捕获（下一次发射重新捕获）。</summary>
        internal static void ClearCapture()
        {
            CapturedData = null;
            CapturedPlayer = null;
        }

        /// <summary>当前会话是否仍是捕获的那一个。</summary>
        internal static bool MatchesCurrent()
        {
            try
            {
                GameData data = GameMain.data;
                Player player = GameMain.mainPlayer;
                if (CapturedData == null && CapturedPlayer == null)
                {
                    return true; // 没有捕获（未发射过）→ 无需守卫
                }
                if (CapturedData != null && !ReferenceEquals(data, CapturedData))
                {
                    return false;
                }
                if (CapturedPlayer != null && !ReferenceEquals(player, CapturedPlayer))
                {
                    return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 每帧入口调用：若处于航行状态但当前 GameData/Player 已不是发射时捕获的实例，
        /// **静默清空本 MOD 状态**（不碰新玩家位置/速度、不弹窗），返回 true 表示已清理。
        /// </summary>
        internal static bool TryClearIfStale()
        {
            try
            {
                if (!SlingshotVoyage.Occupied || !HasCapture)
                {
                    return false;
                }
                if (MatchesCurrent())
                {
                    return false;
                }
                long tick = SlingshotBuildingCore.CurrentTick;
                if (tick - _lastStaleLogTick > SlingshotConsts.StatusLogIntervalTicks)
                {
                    _lastStaleLogTick = tick;
                    Plugin.Log.LogWarning("[Slingshot] 检测到会话已切换（读入其它存档/新游戏）："
                        + "静默清空引力弹弓航行状态。phase=" + SlingshotVoyage.Phase
                        + " 捕获Data=" + (CapturedData != null ? CapturedData.GetHashCode() : 0)
                        + " 当前Data=" + (GameMain.data != null ? GameMain.data.GetHashCode() : 0)
                        + "（不修改新玩家位置/速度）");
                }
                SlingshotVoyage.ClearStateSilentlyForSessionChange("会话已切换");
                ClearCapture();
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 跨档守卫异常（已隔离，尝试清理状态）：" + ex.Message);
                try
                {
                    SlingshotVoyage.ClearStateSilentlyForSessionChange("跨档守卫异常");
                    ClearCapture();
                }
                catch
                {
                }
                return true;
            }
        }

        // ------------------------------------------------------------------ 补丁：读档/新游戏清状态

        internal static void Attach(Harmony harmony)
        {
            try
            {
                // 本次读档会替换 GameMain.data；Prefix 里把本 MOD 静态状态彻底清干净
                // （不读写任何侧车文件——0.11.0 的侧车已整套回滚）。
                SlingshotPatches.Patch(harmony, typeof(GameSave), "LoadCurrentGame", new Type[] { typeof(string) },
                    new HarmonyMethod(typeof(SlingshotSessionGuard).GetMethod(
                        nameof(LoadCurrentGamePrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                    null, "SESSION GameSave.LoadCurrentGame.Prefix(清状态)");
                // 新游戏同样清状态
                SlingshotPatches.Patch(harmony, typeof(GameData), "NewGame", null,
                    null,
                    new HarmonyMethod(typeof(SlingshotSessionGuard).GetMethod(
                        nameof(NewGamePostfix), BindingFlags.Static | BindingFlags.NonPublic)),
                    "SESSION GameData.NewGame.Postfix(清状态)");
                Plugin.Log.LogInfo("[Slingshot] 已挂载跨档守卫补丁（LoadCurrentGame/NewGame 仅清状态，不读写侧车）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 挂载跨档守卫补丁失败（每帧守卫仍生效）：" + ex);
            }
        }

        private static void LoadCurrentGamePrefix(string saveName)
        {
            try
            {
                Plugin.Log.LogInfo("[Slingshot] 读档开始（" + (saveName ?? "?")
                    + "）：清空本 MOD 航行状态（自然继承语义，不修改原版玩家存档数据）");
                ClearForSessionChange();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 读档前清状态异常（已隔离）：" + ex.Message);
            }
        }

        private static void NewGamePostfix()
        {
            try
            {
                ClearForSessionChange();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Slingshot] 新游戏清状态异常（已隔离）：" + ex.Message);
            }
        }

        /// <summary>读档/新游戏统一清状态（会切换会话，故先清捕获再清静态状态）。</summary>
        internal static void ClearForSessionChange()
        {
            ClearCapture();
            SlingshotVoyage.PrepareForLoad();
        }
    }
}

