using System;
using HarmonyLib;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 元素熔炉的诊断 / 兜底补丁。
    ///
    /// 注意：这些补丁类由 Plugin.cs 的 `harmony.PatchAll(typeof(Plugin).Assembly)` 统一挂载，
    /// 不在这里重复 PatchAll（重复挂载会报重复补丁）。所有补丁体都被 try/catch 包住，
    /// 运行时异常只记日志，绝不影响游戏主循环。
    ///
    /// 本文件不属于「配方选择逻辑改造」：选择过滤完全由原版 UIRecipePicker 按 ERecipeType 等值完成
    /// （2713 的 prefabDesc.assemblerRecipeType = 20），所以这里只做三件事：
    /// 1) 兜底 ensure（OnLoadingFinished 万一在 prefab 就绪前触发，或读到旧存档）；
    /// 2) 诊断日志（选择器入口 / 装机配方），供 Lead 实机验证 grep；
    /// 3) 推迟的配方清单核查（新增配方由 LDBTool PostAdd 在 onLoadingFinished 之后注入）。
    /// </summary>
    internal static class ElementFurnacePatches
    {
        private static bool _loggedPickerOpen;
        private static bool _warnedException;

        private static void SafeLogError(string where, Exception e)
        {
            try
            {
                if (!_warnedException)
                {
                    _warnedException = true;
                    Plugin.Log.LogError("[元素熔炉] 补丁 " + where + " 异常（已隔离，后续同类不再刷屏）：" + e);
                }
                else
                {
                    Plugin.Log.LogDebug("[元素熔炉] 补丁 " + where + " 异常（已隔离）：" + e.Message);
                }
            }
            catch
            {
                // 日志本身失败也不能抛。
            }
        }

        /// <summary>
        /// 打开机器窗口 / 切换机台时兜底配置一次 prefab（幂等，成功一次后内部只做轻量比较）。
        /// 2713 若是加特性之前就建好的，它的 AssemblerComponent 不会被创建，需要在游戏里拆掉重建。
        /// </summary>
        [HarmonyPatch(typeof(UIAssemblerWindow), "OnAssemblerIdChange")]
        internal static class AssemblerIdChangePatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIAssemblerWindow __instance)
            {
                try
                {
                    if (!ElementFurnaceConfig.Enabled)
                    {
                        return;
                    }
                    ElementFurnaceFeature.EnsurePrefabConfigured("UIAssemblerWindow.OnAssemblerIdChange");
                    ElementFurnaceFeature.VerifyRecipeInventoryOnce();
                }
                catch (Exception e)
                {
                    SafeLogError("OnAssemblerIdChange", e);
                }
            }
        }

        /// <summary>
        /// 点击「选择配方」按钮：兜底 ensure + 一次性诊断。
        /// 原版此处会读 itemProto.prefabDesc.assemblerRecipeType 作为 UIRecipePicker 的过滤器，
        /// 所以必须保证 prefab 已配置成 20。
        /// </summary>
        [HarmonyPatch(typeof(UIAssemblerWindow), "OnSelectRecipeClick")]
        internal static class SelectRecipeClickPatch
        {
            [HarmonyPrefix]
            private static void Prefix(UIAssemblerWindow __instance)
            {
                try
                {
                    if (!ElementFurnaceConfig.Enabled)
                    {
                        return;
                    }
                    ElementFurnaceFeature.EnsurePrefabConfigured("UIAssemblerWindow.OnSelectRecipeClick");
                    ElementFurnaceFeature.VerifyRecipeInventoryOnce();
                }
                catch (Exception e)
                {
                    SafeLogError("OnSelectRecipeClick", e);
                }
            }
        }

        /// <summary>
        /// UIRecipePicker.Popup(Vector2, Action&lt;RecipeProto&gt;, ERecipeType)：过滤器 == 20 时打一行日志，
        /// 这是「2713 的选择器确实以 filter=20 打开」的可 grep 证据（普通熔炉是 filter=1，不会打印）。
        /// </summary>
        [HarmonyPatch(typeof(UIRecipePicker), "Popup",
            new Type[] { typeof(UnityEngine.Vector2), typeof(Action<RecipeProto>), typeof(ERecipeType) })]
        internal static class RecipePickerPopupPatch
        {
            [HarmonyPrefix]
            private static void Prefix(ERecipeType _filter)
            {
                try
                {
                    if (!ElementFurnaceConfig.Enabled || !ElementFurnaceConfig.VerboseLog)
                    {
                        return;
                    }
                    if ((byte)_filter != ElementFurnaceConsts.CustomRecipeType || _loggedPickerOpen)
                    {
                        return;
                    }
                    _loggedPickerOpen = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[元素熔炉] 2713 配方选择器以 filter={0} 打开（原版 UIRecipePicker 按 proto.Type 等值过滤 ⇒ 只显示 Type={0} 配方；普通机器 filter=1 看不到它们）。",
                        (byte)_filter));
                }
                catch (Exception e)
                {
                    SafeLogError("UIRecipePicker.Popup", e);
                }
            }
        }

        /// <summary>
        /// AssemblerComponent.SetRecipe：Type=20 配方装上机器时打日志（验证输入输出/时间）。
        /// 同时做一次延迟的配方清单核查。
        /// </summary>
        [HarmonyPatch(typeof(AssemblerComponent), "SetRecipe")]
        internal static class AssemblerSetRecipePatch
        {
            [HarmonyPostfix]
            private static void Postfix(ref AssemblerComponent __instance, int recpId)
            {
                try
                {
                    if (!ElementFurnaceConfig.Enabled)
                    {
                        return;
                    }
                    ElementFurnaceFeature.VerifyRecipeInventoryOnce();
                    ElementFurnaceFeature.LogRecipeSelected(__instance, recpId);
                }
                catch (Exception e)
                {
                    SafeLogError("AssemblerComponent.SetRecipe", e);
                }
            }
        }
    }
}
