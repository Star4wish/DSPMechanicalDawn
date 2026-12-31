using System;
using HarmonyLib;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 元素熔炉的补丁层：兜底 ensure + 选择器过滤器改写 + 缓冲放大 + 诊断日志。
    ///
    /// 注意：这些补丁类由 Plugin.cs 的 `harmony.PatchAll(typeof(Plugin).Assembly)` 统一挂载，
    /// 不在这里重复 PatchAll（重复挂载会报重复补丁）。所有补丁体都被 try/catch 包住，
    /// 运行时异常只记日志，绝不影响游戏主循环。
    ///
    /// v1.11-2713 新增/改动（2026-11-10）：
    /// 1) `UIRecipePicker.Popup(..., ERecipeType)` 前缀：2713（filter==20）时把过滤器**改写成 Smelt** 再交给原版
    ///    ⇒ 页①Smelt 层变成纯原版行为（遗迹开局能开工不再依赖私有字段反射，见 ElementFurnacePickerLayer）；
    /// 2) `AssemblerComponent.UpdateNeeds` 后置：把 2713 的输入需求放大到「每类 100」（§10.5）；
    /// 3) `AssemblerComponent.SetRecipe` 后置：把 Type=20 专属配方的 recipeType 改写成 Smelt（输出上限 ≈200，§10.5）。
    /// 2/3 都是 `Features/ElementFurnace` 内的可选配置项，默认开、可单独关。
    /// </summary>
    internal static class ElementFurnacePatches
    {
        private static bool _loggedPickerOpen;
        private static bool _loggedSmeltAccepted;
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
        /// 所以必须保证 prefab 已配置成 20（随后由 Popup 前缀改写成 Smelt 打开）。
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
        /// `UIRecipePicker.Popup(Vector2, Action&lt;RecipeProto&gt;, ERecipeType)` 前缀：
        /// - filter == 20（只有 2713 命中）→ 标记「这是元素熔炉的选择器」，并把过滤器改写成 Smelt；
        ///   第 1 页因此由原版按 `filter == proto.Type` 原生填充全部已解锁 Smelt 配方（§10.4 冶炼层），
        ///   页②的 14 条专属由统一的 `RecipePicker` 页签接管（0.5.0 起：2713 单页签「熔炼」= Type1+20，旧两页补位已停用）。
        /// - 其它 filter（普通电弧熔炉 = Smelt、装配器 = Assemble）→ 清状态，本层完全不介入。
        /// 这是「遗迹在宇宙矩阵之前能开工」的可 grep 证据行。
        /// </summary>
        [HarmonyPatch(typeof(UIRecipePicker), "Popup",
            new Type[] { typeof(UnityEngine.Vector2), typeof(Action<RecipeProto>), typeof(ERecipeType) })]
        internal static class RecipePickerPopupPatch
        {
            [HarmonyPrefix]
            private static void Prefix(ref ERecipeType _filter)
            {
                try
                {
                    if (!ElementFurnaceConfig.Enabled)
                    {
                        return;
                    }
                    byte originalFilter = (byte)_filter;
                    if (originalFilter != ElementFurnaceConsts.CustomRecipeType)
                    {
                        ElementFurnacePickerLayer.OnOtherPickerOpening();
                        return;
                    }

                    bool includeSmelt = ElementFurnaceConfig.ShowSmeltRecipes;
                    ElementFurnacePickerLayer.OnFurnacePickerOpening(includeSmelt);
                    // GridIndex 规范迁移：不再把 filter=20 改写成1。DSPCore 原生 UIRecipePicker 按实际 TabSlot 展示；
                    // ElementFurnaceFeature 在启动时注册 matcher 使机器类型20接受普通 Smelt(1)，并精确接受 Type20 专属。

                    if (!_loggedPickerOpen && ElementFurnaceConfig.VerboseLog)
                    {
                        _loggedPickerOpen = true;
                        Plugin.Log.LogInfo(string.Format(
                        "[元素熔炉] 2713 配方选择器打开：filter 保持 {0}；由 DSPCore 原生 TabSlot 选择器展示 = "
                            + "{1} + {2} 条 Type={3} 专属。",
                            originalFilter,
                            includeSmelt ? "普通 Smelt(1) + Type" + ElementFurnaceConsts.CustomRecipeType + " 专属"
                                : "仅 Type" + ElementFurnaceConsts.CustomRecipeType + " 专属（ShowSmeltRecipes=false）",
                            ElementFurnaceConsts.SpecExclusiveRecipeIds.Length,
                            ElementFurnaceConsts.CustomRecipeType));
                    }
                }
                catch (Exception e)
                {
                    SafeLogError("UIRecipePicker.Popup", e);
                }
            }
        }

        /// <summary>
        /// `AssemblerComponent.SetRecipe` 后置：Type=20 配方装上机器时打日志（验证输入输出/时间），
        /// 放大输出缓冲（§10.5 输出 200），并记录「Smelt 层在数据层本就放行」的证据（C 项）。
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

                    // 输出缓冲放大（§10.5：200）——只对 2713 的 Type=20 专属配方生效。
                    ElementFurnaceBuffers.ApplyOutputBuffer(ref __instance);

                    // C 项证据：Smelt 层配方在数据层不需要任何补丁——原版 SetRecipe 不校验配方类型，
                    // InsertInto 按物品 ID 匹配 requires，InternalUpdate 只按类型决定产物上限。
                    if (!_loggedSmeltAccepted && ElementFurnaceConfig.VerboseLog && recpId > 0
                        && ElementFurnaceBuffers.IsFurnaceAssembler(__instance))
                    {
                        RecipeProto proto = LDB.recipes != null ? LDB.recipes.Select(recpId) : null;
                        if (proto != null && (byte)proto.Type == ElementFurnaceConsts.SmeltRecipeType)
                        {
                            _loggedSmeltAccepted = true;
                            Plugin.Log.LogInfo(string.Format(
                                "[元素熔炉] Smelt 层放行验证：2713 entity={0} 装上了普通冶炼配方 {1}「{2}」" +
                                "（原版 SetRecipe/InsertInto/UpdateNeeds 均不校验配方类型 ⇒ 数据层可直接跑，" +
                                "不需要 UI 补丁；这才是遗迹在宇宙矩阵之前能开工的硬保证）。",
                                __instance.entityId, recpId, proto.name));
                        }
                    }
                }
                catch (Exception e)
                {
                    SafeLogError("AssemblerComponent.SetRecipe", e);
                }
            }
        }

        /// <summary>
        /// `AssemblerComponent.UpdateNeeds` 后置：2713 的输入缓冲放大到「每类 100」（设计 §10.5）。
        /// 只在 2713 上改 needs[]，其它装配器完全不受影响；每 tick 调用，实现保持零分配。
        /// </summary>
        [HarmonyPatch(typeof(AssemblerComponent), "UpdateNeeds")]
        internal static class AssemblerUpdateNeedsPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ref AssemblerComponent __instance)
            {
                try
                {
                    if (!ElementFurnaceConfig.Enabled)
                    {
                        return;
                    }
                    ElementFurnaceBuffers.ApplyInputBuffer(ref __instance);
                }
                catch (Exception e)
                {
                    SafeLogError("AssemblerComponent.UpdateNeeds", e);
                }
            }
        }

        /// <summary>
        /// `AssemblerComponent.SetPCState(PowerConsumerComponent[])` 前缀：把 2713 每实体 consumer 的
        /// workEnergyPerTick/idleEnergyPerTick 校准为方案 v3.0 §2.6 的 90000/4000（5.4 MW / 240 kW）。
        /// 新机器由 prefabDesc 继承正确值；旧存档里已建的 2713 仍保存旧 consumer 值，这里在每次
        /// `SetPCState`（其内部按 replicating 重算 requiredEnergy）之前按实体改回，保证电网结算、
        /// 鼠标悬停与 `power` 统计一致。只命中 2713 的速度（默认 40000），其它装配器不受影响。
        /// </summary>
        [HarmonyPatch(typeof(AssemblerComponent), "SetPCState", new Type[] { typeof(PowerConsumerComponent[]) })]
        internal static class AssemblerSetPCStatePatch
        {
            [HarmonyPrefix]
            private static void Prefix(ref AssemblerComponent __instance, PowerConsumerComponent[] pcPool)
            {
                try
                {
                    if (!ElementFurnaceConfig.Enabled)
                    {
                        return;
                    }
                    ElementFurnacePower.AlignConsumer(ref __instance, pcPool);
                }
                catch (Exception e)
                {
                    SafeLogError("AssemblerComponent.SetPCState", e);
                }
            }
        }

        /// <summary>
        /// `GameLogic.LogicFrame()` 后缀：每 64 tick（约 1 秒）低频兜底校准全部 2713 的 consumer 功耗字段。
        /// 原因：`AssemblerComponent.SetPCState` 带 `[MethodImpl(AggressiveInlining)]`，在 Mono JIT 下极小方法
        /// 可能被内联而绕过 Harmony 前缀。引擎的 SetPCState 只重写 `requiredEnergy`，不改 work/idle 字段，
        /// 所以每秒把 work/idle 写回 90000/4000 后，引擎后续每 tick 的结算与 UI 显示立即恢复正确；
        /// 该兜底按实体 protoId==2713 精确识别，覆盖无配方待机的旧 2713。与上面的前缀幂等、不冲突。
        /// </summary>
        [HarmonyPatch(typeof(GameLogic), "LogicFrame", new Type[0])]
        internal static class LogicFramePowerHealPatch
        {
            private static void Postfix()
            {
                try
                {
                    if (!ElementFurnaceConfig.Enabled)
                    {
                        return;
                    }
                    if ((GameMain.gameTick & 0x3F) != 0)
                    {
                        return;
                    }
                    ElementFurnacePower.AlignAllFurnaces();
                }
                catch (Exception e)
                {
                    SafeLogError("GameLogic.LogicFrame(2713功耗兜底)", e);
                }
            }
        }
    }
}
