using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 矿脉诊断（DevConsole `veins`）：
    ///  * 落位：每组的产物 / 类型 / 细胞数 / 储量 / 中心经纬度 / 簇半径 / 离出生点距离（第 2 轮 #10 的取证口径）；
    ///  * 〔0.5.0 #3/#16〕每组补上 **产物物品名** 与 **矿簇显示名**（`VeinProto.name`），
    ///    并追加「矿脉名自检」全表（键 / 当前名 / 产物 / 映射目标），用于验证「产物=1002 单质铜」与「显示名=黄铜矿脉」；
    ///  * 可选取证开关（配置项，默认关，仅供无人值守截图）：
    ///      `[Dev] VeinDiagFrame=true` —— 把机甲送到目标矿簇旁，并打开 `UIVeinDetail` 的全部悬浮标签；
    ///      `[Dev] VeinDiagLanguageProbe=true` —— 输出时临时切到英文再切回中文，验证双语矿名。
    /// </summary>
    internal static class VeinDiag
    {
        // ---- 取证开关（WorldgenFeature.Install 里从 cfg 写入）----
        internal static bool FrameForShot;
        internal static bool LanguageProbe;
        internal static int FrameGroupIndex = -1;

        // ---- 取景时的「矿脉标签显示」临时开关（UIGame.dfVeinOn）----
        // UIGame._Update 每帧用 dfVeinOnFinal 决定是否保留 UIVeinDetail 的标签；
        // 只调 veinDetail._Open() 会在下一帧被关掉，所以取景期间必须临时打开 dfVeinOn，
        // 并在 ~30 秒后自动还原（不写玩家存档设置；有 UIGame._Update 后置兜底）。
        private static int _restoreAtSecond = -1;
        private static bool _dfVeinOnBefore;
        private static bool _restoreArmed;

        internal static void Configure(bool frameForShot, bool languageProbe, int frameGroupIndex)
        {
            FrameForShot = frameForShot;
            LanguageProbe = languageProbe;
            FrameGroupIndex = frameGroupIndex;
        }

        /// <summary>由 WorldgenFeature.Install 调用：挂 UIGame._Update 后置，用于把取景临时打开的矿脉标签自动还原。〔0.18.0〕只在开发命令通道开启时挂载，发布态不再每帧进这个后置。</summary>
        internal static void InstallPatches(HarmonyLib.Harmony harmony)
        {
            if (!DevConsole.Enabled)
            {
                return;
            }
            try
            {
                System.Reflection.MethodInfo update = HarmonyLib.AccessTools.Method(typeof(UIGame), "_Update", new Type[0]);
                if (update == null)
                {
                    Plugin.Log.LogWarning("[Worldgen][矿脉取景] 找不到 UIGame._Update，标签临时开关不会自动还原（重启游戏即恢复）。");
                    return;
                }
                harmony.Patch(update, postfix: new HarmonyLib.HarmonyMethod(
                    typeof(VeinDiag).GetMethod(nameof(UiGameUpdatePostfix), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)));
                Plugin.Log.LogInfo("[Worldgen][矿脉取景] 补丁已装：UIGame._Update Postfix（取景后自动还原 dfVeinOn）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Worldgen][矿脉取景] 安装 UIGame._Update 后置失败（标签开关可能不会自动还原）：" + ex.Message);
            }
        }

        private static void UiGameUpdatePostfix()
        {
            try
            {
                if (!_restoreArmed || _restoreAtSecond < 0)
                {
                    return;
                }
                if (UnityEngine.Time.realtimeSinceStartup < _restoreAtSecond)
                {
                    return;
                }
                _restoreArmed = false;
                _restoreAtSecond = -1;
                UIRoot root = UIRoot.instance;
                if (root != null && root.uiGame != null)
                {
                    root.uiGame.dfVeinOn = _dfVeinOnBefore;
                }
            }
            catch
            {
            }
        }

        /// <summary>DevConsole `veins`：当前所在星球的矿脉分组统计 + 矿脉名自检（+ 可选截图取景）。</summary>
        internal static void Dump(StringBuilder output)
        {
            if (output == null)
            {
                return;
            }
            PlanetData planet = GameMain.localPlanet;
            if (planet == null)
            {
                output.AppendLine("  当前没有所在星球（可能在主菜单）。");
                return;
            }
            PlanetFactory factory = planet.factory;
            if (factory == null || factory.veinPool == null)
            {
                output.AppendLine("  当前星球工厂未加载，没有矿脉数据（先用 loadplanet 或落地）。");
                return;
            }

            // 先确保 #16 的改名已应用（幂等；正常由 VeinProto.RefreshTranslation 后置完成）。
            VeinNaming.Apply();

            DumpGroups(planet, factory, output);
            VeinNaming.DumpNames(output);

            if (LanguageProbe)
            {
                DumpEnglishNames(output);
            }
            if (FrameForShot)
            {
                FrameAndOpenTips(planet, factory, output);
            }
        }

        private static void DumpGroups(PlanetData planet, PlanetFactory factory, StringBuilder output)
        {
            VeinData[] pool = factory.veinPool;
            int cursor = Math.Min(factory.veinCursor, pool.Length);
            Vector3 birthDir = planet.birthPoint.sqrMagnitude > 1e-6f ? planet.birthPoint.normalized : Vector3.up;
            float radius = planet.realRadius > 1f ? planet.realRadius : planet.radius;
            if (radius < 1f)
            {
                radius = 200f;
            }

            Dictionary<int, List<int>> cellsByGroup = new Dictionary<int, List<int>>();
            List<int> groupOrder = new List<int>();
            for (int i = 1; i < cursor; i++)
            {
                VeinData vein = pool[i];
                if (vein.id != i || vein.amount <= 0)
                {
                    continue;
                }
                List<int> list;
                if (!cellsByGroup.TryGetValue(vein.groupIndex, out list))
                {
                    list = new List<int>(8);
                    cellsByGroup[vein.groupIndex] = list;
                    groupOrder.Add(vein.groupIndex);
                }
                list.Add(i);
            }

            output.AppendLine(string.Format(
                "  [矿脉诊断] 星球 {0}(id={1}) theme={2} type={3} 半径={4:F1} 出生点纬度={5:F1}° 经度={6:F1}°",
                planet.displayName, planet.id, planet.theme, planet.type, radius,
                Lat(birthDir), Lon(birthDir)));
            bool rareFilterActive = WorldgenFeature.IsVeinFilterActiveForPlanet(planet);
            bool banActive = WorldgenFeature.IsBanTableActiveForPlanet(planet);
            string effectiveBansText;
            string filterStateText;
            if (!rareFilterActive)
            {
                effectiveBansText = "无（§1.2 删矿表未启用）";
                filterStateText = "未生效（旧档/未启用）";
            }
            else if (banActive)
            {
                effectiveBansText = RareVeinPolicy.DescribeEffectiveBans(planet);
                filterStateText = "稀有矿过滤+§1.2删矿表生效";
            }
            else
            {
                effectiveBansText = "无（§1.2 删矿表未启用：旧 MOD 存档标记不含删矿表位，v0.16 新增，旧档不追溯）";
                filterStateText = "稀有矿过滤生效；§1.2 删矿表未启用（旧档不追溯）";
            }
            output.AppendLine(string.Format(
                "  [禁产规则] 母星系={0} 生效禁产={1} 过滤={2}",
                RareVeinPolicy.IsInBirthStarSystem(planet) ? "是" : "否",
                effectiveBansText,
                filterStateText));
            output.AppendLine(string.Format("  矿组 {0} 组 / 细胞 {1} 个：", groupOrder.Count, cursor - 1));

            groupOrder.Sort();
            float maxClusterRadius = 0f;
            for (int g = 0; g < groupOrder.Count; g++)
            {
                int groupIndex = groupOrder[g];
                List<int> cells = cellsByGroup[groupIndex];
                Vector3 centerSum = Vector3.zero;
                long amount = 0L;
                int productId = 0;
                EVeinType type = EVeinType.None;
                for (int i = 0; i < cells.Count; i++)
                {
                    VeinData vein = pool[cells[i]];
                    centerSum += vein.pos.normalized;
                    amount += vein.amount;
                    productId = vein.productId;
                    type = vein.type;
                }
                Vector3 centerDir = centerSum.sqrMagnitude > 1e-6f ? centerSum.normalized : Vector3.up;
                float centerHeight = QueryHeight(planet, centerDir);
                Vector3 centerPos = centerDir * centerHeight;

                float maxCellDist = 0f;
                for (int i = 0; i < cells.Count; i++)
                {
                    float d = Vector3.Distance(pool[cells[i]].pos, centerPos);
                    if (d > maxCellDist)
                    {
                        maxCellDist = d;
                    }
                }
                if (maxCellDist > maxClusterRadius)
                {
                    maxClusterRadius = maxCellDist;
                }

                float birthAngle = AngularDistance(centerDir, birthDir);
                output.AppendLine(string.Format(
                    "    #{0} 产物={1}({2}) 类型={3}({4}) 细胞={5} 储量={6:N0} 中心=({7:F1}°,{8:F1}°) 簇半径={9:F1}m 离出生点={10:F1}m",
                    groupIndex, productId, ItemName(productId),
                    (int)type, VeinName(type),
                    cells.Count, amount,
                    Lat(centerDir), Lon(centerDir), maxCellDist, birthAngle * radius));
            }

            // 按产物汇总（#8 验证口径：出生星铜 = 2 组 × 110,000 = 220,000）
            SortedDictionary<int, long> amountByProduct = new SortedDictionary<int, long>();
            SortedDictionary<int, int> groupsByProduct = new SortedDictionary<int, int>();
            SortedDictionary<int, EVeinType> typeByProduct = new SortedDictionary<int, EVeinType>();
            for (int g = 0; g < groupOrder.Count; g++)
            {
                List<int> cells = cellsByGroup[groupOrder[g]];
                if (cells.Count == 0)
                {
                    continue;
                }
                int pid = pool[cells[0]].productId;
                EVeinType actualType = pool[cells[0]].type;
                long sum = 0L;
                for (int i = 0; i < cells.Count; i++)
                {
                    sum += pool[cells[i]].amount;
                }
                long prevAmount;
                amountByProduct.TryGetValue(pid, out prevAmount);
                amountByProduct[pid] = prevAmount + sum;
                int prevGroups;
                groupsByProduct.TryGetValue(pid, out prevGroups);
                groupsByProduct[pid] = prevGroups + 1;
                typeByProduct[pid] = actualType;
            }
            output.AppendLine("  按产物汇总：");
            foreach (KeyValuePair<int, long> kv in amountByProduct)
            {
                int groups;
                groupsByProduct.TryGetValue(kv.Key, out groups);
                output.AppendLine(string.Format(
                    "    产物={0}({1}) 总储量={2:N0} 组数={3} 类型={4}({5}) 单个矿簇名「{6}」",
                    kv.Key, ItemName(kv.Key), kv.Value, groups,
                    (int)typeByProduct[kv.Key], typeByProduct[kv.Key], VeinName(typeByProduct[kv.Key])));
            }

            // §1.2 删矿表自检：只有本档执行删矿表（新宇宙 / 带 banTable 位的 v0.16 存档）才判 PASS/FAIL；
            // 旧 MOD 档（只有 rareFilter）与原版旧档不追溯，不判 PASS/FAIL。
            if (!rareFilterActive)
            {
                output.AppendLine("  [禁产自检] 过滤未生效（旧档/未启用，§16.1 旧档不追溯）：不判 PASS/FAIL；§1.2 规则未执行。");
            }
            else if (!banActive)
            {
                output.AppendLine("  [禁产自检] §1.2 删矿表未启用（旧 MOD 存档标记不含删矿表位，v0.16 新增，旧档不追溯）：不判 PASS/FAIL；稀有矿过滤=生效。");
            }
            else
            {
                List<int> effectiveBans = RareVeinPolicy.EffectiveBanList(planet);
                if (effectiveBans.Count == 0)
                {
                    output.AppendLine("  [禁产自检] 生效禁产=无（非母星系且无行星 id 禁产规则，普通矿保持原版分布）");
                }
                else
                {
                    StringBuilder residual = new StringBuilder();
                    for (int b = 0; b < effectiveBans.Count; b++)
                    {
                        int banId = effectiveBans[b];
                        long banAmount;
                        if (!amountByProduct.TryGetValue(banId, out banAmount) || banAmount <= 0)
                        {
                            continue;
                        }
                        int banGroups;
                        groupsByProduct.TryGetValue(banId, out banGroups);
                        if (residual.Length > 0)
                        {
                            residual.Append(" | ");
                        }
                        residual.Append("产物").Append(banId).Append('(').Append(ItemName(banId)).Append(")=")
                            .Append(banAmount.ToString("N0")).Append("（").Append(banGroups).Append(" 组）");
                    }
                    output.AppendLine(string.Format(
                        "  [禁产自检] 生效禁产={0}：残留 {1}",
                        RareVeinPolicy.DescribeEffectiveBans(planet),
                        residual.Length == 0 ? "无（PASS）" : (residual.ToString() + "（FAIL）")));
                }
            }

            output.AppendLine(string.Format(
                "  汇总：最大簇半径 {0:F1} 米（原版一簇通常 2~8 米；>20 米说明仍在「散乱」随机撒点）。", maxClusterRadius));
            output.AppendLine("  提示：产物=1011/1014/1016 的组应在出生点附近（`离出生点` 应在 20~40 米量级）；" +
                              "出生星铜矿组应为 产物=1002(单质铜) 且 类型=15(单质铜脉)；其它星球铜矿为 产物=6180(黄铜矿) 且 类型=2(黄铜矿脉)。");
        }

        /// <summary>临时切到英文，打印英文矿名后再切回中文（#16 双语取证）。</summary>
        private static void DumpEnglishNames(StringBuilder output)
        {
            output.AppendLine("  [矿脉名自检·英文]");
            try
            {
                int zh = Localization.CurrentLanguageIndex;
                int en = FindLanguageIndex(Localization.LCID_ENUS);
                if (en < 0)
                {
                    output.AppendLine("    找不到 en-US 语言条目，跳过。");
                    return;
                }
                Localization.CurrentLanguageIndex = en;
                VeinNaming.Apply();
                VeinNaming.DumpNames(output);
                Localization.CurrentLanguageIndex = zh;
                VeinNaming.Apply();
                output.AppendLine("    已切回原语言。");
            }
            catch (Exception ex)
            {
                output.AppendLine("    英文探针失败：" + ex.Message);
            }
        }

        private static int FindLanguageIndex(int lcid)
        {
            try
            {
                int count = Localization.LanguageCount;
                for (int i = 0; i < count; i++)
                {
                    if (Localization.Languages[i] != null && Localization.Languages[i].lcId == lcid)
                    {
                        return i;
                    }
                }
            }
            catch
            {
            }
            return -1;
        }

        /// <summary>
        /// 无人值守截图取景：把机甲送到目标矿簇旁（默认取第一个 1002/Copper 组），
        /// 再打开 `UIVeinDetail`（它会为所有矿组创建世界锚定的悬浮标签）。
        /// </summary>
        private static void FrameAndOpenTips(PlanetData planet, PlanetFactory factory, StringBuilder output)
        {
            output.AppendLine("  [矿脉截图取景]");
            try
            {
                int groupIndex = FrameGroupIndex;
                if (groupIndex <= 0)
                {
                    groupIndex = PickShotGroup(planet, factory);
                }
                if (groupIndex <= 0)
                {
                    output.AppendLine("    没找到可用的矿组。");
                    return;
                }

                Vector3 dir = GroupCenterDir(factory, groupIndex);
                float height = QueryHeight(planet, dir);
                float radius = planet.realRadius > 1f ? planet.realRadius : 200f;
                float standAngle = 9f / radius;
                Vector3 standDir = TangentOffset(dir, standAngle);
                float standHeight = QueryHeight(planet, standDir);
                if (standHeight < 1f)
                {
                    standHeight = height;
                }
                Vector3 standPos = standDir * (standHeight + 2.0f);
                Vector3 target = dir * height;
                Vector3 forward = target - standPos;
                if (forward.sqrMagnitude < 1e-4f)
                {
                    forward = standDir;
                }
                Quaternion rot = Quaternion.LookRotation(forward.normalized, standDir);

                Player player = GameMain.mainPlayer;
                if (player != null)
                {
                    player.transform.localPosition = standPos;
                    player.transform.localRotation = rot;
                    player.transform.localScale = Vector3.one;
                    player.uPosition = planet.uPosition + (VectorLF3)(planet.runtimeRotation * standPos);
                    player.uRotation = planet.runtimeRotation * rot;
                    player.uVelocity = VectorLF3.zero;
                    try
                    {
                        player.controller.velocityOnLanding = Vector3.zero;
                    }
                    catch
                    {
                    }
                    player.planetId = planet.id;
                }

                int tips = OpenVeinTips(planet);
                output.AppendLine(string.Format(
                    "    已传送到矿组 #{0} 旁（矿簇中心 {1:F1}°,{2:F1}°，相距约 9 米）；悬浮标签 {3} 个。现在 `shot` 截图即可。",
                    groupIndex, Lat(dir), Lon(dir), tips));
            }
            catch (Exception ex)
            {
                output.AppendLine("    取景失败：" + ex.Message);
            }
        }

        /// <summary>优先选 1002（单质铜）矿组；其次 Copper 类型；最后任一非油矿组。</summary>
        private static int PickShotGroup(PlanetData planet, PlanetFactory factory)
        {
            int copperType = -1;
            int any = -1;
            int n = Math.Min(factory.veinCursor, factory.veinPool.Length);
            for (int i = 1; i < n; i++)
            {
                VeinData v = factory.veinPool[i];
                if (v.id != i || v.amount <= 0)
                {
                    continue;
                }
                if (v.productId == WorldgenRules.ItemNaturalCopper)
                {
                    return v.groupIndex;
                }
                if ((int)v.type == (int)EVeinType.Copper && copperType < 0)
                {
                    copperType = v.groupIndex;
                }
                if (v.type != EVeinType.Oil && any < 0)
                {
                    any = v.groupIndex;
                }
            }
            return copperType > 0 ? copperType : any;
        }

        private static Vector3 GroupCenterDir(PlanetFactory factory, int groupIndex)
        {
            Vector3 sum = Vector3.zero;
            int n = Math.Min(factory.veinCursor, factory.veinPool.Length);
            for (int i = 1; i < n; i++)
            {
                VeinData v = factory.veinPool[i];
                if (v.id == i && v.groupIndex == groupIndex && v.amount > 0)
                {
                    sum += v.pos.normalized;
                }
            }
            return sum.sqrMagnitude > 1e-6f ? sum.normalized : Vector3.up;
        }

        /// <summary>打开矿脉详情（UIVeinDetail）；它会在 SetInspectPlanet 里为所有矿组建悬浮标签。返回标签数。</summary>
        private static int OpenVeinTips(PlanetData planet)
        {
            try
            {
                if (UIRoot.instance == null || UIRoot.instance.uiGame == null)
                {
                    return 0;
                }
                UIVeinDetail detail = UIRoot.instance.uiGame.veinDetail;
                if (detail == null)
                {
                    return 0;
                }
                // 关键：UIGame._Update 每帧按 dfVeinOnFinal 决定是否保留标签；只 _Open() 会被下一帧关掉。
                if (!_restoreArmed)
                {
                    _dfVeinOnBefore = UIRoot.instance.uiGame.dfVeinOn;
                    _restoreAtSecond = (int)(UnityEngine.Time.realtimeSinceStartup + 30f);
                    _restoreArmed = true;
                }
                UIRoot.instance.uiGame.dfVeinOn = true;
                detail._Open();
                detail.SetInspectPlanet(planet);
                return detail.allTips == null ? 0 : detail.allTips.Count;
            }
            catch
            {
                return 0;
            }
        }

        private static Vector3 TangentOffset(Vector3 dir, float radians)
        {
            Vector3 axis = Vector3.Cross(dir, Vector3.up);
            if (axis.sqrMagnitude < 1e-4f)
            {
                axis = Vector3.Cross(dir, Vector3.right);
            }
            if (axis.sqrMagnitude < 1e-4f)
            {
                return dir;
            }
            return Quaternion.AngleAxis(radians * Mathf.Rad2Deg, axis.normalized) * dir;
        }

        private static string ItemName(int itemId)
        {
            try
            {
                ItemProto proto = LDB.items == null ? null : LDB.items.Select(itemId);
                return proto == null ? "?" : proto.name;
            }
            catch
            {
                return "?";
            }
        }

        /// <summary>按产物反查矿脉类型并取其显示名（0.8.0：1002 → 单质铜脉；6180 → 黄铜矿脉）。</summary>
        private static string ProductVeinName(int productId)
        {
            try
            {
                if (LDB.veins == null)
                {
                    return "?";
                }
                VeinProto byItem = LDB.veins.Select(LDB.veins.GetVeinTypeByItemId(productId) is EVeinType t && (int)t > 0 ? (int)t : -1);
                if (byItem != null)
                {
                    return byItem.name;
                }
                int[] products = PlanetModelingManager.veinProducts;
                if (products != null)
                {
                    for (int i = 1; i < products.Length; i++)
                    {
                        if (products[i] == productId)
                        {
                            VeinProto p = LDB.veins.Select(i);
                            if (p != null)
                            {
                                return p.name;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return "?";
        }

        private static string VeinName(EVeinType type)
        {
            try
            {
                VeinProto proto = LDB.veins == null ? null : LDB.veins.Select((int)type);
                return proto == null ? "?" : proto.name;
            }
            catch
            {
                return "?";
            }
        }

        private static float QueryHeight(PlanetData planet, Vector3 dir)
        {
            float height = planet.realRadius > 1f ? planet.realRadius : planet.radius;
            if (planet.data != null)
            {
                try
                {
                    float h = planet.data.QueryHeight(dir);
                    if (h > 1f)
                    {
                        height = h;
                    }
                }
                catch
                {
                }
            }
            return height;
        }

        private static float AngularDistance(Vector3 a, Vector3 b)
        {
            if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f)
            {
                return 0f;
            }
            return (a.normalized - b.normalized).magnitude;
        }

        private static float Lat(Vector3 pos)
        {
            if (pos.sqrMagnitude < 1e-8f)
            {
                return 0f;
            }
            return Mathf.Asin(Mathf.Clamp(pos.normalized.y, -1f, 1f)) * 57.29578f;
        }

        private static float Lon(Vector3 pos)
        {
            if (pos.sqrMagnitude < 1e-8f)
            {
                return 0f;
            }
            Vector3 dir = pos.normalized;
            return Mathf.Atan2(dir.x, dir.z) * 57.29578f;
        }
    }
}
