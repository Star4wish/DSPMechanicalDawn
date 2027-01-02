using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>一条矿组（VeinGroup）的规划结果：细胞位置 + 储量，尚未写进 PlanetRawData。</summary>
    internal sealed class VeinGroupPlan
    {
        internal int GroupIndex;
        internal int ProductId;
        internal string Label;
        internal EVeinType Type;
        internal int ModelBase;
        internal int ModelCount;
        internal long Amount;

        /// <summary>矿组中心方向（单位向量，球面）。</summary>
        internal Vector3 CenterDir;

        /// <summary>本组细胞的世界坐标（已贴地）。</summary>
        internal readonly List<Vector3> Cells = new List<Vector3>(8);

        /// <summary>细胞到矿组中心的最大距离（米），用于日志证明「聚簇」而非「散乱」。</summary>
        internal float MaxCellDist;
    }

    /// <summary>
    /// 矿脉落位：完全复刻原版 <c>PlanetAlgorithm.GenerateVeins</c> 的「聚簇」写法
    /// （反编译证据见 Features/Worldgen/_scratch/GameFull.cs:544852-545256）。
    ///
    /// 原版做法（同构，本类逐条照抄常量与公式）：
    ///   ① 先给「矿组中心」取一个单位方向（`veinVectors[i]`），组中心之间保持最小间距
    ///      `num*num*196`（`num = 2.1 / planet.radius`，即约 14×2.1 米的球面距离）；
    ///   ② 在组中心的切平面上用二维「随机游走 + 最小间距」长出一簇局部坐标 `tmp_vecs`：
    ///      · 从 (0,0) 起，每次从「半径 ≤ 6」的已有点出发，朝随机方向走 1 步（朝父点回拉 0.2）；
    ///      · 新点与簇内任一已有点距离² < 0.85 则丢弃（保证矿柱不互相重叠）；
    ///   ③ 局部坐标 (x,y) 映射回球面：`dir = (center + (x*right + y*forward) * num).normalized`，
    ///      再 `QueryHeight` 贴地、水下丢弃。
    /// 结果：一组 6~25 个细胞聚成半径约 2~6 米的小矿簇 —— 这就是玩家说的「原版聚簇」。
    ///
    /// 旧实现（v0.3.4 及更早）的两个问题（用户第 2 轮反馈第 10 项「地中海矿脉散乱」）：
    ///   · 远处矿种 `FarSpread = 0` → 每个细胞都是**全星球随机方向**，8 个细胞散落在整颗星球上；
    ///   · 近处矿种 `NearLandingSpread = 0.10` → 每个细胞在锚点 ±0.1 弧度（≈±20 米）随机撒，也远大于原版簇半径。
    /// 本类把两者统一改成「先定矿组中心、再长簇」。
    ///
    /// 另外按用户要求把「同一矿种的多个矿组」摆在同一片区域（同一 field 内偏移约 9 米），
    /// 并把 1011 陨铁 / 1014 光栅石 / 1016 单极磁石 三个蓝糖阶段矿种固定在出生点周围（见 NearFieldRadius）。
    /// </summary>
    internal static class VeinClusterPlanner
    {
        // ---------------- 原版常量（GameFull.cs 行号对应 PlanetAlgorithm.GenerateVeins）----------------

        /// <summary>原版矿脉网格步长（世界单位/米）：`num = 2.1f / planet.radius`（:544869）。</summary>
        internal const float CellSpacingUnits = 2.1f;

        /// <summary>组中心最小间距因子：`num*num*196` → 14×步长（:545108/545111）。</summary>
        private const float GroupMinSepFactor = 14f;

        /// <summary>簇内节点继续生长的最大半径（:545174 的 36f 开方）。</summary>
        private const float BlobNodeMaxRadius = 6f;

        /// <summary>簇内新点与已有点的最小间距²（:545186 的 0.85f）。</summary>
        private const float BlobMinGapSqr = 0.85f;

        /// <summary>新方向朝父节点回拉的系数（:545180 的 0.2f）。</summary>
        private const float BlobAttraction = 0.2f;

        // ---------------- 本 MOD 落位口径 ----------------

        /// <summary>
        /// 近出生点矿场离出生点的角距：原版 birthResourcePoint0/1 就是 0.1 弧度（≈20 米），
        /// 这里取 0.125 弧度（≈25 米）——四片矿场按 90° 均布时相邻两片约 37 米，正好不重叠
        /// （单簇半径实测 ≈6.6 米 + 组偏移 10 米 ≈ 17 米）。
        /// </summary>
        private const float NearFieldRadius = 0.125f;

        /// <summary>同一矿场里第 2/3 组的切向偏移（弧度，≈10 米）——「一片区域内多个同类型矿组」。</summary>
        private const float GroupSpreadInField = 0.05f;

        // Issue #3：原油不再用 OilGroupSpreadInField（0.07 弧度≈14 米）把 3 口井挤在同一个 fieldDir 周围，
        // 改为 BuildOilField 的「每口井独立落点 + 干地净空」口径。

        /// <summary>独立油井之间的最小角距（弧度，≈36 米）——3 座原油萃取器在百米圈内拉开距离避免碰撞。</summary>
        private const float OilWellMinSep = 0.18f;

        /// <summary>独立油井之间的放宽最小角距（弧度，≈28 米）——水域多的种子兜底。</summary>
        private const float OilWellMinSepRelaxed = 0.14f;

        /// <summary>油井离出生点的最小角距（弧度，≈36 米，位于 4 片起始矿场外缘之外）。</summary>
        private const float OilBirthMinSep = 0.18f;

        /// <summary>地中海油井最大分布半径（米）：全部落在出生点周围 100 m 半径内。</summary>
        private const float OilBirthMaxRadiusMeters = 100f;

        /// <summary>油井中心周围要求的干地净空半径（弧度，≈9 米）——整圈采样点都要高于海平面。</summary>
        private const float OilClearanceRadius = 0.045f;

        /// <summary>远处矿场之间、以及远处矿场与出生点之间的最小间距（弧度，≈110 米）。</summary>
        private const float FarFieldMinSep = 0.55f;

        /// <summary>矿组中心重试次数（落水时绕中心另找）。</summary>
        private const int GroupCenterAttempts = 8;

        /// <summary>不同矿种细胞之间的最小球面距离（米）：大于普通采矿机覆盖半径 2×，避免跨矿种重叠导致无法采集。</summary>
        private const float CrossTypeCellMinDist = 14f;

        /// <summary>矿场中心初筛时的额外角距余量（弧度），补偿 GroupSpreadInField 偏移。</summary>
        private const float CrossTypeFieldMinSepMargin = 0.04f;

        // ================= 对外入口 =================

        /// <summary>
        /// 规划整张矿表的落位（不写 raw）。返回按 groupIndex 递增的矿组列表。
        /// <paramref name="startGroup"/> = 起始组号（Replace 模式 0，AddOnly 模式 = 原版最大组号）。
        /// </summary>
        internal static List<VeinGroupPlan> Plan(PlanetData planet, PlanetRawData raw, VeinRule[] table,
            System.Random rng, int startGroup, bool replaceMode, StringBuilder detail)
        {
            List<VeinGroupPlan> plans = new List<VeinGroupPlan>(table.Length * 2);
            if (planet == null || raw == null || table == null || table.Length == 0)
            {
                return plans;
            }

            float step = GetGridStep(planet);
            Vector3 birthDir = BirthDir(planet);
            // 原版 GenBirthPoints 写下的两个「陆地校验过的矿点方向」（:206677-206737），作为近出生点矿场的主方位基准与兜底。
            Vector3 nearA = planet.birthResourcePoint0;
            Vector3 nearB = planet.birthResourcePoint1;

            // AddOnly 模式下原版矿脉还在，落位要避开它们的矿组中心与细胞位置；Replace 模式下它们会被整批丢弃。
            List<Vector3> occupied = replaceMode
                ? new List<Vector3>(0)
                : CollectExistingGroupDirs(raw);
            List<Vector3> occupiedCells = replaceMode
                ? new List<Vector3>(128)
                : CollectExistingCellPositions(raw);

            List<Vector3> fieldDirs = new List<Vector3>(table.Length);
            int nearCount = 0;
            int nearK = 0;
            for (int i = 0; i < table.Length; i++)
            {
                if (table[i].NearLanding)
                {
                    nearCount++;
                }
            }

            int groupCursor = startGroup;
            for (int r = 0; r < table.Length; r++)
            {
                VeinRule rule = table[r];
                if (!WorldgenRules.ItemExists(rule.ProductId))
                {
                    Plugin.Log.LogError(string.Format(
                        "[Worldgen] 物品 {0}（{1}）未注册，该规则跳过（数据层注入可能失败）。",
                        rule.ProductId, rule.Label));
                    continue;
                }

                EVeinType veinType;
                int modelBase;
                int modelCount;
                if (!WorldgenRules.TryResolveVeinType(rule, out veinType, out modelBase, out modelCount))
                {
                    continue;
                }

                bool isOil = veinType == EVeinType.Oil;
                List<VeinGroupPlan> fieldPlans;
                if (isOil && !rule.NearLanding)
                {
                    // Issue #3：3 口原油井各自独立找「带干地净空」的落点，
                    // 不再共用 fieldDir 做 0.07 弧度（≈14 米）的切向偏移，避免 3 座萃取器挤在一起互相碰撞。
                    fieldPlans = BuildOilField(planet, raw, rule, rng, veinType, modelBase, modelCount,
                        birthDir, step, ref groupCursor, fieldDirs, occupied);
                }
                else
                {
                    List<Vector3> candidates;
                    if (rule.NearLanding)
                    {
                        candidates = NearFieldCandidates(birthDir, nearA, nearB, nearK, nearCount);
                        nearK++;
                    }
                    else if (rule.MidNearLanding)
                    {
                        candidates = MidNearFieldCandidates(birthDir, nearA, nearK);
                        nearK++;
                    }
                    else
                    {
                        // 非原油常规候选直接按对应陆地阈值筛选，避免候选全落在浅滩导致整条规则跳过。
                        candidates = FarFieldCandidates(planet, raw, rng, fieldDirs, occupied, birthDir, step, isOil);
                    }

                    fieldPlans = BuildField(planet, raw, rule, rng, veinType, modelBase, modelCount,
                        candidates, step, ref groupCursor, fieldDirs, occupied, occupiedCells);
                }

                if (fieldPlans == null || fieldPlans.Count == 0)
                {
                    // 兜底第 1 档：放远到随机陆地，但仍然保留真实 occupied/occupiedCells 防止跨矿种重叠。
                    List<Vector3> retry = FarFieldCandidates(planet, raw, rng, fieldDirs,
                        occupied, birthDir, step, isOil);
                    if (retry.Count > 0)
                    {
                        fieldPlans = BuildField(planet, raw, rule, rng, veinType, modelBase, modelCount,
                            retry, step, ref groupCursor, fieldDirs, occupied, occupiedCells);
                    }
                    if (fieldPlans == null || fieldPlans.Count == 0)
                    {
                        // 兜底第 2 档：极端兜底（清空碰撞限制），确保绝不因放不下而丢矿种（设计 §4.4）。
                        retry = FarFieldCandidates(planet, raw, rng, new List<Vector3>(),
                            new List<Vector3>(), birthDir, step, isOil);
                        if (retry.Count == 0)
                        {
                            retry.Add(RandomUnit(rng));
                            retry.Add(RandomUnit(rng));
                        }
                        fieldPlans = BuildField(planet, raw, rule, rng, veinType, modelBase, modelCount,
                            retry, step, ref groupCursor, fieldDirs, new List<Vector3>(), new List<Vector3>());
                    }
                    if (fieldPlans != null && fieldPlans.Count > 0)
                    {
                        Plugin.Log.LogWarning(string.Format(
                            "[Worldgen] 矿种 {0}（产物{1}）的近出生点/常规候选都落不了地，已回退到「远处随机陆地」。",
                            rule.Label, rule.ProductId));
                    }
                }

                if (fieldPlans == null || fieldPlans.Count == 0)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Worldgen] 矿种 {0}（产物{1}）找不到能落地的矿场位置，整条规则跳过。",
                        rule.Label, rule.ProductId));
                    continue;
                }

                for (int i = 0; i < fieldPlans.Count; i++)
                {
                    plans.Add(fieldPlans[i]);
                    for (int c = 0; c < fieldPlans[i].Cells.Count; c++)
                    {
                        occupiedCells.Add(fieldPlans[i].Cells[c]);
                    }
                }

                if (detail != null)
                {
                    for (int i = 0; i < fieldPlans.Count; i++)
                    {
                        VeinGroupPlan p = fieldPlans[i];
                        float lat;
                        float lon;
                        LatLon(p.CenterDir, out lat, out lon);
                        detail.AppendFormat("[{0} 组#{1} 产物{2} 细胞{3} 储量{4:N0} 中心({5:F1}°,{6:F1}°) 簇半径{7:F1}m]",
                            rule.Label, p.GroupIndex, p.ProductId, p.Cells.Count, p.Amount, lat, lon, p.MaxCellDist);
                    }
                }
            }

            return plans;
        }

        /// <summary>矿脉网格步长（弧度/世界单位）——原版 `2.1f / planet.radius`。</summary>
        internal static float GetGridStep(PlanetData planet)
        {
            float radius = planet == null ? 200f : planet.radius;
            if (radius < 1f)
            {
                radius = 200f;
            }
            return CellSpacingUnits / radius;
        }

        /// <summary>一组细胞在切平面上的局部布局（单位 = 网格步长）。复刻原版 blob 生长。</summary>
        internal static List<Vector2> BuildClusterLayout(int cells, System.Random rng)
        {
            List<Vector2> points = new List<Vector2>(Mathf.Max(1, cells));
            points.Add(Vector2.zero);
            if (cells <= 1 || rng == null)
            {
                return points;
            }

            // 原版外层是 `while (num22++ < 20)`：最多 20 轮，每轮遍历当前所有节点尝试长出新点。
            for (int round = 0; round < 20 && points.Count < cells; round++)
            {
                int count = points.Count;
                for (int i = 0; i < count && points.Count < cells; i++)
                {
                    if (points[i].sqrMagnitude > BlobNodeMaxRadius * BlobNodeMaxRadius)
                    {
                        continue;
                    }
                    double angle = rng.NextDouble() * Math.PI * 2.0;
                    Vector2 dir = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
                    dir += points[i] * BlobAttraction;
                    if (dir.sqrMagnitude < 1e-6f)
                    {
                        continue;
                    }
                    dir.Normalize();
                    Vector2 candidate = points[i] + dir;

                    bool tooClose = false;
                    for (int k = 0; k < points.Count; k++)
                    {
                        if ((points[k] - candidate).sqrMagnitude < BlobMinGapSqr)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                    if (!tooClose)
                    {
                        points.Add(candidate);
                    }
                }
            }
            return points;
        }

        /// <summary>把切平面局部坐标映射回球面方向（原版 :545149/545217 同构）。</summary>
        internal static Vector3 TangentToDir(Vector3 centerDir, Vector2 local, float step)
        {
            Vector3 center = centerDir.sqrMagnitude > 1e-8f ? centerDir.normalized : Vector3.up;
            Quaternion q = Quaternion.FromToRotation(Vector3.up, center);
            Vector3 right = q * Vector3.right;
            Vector3 forward = q * Vector3.forward;
            return (center + (local.x * right + local.y * forward) * step).normalized;
        }

        /// <summary>球面纬度/经度（日志与实机核对用，与 DevConsole `solar` 同口径）。</summary>
        internal static void LatLon(Vector3 pos, out float lat, out float lon)
        {
            lat = 0f;
            lon = 0f;
            if (pos.sqrMagnitude < 1e-8f)
            {
                return;
            }
            Vector3 dir = pos.normalized;
            lat = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * 57.29578f;
            lon = Mathf.Atan2(dir.x, dir.z) * 57.29578f;
        }

        /// <summary>单位方向之间的球面距离（用弦长近似，省 acos）。</summary>
        internal static float AngularDistance(Vector3 a, Vector3 b)
        {
            if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f)
            {
                return float.MaxValue;
            }
            return (a.normalized - b.normalized).magnitude;
        }

        // ================= 矿场（field）=================

        /// <summary>
        /// 近出生点矿场候选方向。
        /// 语义：出生点周围若干球面圆（半径从 NearFieldRadius 到 0.05~0.30 弧度，≈10~60 米）上，
        /// 按 nearCount 均布基准方位角、再叠加全向偏移扫描；第 0 片矿场方位对齐原版 birthResourcePoint0。
        ///
        /// 为什么需要这么密的扫描（v0.3.5 实机教训）：出生星是 Ocean 类型，陆地占比低，
        /// 只用「单一半径 + ±90°」时第 4 个近矿种（光栅石 1014）的候选全部落海，
        /// 结果回退到「远处随机陆地」（离出生点 300 米，违反用户「蓝糖三矿集中在出生点附近」的要求）。
        /// 这里改成 8 个半径 × 17 个方位 + 原版两个陆地校验点，保证四片近矿场都能落地。
        /// </summary>
        private static List<Vector3> NearFieldCandidates(Vector3 birthDir, Vector3 nearA, Vector3 nearB,
            int nearIndex, int nearCount)
        {
            List<Vector3> list = new List<Vector3>(160);
            int count = Mathf.Max(1, nearCount);

            Vector3 t1;
            Vector3 t2;
            BearingBasis(birthDir, out t1, out t2);
            float bearingA = BearingOf(birthDir, t1, t2, nearA);
            float stepDeg = 360f / count;
            float bearing = bearingA + nearIndex * stepDeg;

            // 半径优先级：先用设计口径 0.125，再向内（更靠近出生点）→ 向外扩展。
            float[] radii = { NearFieldRadius, 0.10f, 0.08f, 0.05f, 0.16f, 0.20f, 0.25f, 0.30f };
            // 方位偏移扫描：0 优先，其后左右交替。
            float[] deltas =
            {
                0f, 22.5f, -22.5f, 45f, -45f, 67.5f, -67.5f, 90f, -90f,
                112.5f, -112.5f, 135f, -135f, 157.5f, -157.5f, 180f
            };

            for (int r = 0; r < radii.Length; r++)
            {
                for (int d = 0; d < deltas.Length; d++)
                {
                    list.Add(OrbitAround(birthDir, radii[r], bearing + deltas[d]));
                }
            }
            // 原版两个做过陆地校验的点（就在 0.1 弧度附近）作为强兜底。
            if (nearA.sqrMagnitude > 1e-6f)
            {
                list.Add(nearA);
            }
            if (nearB.sqrMagnitude > 1e-6f)
            {
                list.Add(nearB);
            }
            return list;
        }

        /// <summary>
        /// 中近出生点矿场候选方向（如分形硅石 1013）：分布在约 52–100 m 圈层，
        /// 从 nearA 基准方位偏移 45° 错开 4 片起始矿场。
        /// </summary>
        private static List<Vector3> MidNearFieldCandidates(Vector3 birthDir, Vector3 nearA, int offsetIndex)
        {
            List<Vector3> list = new List<Vector3>(112);
            Vector3 t1;
            Vector3 t2;
            BearingBasis(birthDir, out t1, out t2);
            float baseBearing = BearingOf(birthDir, t1, t2, nearA) + 45f + offsetIndex * 90f;

            float[] radii = { 0.26f, 0.30f, 0.35f, 0.40f, 0.45f, 0.50f };
            float[] deltas =
            {
                0f, 22.5f, -22.5f, 45f, -45f, 67.5f, -67.5f, 90f, -90f,
                112.5f, -112.5f, 135f, -135f, 157.5f, -157.5f, 180f
            };

            for (int r = 0; r < radii.Length; r++)
            {
                for (int d = 0; d < deltas.Length; d++)
                {
                    list.Add(OrbitAround(birthDir, radii[r], baseBearing + deltas[d]));
                }
            }
            return list;
        }

        /// <summary>
        /// 远处矿场候选：随机方向，要求是陆地、离出生点够远、离其它矿场/已有矿组够远。
        /// isOil=true 时按原油阈值（有海洋则 height >= radius + 0.5）筛陆地，避免候选全落在浅滩。
        /// </summary>
        private static List<Vector3> FarFieldCandidates(PlanetData planet, PlanetRawData raw, System.Random rng,
            List<Vector3> fieldDirs, List<Vector3> occupied, Vector3 birthDir, float step, bool isOil)
        {
            List<Vector3> list = new List<Vector3>(4);
            float groupMinSep = step * GroupMinSepFactor;

            for (int attempt = 0; attempt < 256; attempt++)
            {
                Vector3 dir = RandomUnit(rng);
                if (AngularDistance(dir, birthDir) < FarFieldMinSep)
                {
                    continue;
                }
                if (!IsLandDirection(planet, raw, dir, isOil))
                {
                    continue;
                }
                bool conflict = false;
                for (int i = 0; i < fieldDirs.Count; i++)
                {
                    if (AngularDistance(dir, fieldDirs[i]) < FarFieldMinSep)
                    {
                        conflict = true;
                        break;
                    }
                }
                if (!conflict)
                {
                    for (int i = 0; i < occupied.Count; i++)
                    {
                        if (AngularDistance(dir, occupied[i]) < groupMinSep)
                        {
                            conflict = true;
                            break;
                        }
                    }
                }
                if (conflict)
                {
                    continue;
                }
                list.Add(dir);
                if (list.Count >= 3)
                {
                    break;
                }
            }

            if (list.Count == 0)
            {
                // 极端兜底：纯随机（原版 GenerateVeins 也有「找不到就跳过」的路径，这里宁可落到远处也不丢矿种）。
                Plugin.Log.LogWarning("[Worldgen] 远处矿场找不到满足间距的陆地位置，回退为随机方向。");
                for (int i = 0; i < 34; i++)
                {
                    Vector3 dir = RandomUnit(rng);
                    if (AngularDistance(dir, birthDir) < FarFieldMinSep * 0.6f)
                    {
                        continue;
                    }
                    list.Add(dir);
                    if (list.Count >= 3)
                    {
                        break;
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// 在一个矿场里把该矿种的全部矿组摆好，选「落地细胞最多」的候选方向。
        /// 同一矿场的第 2/3 组沿切向偏移 GroupSpreadInField（≈9 米），形成「一片区域内多个同类型矿组」。
        /// </summary>
        private static List<VeinGroupPlan> BuildField(PlanetData planet, PlanetRawData raw, VeinRule rule,
            System.Random rng, EVeinType veinType, int modelBase, int modelCount, List<Vector3> candidates,
            float step, ref int groupCursor, List<Vector3> fieldDirs, List<Vector3> occupied,
            List<Vector3> occupiedCells)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return null;
            }

            List<VeinGroupPlan> best = null;
            int bestCells = -1;
            int bestCursor = groupCursor;
            Vector3 bestFieldDir = Vector3.zero;
            float groupMinSep = step * GroupMinSepFactor;
            float fieldMinSep = groupMinSep + CrossTypeFieldMinSepMargin;

            for (int c = 0; c < candidates.Count; c++)
            {
                Vector3 fieldDir = candidates[c];
                if (fieldDir.sqrMagnitude < 1e-8f)
                {
                    continue;
                }
                // 与已占用方向冲突就跳过（留出 GroupSpreadInField 余量，避免偏移后贴近其他矿种）。
                bool conflict = false;
                for (int i = 0; i < occupied.Count; i++)
                {
                    if (AngularDistance(fieldDir, occupied[i]) < fieldMinSep)
                    {
                        conflict = true;
                        break;
                    }
                }
                if (conflict)
                {
                    continue;
                }

                List<VeinGroupPlan> plans = new List<VeinGroupPlan>(rule.Groups);
                int cursor = groupCursor;
                int totalCells = 0;
                bool ok = true;

                for (int g = 0; g < rule.Groups; g++)
                {
                    Vector3 groupDir = GroupDir(fieldDir, g, rule.Groups, step);
                    Vector3 usedCenter;
                    List<Vector3> cells = BuildGroupCells(planet, raw, rng, groupDir, rule.CellsPerGroup, step, veinType,
                        occupied, groupMinSep, occupiedCells, CrossTypeCellMinDist, out usedCenter);
                    if (cells.Count == 0)
                    {
                        ok = false;
                        break;
                    }

                    cursor++;
                    VeinGroupPlan plan = new VeinGroupPlan();
                    plan.GroupIndex = cursor;
                    plan.ProductId = rule.ProductId;
                    plan.Label = rule.Label;
                    plan.Type = veinType;
                    plan.ModelBase = modelBase;
                    plan.ModelCount = modelCount;
                    plan.Amount = rule.AmountPerGroup;
                    // 用「实际落地用的组中心」而不是名义中心：落水重试会抖动中心，
                    // 名义中心会让日志里的簇半径/离出生点距离虚高（实机 v3 曾出现 18m 的假簇半径）。
                    Vector3 centerUnit = usedCenter.sqrMagnitude > 1e-8f ? usedCenter.normalized : groupDir.normalized;
                    plan.CenterDir = centerUnit;
                    // 簇半径：细胞到「组中心方向 × 该细胞半径」的距离（等价于忽略地形起伏的球面切向距离），
                    // 日志用它证明是「一簇」而不是「散落整颗星球」（原版一簇 2~8 米）。
                    for (int i = 0; i < cells.Count; i++)
                    {
                        plan.Cells.Add(cells[i]);
                        float dist = Vector3.Distance(cells[i], centerUnit * cells[i].magnitude);
                        if (dist > plan.MaxCellDist)
                        {
                            plan.MaxCellDist = dist;
                        }
                    }
                    plans.Add(plan);
                    totalCells += cells.Count;
                }

                if (!ok || plans.Count == 0)
                {
                    continue;
                }
                if (totalCells > bestCells)
                {
                    best = plans;
                    bestCells = totalCells;
                    bestCursor = cursor;
                    bestFieldDir = fieldDir;
                }
                if (totalCells >= rule.Groups * rule.CellsPerGroup)
                {
                    break; // 已经全落地，不用再试其它候选
                }
            }

            if (best == null)
            {
                return null;
            }

            groupCursor = bestCursor;
            fieldDirs.Add(bestFieldDir);
            for (int i = 0; i < best.Count; i++)
            {
                occupied.Add(best[i].CenterDir);
            }
            return best;
        }

        /// <summary>
        /// 地中海原油矿场：3 口独立油井全部落在出生点周围 100 m 半径内（R=200 m 时约 0.50 弧度）。
        /// 按「近距严格 → 近距放宽 → 百米兜底 → 极端陆地兜底」4 档逐步放宽约束，保证不丢井；
        /// 接受后立刻写入 occupied/fieldDirs，后续油井必须与它保持最小间距。
        /// </summary>
        private static List<VeinGroupPlan> BuildOilField(PlanetData planet, PlanetRawData raw, VeinRule rule,
            System.Random rng, EVeinType veinType, int modelBase, int modelCount, Vector3 birthDir, float step,
            ref int groupCursor, List<Vector3> fieldDirs, List<Vector3> occupied)
        {
            int groups = rule.Groups;
            List<VeinGroupPlan> plans = new List<VeinGroupPlan>(Mathf.Max(0, groups));
            if (groups <= 0)
            {
                return plans;
            }

            float radius = planet != null && planet.radius > 1f ? planet.radius : 200f;
            float maxRad = OilBirthMaxRadiusMeters / radius; // 100m / 200m = 0.50 rad
            float fallbackSep = step * GroupMinSepFactor;

            for (int g = 0; g < groups; g++)
            {
                bool placed = false;
                for (int pass = 0; pass < 4 && !placed; pass++)
                {
                    float minBirth;
                    float sampleMaxRad;
                    float minSep;
                    float clearanceRad;
                    int attempts;
                    string passName;
                    bool allowGlobalFallback = false;
                    if (pass == 0)
                    {
                        minBirth = OilBirthMinSep;
                        sampleMaxRad = Mathf.Min(maxRad, 0.47f);
                        minSep = OilWellMinSep;
                        clearanceRad = OilClearanceRadius;
                        attempts = 400;
                        passName = "近距严格";
                    }
                    else if (pass == 1)
                    {
                        minBirth = 0.14f;
                        sampleMaxRad = maxRad;
                        minSep = OilWellMinSepRelaxed;
                        clearanceRad = 0.025f;
                        attempts = 300;
                        passName = "近距放宽";
                    }
                    else if (pass == 2)
                    {
                        minBirth = fallbackSep;
                        sampleMaxRad = maxRad;
                        minSep = fallbackSep;
                        clearanceRad = 0f;
                        attempts = 200;
                        passName = "百米兜底";
                    }
                    else
                    {
                        minBirth = fallbackSep;
                        sampleMaxRad = 0.75f;
                        minSep = fallbackSep;
                        clearanceRad = 0f;
                        attempts = 250;
                        passName = "极端陆地兜底";
                        allowGlobalFallback = true;
                    }

                    for (int attempt = 0; attempt < attempts; attempt++)
                    {
                        Vector3 dir;
                        if (allowGlobalFallback && attempt >= 100)
                        {
                            dir = RandomUnit(rng);
                        }
                        else
                        {
                            float span = Mathf.Max(0.01f, sampleMaxRad - minBirth);
                            float r = minBirth + (float)rng.NextDouble() * span;
                            float deg = (float)(rng.NextDouble() * 360.0);
                            dir = OrbitAround(birthDir, r, deg);
                        }

                        float angDist = AngularDistance(dir, birthDir);
                        if (angDist < minBirth)
                        {
                            continue;
                        }
                        if (!allowGlobalFallback && Vector3.Angle(dir, birthDir) * Mathf.Deg2Rad > maxRad)
                        {
                            continue;
                        }
                        bool conflict = false;
                        for (int i = 0; i < occupied.Count; i++)
                        {
                            if (AngularDistance(dir, occupied[i]) < minSep)
                            {
                                conflict = true;
                                break;
                            }
                        }
                        if (conflict)
                        {
                            continue;
                        }
                        if (!HasOilLandClearance(planet, raw, dir, clearanceRad))
                        {
                            continue;
                        }

                        float h = raw.QueryHeight(dir);
                        Vector3 unit = dir.normalized;
                        groupCursor++;
                        VeinGroupPlan plan = new VeinGroupPlan();
                        plan.GroupIndex = groupCursor;
                        plan.ProductId = rule.ProductId;
                        plan.Label = rule.Label;
                        plan.Type = veinType;
                        plan.ModelBase = modelBase;
                        plan.ModelCount = modelCount;
                        plan.Amount = rule.AmountPerGroup;
                        plan.CenterDir = unit;
                        plan.Cells.Add(unit * h);
                        plan.MaxCellDist = 0f;
                        plans.Add(plan);
                        // 立刻登记占用：后续油井必须与已放下的井保持 minSep，避免 3 口井再次挤成一团。
                        occupied.Add(unit);
                        fieldDirs.Add(unit);
                        placed = true;
                        if (pass > 0)
                        {
                            Plugin.Log.LogInfo(string.Format(
                                "[Worldgen] 原油井 {0}/{1} 采用「{2}」约束落地：距出生点 {3:F1} 米，最小间距 {4:F2} 弧度（≈{5:F0} 米），干地净空 {6:F3} 弧度。",
                                g + 1, groups, passName, Vector3.Angle(unit, birthDir) * Mathf.Deg2Rad * radius, minSep, minSep * radius, clearanceRad));
                        }
                        break;
                    }
                }

                if (!placed)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Worldgen] 原油井 {0}/{1} 在 4 档约束下都找不到落点，本次少放一口井。",
                        g + 1, groups));
                }
            }
            return plans;
        }

        /// <summary>
        /// 矿场里第 g 组的中心方向（第 0 组在矿场中心，其余沿切向交替偏移）。
        /// 原油已改走 BuildOilField 的独立落点口径（Issue #3），这里只服务非原油矿场。
        /// </summary>
        private static Vector3 GroupDir(Vector3 fieldDir, int g, int groups, float step)
        {
            if (g <= 0 || groups <= 1 || step <= 0f)
            {
                return fieldDir.normalized;
            }
            float angle = Mathf.PI * (g - 1);
            int ring = (g + 1) / 2;
            float radiusRad = GroupSpreadInField * ring;
            Vector2 local = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (radiusRad / step);
            return TangentToDir(fieldDir, local, step);
        }

        /// <summary>
        /// 一个矿组：先按原版 blob 长出 CellsPerGroup 个局部点，再逐个贴地；水下的丢掉。
        /// 落水太多时绕组中心小幅抖动重试（最多 GroupCenterAttempts 次），取落地最多的那次。
        /// 原油（Oil）沿用原版陆地阈值 `height >= radius + 0.5`（有海洋时），避免油井生成在浅滩/水下。
        /// </summary>
        private static List<Vector3> BuildGroupCells(PlanetData planet, PlanetRawData raw, System.Random rng,
            Vector3 groupDir, int cellCount, float step, EVeinType veinType,
            List<Vector3> occupied, float groupMinSep, List<Vector3> occupiedCells, float minCellDist,
            out Vector3 usedCenter)
        {
            List<Vector3> best = new List<Vector3>(cellCount);
            List<Vector2> layout = BuildClusterLayout(cellCount, rng);
            usedCenter = groupDir;
            float minCellDistSqr = minCellDist * minCellDist;

            for (int attempt = 0; attempt < GroupCenterAttempts; attempt++)
            {
                Vector3 center = groupDir;
                if (attempt > 0)
                {
                    // 抖动半径逐次放大（0.02→0.14 弧度），只在落水时才会用到。
                    float jitter = 0.02f + 0.02f * (attempt - 1);
                    double ang = rng.NextDouble() * Math.PI * 2.0;
                    Vector2 local = new Vector2((float)Math.Cos(ang), (float)Math.Sin(ang)) * (jitter / step);
                    center = TangentToDir(groupDir, local, step);
                }

                // 防止 GroupSpreadInField 偏移或落水抖动把当前矿组推进其他矿种中心附近。
                if (occupied != null && occupied.Count > 0 && groupMinSep > 0f)
                {
                    bool centerConflict = false;
                    for (int i = 0; i < occupied.Count; i++)
                    {
                        if (AngularDistance(center, occupied[i]) < groupMinSep)
                        {
                            centerConflict = true;
                            break;
                        }
                    }
                    if (centerConflict)
                    {
                        continue;
                    }
                }

                List<Vector3> cells = new List<Vector3>(cellCount);
                for (int i = 0; i < layout.Count; i++)
                {
                    Vector3 dir = TangentToDir(center, layout[i], step);
                    float height = raw.QueryHeight(dir);
                    // 原油与原版一致：有海洋时需高出海平面 0.5 米才允许生成油井。
                    bool isLand = planet.waterItemId == 0
                        ? height >= 1f
                        : (veinType == EVeinType.Oil ? height >= planet.radius + 0.5f : height >= planet.radius);
                    if (!isLand || height < 1f)
                    {
                        continue;
                    }
                    Vector3 pos = dir.normalized * height;
                    if (occupiedCells != null && occupiedCells.Count > 0 && minCellDistSqr > 0f)
                    {
                        bool cellConflict = false;
                        for (int k = 0; k < occupiedCells.Count; k++)
                        {
                            if ((pos - occupiedCells[k]).sqrMagnitude < minCellDistSqr)
                            {
                                cellConflict = true;
                                break;
                            }
                        }
                        if (cellConflict)
                        {
                            continue;
                        }
                    }
                    cells.Add(pos);
                }

                if (cells.Count > best.Count)
                {
                    best = cells;
                    usedCenter = center;
                }
                if (best.Count >= cellCount)
                {
                    break;
                }
            }
            return best;
        }

        // ================= 小工具 =================

        private static bool IsLandDirection(PlanetData planet, PlanetRawData raw, Vector3 dir, bool isOil)
        {
            float height = raw.QueryHeight(dir);
            if (height < 1f)
            {
                return false;
            }
            if (planet.waterItemId == 0)
            {
                return true;
            }
            // 原油沿用原版阈值：有海洋时需高出海平面 0.5 米。
            return isOil ? height >= planet.radius + 0.5f : height >= planet.radius;
        }

        /// <summary>
        /// 油井「干地净空」校验：中心必须高于海平面；有海洋时再沿 8 个 45° 方位、在 clearanceRad 弧度处采样，
        /// 要求整圈采样点都高于海平面 0.2 米，保证井口周围是连续陆地而不是水边/浅滩（Issue #3）。
        /// </summary>
        private static bool HasOilLandClearance(PlanetData planet, PlanetRawData raw, Vector3 dir, float clearanceRad)
        {
            float h = raw.QueryHeight(dir);
            if (planet.waterItemId == 0)
            {
                if (h < 1f)
                {
                    return false;
                }
            }
            else if (h < planet.radius + 0.5f)
            {
                return false;
            }

            if (planet.waterItemId != 0 && clearanceRad > 0f)
            {
                float step = GetGridStep(planet);
                for (int i = 0; i < 8; i++)
                {
                    float angle = i * (Mathf.PI * 2f / 8f);
                    Vector2 local = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (clearanceRad / step);
                    Vector3 sample = TangentToDir(dir, local, step);
                    if (raw.QueryHeight(sample) < planet.radius + 0.2f)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static Vector3 BirthDir(PlanetData planet)
        {
            Vector3 dir = planet.birthPoint;
            if (dir.sqrMagnitude < 1e-6f)
            {
                return Vector3.up;
            }
            return dir.normalized;
        }

        /// <summary>
        /// 球面「绕点偏移」：返回 centerDir 周围 radiusRad 弧度圆上、方位角 bearingDeg 处的方向。
        /// 注意与「把方向向量自身旋转 bearingDeg」不同 —— 后者会把点甩到 90° 之外。
        /// </summary>
        private static Vector3 OrbitAround(Vector3 centerDir, float radiusRad, float bearingDeg)
        {
            Vector3 center = centerDir.sqrMagnitude > 1e-8f ? centerDir.normalized : Vector3.up;
            Vector3 t1;
            Vector3 t2;
            BearingBasis(center, out t1, out t2);
            float bearing = bearingDeg * Mathf.Deg2Rad;
            Vector3 tangent = (Mathf.Cos(bearing) * t1 + Mathf.Sin(bearing) * t2) * Mathf.Sin(radiusRad);
            Vector3 dir = center * Mathf.Cos(radiusRad) + tangent;
            if (dir.sqrMagnitude < 1e-8f)
            {
                return center;
            }
            return dir.normalized;
        }

        /// <summary>以 centerDir 为法线的切平面基（t1/t2 互相垂直且都切于球面）。</summary>
        private static void BearingBasis(Vector3 centerDir, out Vector3 t1, out Vector3 t2)
        {
            Vector3 c = centerDir.sqrMagnitude > 1e-8f ? centerDir.normalized : Vector3.up;
            t1 = Vector3.Cross(c, Vector3.up);
            if (t1.sqrMagnitude < 1e-4f)
            {
                t1 = Vector3.Cross(c, Vector3.right);
            }
            t1.Normalize();
            t2 = Vector3.Cross(c, t1).normalized;
        }

        /// <summary>某个方向相对 centerDir 的方位角（度），用于把第 0 个矿场对齐原版铁脉位。</summary>
        private static float BearingOf(Vector3 centerDir, Vector3 t1, Vector3 t2, Vector3 dir)
        {
            if (dir.sqrMagnitude < 1e-6f)
            {
                return 0f;
            }
            Vector3 d = dir.normalized;
            float x = Vector3.Dot(d, t1);
            float y = Vector3.Dot(d, t2);
            if (Math.Abs(x) < 1e-6f && Math.Abs(y) < 1e-6f)
            {
                return 0f;
            }
            return Mathf.Atan2(y, x) * Mathf.Rad2Deg;
        }

        /// <summary>原版矿组中心（按 groupIndex 平均后归一化），仅 AddOnly 模式用于避让。</summary>
        private static List<Vector3> CollectExistingGroupDirs(PlanetRawData raw)
        {
            List<Vector3> dirs = new List<Vector3>();
            if (raw == null || raw.veinPool == null)
            {
                return dirs;
            }
            int cursor = Math.Min(raw.veinCursor, raw.veinPool.Length);
            Dictionary<int, Vector3> sums = new Dictionary<int, Vector3>();
            Dictionary<int, int> counts = new Dictionary<int, int>();
            for (int i = 1; i < cursor; i++)
            {
                VeinData vein = raw.veinPool[i];
                if (vein.id != i || vein.amount <= 0)
                {
                    continue;
                }
                int group = vein.groupIndex;
                Vector3 sum;
                sums.TryGetValue(group, out sum);
                sums[group] = sum + vein.pos.normalized;
                int count;
                counts.TryGetValue(group, out count);
                counts[group] = count + 1;
            }
            foreach (KeyValuePair<int, Vector3> pair in sums)
            {
                if (pair.Value.sqrMagnitude > 1e-6f)
                {
                    dirs.Add(pair.Value.normalized);
                }
            }
            return dirs;
        }

        /// <summary>原版矿脉细胞世界坐标，仅 AddOnly 模式用于跨矿种细胞净距检查。</summary>
        private static List<Vector3> CollectExistingCellPositions(PlanetRawData raw)
        {
            List<Vector3> positions = new List<Vector3>();
            if (raw == null || raw.veinPool == null)
            {
                return positions;
            }
            int cursor = Math.Min(raw.veinCursor, raw.veinPool.Length);
            for (int i = 1; i < cursor; i++)
            {
                VeinData vein = raw.veinPool[i];
                if (vein.id != i || vein.amount <= 0)
                {
                    continue;
                }
                positions.Add(vein.pos);
            }
            return positions;
        }

        private static Vector3 RandomUnit(System.Random rng)
        {
            float x = (float)(rng.NextDouble() * 2.0 - 1.0);
            float y = (float)(rng.NextDouble() * 2.0 - 1.0);
            float z = (float)(rng.NextDouble() * 2.0 - 1.0);
            Vector3 v = new Vector3(x, y, z);
            if (v.sqrMagnitude < 1e-4f)
            {
                return Vector3.up;
            }
            return v.normalized;
        }
    }
}
