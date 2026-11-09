using System;
using System.Collections.Generic;
using System.Text;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 「星球级」层：**只读观测 + 接口预留**（MVP 不产生任何玩法数值）。
    ///
    /// 判定依据（原文核对）：
    /// - 设计文档 §10.1 定位（`开发文档\机械黎明-总设计-v1.11.md` L1314）：「星球级完美熔炼工厂：任意矿物 100% 分解成
    ///   对应单质，完美分离。」「数量无限制。」
    /// - 设计文档 §10.3 行为契约（同文件 L1346–1357）：8 条契约逐条是「任意矿/100%分解/按配方输出/无炉渣/满仓停配方/
    ///   后台静默/无视副产物/14 条配方可选」，**没有任何倍率、上限、或「按已建数量修正产能」的数值**。
    /// - `_analysis/spec-machines.md` §1.2（= §10.3 逐条）与 §1.9 验收（3 条）同样没有星球级数值。
    ///
    /// 结论：「星球级」在本设计中是**定位用词**（一台机器即可承担全星球的熔炼需求 + 建造数量无限制），
    /// 不存在「N 座 2713 给全星球熔炼加成」的机制。因此这里**不编数值**：
    /// - <see cref="CountFurnaces"/>：只读统计某星球已建 2713 数量（供 UI/日志观测与将来扩展）；
    /// - <see cref="GetThroughputMultiplier"/>：恒返回 <see cref="DocumentedMultiplier"/> = 1.0，**不参与生产**；
    /// - <see cref="NotifyFurnaceWindowOpened"/>：2713 的配方选择器每次打开时打一行本星球统计（可 grep）。
    ///
    /// 将来若设计给出具体倍率，落地方式（预留说明）：
    /// 1) 在 <see cref="GetThroughputMultiplier"/> 里返回真实系数；
    /// 2) 把系数乘到 `prefabDesc.assemblerSpeed`（= 10000 × 倍率 × 该系数）即可让同星球全部 2713 生效，
    ///    这是引擎读取速度的唯一入口（`PlanetFactory.cs` L1223-1227 → `FactorySystem.NewAssemblerComponent(entityId, desc.assemblerSpeed)`）；
    /// 3) 若只想影响「之后新建的」而不动旧机台，需在 `AssemblerComponent.speed` 上单独写（L2 级改动，MVP 不做）。
    /// </summary>
    internal static class ElementFurnacePlanetWide
    {
        /// <summary>
        /// 设计文档对星球级产能修正**没有定义数值**，故按「不修改」取值 1.0。
        /// 严禁在此写推测值（例如 1.1 / 2.0）——那会让 MOD 行为偏离设计文档。
        /// </summary>
        internal const float DocumentedMultiplier = 1f;

        /// <summary>已打印过统计的星球 id（每个星球一次，避免 UI 反复刷新刷屏）。</summary>
        private static readonly HashSet<int> LoggedPlanets = new HashSet<int>();

        /// <summary>
        /// 预留：机器建成时调用（当前未接入建造事件；将来若要「全星球熔炼加速/共享配方」，在这里登记 planetId）。
        /// 现在唯一行为是让该星球下次打开窗口时重新打印一次统计。
        /// </summary>
        internal static void OnFurnaceBuilt(int planetId)
        {
            try
            {
                LoggedPlanets.Remove(planetId);
            }
            catch (Exception e)
            {
                LogError("OnFurnaceBuilt", e);
            }
        }

        /// <summary>
        /// 只读统计某星球上已建成的 2713 数量。
        /// 走 `PlanetData.factory`（已加载的工厂，不触发创建）；`PlanetFactory.entityPool` 里 `id == index` 表示该槽位有效。
        /// 任何异常/未加载一律返回 0，不影响调用方。
        /// </summary>
        internal static int CountFurnaces(int planetId)
        {
            try
            {
                if (GameMain.galaxy == null || GameMain.data == null)
                {
                    return 0;
                }
                PlanetData planet = GameMain.galaxy.PlanetById(planetId);
                PlanetFactory factory = planet != null ? planet.factory : null;
                if (factory == null || factory.entityPool == null)
                {
                    return 0;
                }
                EntityData[] pool = factory.entityPool;
                int cursor = factory.entityCursor;
                if (cursor > pool.Length)
                {
                    cursor = pool.Length;
                }
                int count = 0;
                for (int i = 1; i < cursor; i++)
                {
                    if (pool[i].id == i && pool[i].protoId == ElementFurnaceConsts.ItemId)
                    {
                        count++;
                    }
                }
                return count;
            }
            catch (Exception e)
            {
                LogError("CountFurnaces", e);
                return 0;
            }
        }

        /// <summary>
        /// 星球级产能修正系数。设计未定义 ⇒ 恒 1.0（见类注释）。
        /// 保留 planetId 参数，便于将来按星球统计值返回真实倍率。
        /// </summary>
        internal static float GetThroughputMultiplier(int planetId)
        {
            // 目前无「按数量递增」的设计，保持中性值；这里显式使用参数以免被误读为占位实现。
            if (planetId < 0)
            {
                return DocumentedMultiplier;
            }
            return DocumentedMultiplier;
        }

        /// <summary>
        /// 2713 配方选择器打开时调用（由 <see cref="ElementFurnacePickerLayer"/> 在 filter==20 分支里调用）。
        /// 每个星球只打印一次，内容是可 grep 的实机验证证据。
        /// </summary>
        internal static void NotifyFurnaceWindowOpened(int planetId)
        {
            try
            {
                if (!ElementFurnaceConfig.Enabled || !ElementFurnaceConfig.PlanetWideDiagnostics)
                {
                    return;
                }
                if (planetId < 0 || LoggedPlanets.Contains(planetId))
                {
                    return;
                }
                LoggedPlanets.Add(planetId);
                Plugin.Log.LogInfo(string.Format(
                    "[元素熔炉] 星球级观测：星球 {0} 已建 2713 共 {1} 座；星球级产能修正 = {2}×（设计文档 §10.3 未定义该数值，保持 1×）。",
                    planetId, CountFurnaces(planetId), DocumentedMultiplier));
            }
            catch (Exception e)
            {
                LogError("NotifyFurnaceWindowOpened", e);
            }
        }

        /// <summary>当前星球的一行状态（写进配置快照/手动日志）。</summary>
        internal static string DescribeStatus()
        {
            try
            {
                int planetId = -1;
                if (GameMain.data != null && GameMain.data.localPlanet != null)
                {
                    planetId = GameMain.data.localPlanet.id;
                }
                if (planetId < 0)
                {
                    return "星球级观测：当前无本地星球（主菜单/加载中），产能修正 1×（设计未定义星球级数值）";
                }
                return string.Format(
                    "星球级观测：本地星球 {0} 已建 2713 共 {1} 座，产能修正 {2}×（设计未定义星球级数值，未实现任何加成）",
                    planetId, CountFurnaces(planetId), GetThroughputMultiplier(planetId));
            }
            catch (Exception e)
            {
                LogError("DescribeStatus", e);
                return "星球级观测：读取失败（详见日志）";
            }
        }

        /// <summary>手动打印一次状态（供 DevConsole/调试用）。</summary>
        internal static void LogStatus()
        {
            try
            {
                if (Plugin.Log == null)
                {
                    return;
                }
                Plugin.Log.LogInfo("[元素熔炉] " + DescribeStatus());
            }
            catch (Exception e)
            {
                LogError("LogStatus", e);
            }
        }

        private static void LogError(string where, Exception e)
        {
            try
            {
                if (Plugin.Log != null)
                {
                    Plugin.Log.LogDebug("[元素熔炉] 星球级层 " + where + " 异常（已隔离）：" + e.Message);
                }
            }
            catch
            {
                // 日志失败也不能抛。
            }
        }

        /// <summary>调试用：把计数结果拼成多行文本（当前无调用方，保留给后续 UI 面板）。</summary>
        internal static string DescribeAllPlanets()
        {
            try
            {
                if (GameMain.galaxy == null || GameMain.data == null)
                {
                    return "星球级观测：银河未就绪";
                }
                StringBuilder sb = new StringBuilder();
                StarData[] stars = GameMain.galaxy.stars;
                if (stars == null)
                {
                    return "星球级观测：银河未就绪";
                }
                for (int s = 0; s < GameMain.galaxy.starCount && s < stars.Length; s++)
                {
                    StarData star = stars[s];
                    if (star == null || star.planets == null)
                    {
                        continue;
                    }
                    for (int i = 0; i < star.planetCount && i < star.planets.Length; i++)
                    {
                        PlanetData planet = star.planets[i];
                        if (planet == null || planet.factory == null)
                        {
                            continue;
                        }
                        int count = CountFurnaces(planet.id);
                        if (count > 0)
                        {
                            sb.Append(planet.displayName).Append(": ").Append(count).Append(" 座; ");
                        }
                    }
                }
                if (sb.Length == 0)
                {
                    return "星球级观测：已加载星球里没有 2713";
                }
                return "星球级观测：" + sb.ToString().TrimEnd(' ', ';');
            }
            catch (Exception e)
            {
                LogError("DescribeAllPlanets", e);
                return "星球级观测：读取失败（详见日志）";
            }
        }
    }
}
