using System;
using HarmonyLib;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 〔0.8.5〕元素熔炉 14 条专属配方的开局面板解锁。
    ///
    /// 这些配方原本挂在隐藏科技 1976 下；用户要求「无需科技、开局即解锁」。
    /// 不改原版科技 ID（避免科技树/旧档依赖），而是在游戏加载后把 14 条配方直接加入
    /// GameHistoryData.recipeUnlocked；新档/旧档都在首次 LogicFrame 后生效。
    /// </summary>
    internal static class ElementFurnaceStartUnlock
    {
        private static bool _done;
        private static long _tick;

        [HarmonyPatch(typeof(GameLogic), "LogicFrame")]
        internal static class LogicFramePostfix
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                if (_done || (++_tick % 30L) != 0L)
                {
                    return;
                }
                TryUnlock();
            }
        }

        internal static void TryUnlock()
        {
            try
            {
                if (GameMain.history == null || GameMain.history.recipeUnlocked == null)
                {
                    return;
                }
                int added = 0;
                int[] ids = ElementFurnaceConsts.SpecExclusiveRecipeIds;
                for (int i = 0; i < ids.Length; i++)
                {
                    if (GameMain.history.recipeUnlocked.Add(Injector.ResolveRecipeId(ids[i])))
                    {
                        added++;
                    }
                }
                if (added > 0)
                {
                    Plugin.Log.LogInfo("[元素熔炉] 开局解锁专属配方 " + added + " 条（无需科技 1976）。");
                }
                _done = added == 0;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[元素熔炉] 开局配方解锁失败（已隔离）：" + ex.Message);
                _done = true;
            }
        }
    }
}
