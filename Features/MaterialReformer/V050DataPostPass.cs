using System;
using DSPMechDawn.Data;
using UnityEngine;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 〔0.5.0〕数据后置应用器（放在 Features/MaterialReformer 内是为了不修改 Core/Injector）：
    ///
    /// 1. `#12` 无限科技「物质重组速度」(`3994`，旧 ID `1982`) 的引擎侧字段：
    ///    - `MaxLevel=10000`（无限档）、`Level=1`、`LevelCoef1=14400000`、`LevelCoef2=0`、
    ///      `HashNeeded=0`（`GetHashNeeded(level)=HashNeeded+level*LevelCoef1`，从 1 级开始，
    ///      首级 14.4M、每级 +14.4M；Level 必须 ≥1，原版升级通知才会从 curLevel=1 正常触发）；
    ///    - `Published=true` / `IsHiddenTech=false` / `IsObsolete=false` / `IsLabTech=true`；
    ///      科技树按 `MaxLevel>0` 显示为可升级无限科技；
    ///    - 位置 `(13,-55)`（升级页 3993 右侧），`PreTechs` 留空、`PreTechsImplicit={1963,1508}`；
    ///    - 数据里的 `Items={6006 宇宙矩阵}`、`ItemPoints={2}` 由 Injector 注册时已写入。
    ///
    /// 2. `#5` 配方名称/描述：把 `RecipeTextOverrides.All` 里的名称/描述本地化 key 写进
    ///    `RecipeProto.Name/Description` 并 `RefreshTranslation()`。键本身由 Injector 从 `GeneratedText` 注册。
    ///
    /// 时机：`FeatureRegistry.OnLoadingFinished()` 在 `Injector.OnLoadingFinished()` 之后调用，
    /// 此时 LDB/TechProto/RecipeProto 与本地化都已就绪。
    /// </summary>
    internal static class V050DataPostPass
    {
        private const string Tag = "[0.5.0 数据后置]";

        internal static void OnLoadingFinished()
        {
            try
            {
                ApplyInfiniteTech();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 无限科技字段写入失败（已隔离）：" + ex);
            }
            try
            {
                ApplyRecipeTexts();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 配方名称/描述写入失败（已隔离）：" + ex);
            }
        }

        private static void ApplyInfiniteTech()
        {
            TechProto tech = LDB.techs.Select(MaterialReformerConsts.SpeedTechId);
            if (tech == null)
            {
                Plugin.Log.LogWarning(Tag + " 找不到科技 " + MaterialReformerConsts.SpeedTechId +
                    "（数据未注册？），物质重组速度科技不可用。");
                return;
            }
            tech.MaxLevel = MaterialReformerConsts.SpeedMaxLevel;
            tech.Level = 1;
            tech.LevelCoef1 = 14400000;
            tech.LevelCoef2 = 0;
            tech.HashNeeded = 0L;
            tech.Position = new Vector2(13f, -55f);
            tech.PreTechs = new int[0];
            tech.PreTechsImplicit = new int[] { 1963, 1508 };
            tech.Published = true;
            tech.IsHiddenTech = false;
            tech.IsObsolete = false;
            tech.IsLabTech = true;
            tech.RefreshTranslation();
            TechProto legacy = LDB.techs.Select(MaterialReformerConsts.LegacySpeedTechId);
            if (legacy != null)
            {
                legacy.Published = false;
                legacy.IsHiddenTech = true;
                legacy.IsObsolete = true;
                legacy.PreTechs = new int[0];
                legacy.PreTechsImplicit = new int[0];
                legacy.UnlockRecipes = new int[0];
            }
            Plugin.Log.LogInfo(string.Format(
                "{0} 无限科技「{1}」已配置：ID={2} Level={3} MaxLevel={4} LevelCoef1={5} HashNeeded={6} Position=({7},{8})（对标原版 3904 研究速度）；速度加成 = +(curLevel-{3})×{9:P0}",
                Tag, tech.name, tech.ID, tech.Level, tech.MaxLevel, tech.LevelCoef1, tech.HashNeeded,
                tech.Position.x, tech.Position.y, MaterialReformerConsts.SpeedPerTechLevel));
        }

        private static void ApplyRecipeTexts()
        {
            if (RecipeTextOverrides.All == null)
            {
                return;
            }
            int applied = 0;
            int renamed = 0;
            int described = 0;
            int missing = 0;
            for (int i = 0; i < RecipeTextOverrides.All.Length; i++)
            {
                RecipeTextDef def = RecipeTextOverrides.All[i];
                RecipeProto proto = LDB.recipes.Select(Injector.ResolveRecipeId(def.RecipeId));
                if (proto == null)
                {
                    missing++;
                    continue;
                }
                if (!string.IsNullOrEmpty(def.NameKey))
                {
                    proto.Name = def.NameKey;
                    renamed++;
                }
                if (!string.IsNullOrEmpty(def.DescKey))
                {
                    proto.Description = def.DescKey;
                    described++;
                }
                proto.RefreshTranslation();
                applied++;
            }
            Plugin.Log.LogInfo(string.Format(
                "{0} 配方文案已应用：{1} 条（改名 {2} / 描述 {3}；缺失配方 {4}）",
                Tag, applied, renamed, described, missing));
        }
    }
}
