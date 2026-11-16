using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 2705 物质重组炉的装配器窗口改造（不新增 UI prefab，复用原版装配器窗口的控件）。
    ///
    /// 原版行为：assembler.recipeId == 0 时 _OnUpdate 走"待机"分支 —— 显示配方组（可点"选择配方"，
    /// 对 2705 会弹出一个空的配方选择器），隐藏产物组。本补丁把它改成：
    /// 隐藏配方组、显示产物组（左侧=输入缓冲首项，右侧=输出缓冲首项），状态文本显示重组状态与核心余量。
    ///
    /// 规格 §21.8 明确"不做配方面板"，所以这里同时把 OnSelectRecipeClick 对 2705 直接拦掉。
    /// </summary>
    internal static class MaterialReformerUI
    {
        /// <summary>窗口每帧刷新后缀：2705 时改写状态文本 / 缓冲展示。</summary>
        [HarmonyPatch(typeof(UIAssemblerWindow), "_OnUpdate")]
        internal static class PatchAssemblerWindowUpdate
        {
            private static void Postfix(UIAssemblerWindow __instance)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null || __instance.factory == null || __instance.factorySystem == null)
                    {
                        return;
                    }
                    int assemblerId = __instance.assemblerId;
                    if (assemblerId <= 0 || assemblerId >= __instance.factorySystem.assemblerCursor)
                    {
                        return;
                    }
                    if (__instance.factorySystem.assemblerPool[assemblerId].id != assemblerId)
                    {
                        return;
                    }
                    int entityId = __instance.factorySystem.assemblerPool[assemblerId].entityId;
                    if (!MaterialReformerLogic.IsReformerEntity(__instance.factory, entityId))
                    {
                        return;
                    }
                    ReformerState state;
                    if (!MaterialReformerStateStore.TryGet(__instance.factorySystem, entityId, out state))
                    {
                        state = new ReformerState();
                    }
                    Apply(__instance, state);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(MaterialReformerConsts.LogTag + " 窗口刷新失败（已隔离）：" + e);
                }
            }

            private static void Apply(UIAssemblerWindow win, ReformerState state)
            {
                if (win.recipeGroup != null)
                {
                    win.recipeGroup.gameObject.SetActive(false);
                }
                if (win.produceGroup != null)
                {
                    win.produceGroup.gameObject.SetActive(true);
                }

                if (win.stateText != null)
                {
                    win.stateText.text = BuildStateText(state);
                    win.stateText.color = StatusColor(win, state.Status);
                }

                // 左=输入缓冲（按物品 ID 升序取第一项展示），右=输出缓冲。
                ShowBuffer(win.productButton0, win.productIcon0, win.productCountText0, state.Input, state.InputTotal);
                ShowBuffer(win.productButton1, win.productIcon1, win.productCountText1, state.Output, state.OutputTotal);

                // 设计 §8.4：无配方面板，但要给玩家一张「只读映射表」看清 A→B 规则。
                // 复用原版窗口里未被装配器使用的 transferTipText（不新增 prefab）。
                if (win.transferTipText != null)
                {
                    try
                    {
                        win.transferTipText.gameObject.SetActive(true);
                        win.transferTipText.text = MaterialReformerMapping.DescribeTable();
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogWarning(MaterialReformerConsts.LogTag + " 只读映射表写入失败（不影响功能）：" + e.Message);
                    }
                }
            }

            private static string BuildStateText(ReformerState state)
            {
                string core = state.CoreCount + "/" + MaterialReformerConfig.CoreCapacity;
                switch (state.Status)
                {
                    case ReformerStatus.Running:
                        return "运行中：映射 " + MaterialReformerMapping.PairCount + " 对｜核心 " + core + "｜" + LastPairText(state);
                    case ReformerStatus.NoCore:
                        return "等待黎明核心：每 " + MaterialReformerConfig.CorePerBatch + " 件转化消耗 1 个｜核心 " + core;
                    case ReformerStatus.NoSuccessor:
                        return "无可转化目标：该物品在物品表上已是最后一位｜核心 " + core;
                    case ReformerStatus.OutputFull:
                        return "输出缓冲已满（" + MaterialReformerConfig.OutputCapacity + " 件），等待下游取货｜核心 " + core;
                    case ReformerStatus.NoPower:
                        return "未供电：需要 " + (MaterialReformerConsts.WorkEnergyPerTick * 60 / 1000000) + " MW｜核心 " + core;
                    default:
                        return "待机：不设配方，按物品表顺序把物品推进一级｜核心 " + core + LastPairSuffix(state);
                }
            }

            private static string LastPairText(ReformerState state)
            {
                if (state.LastInputId <= 0)
                {
                    return "尚无转化记录";
                }
                return "最近 " + MaterialReformerMapping.Describe(state.LastInputId);
            }

            private static string LastPairSuffix(ReformerState state)
            {
                if (state.LastInputId <= 0)
                {
                    return string.Empty;
                }
                return "｜最近 " + MaterialReformerMapping.Describe(state.LastInputId);
            }

            private static Color StatusColor(UIAssemblerWindow win, ReformerStatus status)
            {
                switch (status)
                {
                    case ReformerStatus.Running:
                        return win.workNormalColor;
                    case ReformerStatus.NoPower:
                    case ReformerStatus.NoCore:
                    case ReformerStatus.OutputFull:
                    case ReformerStatus.NoSuccessor:
                        return win.workStoppedColor;
                    default:
                        return win.idleColor;
                }
            }

            private static void ShowBuffer(UIButton button, UnityEngine.UI.Image icon, UnityEngine.UI.Text countText,
                Dictionary<int, int> buffer, int total)
            {
                int firstId = 0;
                int firstCount = 0;
                if (buffer.Count > 0)
                {
                    foreach (KeyValuePair<int, int> kv in buffer)
                    {
                        if (kv.Value <= 0)
                        {
                            continue;
                        }
                        if (firstId == 0 || kv.Key < firstId)
                        {
                            firstId = kv.Key;
                            firstCount = kv.Value;
                        }
                    }
                }
                if (button != null)
                {
                    button.tips.itemId = firstId;
                    button.tips.itemInc = 0;
                    button.tips.itemCount = total;
                    button.tips.type = UIButton.ItemTipType.Item;
                }
                if (icon != null)
                {
                    ItemProto proto = firstId > 0 && LDB.items != null ? LDB.items.Select(firstId) : null;
                    icon.sprite = proto != null ? proto.iconSprite : null;
                }
                if (countText != null)
                {
                    countText.text = firstCount > 0 ? (firstCount.ToString() + " / " + total) : string.Empty;
                }
            }
        }

        /// <summary>规格 §21.8：2705 不做配方面板 —— 拦掉"选择配方"入口。</summary>
        [HarmonyPatch(typeof(UIAssemblerWindow), "OnSelectRecipeClick")]
        internal static class PatchOnSelectRecipeClick
        {
            private static bool Prefix(UIAssemblerWindow __instance)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null || __instance.factory == null || __instance.factorySystem == null)
                    {
                        return true;
                    }
                    int assemblerId = __instance.assemblerId;
                    if (assemblerId <= 0 || assemblerId >= __instance.factorySystem.assemblerCursor)
                    {
                        return true;
                    }
                    int entityId = __instance.factorySystem.assemblerPool[assemblerId].entityId;
                    if (!MaterialReformerLogic.IsReformerEntity(__instance.factory, entityId))
                    {
                        return true;
                    }
                    // 原版这里会弹 UIRecipePicker（对 2705 是空的）：直接吞掉。
                    return false;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(MaterialReformerConsts.LogTag + " 拦截配方选择失败（已隔离）：" + e);
                    return true;
                }
            }
        }
    }
}
