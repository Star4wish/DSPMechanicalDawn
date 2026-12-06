using System;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 〔0.8.5〕科技树调整：
    ///   · 1979 质量驱动：前置改为行星物流系统 1604；消耗 1200 蓝 + 1200 红 + 600 黄，216K 哈希（数据层已改）。
    ///   · 1605 星际物流系统：前置改为质量驱动 1979 + 高强度钛合金 1414；
    ///     消耗 2000 蓝/红/黄/紫/绿（6001–6005），360K 哈希。
    /// 数据层无法直接改原版科技 1605，因此 LDB 就绪后在这里覆盖。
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
                if (ils != null)
                {
                    ils.PreTechs = new int[] { 1979, 1414 };
                    ils.Items = new int[] { 6001, 6002, 6003, 6004, 6005, 0 };
                    ils.ItemPoints = new int[] { 2000, 2000, 2000, 2000, 2000, 0 };
                    ils.HashNeeded = 360000L;
                    Plugin.Log.LogInfo("[MassDriver] 科技 1605 星际物流系统：前置=1979/1414，消耗 5×2000，360K 哈希。");
                }
                TechProto md = LDB.techs.Select(1979);
                if (md != null)
                {
                    md.PreTechs = new int[] { 1604 };
                    md.Items = new int[] { 6001, 6002, 6003, 0, 0, 0 };
                    md.ItemPoints = new int[] { 1200, 1200, 600, 0, 0, 0 };
                    md.HashNeeded = 216000L;
                    Plugin.Log.LogInfo("[MassDriver] 科技 1979 质量驱动：前置=1604，消耗 1200/1200/600，216K 哈希。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 科技前置/消耗覆盖失败（已隔离）：" + ex.Message);
            }
        }
    }
}

