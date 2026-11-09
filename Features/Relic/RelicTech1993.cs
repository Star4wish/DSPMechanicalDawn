using System;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// 科技 1993（分子装配枢纽）的「消耗式解锁」改造（§22.4）。
    ///
    /// 设计契约是「拿到一台 6007 → 烧掉 → 解锁量产」，实现分两层：
    ///   ① 研究材料替换：<c>TechProto.PropertyOverrideItemArray</c> = { 6007 × 1 }，
    ///      由 <c>TechProto.GenPropertyOverrideItems</c> 的 Postfix 生成（POR 的写法）。
    ///   ② 真正扣物品的链路：把 1993 的 <c>Items/ItemPoints/HashNeeded/IsLabTech</c> 改成
    ///      「6007×1、100 点、36 hash、IsLabTech=false」，走**机甲手搓**（每件物品固定 3600 点）。
    ///
    /// 为什么必须做第 ② 层（实测反编译结论，详见 NOTES.md 第 3 节）：
    ///   · 0.10.35 里 PropertyOverrideItemArray **只**被 GameHistoryData.CheckPropertyAdequateForBuyout/
    ///     BuyoutTech 消费（科技「买断」），研究站根本不看它；
    ///   · 研究站 GameTickLabResearchMode 只认 <c>LabComponent.matrixIds</c>（6001–6006 写死），
    ///     `Items[i] - matrixIds[0]` 越界的物品会被**静默丢弃** → 6007 永远进不了研究材料槽；
    ///   · 而机甲手搓 Link（Player.ManageSupply / Player.GameTick）不检查 IsLabTech、
    ///     也不筛物品类型，建筑物品照样能扣。
    /// 所以「烧掉 1×6007」在 0.10.35 的可实现链路就是机甲手搓；PropertyOverrideItemArray
    /// 仍然按设计写上（买断面板会显示 6007×1，与契约一致），并在 NOTES 里记录这条偏差。
    /// </summary>
    internal static class RelicTech1993
    {
        internal const int TechId = 1993;

        /// <summary>手搓研究每件物品固定贡献的点数（原版硬编码，见 §19.5）。</summary>
        internal const int PointsPerItem = 3600;

        private static bool _mechaCostLogged;
        private static bool _propertyLogged;
        private static bool _missingItemWarned;

        /// <summary>本次进程是否真的改过 1993 的数据（供 OnLoadingFinished 核对日志用）。</summary>
        internal static bool MechaCostApplied;
        internal static bool PropertyOverrideApplied;

        /// <summary>
        /// 把 1993 改成「手搓消耗 1×6007」。
        /// 由 <c>TechProto.Preload</c> 的 Prefix 调用（此时 Preload2 还没重建 itemArray，改完自然生效），
        /// 也会在 OnLoadingFinished 兜底再调一次（幂等）。
        /// </summary>
        internal static void ApplyMechaCost(TechProto proto)
        {
            if (proto == null || proto.ID != TechId)
            {
                return;
            }
            if (!RelicFeature.Enable1993MechaCost || !RelicFeature.HubAllowed)
            {
                return;
            }

            try
            {
                ItemProto hub = LDB.items == null ? null : LDB.items.Select(RuinRegistry.ItemMolecularHub);
                if (hub == null)
                {
                    if (!_missingItemWarned)
                    {
                        _missingItemWarned = true;
                        Plugin.Log.LogWarning(
                            "[MolecularHub] 找不到物品 6007，1993 保持前置 MOD 原样（宇宙矩阵研究），未做消耗式改造。");
                    }
                    return;
                }

                int points = RelicFeature.Tech1993ItemPoints > 0 ? RelicFeature.Tech1993ItemPoints : 100;
                int hashNeeded = RelicFeature.Tech1993HashNeeded > 0 ? RelicFeature.Tech1993HashNeeded : 36;

                int[] items = new int[] { RuinRegistry.ItemMolecularHub };
                int[] itemPoints = new int[] { points };

                proto.Items = items;
                proto.ItemPoints = itemPoints;
                proto.HashNeeded = hashNeeded;
                // 设计口径：1993 不吃宇宙矩阵。IsLabTech=false 后研究站整条跳过（不显示、不扣矩阵、不卡进度）。
                proto.IsLabTech = false;

                // Preload2 会用 Items 重建 itemArray；兜底路径（OnLoadingFinished）已经错过 Preload2，这里手动补上。
                try
                {
                    if (proto.itemArray == null || proto.itemArray.Length != 1
                        || proto.itemArray[0] == null || proto.itemArray[0].ID != RuinRegistry.ItemMolecularHub)
                    {
                        proto.itemArray = new ItemProto[] { hub };
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[MolecularHub] 重建 1993 的 itemArray 失败（已隔离）：" + ex.Message);
                }

                MechaCostApplied = true;

                if (!_mechaCostLogged)
                {
                    _mechaCostLogged = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[MolecularHub] 1993 已改为消耗式解锁：材料=6007×1、ItemPoints={0}、HashNeeded={1}（{2} 点 = 1 件物品）、IsLabTech=false（走机甲手搓，不吃宇宙矩阵）。",
                        points, hashNeeded, (long)points * hashNeeded));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MolecularHub] 改造 1993 数据失败（已隔离）：" + ex);
            }
        }

        /// <summary>
        /// 生成「买断/研究面板」用的替代材料清单。由 <c>TechProto.GenPropertyOverrideItems</c> 的 Postfix 调用。
        /// 生成规则与 POR 一致：count = ceil(GetHashNeeded(Level) × ItemPoints ÷ 3600)，本项目配好时恰好 = 1。
        /// </summary>
        internal static void ApplyPropertyOverride(TechProto proto)
        {
            if (proto == null || proto.ID != TechId)
            {
                return;
            }
            if (!RelicFeature.Enable1993PropertyOverride || !RelicFeature.HubAllowed)
            {
                return;
            }

            try
            {
                // 尊重别的 MOD（例如 POR 的 Postfix 已经填好）—— 有内容就不覆盖。
                if (proto.PropertyOverrideItemArray != null && proto.PropertyOverrideItemArray.Length > 0)
                {
                    return;
                }

                ItemProto hub = LDB.items == null ? null : LDB.items.Select(RuinRegistry.ItemMolecularHub);
                if (hub == null)
                {
                    return;
                }

                int count = CalcPropertyCount(proto);
                proto.PropertyOverrideItemArray = new IDCNT[] { new IDCNT(RuinRegistry.ItemMolecularHub, count) };
                PropertyOverrideApplied = true;

                if (!_propertyLogged)
                {
                    _propertyLogged = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[MolecularHub] 1993 的 PropertyOverrideItemArray 已生成：6007×{0}（买断面板按此显示）。",
                        count));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MolecularHub] 生成 1993 的 PropertyOverrideItemArray 失败（已隔离）：" + ex);
            }
        }

        private static int CalcPropertyCount(TechProto proto)
        {
            int points = RelicFeature.Tech1993ItemPoints > 0 ? RelicFeature.Tech1993ItemPoints : 100;
            long hash = proto.GetHashNeeded(proto.Level);
            if (hash < 1L)
            {
                hash = RelicFeature.Tech1993HashNeeded > 0 ? RelicFeature.Tech1993HashNeeded : 36;
            }
            long total = hash * points;
            long count = (total + PointsPerItem - 1L) / PointsPerItem;
            if (count < 1L)
            {
                count = 1L;
            }
            if (count > int.MaxValue)
            {
                count = int.MaxValue;
            }
            return (int)count;
        }

        /// <summary>诊断：把 1993 当前的关键字段拼成一行日志。</summary>
        internal static string Describe(TechProto proto)
        {
            if (proto == null)
            {
                return "(1993 不存在)";
            }

            string items = proto.Items == null ? "null" : string.Join(",", Array.ConvertAll(proto.Items, x => x.ToString()));
            string points = proto.ItemPoints == null ? "null" : string.Join(",", Array.ConvertAll(proto.ItemPoints, x => x.ToString()));
            string overrideItems = proto.PropertyOverrideItemArray == null
                ? "null"
                : string.Format("[{0}]", string.Join(",", Array.ConvertAll(
                    proto.PropertyOverrideItemArray, x => x.id + "×" + x.count)));

            return string.Format(
                "Items={0} ItemPoints={1} HashNeeded={2} IsLabTech={3} Level={4} MaxLevel={5} PropertyOverrideItemArray={6}",
                items, points, proto.HashNeeded, proto.IsLabTech, proto.Level, proto.MaxLevel, overrideItems);
        }
    }
}
