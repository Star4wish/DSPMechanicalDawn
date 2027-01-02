using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.ProliferatorMk4
{
    /// <summary>
    /// 增产剂 Mk.IV（6211，能力 7，HP 100）特性入口。
    ///
    /// 做法：
    /// 1. 把 6211 追加到原版喷涂机 2313（模型 120）的 prefabDesc.incItemId（去重），使喷涂机可装载 Mk.IV。
    /// 2. 确保 ItemProto 6211 的 Ability=7、HpMax=100。
    /// 3. 检查模型 120 的 lodMaterials 着色器与颜色属性（仅记日志，用于确认 3D 罐体 state→颜色 的映射）；
    ///    罐体颜色由 state/LUT 驱动、无跨能力安全独立颜色属性，故本特性不改 3D 材质（避免破坏原版能力 1/2/4 颜色），
    ///    紫色标识由下面的 UI 补丁呈现。
    /// 4. `UISpraycoaterWindow.RefreshSpraycoaterWindow(SpraycoaterComponent spraycoater)` 后置：
    ///    当装载 6211 或能力 == 7 时，把罐体描边/数量/遮罩/三行说明文字染成紫色。
    ///
    /// 颜色口径（对齐原版 RefreshSpraycoaterWindow）：
    /// 原版对描边/数量/三行文字用 `color.a * 4f`（即全透明 alpha 0.25→1.0），对遮罩用 `color`（base alpha 0.25）。
    /// 故 PurpleBase(a=0.25) 用于遮罩，PurpleFull(a=1.0) 用于其余五处。
    /// </summary>
    internal static class ProliferatorMk4Feature
    {
        private const string Tag = "[ProliferatorMk4]";

        internal const int ItemId = 6211;
        internal const int TargetAbility = 7;
        internal const int TargetHpMax = 100;
        internal const int SpraycoaterItemId = 2313;
        internal const int SpraycoaterModelId = 120;

        private static readonly Color PurpleBase = new Color(0.76f, 0.32f, 1.0f, 0.25f);
        private static readonly Color PurpleFull = new Color(PurpleBase.r, PurpleBase.g, PurpleBase.b, Mathf.Clamp01(PurpleBase.a * 4f));

        private static bool _materialsInspected;

        internal static void Install(Harmony harmony)
        {
            // [HarmonyPatch] 类由 Plugin.cs 的 harmony.PatchAll 自动挂载，这里只记初始化。
            Plugin.Log.LogInfo(Tag + " 已初始化：增产剂 Mk.IV（物品 6211，能力 7，HP 100）将接入喷涂机 2313，UI 以紫色标识。");
        }

        internal static void OnLoadingFinished()
        {
            try
            {
                // 1) 确保 ItemProto 6211 的 Ability/HpMax。
                ItemProto item = LDB.items != null ? LDB.items.Select(ItemId) : null;
                if (item != null)
                {
                    if (item.Ability != TargetAbility)
                    {
                        item.Ability = TargetAbility;
                    }
                    if (item.HpMax != TargetHpMax)
                    {
                        item.HpMax = TargetHpMax;
                    }
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 物品 6211 已校准：Ability={1}、HpMax={2}。", Tag, item.Ability, item.HpMax));
                }
                else
                {
                    Plugin.Log.LogWarning(Tag + " 找不到物品 6211（LDB 未就绪或未注册），跳过校准。");
                }

                // 2) 把 6211 追加到 2313 喷涂机的 incItemId（跨所有 distinct PrefabDesc，去重）。
                ItemProto sprayItem = LDB.items != null ? LDB.items.Select(SpraycoaterItemId) : null;
                ModelProto sprayModel = LDB.models != null ? LDB.models.Select(SpraycoaterModelId) : null;
                PrefabDesc sprayItemDesc = sprayItem != null ? sprayItem.prefabDesc : null;
                PrefabDesc sprayModelDesc = sprayModel != null ? sprayModel.prefabDesc : null;
                PrefabDesc sprayIndexed = GetIndexedDesc(SpraycoaterModelId);

                int patched = 0;
                foreach (PrefabDesc d in DistinctPrefabs(sprayItemDesc, sprayModelDesc, sprayIndexed))
                {
                    int[] merged = AppendUnique(d.incItemId, ItemId);
                    if (!ReferenceEquals(merged, d.incItemId))
                    {
                        d.incItemId = merged;
                        patched++;
                    }
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 喷涂机 2313 的 incItemId 已包含 6211（本批去重后实际改写 {1} 份 PrefabDesc）。",
                    Tag, patched));

                // 3) 检查模型 120 的 3D 罐体材质映射（只记日志，不改材质）。
                InspectSpraycoaterMaterialsOnce(sprayModel);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " OnLoadingFinished 失败（已隔离）：" + e);
            }
        }

        /// <summary>
        /// 打印模型 120 的着色器名与颜色/LUT 相关属性（只记一次、简洁输出）。
        /// 结论（设计上）：3D 罐体颜色由 state（能力）经着色器/LUT 驱动，没有「跨能力安全、只属于能力 7」的独立
        /// 颜色属性可改，故本特性不改 3D 材质——避免破坏原版能力 1/2/4 的颜色；紫色仅由 UI 补丁呈现。
        /// </summary>
        private static void InspectSpraycoaterMaterialsOnce(ModelProto model)
        {
            if (_materialsInspected)
            {
                return;
            }
            _materialsInspected = true;
            try
            {
                PrefabDesc desc = model != null ? model.prefabDesc : null;
                if (desc == null || desc.lodMaterials == null || desc.lodMaterials.Length == 0)
                {
                    Plugin.Log.LogWarning(Tag + " 模型 120 无 lodMaterials，跳过材质检查。");
                    return;
                }
                HashSet<string> shaders = new HashSet<string>();
                List<string> props = new List<string>();
                string[] candidates = {
                    "_Color", "_TintColor", "_BaseColor", "_IncColor", "_LUT", "_LUTTex",
                    "_TankColor", "_LiquidColor", "_Color0", "_Color1", "_Color2", "_Color3", "_State", "_StateColor"
                };
                for (int i = 0; i < desc.lodMaterials.Length; i++)
                {
                    Material[] lod = desc.lodMaterials[i];
                    if (lod == null)
                    {
                        continue;
                    }
                    for (int j = 0; j < lod.Length; j++)
                    {
                        Material m = lod[j];
                        if (m == null)
                        {
                            continue;
                        }
                        if (m.shader != null)
                        {
                            shaders.Add(m.shader.name);
                        }
                        for (int k = 0; k < candidates.Length; k++)
                        {
                            if (m.HasProperty(candidates[k]) && !props.Contains(candidates[k]))
                            {
                                props.Add(candidates[k]);
                            }
                        }
                    }
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 喷涂机 2313（模型120）材质检查：shaders=[{1}]；命中属性=[{2}]。" +
                    "结论：3D 罐体颜色由 state/LUT 驱动、无跨能力安全独立颜色属性，故不改 3D 材质（紫色由 UI 呈现）。",
                    Tag, string.Join(", ", shaders), props.Count > 0 ? string.Join(", ", props) : "无"));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 检查喷涂机材质失败（已隔离）：" + e);
            }
        }

        private static int[] AppendUnique(int[] existing, int itemId)
        {
            if (existing != null)
            {
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] == itemId)
                    {
                        return existing;
                    }
                }
            }
            int[] result = existing != null ? new int[existing.Length + 1] : new int[1];
            if (existing != null)
            {
                Array.Copy(existing, result, existing.Length);
            }
            result[result.Length - 1] = itemId;
            return result;
        }

        private static PrefabDesc GetIndexedDesc(int modelIndex)
        {
            try
            {
                if (PlanetFactory.PrefabDescByModelIndex != null
                    && modelIndex > 0 && modelIndex < PlanetFactory.PrefabDescByModelIndex.Length)
                {
                    return PlanetFactory.PrefabDescByModelIndex[modelIndex];
                }
            }
            catch
            {
                // 护栏失败按 null。
            }
            return null;
        }

        private static List<PrefabDesc> DistinctPrefabs(params PrefabDesc[] descs)
        {
            HashSet<PrefabDesc> seen = new HashSet<PrefabDesc>();
            List<PrefabDesc> list = new List<PrefabDesc>();
            for (int i = 0; i < descs.Length; i++)
            {
                PrefabDesc d = descs[i];
                if (d != null && seen.Add(d))
                {
                    list.Add(d);
                }
            }
            return list;
        }

        /// <summary>是否为 Mk.IV 喷涂（装载 6211 或能力 == 7）。字段读移到这里，避免 Harmony003 对非 ref 结构体参数的误报。</summary>
        private static bool IsMk4Spraycoater(SpraycoaterComponent spraycoater)
        {
            return spraycoater.incItemId == ItemId || spraycoater.incAbility == TargetAbility;
        }

        /// <summary>
        /// `UISpraycoaterWindow.RefreshSpraycoaterWindow(SpraycoaterComponent spraycoater)` 后置。
        /// 方法签名已用 ilspycmd 核实：`private void RefreshSpraycoaterWindow(SpraycoaterComponent spraycoater)`，
        /// 参数 spraycoater 是结构体（按值）。当装载 6211 或能力 == 7 时，把 UI 染成紫色。
        /// </summary>
        [HarmonyPatch(typeof(UISpraycoaterWindow), "RefreshSpraycoaterWindow")]
        internal static class RefreshSpraycoaterWindowPatch
        {
            [HarmonyPostfix]
            private static void Postfix(UISpraycoaterWindow __instance, SpraycoaterComponent spraycoater)
            {
                try
                {
                    if (!IsMk4Spraycoater(spraycoater))
                    {
                        return;
                    }
                    __instance.tankFillOutlineImage.color = PurpleFull;
                    __instance.tankCountText.color = PurpleFull;
                    __instance.tankFillMaskImage.color = PurpleBase; // 原版遮罩用 base alpha（0.25），不是 *4f
                    __instance.incInfoText1.color = PurpleFull;
                    __instance.incInfoText2.color = PurpleFull;
                    __instance.incInfoText3.color = PurpleFull;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError("[ProliferatorMk4] RefreshSpraycoaterWindow 后置失败（已隔离）：" + e);
                }
            }
        }
    }
}
