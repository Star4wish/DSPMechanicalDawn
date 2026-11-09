using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 元素熔炉特性入口（FeatureRegistry 反射调用 Install / OnLoadingFinished）。
    ///
    /// 路线（最省侵入，见 NOTES.md 的引擎取证）：
    /// 1. 只把 2713 的 prefabDesc.assemblerRecipeType 改成 (ERecipeType)20（以及 isAssembler=true、4× 速度）。
    ///    → PlanetFactory 建机器时会创建 AssemblerComponent（PrefabDesc.isAssembler 的唯一判据就是 assemblerRecipeType != None）。
    ///    → 原版 UIAssemblerWindow.OnSelectRecipeClick 用 `itemProto.prefabDesc.assemblerRecipeType` 调
    ///      UIRecipePicker.Popup(..., filter)，而 UIRecipePicker.RefreshIcons 里过滤是 `filter != ERecipeType.None && filter != proto.Type`
    ///      ⇒ 过滤器 20 时只显示 Type=20 的配方，普通电弧熔炉（filter=1）完全看不到它们。**无需 harmony 修改选择器逻辑**。
    /// 2. AssemblerComponent.SetRecipe 不校验配方类型，InternalUpdate 只按配方类型决定产物堆积上限
    ///    ⇒ Type=20 走 default 分支（19× 产物量），生产/投料/存档全部照常工作。
    /// 3. CommonAPI 的 AssemblerRecipeSystem 子模块**未加载**（Plugin.cs 的 CommonAPISubmoduleDependency 里没有它），
    ///    所以它的「拒绝未绑定 Type=20 配方」前缀与 UI transpiler 都不存在，不会与我们冲突。
    /// </summary>
    internal static class ElementFurnaceFeature
    {
        private const string Tag = "[元素熔炉]";

        private static bool _prefabConfigured;
        private static bool _warnedMissingItem;
        private static bool _warnedMissingPrefab;
        private static bool _inventoryVerified;
        private static bool _inventoryWarned;

        internal static void Install(Harmony harmony)
        {
            try
            {
                ElementFurnaceConfig.Init(Plugin.Instance != null ? Plugin.Instance.Config : null);
                if (!ElementFurnaceConfig.Enabled)
                {
                    Plugin.Log.LogInfo(Tag + " 已禁用（Features/EnableElementFurnace = false），本特性不生效。");
                    return;
                }

                Plugin.Log.LogInfo(string.Format(
                    "{0} 特性已挂载：2713 接受 Type={1} 专属配方；工作速度 {2}×（assemblerSpeed={3}）。补丁由 Plugin 的 PatchAll 统一挂上。",
                    Tag, ElementFurnaceConsts.CustomRecipeType, ElementFurnaceConfig.SpeedMultiplier,
                    ElementFurnaceConsts.SpeedUnit * ElementFurnaceConfig.SpeedMultiplier));

                if (harmony == null)
                {
                    Plugin.Log.LogWarning(Tag + " 收到空 Harmony 实例，补丁可能未挂载（不影响 prefab 改造）。");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " Install 失败（已隔离）：" + e);
            }
        }

        internal static void OnLoadingFinished()
        {
            try
            {
                if (!ElementFurnaceConfig.Enabled)
                {
                    return;
                }
                // PostLoad 末尾（CommonAPI ProtoRegistry.PostLoad → onLoadingFinished）触发时：
                // items 已 Preload（ItemProto.prefabDesc 已指向 ModelProto 708 的 PrefabDesc）、
                // PlanetFactory.PrefabDescByModelIndex 已由 InitPrefabDescArray 建立（引用数组，改字段立即可见）。
                EnsurePrefabConfigured("OnLoadingFinished");
                DumpConfiguration("OnLoadingFinished");
                VerifyRecipeInventoryOnce();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " OnLoadingFinished 失败（已隔离）：" + e);
            }
        }

        /// <summary>
        /// 幂等地把 2713 的 PrefabDesc 改造成「自定义配方类型 20 的装配器」。
        /// 可以从 OnLoadingFinished 调，也可以在 UI 补丁里作为兜底 lazy 调用（防止 prefab 尚未就绪或存档场景）。
        /// </summary>
        internal static bool EnsurePrefabConfigured(string reason)
        {
            if (!ElementFurnaceConfig.Enabled)
            {
                return false;
            }
            try
            {
                if (LDB.items == null)
                {
                    return false;
                }
                ItemProto item = LDB.items.Select(ElementFurnaceConsts.ItemId);
                if (item == null)
                {
                    if (!_warnedMissingItem)
                    {
                        _warnedMissingItem = true;
                        Plugin.Log.LogWarning(string.Format("{0} 还没找到物品 {1}（LDB 未就绪），稍后重试。来源：{2}",
                            Tag, ElementFurnaceConsts.ItemId, reason));
                    }
                    return false;
                }

                PrefabDesc desc = item.prefabDesc;
                if (desc == null)
                {
                    if (!_warnedMissingPrefab)
                    {
                        _warnedMissingPrefab = true;
                        Plugin.Log.LogWarning(string.Format("{0} 物品 {1} 的 prefabDesc 为空（模型 {2} 可能未加载），稍后重试。来源：{3}",
                            Tag, ElementFurnaceConsts.ItemId, item.ModelIndex, reason));
                    }
                    return false;
                }

                int desiredSpeed = ElementFurnaceConsts.SpeedUnit * ElementFurnaceConfig.SpeedMultiplier;
                bool changed = false;
                ApplyToDesc(desc, desiredSpeed, ref changed);

                // ItemProto.prefabDesc 与 ModelProto.prefabDesc 正常是同一引用；若因某种原因不是，同步一次。
                if (LDB.models != null)
                {
                    ModelProto model = LDB.models.Select(item.ModelIndex);
                    if (model != null && model.prefabDesc != null && !ReferenceEquals(model.prefabDesc, desc))
                    {
                        ApplyToDesc(model.prefabDesc, desiredSpeed, ref changed);
                    }
                }

                if (changed || !_prefabConfigured)
                {
                    _prefabConfigured = true;
                    Plugin.Log.LogInfo(string.Format(
                        "{0} 已配置 2713：assemblerRecipeType={1}（原版 ERecipeType 里没有 20，属自定义值）、isAssembler={2}、assemblerSpeed={3}（{4}×）。来源：{5}",
                        Tag, (byte)desc.assemblerRecipeType, desc.isAssembler, desc.assemblerSpeed,
                        desc.assemblerSpeed / (float)ElementFurnaceConsts.SpeedUnit, reason));
                }
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 配置 2713 prefabDesc 失败（已隔离）：" + e);
                return false;
            }
        }

        private static void ApplyToDesc(PrefabDesc desc, int desiredSpeed, ref bool changed)
        {
            if ((byte)desc.assemblerRecipeType != ElementFurnaceConsts.CustomRecipeType)
            {
                desc.assemblerRecipeType = (ERecipeType)ElementFurnaceConsts.CustomRecipeType;
                changed = true;
            }
            if (!desc.isAssembler)
            {
                desc.isAssembler = true;
                changed = true;
            }
            if (desc.assemblerSpeed != desiredSpeed)
            {
                desc.assemblerSpeed = desiredSpeed;
                changed = true;
            }
        }

        /// <summary>
        /// 打印当前 2713 的实际配置（Lead 实机验证时按关键字 grep 这一行即可）。
        /// </summary>
        internal static void DumpConfiguration(string reason)
        {
            try
            {
                if (Plugin.Log == null || LDB.items == null)
                {
                    return;
                }
                ItemProto item = LDB.items.Select(ElementFurnaceConsts.ItemId);
                PrefabDesc desc = item != null ? item.prefabDesc : null;
                if (desc == null)
                {
                    Plugin.Log.LogWarning(Tag + " 配置快照：物品/prefabDesc 不可用（" + reason + "）。");
                    return;
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 配置快照（{1}）：item={2} model={3} buildIndex={4} assemblerRecipeType={5} isAssembler={6} assemblerSpeed={7}",
                    Tag, reason, ElementFurnaceConsts.ItemId, item.ModelIndex, item.BuildIndex,
                    (byte)desc.assemblerRecipeType, desc.isAssembler, desc.assemblerSpeed));

                if (ElementFurnaceConfig.PlanetWideDiagnostics)
                {
                    Plugin.Log.LogInfo(Tag + " " + ElementFurnacePlanetWide.DescribeStatus());
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 配置快照失败（已隔离）：" + e);
            }
        }

        /// <summary>
        /// 核查 LDB 里 Type=20 的配方清单。注意：新增配方（46163/46164）由 LDBTool 的 PostAdd 在
        /// onLoadingFinished **之后**才注入，所以 OnLoadingFinished 时可能还没出现——此时只记一次提示，
        /// 之后由 UI 补丁 lazy 重试，直到 10 条专属配方全部就位才打「核查通过」。
        /// </summary>
        internal static void VerifyRecipeInventoryOnce()
        {
            if (_inventoryVerified || !ElementFurnaceConfig.Enabled)
            {
                return;
            }
            try
            {
                if (LDB.recipes == null || LDB.recipes.dataArray == null)
                {
                    return;
                }

                RecipeProto[] arr = LDB.recipes.dataArray;
                List<int> customIds = new List<int>();
                for (int i = 0; i < arr.Length; i++)
                {
                    RecipeProto proto = arr[i];
                    if (proto != null && (byte)proto.Type == ElementFurnaceConsts.CustomRecipeType)
                    {
                        customIds.Add(proto.ID);
                    }
                }

                List<int> missing = new List<int>();
                for (int i = 0; i < ElementFurnaceConsts.SpecExclusiveRecipeIds.Length; i++)
                {
                    int id = ElementFurnaceConsts.SpecExclusiveRecipeIds[i];
                    if (!customIds.Contains(id))
                    {
                        missing.Add(id);
                    }
                }

                if (missing.Count > 0)
                {
                    if (!_inventoryWarned && ElementFurnaceConfig.VerboseLog)
                    {
                        _inventoryWarned = true;
                        Plugin.Log.LogInfo(string.Format(
                            "{0} 专属配方尚未全部就位（LDB 里 Type=20 现有 {1} 条），缺：{2}。新增配方由 LDBTool PostAdd 注入，稍后自动重查。",
                            Tag, customIds.Count, Join(missing)));
                    }
                    return;
                }

                _inventoryVerified = true;
                Plugin.Log.LogInfo(string.Format(
                    "{0} 专属配方核查通过：LDB 中 Type={1} 配方共 {2} 条 [{3}]；2713 专属 14 条里属于 Type20 的 {4} 条全部就位。",
                    Tag, ElementFurnaceConsts.CustomRecipeType, customIds.Count,
                    Join(customIds), ElementFurnaceConsts.SpecExclusiveRecipeIds.Length));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 配方清单核查失败（已隔离）：" + e);
            }
        }

        /// <summary>配方被装到机器上时打印一行（用于验证「只在该机器出现」与「2.0s 生产」）。</summary>
        internal static void LogRecipeSelected(AssemblerComponent assembler, int recipeId)
        {
            try
            {
                if (!ElementFurnaceConfig.Enabled || !ElementFurnaceConfig.VerboseLog || recipeId <= 0)
                {
                    return;
                }
                RecipeProto proto = LDB.recipes != null ? LDB.recipes.Select(recipeId) : null;
                if (proto == null)
                {
                    return;
                }
                if ((byte)proto.Type != ElementFurnaceConsts.CustomRecipeType)
                {
                    return;
                }
                string itemName = proto.name ?? ("recipe " + recipeId);
                Plugin.Log.LogInfo(string.Format(
                    "{0} 机台 entity={1} 装上了专属配方 {2}「{3}」：Type={4} TimeSpend={5}（{6} tick = {7:0.###}s）输入×{8} 产出×{9}",
                    Tag, assembler.entityId, recipeId, itemName, (byte)proto.Type, proto.TimeSpend,
                    proto.TimeSpend, proto.TimeSpend / (double)ElementFurnaceConsts.TicksPerSecond,
                    CountOf(proto.ItemCounts), CountOf(proto.ResultCounts)));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 记录配方选择失败（已隔离）：" + e);
            }
        }

        private static int CountOf(int[] counts)
        {
            if (counts == null)
            {
                return 0;
            }
            int total = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                total += counts[i];
            }
            return total;
        }

        private static string Join(List<int> values)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(values[i]);
            }
            return sb.ToString();
        }
    }
}
