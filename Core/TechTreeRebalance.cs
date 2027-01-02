using System;
using System.Collections.Generic;
using UnityEngine;

namespace DSPMechDawn
{
    /// <summary>
    /// WP2 科技树整体配平（全部 108 项原版第 0 页科技〔1415 移山填海工程已隐藏屏蔽〕+ 分子装配枢纽 1993 位置）。
    ///
    /// 本类只做两件事：
    ///   1. 对表 B 的 108 项原版科技写入精确 Position；
    ///   2. 对表 B 标 *CHANGED* 的 18 项同步覆盖 PreTechs / HashNeeded / Items / ItemPoints，
    ///      并调用 Preload2() / RefreshTranslation() 刷新科技自身缓存。
    ///
    /// 阶段垂直隔断：S1 X=5..25、S2 33..45、S3 53..65、S4 73..77、S5 85..97、
    /// S6 105..117、S7 125..129；隔断列 29/49/69/81/101/121 不放置科技。
    /// 1993 由 DSP-MolecularHub 注册，本类仅在它存在时把位置固定到 (125,-4)，不碰其研究字段。
    /// </summary>
    internal static class TechTreeRebalance
    {
        private const string Tag = "[科技配平]";
        private const int MolecularHubTechId = 1993;
        private const int InfoMatrixTechId = 1303;
        private const int BlueMatrixId = 6001;
        private const int RedMatrixId = 6002;
        private const int YellowMatrixId = 6003;
        private const int PurpleMatrixId = 6004;
        private const int GreenMatrixId = 6005;
        private const int WhiteMatrixId = 6006;
        private const int OrangeMatrixId = 6011;
        private const int DriveEngineLv1TechId = 2901;
        private const int BituminousCoalId = 1006; // 原版 1006「煤矿」，本 MOD 改名为「烟煤」
        private const int MagneticCoilId = 1202;
        private const int UnipolarMagnetId = 1016;

        private static readonly int[] HiddenObsoleteVanillaTechIds = new int[] { 1413, 1415 };

        private struct Row
        {
            public int Id;
            public float X;
            public float Y;
            public bool Changed;
            public long HashNeeded;
            public int[] Pre;
            public int[] Items;
            public int[] ItemPoints;
        }

        private static Row R(int id, float x, float y)
        {
            Row row = new Row();
            row.Id = id;
            row.X = x;
            row.Y = y;
            return row;
        }

        private static Row C(int id, float x, float y, long hashNeeded, int[] pre, int[] items, int[] itemPoints)
        {
            Row row = new Row();
            row.Id = id;
            row.X = x;
            row.Y = y;
            row.Changed = true;
            row.HashNeeded = hashNeeded;
            row.Pre = pre;
            row.Items = items;
            row.ItemPoints = itemPoints;
            return row;
        }

        private static readonly Row[] Rows = new Row[]
        {
            // S1 蓝糖区（含 T0 手搓）X = 5..25
            R(1, 5f, 1f),
            R(1001, 9f, 1f),
            R(1002, 13f, 1f),
            R(1101, 13f, -27f),
            R(1102, 17f, -27f),
            R(1105, 17f, -31f),
            R(1111, 21f, -31f),
            R(1120, 13f, -23f),
            R(1121, 21f, -23f),
            R(1131, 25f, -19f),
            R(1151, 21f, -11f),
            R(1201, 13f, -3f),
            R(1302, 21f, -7f),
            R(1311, 17f, -7f),
            R(1401, 13f, 5f),
            R(1402, 17f, 5f),
            R(1411, 17f, 13f),
            R(1412, 17f, -15f),
            R(1501, 21f, 1f),
            R(1601, 13f, 21f),
            R(1602, 17f, 21f),
            R(1701, 13f, -35f),
            R(1801, 13f, -47f),
            R(1802, 17f, 9f),
            R(1805, 13f, -43f),
            R(1806, 17f, -47f),
            R(1819, 21f, -59f),
            R(1826, 17f, -59f),

            // S2 红糖区 X = 33..45
            R(1103, 33f, -27f),
            R(1104, 37f, -27f),
            R(1112, 33f, -31f),
            R(1113, 37f, -31f),
            R(1122, 33f, -23f),
            R(1123, 37f, -23f),
            R(1124, 41f, -23f),
            R(1134, 33f, -15f),
            R(1152, 33f, -11f),
            R(1202, 33f, -3f),
            R(1403, 33f, 5f),
            C(1502, 37f, 1f, 36000L, new int[] { 1984 }, new int[] { 6001, 6002 }, new int[] { 20, 20 }),
            R(1503, 41f, 1f),
            R(1511, 37f, 9f),
            R(1513, 41f, 5f),
            R(1603, 33f, 21f),
            R(1604, 37f, 21f),
            R(1608, 33f, 17f),
            R(1702, 33f, -35f),
            R(1703, 37f, -35f),
            R(1711, 37f, -39f),
            R(1807, 33f, -47f),
            R(1808, 33f, -43f),
            R(1810, 33f, -51f),
            R(1812, 33f, -55f),
            R(1820, 33f, -59f),

            // S3 黄糖区 X = 53..65
            C(1114, 53f, -31f, 288000L, new int[] { 1113 }, new int[] { 6001, 6002, 6003 }, new int[] { 20, 20, 20 }),
            R(1132, 53f, -19f),
            R(1133, 57f, -15f),
            C(1414, 53f, 13f, 144000L, new int[] { 1411 }, new int[] { 6001, 6002, 6003 }, new int[] { 20, 20, 2 }),
            R(1416, 53f, -15f),
            C(1504, 53f, 1f, 108000L, new int[] { 1503 }, new int[] { 6001, 6002, 6003 }, new int[] { 20, 20, 20 }),
            R(1512, 57f, 9f),
            R(1521, 53f, 5f),
            R(1607, 53f, 17f),
            R(1712, 53f, -39f),
            C(1803, 53f, -27f, 72000L, new int[] { 1123 }, new int[] { 6001, 6002, 6003 }, new int[] { 20, 20, 20 }),
            C(1809, 53f, -47f, 180000L, new int[] { 1807 }, new int[] { 6001, 6002, 6003 }, new int[] { 12, 12, 12 }),
            R(1813, 53f, -55f),
            C(1814, 53f, -43f, 144000L, new int[] { 1807 }, new int[] { 6001, 6002, 6003 }, new int[] { 10, 10, 10 }),
            R(1821, 53f, -63f),

            // S4 橙糖区 X = 73..77
            C(1125, 73f, -23f, 240000L, new int[] { 1124, 1989 }, new int[] { 6001, 6002, 6003, 6011 }, new int[] { 12, 12, 12, 12 }),
            C(1126, 73f, -19f, 240000L, new int[] { 1132, 1989 }, new int[] { 6001, 6002, 6003, 6011 }, new int[] { 12, 12, 12, 12 }),
            C(1142, 73f, -31f, 240000L, new int[] { 1124, 1989 }, new int[] { 6001, 6002, 6003, 6011 }, new int[] { 12, 12, 12, 12 }),
            C(1143, 77f, -31f, 300000L, new int[] { 1142 }, new int[] { 6001, 6002, 6003, 6011 }, new int[] { 12, 12, 12, 12 }),
            C(1153, 73f, -11f, 360000L, new int[] { 1152, 1132, 1989 }, new int[] { 6001, 6002, 6003, 6011 }, new int[] { 8, 8, 8, 8 }),
            C(1312, 77f, -7f, 288000L, new int[] { 1302, 1133, 1930 }, new int[] { 6001, 6002, 6003, 6011 }, new int[] { 10, 10, 10, 10 }),
            C(1815, 73f, -43f, 240000L, new int[] { 1814, 1989 }, new int[] { 6001, 6002, 6003, 6011 }, new int[] { 12, 12, 12, 12 }),
            C(1824, 73f, -51f, 216000L, new int[] { 1810, 1989 }, new int[] { 6001, 6002, 6003, 6011 }, new int[] { 10, 10, 10, 10 }),

            // S5 紫糖区（含黑雾 3）X = 85..97
            R(1141, 85f, -23f),
            R(1203, 93f, -3f),
            R(1303, 89f, -19f),
            R(1305, 93f, -31f),
            R(1417, 89f, -23f),
            R(1522, 85f, 5f),
            C(1704, 85f, -35f, 360000L, new int[] { 1143, 1703 }, new int[] { 6001, 6002, 6003, 6011, 6004 }, new int[] { 12, 12, 12, 12, 12 }),
            C(1705, 93f, -35f, 576000L, new int[] { 1303, 1704, 1942 }, new int[] { 6001, 6002, 6003, 6011, 6004 }, new int[] { 10, 10, 10, 10, 10 }),
            R(1804, 85f, -27f),
            R(1811, 85f, -47f),
            R(1816, 85f, -43f),
            R(1822, 85f, -59f),
            R(1901, 85f, -7f),
            R(1902, 97f, -7f),
            R(1903, 93f, -23f),

            // S6 绿糖区（含黑雾 2）X = 105..117
            R(1144, 117f, -3f),
            R(1145, 113f, -3f),
            R(1304, 105f, -19f),
            R(1505, 105f, 1f),
            R(1506, 109f, 1f),
            R(1507, 113f, 1f),
            R(1509, 109f, -3f),
            R(1523, 105f, 5f),
            C(1605, 105f, 21f, 360000L, new int[] { 1979, 1414 }, new int[] { 6001, 6002, 6003, 6011, 6004, 6005 }, new int[] { 20, 20, 20, 20, 20, 20 }),
            C(1606, 109f, 13f, 432000L, new int[] { 1605, 1512 }, new int[] { 6001, 6002, 6003, 6011, 6004, 6005 }, new int[] { 10, 10, 10, 10, 10, 10 }),
            R(1817, 105f, -43f),
            R(1818, 117f, -47f),
            R(1823, 105f, -63f),
            R(1904, 117f, -7f),

            // S7 白糖与终局 X = 125..129
            R(1508, 125f, 1f),
        };

        /// <summary>
        /// 应用全部位置与 CHANGED 字段；可重复调用（幂等）。
        /// 调用方在其后统一执行 TechCacheSync.NormalizeAfterLoad() 重建 postTechArray / unlockRecipeArray。
        /// </summary>
        internal static void Apply()
        {
            if (LDB.techs == null || LDB.techs.dataArray == null)
            {
                return;
            }

            int positioned = 0;
            int changed = 0;
            int missing = 0;
            for (int i = 0; i < Rows.Length; i++)
            {
                Row row = Rows[i];
                TechProto tech = LDB.techs.Select(row.Id);
                if (tech == null)
                {
                    missing++;
                    Plugin.Log.LogWarning(string.Format("{0} 找不到原版科技 {1}，跳过其位置/字段覆盖。", Tag, row.Id));
                    continue;
                }

                tech.Position = new Vector2(row.X, row.Y);
                positioned++;

                if (!row.Changed)
                {
                    continue;
                }

                tech.PreTechs = Clone(row.Pre);
                tech.Items = Clone(row.Items);
                tech.ItemPoints = Clone(row.ItemPoints);
                tech.HashNeeded = row.HashNeeded;
                tech.Preload2();
                tech.RefreshTranslation();
                changed++;
            }

            // 1993 由 DSP-MolecularHub 注册：只在存在时固定位置，不触碰该科技的研究字段。
            TechProto hub = LDB.techs.Select(MolecularHubTechId);
            if (hub != null)
            {
                hub.Position = new Vector2(125f, -4f);
            }

            int driveAndWarpUpgraded;
            int warperUnbound;
            UpgradeDriveEngineAndWarperTechs(out driveAndWarpUpgraded, out warperUnbound);

            StripDriveEngineLv1CoalCost();

            ReplaceStarterTechCoilsWithUnipolarMagnets();

            RewireReplacedPreTechs();

            int hiddenObsolete;
            HideObsoleteVanillaTechs(out hiddenObsolete);

            int orangeAdded;
            int whiteSimplified;
            NormalizeMatrixRequirements(out orangeAdded, out whiteSimplified);

            Plugin.Log.LogInfo(string.Format(
                "{0} 已应用：原版科技定位 {1}/{2}，*CHANGED* 字段覆盖 {3} 项，缺失 {4} 项；屏蔽空壳原版科技 {5} 项；驱动引擎/翘曲升级引力矩阵 {6} 项（解绑原版翘曲配方 {7} 条）；补齐化工矩阵 {8} 项，宇宙矩阵精简为纯宇宙矩阵 {9} 项；1993 分子装配枢纽位置={10}。",
                Tag, positioned, Rows.Length, changed, missing, hiddenObsolete, driveAndWarpUpgraded, warperUnbound, orangeAdded, whiteSimplified, hub != null ? "(125,-4)" : "未安装"));
        }

        private static void HideObsoleteVanillaTechs(out int hiddenObsolete)
        {
            hiddenObsolete = 0;
            for (int i = 0; i < HiddenObsoleteVanillaTechIds.Length; i++)
            {
                int id = HiddenObsoleteVanillaTechIds[i];
                TechProto tech = LDB.techs.Select(id);
                if (tech == null)
                {
                    Plugin.Log.LogWarning(string.Format("{0} 找不到要屏蔽的空壳原版科技 {1}。", Tag, id));
                    continue;
                }
                tech.Published = false;
                tech.IsHiddenTech = true;
                tech.IsObsolete = true;
                tech.PreTechs = new int[0];
                tech.PreTechsImplicit = new int[0];
                TechCacheSync.SetUnlockRecipes(tech, new int[0]);
                tech.postTechArray = new TechProto[0];
                tech.Preload2();
                tech.RefreshTranslation();
                hiddenObsolete++;
            }
        }

        private static void UpgradeDriveEngineAndWarperTechs(out int upgraded, out int unbound)
        {
            upgraded = 0;
            unbound = 0;

            // 1. 解绑原版紫糖科技 1704/1705 上的翘曲器配方 78/79（保留引力透镜 101 与引力矩阵 102 避免绿糖死锁）
            unbound += RemoveRecipeFromTech(1704, 78);
            unbound += RemoveRecipeFromTech(1705, 79);

            // 将 78/79 的 preTech 指向新的绿糖科技 1995/1996
            if (LDB.recipes != null)
            {
                TechProto t1995 = LDB.techs.Select(1995);
                TechProto t1996 = LDB.techs.Select(1996);
                RecipeProto r78 = LDB.recipes.Select(78);
                if (r78 != null && t1995 != null)
                {
                    r78.preTech = t1995;
                }
                RecipeProto r79 = LDB.recipes.Select(79);
                if (r79 != null && t1996 != null)
                {
                    r79.preTech = t1996;
                }
            }

            // 2. 驱动引擎 Lv.2 及后续非白糖等级 + 翘曲器相关非白糖升级科技升级至 6 色绿糖（不重排升级页位置）
            int[] greenSet = new int[] { BlueMatrixId, RedMatrixId, YellowMatrixId, OrangeMatrixId, PurpleMatrixId, GreenMatrixId };
            TechProto[] all = LDB.techs.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                TechProto tech = all[i];
                if (tech == null || !tech.IsLabTech || !tech.Published || tech.IsObsolete || tech.ID == MolecularHubTechId
                    || tech.Items == null || tech.ItemPoints == null || tech.Items.Length == 0)
                {
                    continue;
                }

                int len = Math.Min(tech.Items.Length, tech.ItemPoints.Length);
                if (IndexOf(tech.Items, len, WhiteMatrixId) >= 0)
                {
                    continue;
                }

                bool isDriveEngineLv2Plus = tech.ID >= 2902 && tech.ID <= 2906;
                bool isWarperUpgrade = false;
                if (tech.ID >= 2000)
                {
                    if (tech.ID >= 3404 && tech.ID <= 3499)
                    {
                        isWarperUpgrade = true;
                    }
                    else if (tech.UnlockFunctions != null)
                    {
                        for (int f = 0; f < tech.UnlockFunctions.Length; f++)
                        {
                            int fn = tech.UnlockFunctions[f];
                            if (fn == 17 || fn == 27) // logisticShipWarpDrive / maxWarpSpeed
                            {
                                isWarperUpgrade = true;
                                break;
                            }
                        }
                    }
                }

                if (!isDriveEngineLv2Plus && !isWarperUpgrade)
                {
                    continue;
                }

                bool alreadySixGreen = len == 6;
                if (alreadySixGreen)
                {
                    for (int k = 0; k < 6; k++)
                    {
                        if (tech.Items[k] != greenSet[k])
                        {
                            alreadySixGreen = false;
                            break;
                        }
                    }
                }
                if (alreadySixGreen)
                {
                    continue;
                }

                int maxPts = 0;
                for (int k = 0; k < len; k++)
                {
                    if (tech.ItemPoints[k] > maxPts)
                    {
                        maxPts = tech.ItemPoints[k];
                    }
                }
                if (maxPts <= 0)
                {
                    maxPts = 10;
                }

                tech.Items = (int[])greenSet.Clone();
                tech.ItemPoints = new int[] { maxPts, maxPts, maxPts, maxPts, maxPts, maxPts };
                tech.Preload2();
                tech.RefreshTranslation();
                upgraded++;
            }
        }

        /// <summary>
        /// 科技 2901「驱动引擎」Lv.1 为原版手搓研究科技（IsLabTech=false）：
        ///   原版 Items={1006 烟煤, 1407 动力引擎}、ItemPoints={30, 10}、HashNeeded=18000，
        ///   按 game_all.cs TechComponent 口径 数量 = ceil(HashNeeded × ItemPoints / 3600) → 烟煤 150 + 动力引擎 50。
        /// 按要求删掉烟煤一项：仅移除 1006 及其 30 点，HashNeeded=18000 与动力引擎 10 点保持不动 → 只剩动力引擎 50。
        /// 幂等：Items 中已无 1006 时直接返回（已改过或原版数据不同，不重复处理）。
        /// </summary>
        /// <summary>
        /// 开局非研究站手搓科技（1001 电磁学、1002 电磁矩阵、1401 自动化冶金）消耗的磁线圈（1202）
        /// 统一替换为单极磁石（1016）。幂等：不含 1202 时跳过。
        /// </summary>
        private static void ReplaceStarterTechCoilsWithUnipolarMagnets()
        {
            List<int> updated = new List<int>();
            TechProto[] all = LDB.techs.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                TechProto tech = all[i];
                if (tech == null || tech.IsLabTech || !tech.Published || tech.IsObsolete || tech.Items == null || tech.Items.Length == 0)
                {
                    continue;
                }
                bool changed = false;
                for (int j = 0; j < tech.Items.Length; j++)
                {
                    if (tech.Items[j] == MagneticCoilId)
                    {
                        tech.Items[j] = UnipolarMagnetId;
                        changed = true;
                    }
                }
                if (changed)
                {
                    tech.Preload2();
                    tech.RefreshTranslation();
                    updated.Add(tech.ID);
                }
            }
            if (updated.Count > 0)
            {
                Plugin.Log.LogInfo(string.Format(
                    "{0} 开局手搓科技消耗已将磁线圈({1})替换为单极磁石({2})：[{3}]。",
                    Tag, MagneticCoilId, UnipolarMagnetId, string.Join(",", updated.ToArray())));
            }
        }

        /// <summary>
        /// 屏蔽原版空壳科技 1413（钛矿冶炼）前，将其下游隐式前置（1812 钛化弹箱、1814 高爆炮弹组）
        /// 改接至 1914（钛资源利用），并为 1414（高强度钛合金）补充 1914 作为隐式前置。
        /// </summary>
        private static void RewireReplacedPreTechs()
        {
            const int ObsoleteTitaniumTechId = 1413;
            const int ReplacementTitaniumTechId = 1914;
            int[] replaceImplicitIds = new int[] { 1812, 1814 };

            for (int i = 0; i < replaceImplicitIds.Length; i++)
            {
                TechProto tech = LDB.techs.Select(replaceImplicitIds[i]);
                if (tech == null || tech.PreTechsImplicit == null || tech.PreTechsImplicit.Length == 0)
                {
                    continue;
                }
                bool changed = false;
                List<int> next = new List<int>(tech.PreTechsImplicit.Length);
                for (int j = 0; j < tech.PreTechsImplicit.Length; j++)
                {
                    int pid = tech.PreTechsImplicit[j];
                    if (pid == ObsoleteTitaniumTechId)
                    {
                        pid = ReplacementTitaniumTechId;
                        changed = true;
                    }
                    if (!next.Contains(pid))
                    {
                        next.Add(pid);
                    }
                }
                if (changed)
                {
                    tech.PreTechsImplicit = next.ToArray();
                    tech.Preload2();
                    tech.RefreshTranslation();
                }
            }

            TechProto t1414 = LDB.techs.Select(1414);
            if (t1414 != null)
            {
                List<int> imp = new List<int>(t1414.PreTechsImplicit ?? new int[0]);
                bool changed = false;
                if (imp.Remove(ObsoleteTitaniumTechId))
                {
                    changed = true;
                }
                if (!imp.Contains(ReplacementTitaniumTechId))
                {
                    imp.Add(ReplacementTitaniumTechId);
                    changed = true;
                }
                if (changed)
                {
                    t1414.PreTechsImplicit = imp.ToArray();
                    t1414.Preload2();
                    t1414.RefreshTranslation();
                }
            }
        }

        private static void StripDriveEngineLv1CoalCost()
        {
            TechProto tech = LDB.techs.Select(DriveEngineLv1TechId);
            if (tech == null || tech.Items == null || tech.ItemPoints == null)
            {
                return;
            }

            int len = Math.Min(tech.Items.Length, tech.ItemPoints.Length);
            int coalIndex = IndexOf(tech.Items, len, BituminousCoalId);
            if (coalIndex < 0)
            {
                return;
            }

            if (len <= 1)
            {
                Plugin.Log.LogWarning(string.Format("{0} 科技 {1} 仅有烟煤一项研发材料，跳过移除以免科技无法研究。", Tag, DriveEngineLv1TechId));
                return;
            }

            int removedCoalCount = (int)(tech.GetHashNeeded(tech.Level) * tech.ItemPoints[coalIndex] / 3600);
            List<int> newItems = new List<int>(len - 1);
            List<int> newPoints = new List<int>(len - 1);
            for (int i = 0; i < len; i++)
            {
                if (i == coalIndex)
                {
                    continue;
                }
                newItems.Add(tech.Items[i]);
                newPoints.Add(tech.ItemPoints[i]);
            }

            tech.Items = newItems.ToArray();
            tech.ItemPoints = newPoints.ToArray();
            tech.Preload2();
            tech.RefreshTranslation();

            Plugin.Log.LogInfo(string.Format(
                "{0} 科技 {1}「驱动引擎」研发消耗已移除烟煤({2})×{3}，保留 Items=[{4}] ItemPoints=[{5}]，HashNeeded={6} 不变。",
                Tag, DriveEngineLv1TechId, BituminousCoalId, removedCoalCount,
                string.Join(",", tech.Items), string.Join(",", tech.ItemPoints), tech.HashNeeded));
        }

        private static int RemoveRecipeFromTech(int techId, int recipeId)
        {
            TechProto tech = LDB.techs.Select(techId);
            if (tech == null || tech.UnlockRecipes == null || tech.UnlockRecipes.Length == 0)
            {
                return 0;
            }
            List<int> kept = new List<int>(tech.UnlockRecipes.Length);
            bool removed = false;
            for (int i = 0; i < tech.UnlockRecipes.Length; i++)
            {
                if (tech.UnlockRecipes[i] == recipeId)
                {
                    removed = true;
                    continue;
                }
                kept.Add(tech.UnlockRecipes[i]);
            }
            if (!removed)
            {
                return 0;
            }
            TechCacheSync.SetUnlockRecipes(tech, kept.ToArray());
            tech.Preload2();
            tech.RefreshTranslation();
            return 1;
        }

        private static void NormalizeMatrixRequirements(out int orangeAdded, out int whiteSimplified)
        {
            orangeAdded = 0;
            whiteSimplified = 0;
            TechProto[] all = LDB.techs.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                TechProto tech = all[i];
                if (tech == null || !tech.IsLabTech || !tech.Published || tech.IsObsolete || tech.ID == MolecularHubTechId
                    || tech.Items == null || tech.ItemPoints == null || tech.Items.Length == 0)
                {
                    continue;
                }

                int len = Math.Min(tech.Items.Length, tech.ItemPoints.Length);

                // 规则 A：白糖科技仅保留白糖（6006）及任何非基础六色矩阵项
                if (IndexOf(tech.Items, len, WhiteMatrixId) >= 0)
                {
                    List<int> newItems = new List<int>(len);
                    List<int> newPoints = new List<int>(len);
                    bool changed = false;
                    for (int j = 0; j < len; j++)
                    {
                        int id = tech.Items[j];
                        if (id == BlueMatrixId || id == RedMatrixId || id == YellowMatrixId
                            || id == OrangeMatrixId || id == PurpleMatrixId || id == GreenMatrixId)
                        {
                            changed = true;
                            continue;
                        }
                        newItems.Add(id);
                        newPoints.Add(tech.ItemPoints[j]);
                    }
                    if (changed && newItems.Count > 0)
                    {
                        tech.Items = newItems.ToArray();
                        tech.ItemPoints = newPoints.ToArray();
                        tech.Preload2();
                        tech.RefreshTranslation();
                        whiteSimplified++;
                    }
                    continue;
                }

                // 规则 B：紫糖 / 绿糖科技（及 1303 信息矩阵）补齐橙糖（6011）
                int idxPurple = IndexOf(tech.Items, len, PurpleMatrixId);
                int idxGreen = IndexOf(tech.Items, len, GreenMatrixId);
                bool hasOrange = IndexOf(tech.Items, len, OrangeMatrixId) >= 0;
                if ((idxPurple >= 0 || idxGreen >= 0 || tech.ID == InfoMatrixTechId) && !hasOrange)
                {
                    int idxYellow = IndexOf(tech.Items, len, YellowMatrixId);
                    int orangePoints = idxPurple >= 0
                        ? tech.ItemPoints[idxPurple]
                        : (idxGreen >= 0
                            ? tech.ItemPoints[idxGreen]
                            : (idxYellow >= 0 ? tech.ItemPoints[idxYellow] : 10));

                    int insertIdx;
                    if (idxYellow >= 0)
                    {
                        insertIdx = idxYellow + 1;
                    }
                    else if (idxPurple >= 0 && idxGreen >= 0)
                    {
                        insertIdx = Math.Min(idxPurple, idxGreen);
                    }
                    else if (idxPurple >= 0)
                    {
                        insertIdx = idxPurple;
                    }
                    else if (idxGreen >= 0)
                    {
                        insertIdx = idxGreen;
                    }
                    else
                    {
                        insertIdx = len;
                    }

                    List<int> newItems = new List<int>(len + 1);
                    List<int> newPoints = new List<int>(len + 1);
                    for (int j = 0; j < len; j++)
                    {
                        if (j == insertIdx)
                        {
                            newItems.Add(OrangeMatrixId);
                            newPoints.Add(orangePoints);
                        }
                        newItems.Add(tech.Items[j]);
                        newPoints.Add(tech.ItemPoints[j]);
                    }
                    if (insertIdx >= len)
                    {
                        newItems.Add(OrangeMatrixId);
                        newPoints.Add(orangePoints);
                    }

                    tech.Items = newItems.ToArray();
                    tech.ItemPoints = newPoints.ToArray();
                    tech.Preload2();
                    tech.RefreshTranslation();
                    orangeAdded++;
                }
            }
        }

        private static int IndexOf(int[] arr, int len, int value)
        {
            for (int i = 0; i < len; i++)
            {
                if (arr[i] == value)
                {
                    return i;
                }
            }
            return -1;
        }

        private static int[] Clone(int[] source)
        {
            return source == null ? new int[0] : (int[])source.Clone();
        }
    }
}
