using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 矿脉落位诊断（v0.3.5，用户第 2 轮反馈第 10 项「地中海矿脉散乱」的实机取证）。
    ///
    /// 由 DevConsole `veins` 转调，输出当前星球每个矿组的：
    ///   产物 / 类型 / 细胞数 / 储量 / 组中心经纬度 / **簇半径（细胞到组中心的最大距离，米）** / 离出生点距离（米）。
    /// 「簇半径」是关键指标：原版一簇矿柱通常 2~8 米，旧实现（细胞独立随机落点）会到几十米甚至整颗星球。
    /// </summary>
    internal static class VeinDiag
    {
        /// <summary>DevConsole `veins`：当前所在星球的矿脉分组统计。</summary>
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
                    "    #{0} 产物={1} 类型={2} 细胞={3} 储量={4:N0} 中心=({5:F1}°,{6:F1}°) 簇半径={7:F1}m 离出生点={8:F1}m",
                    groupIndex, productId, type, cells.Count, amount,
                    Lat(centerDir), Lon(centerDir), maxCellDist, birthAngle * radius));
            }

            output.AppendLine(string.Format(
                "  汇总：最大簇半径 {0:F1} 米（原版一簇通常 2~8 米；>20 米说明仍在「散乱」随机撒点）。", maxClusterRadius));
            output.AppendLine("  提示：产物=1011/1014/1016 的组应在出生点附近（`离出生点` 应在 20~40 米量级）。");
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
