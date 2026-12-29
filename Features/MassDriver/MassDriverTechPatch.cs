using System;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 〔WP2〕科技树调整：
    ///   · 1979 质量驱动：前置行星物流系统 1604；研发材料 = 蓝/红/黄矩阵各 600（6001/6002/6003），
    ///     216K 哈希；S3 位置 (53,21)。
    ///   · 1605 星际物流系统：前置质量驱动 1979 + 高强度钛合金 1414；
    ///     研发材料 = 蓝/红/黄/橙/紫/绿矩阵各 2000（6001/6002/6003/6011/6004/6005），
    ///     360K 哈希；S6 位置 (105,21)。
    /// 数据层无法直接改原版科技 1605/1979，因此 LDB 就绪后在这里覆盖。
    ///
    /// 〔0.14.1〕修复「改了 Items/ItemPoints 但浮窗不更新」：
    ///   UITechTip / UITechNode 的消耗格读的是 TechProto.itemArray（ItemProto[]，由 Preload2 从 Items 构建的缓存），
    ///   科技树前置连线读 preTechArray / postTechArray，解锁需求读 unlockNeedItemArray。只改 Items/PreTechs 不会刷新这些缓存，
    ///   所以旧补丁下界面仍是旧的 3 种矩阵（且 1979 带 3 个空白占位）。这里改完字段后调用游戏自己的 Preload2() 重建全部缓存，
    ///   并 RefreshTranslation() 让新文案立即生效。
    /// 消耗换算：格内数量 = HashNeeded × ItemPoints[i] / 3600（TechProto.kPointPerItem=3600）。
    ///   1979：216000 × 10 / 3600 = 600；1605：360000 × 20 / 3600 = 2000。
    ///   Items 数组不再带尾部 0 占位——浮窗按 itemArray.Length 逐格显示，带 0 会画出白色空格。
    /// </summary>
    internal static class MassDriverTechPatch
    {
        internal static void OnLoadingFinished()
        {
            try
            {
                if (LDB.techs == null)
                {
                    return;
                }
                TechProto ils = LDB.techs.Select(1605);
                if (ils == null)
                {
                    Plugin.Log.LogWarning("[MassDriver] 找不到科技 1605 星际物流系统，研发消耗未覆盖。");
                }
                else
                {
                    ils.PreTechs = new int[] { 1979, 1414 };
                    ils.Items = new int[] { 6001, 6002, 6003, 6011, 6004, 6005 };
                    ils.ItemPoints = new int[] { 20, 20, 20, 20, 20, 20 };
                    ils.HashNeeded = 360000L;
                    ils.Position = new Vector2(105f, 21f);
                    // 〔0.14.1〕科技描述/完成文案改由本 MOD 的本地化键提供（GeneratedText 注册）。
                    ils.Desc = "MechDawn_Tech_1605_Desc";
                    ils.Conclusion = "MechDawn_Tech_1605_Conclusion";
                    // 重建 itemArray / preTechArray / postTechArray / unlockRecipeArray / unlockNeedItemArray。
                    ils.Preload2();
                    ils.RefreshTranslation();
                    Plugin.Log.LogInfo("[MassDriver] 科技 1605 星际物流系统：前置=1979/1414，消耗 蓝/红/黄/橙/紫/绿 各 2000，360K 哈希，位置=(105,21)。");
                }
                TechProto md = LDB.techs.Select(1979);
                if (md == null)
                {
                    Plugin.Log.LogWarning("[MassDriver] 找不到科技 1979 质量驱动，研发消耗未覆盖。");
                }
                else
                {
                    md.PreTechs = new int[] { 1604 };
                    md.Items = new int[] { 6001, 6002, 6003 };
                    md.ItemPoints = new int[] { 10, 10, 10 };
                    md.HashNeeded = 216000L;
                    md.Position = new Vector2(53f, 21f);
                    md.Preload2();
                    md.RefreshTranslation();
                    Plugin.Log.LogInfo("[MassDriver] 科技 1979 质量驱动：前置=1604，消耗 蓝/红/黄 各 600，216K 哈希，位置=(53,21)。");
                }
                // 全部科技字段调整后，统一由缓存同步重建 postTechArray / unlockRecipeArray。
                TechCacheSync.NormalizeAfterLoad();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 科技前置/消耗覆盖失败（已隔离）：" + ex.Message);
            }
        }
    }
}
