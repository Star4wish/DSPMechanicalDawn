using System;
using HarmonyLib;

namespace DSPMechDawn.Features.Slingshot
{
    /// <summary>
    /// 〔引力弹弓〕2715 特性入口。FeatureRegistry 会反射扫描 `DSPMechDawn.Features.*` 下的静态类：
    /// 有 `Install(Harmony)` 就在 PatchAll 之后调用它，有 `OnLoadingFinished()` 就在 LDB 收尾后调用。
    /// 因此新增本特性**不需要改 Plugin.cs**。
    ///
    /// 数据层（物品 2715 / 配方 8219 / 科技 1984 / 文案）由 Data/Generated* + Core/Injector 统一注册，
    /// 与本特性的开关无关（关闭行为时建筑原型仍然注册，旧档可读）。
    /// </summary>
    internal static class SlingshotFeature
    {
        /// <summary>是否已成功完成安装（配置 + 补丁 + 存档段）。</summary>
        internal static bool Installed { get; private set; }

        internal static void Install(Harmony harmony)
        {
            try
            {
                SlingshotConfig.Init(Plugin.Instance != null ? Plugin.Instance.Config : null);
                if (!SlingshotConfig.Enabled)
                {
                    Plugin.Log.LogInfo("[Slingshot] EnableSlingshot=false：2715 行为停用（建筑外观/数据仍注册，存档段不读写）");
                    return;
                }
                // 工厂私有段：目标行星落盘（Core/FactorySaveSection 统一容器，magic SLNG）
                SlingshotSaveState.Register();
                // 全部 Harmony 补丁（缺目标自动降级）
                SlingshotPatches.Attach(harmony);
                Installed = true;
                Plugin.Log.LogInfo("[Slingshot] 2715 引力弹弓特性已安装（等待 OnLoadingFinished 校验 LDB）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Slingshot] Install 异常（特性被隔离，不影响其它功能）: " + ex);
            }
        }

        /// <summary>LDB 收尾后校验数据层是否注册到位，并把共享模型的关键事实打进日志。</summary>
        internal static void OnLoadingFinished()
        {
            try
            {
                if (!SlingshotConfig.Enabled)
                {
                    return;
                }
                ItemProto item = LDB.items.Select(SlingshotConsts.ItemId);
                ItemProto source = LDB.items.Select(SlingshotConsts.SourceItemId);
                if (item == null)
                {
                    Plugin.Log.LogError("[Slingshot] LDB 里找不到物品 " + SlingshotConsts.ItemId + "，数据注入失败？");
                    return;
                }
                if (source == null)
                {
                    Plugin.Log.LogError("[Slingshot] LDB 里找不到源物品 " + SlingshotConsts.SourceItemId + "（2311 电磁轨道弹射器）");
                    return;
                }
                PrefabDesc desc = item.prefabDesc;
                bool descNone = desc == null || object.ReferenceEquals(desc, PrefabDesc.none);
                bool sharedDesc = !descNone && source.prefabDesc != null && object.ReferenceEquals(desc, source.prefabDesc);
                Plugin.Log.LogInfo(
                    "[Slingshot] PrefabDesc 核查 " + SlingshotConsts.ItemId + ": ModelIndex=" + item.ModelIndex
                    + "（期望共享模型 " + SlingshotConsts.ReuseModelId + "）"
                    + " prefabDesc=" + (descNone ? "none" : "ok")
                    + " 与2311同一实例=" + sharedDesc
                    + (descNone
                        ? string.Empty
                        : (" isEjector=" + desc.isEjector
                            + " ejectorBulletId=" + desc.ejectorBulletId
                            + " chargeFrame=" + desc.ejectorChargeFrame
                            + " coldFrame=" + desc.ejectorColdFrame
                            + " workEnergyPerTick=" + desc.workEnergyPerTick
                            + " idleEnergyPerTick=" + desc.idleEnergyPerTick)));
                if (item.ModelIndex != SlingshotConsts.ReuseModelId)
                {
                    Plugin.Log.LogError("[Slingshot] 2715 的 ModelIndex=" + item.ModelIndex
                        + "，不是期望的 " + SlingshotConsts.ReuseModelId + "（共享模型失败，需要检查 Injector.ReuseModelId 分支）");
                }
                if (!descNone && !desc.isEjector)
                {
                    // 共享模型本应带 isEjector；若为 false 则工厂不会创建 EjectorComponent，
                    // UI/发射都会不可用（属于硬故障，明确报错而不是静默）。
                    Plugin.Log.LogError("[Slingshot] 2715 的 prefabDesc.isEjector=false：工厂不会创建弹射器组件，UI/发射不可用！");
                }
                ModelProto model = LDB.models.Select(item.ModelIndex);
                Plugin.Log.LogInfo("[Slingshot] ModelProto 核查: modelIndex=" + item.ModelIndex
                    + " model=" + (model == null ? "null" : "ok")
                    + " HpMax=" + (model != null ? model.HpMax.ToString() : "-")
                    + "（共享模型，血量自动继承 2311）");
                // 科技/配方
                TechProto tech = LDB.techs.Select(SlingshotConsts.TechId);
                if (tech == null)
                {
                    Plugin.Log.LogError("[Slingshot] 找不到科技 " + SlingshotConsts.TechId);
                }
                else
                {
                    Plugin.Log.LogInfo("[Slingshot] 科技核查 " + SlingshotConsts.TechId + ": "
                        + tech.Name + " PreTechs=[" + Join(tech.PreTechs) + "]"
                        + " Unlock=[" + Join(tech.UnlockRecipes) + "]"
                        + " Items=[" + Join(tech.Items) + "] Points=[" + Join(tech.ItemPoints) + "]"
                        + " Hash=" + tech.HashNeeded);
                    if (tech.PreTechs == null || Array.IndexOf(tech.PreTechs, 2102) < 0)
                    {
                        Plugin.Log.LogWarning("[Slingshot] 科技 1984 的前置里没有 2102（机甲核心 Ⅱ）——"
                            + "能量门槛只能靠运行时 coreEnergyCap 校验兜底。");
                    }
                }
                RecipeProto recipe = LDB.recipes.Select(Injector.ResolveRecipeId(SlingshotConsts.RecipeId));
                if (recipe == null)
                {
                    Plugin.Log.LogError("[Slingshot] 找不到配方 " + SlingshotConsts.RecipeId);
                }
                else
                {
                    Plugin.Log.LogInfo("[Slingshot] 配方核查 " + SlingshotConsts.RecipeId + ": " + recipe.Name
                        + " 产物=" + (recipe.Results != null && recipe.Results.Length > 0 ? recipe.Results[0].ToString() : "-")
                        + " 工时=" + recipe.TimeSpend + "tick");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Slingshot] OnLoadingFinished 异常: " + ex);
            }
        }

        private static string Join(int[] array)
        {
            if (array == null || array.Length == 0)
            {
                return string.Empty;
            }
            string s = string.Empty;
            for (int i = 0; i < array.Length; i++)
            {
                if (i > 0)
                {
                    s += ",";
                }
                s += array[i].ToString();
            }
            return s;
        }
    }
}
