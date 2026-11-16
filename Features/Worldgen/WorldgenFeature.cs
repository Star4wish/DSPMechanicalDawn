using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 世界生成：新宇宙的出生星球（地中海）矿脉改造。
    ///
    /// 引擎事实（行号见 NOTES.md）：
    ///  * 矿脉由 PlanetAlgorithm.GenerateVeins() 写入 PlanetRawData.veinPool；
    ///  * PlanetData.SummarizeVeinGroups() 按 groupIndex 把 veinPool 聚合成 veilGroups；
    ///  * PlanetFactory.Init 再把 PlanetRawData.veinPool 整体拷进工厂（矿机产出读 productId）。
    /// 因此本特性只在 SummarizeVeinGroups 之前改写 veinPool：一次改写，分组表/工厂/哈希/矿机全部自动生效。
    ///
    /// 存档安全：只在 UniverseGen.CreateGalaxy（新宇宙）之后才置位待处理标记；
    /// 读旧存档不会走 CreateGalaxy → 完全不动玩家既有存档。
    /// </summary>
    internal static class WorldgenFeature
    {
        // ---- 配置 ----
        internal static bool Enabled;
        internal static bool Verbose;
        private static string _tableName = WorldgenRules.TableFull;
        private static bool _replaceMode = true;

        // ---- 新宇宙标记 ----
        // 只认「本次会话新建的那个 GalaxyData 实例」：读旧存档会反序列化出另一个实例，
        // 因此即使 seed 相同也不会被误注入（这是保护玩家存档的关键）。
        private static volatile bool _pendingUniverse;
        private static volatile GalaxyData _pendingGalaxy;
        private static volatile int _pendingBirthPlanetId;
        private static volatile int _injectionAttempts;

        /// <summary>CreateGalaxy 执行期间置位：只有新宇宙生成时才会为 true（读旧档永远走不到）。</summary>
        private static volatile bool _generatingNewUniverse;

        /// <summary>本次 CreateGalaxy 是否由「读取存档」触发（DSPGame.LoadFile 非空）。</summary>
        private static volatile bool _isSaveLoad;

        /// <summary>已注入标记：天然铜（6180）是本 MOD 独有产物，原版矿脉永远不会出现它。</summary>
        private const int InjectionMarkerProductId = WorldgenRules.ItemNaturalCopper;
        private const int MaxInjectionAttempts = 3;

        /// <summary>本次 CreateGalaxy 的调用方是否已知（由 NewGame/Import 前缀置位）。</summary>
        private static volatile bool _callerKnown;

        /// <summary>由 GameMain.NewGame 前缀调用：标记「接下来这次 CreateGalaxy 属于开新档」。</summary>
        internal static void MarkNewGame()
        {
            _callerKnown = true;
            _isSaveLoad = false;
            _rebuildSavedLayout = false;
            ModWorldgenSaveOrigin = false;
            // 开新档时清掉上一次读档残留的标记状态（避免串档）。
            WorldgenSaveFlag.ResetForNewGame();
        }

        /// <summary>由 GameMain.Import 前缀调用：标记「接下来这次 CreateGalaxy 属于读旧档」。</summary>
        internal static void MarkSaveLoad()
        {
            _callerKnown = true;
            _isSaveLoad = true;
        }

        // ---- 汇总后核对日志 ----
        private static volatile bool _awaitSummaryLog;
        private static volatile int _awaitSummaryPlanetId;

        // ---- §6.2 / §22.8⑦：稀有矿只在「地中海类型」星球生成（E.1 v1.8⑤、v1.11①）----
        // 生成阶段按星球过滤 PlanetRawData.veinPool；统计按星球 id 记录，工厂加载时打印给 Lead 核对。
        private static readonly object _rareStateLock = new object();
        private static readonly Dictionary<int, RareFilterStat> _rareStats = new Dictionary<int, RareFilterStat>();
        private static readonly HashSet<int> _rareStageLogged = new HashSet<int>();
        private static readonly HashSet<int> _factoryLoggedOther = new HashSet<int>();

        // ---- P0：本 MOD 存档的读档重建（GameData 尾部标记，见 WorldgenSaveFlag）----
        /// <summary>本次 CreateGalaxy 是「读档 + 存档标记要求固定 6 轨」→ 必须重建同样布局。</summary>
        private static volatile bool _rebuildSavedLayout;
        private static string _themeOverridesText = "";

        /// <summary>
        /// 当前这局的存档是否「本 MOD 世界生成的产物」：新宇宙=true；读本 MOD 档=沿用存档标记；读原版旧档=false。
        /// 写存档标记时用它决定 rareFilter 位，避免把原版旧档「洗」成本 MOD 档后下次读档误开过滤。
        /// </summary>
        internal static bool ModWorldgenSaveOrigin;

        private const float NearLandingSpread = 0.10f;
        private const float FarSpread = 0.0f; // 远处随机方向
        private const int MaxPositionAttempts = 256;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var cfg = Plugin.Instance.Config;
                Enabled = cfg.Bind("Features", "EnableWorldgen", true,
                    "世界生成改造总开关：新宇宙的出生星球矿脉按 §6.5 规则表重写（只影响新档，不碰旧存档）。").Value;
                _tableName = cfg.Bind("Features", "Worldgen.Table", WorldgenRules.TableFull,
                    "矿脉规则表：Full=地中海珍奇 14 脉（§6.5）；SmallMines=只装三片开局小矿 6 脉。").Value;
                string mode = cfg.Bind("Features", "Worldgen.Mode", "Replace",
                    "Replace=先丢弃出生星球原版矿脉再按表注入（v1.11 地中海口径）；AddOnly=保留原版矿脉、只追加（调试/分步验证用）。").Value;
                _replaceMode = !string.Equals(mode, "AddOnly", StringComparison.OrdinalIgnoreCase);
                Verbose = cfg.Bind("Features", "Worldgen.Verbose", true,
                    "逐组打印矿脉注入日志与汇总核对日志。").Value;

                bool fixedBirthSystem = cfg.Bind("Features", "Worldgen.FixedBirthSystem", true,
                    "固定开局星系（§6.3）：新宇宙的母星系重建为「熔岩/气态巨星/地中海/月球/极寒冻土/飓风石林」6 轨。只影响新档。").Value;
                string themeOverrides = cfg.Bind("Features", "Worldgen.ThemeOverrides", "",
                    "强制指定 6 轨主题 id，形如 \"Lava=7,GasGiant=13,Mediterranean=1,Moon=9,IceWorld=5,Hurricane=8\"；留空=按主题名/星球类型自动解析（日志会打印整张主题表）。").Value;
                bool moveAsterBelt = cfg.Bind("Features", "Worldgen.MoveAsterBelt", true,
                    "重建 6 轨后把原版按旧布局算的小行星带挪到空闲轨道（避免与小行星轨道重叠）。").Value;
                BirthGalaxy.Configure(fixedBirthSystem, themeOverrides, moveAsterBelt);
                _themeOverridesText = themeOverrides ?? "";

                // ---- §6.2 / §22.8⑦：稀有矿只在地中海（v1.8⑤ / v1.11①）----
                bool onlyMediterraneanRareVeins = cfg.Bind("Features", "Worldgen.OnlyMediterraneanRareVeins", true,
                    "§6.2：稀有矿只在「地中海类型」星球生成；其他星球在生成阶段移除全部稀有矿脉（普通矿保留）。只影响新宇宙，不回溯旧档。").Value;
                string mediterraneanThemes = cfg.Bind("Features", "Worldgen.MediterraneanThemes", "",
                    "显式指定「地中海类型」主题 id（逗号分隔），优先级最高；留空 = 按主题分布/星球类型/名称自动判定。").Value;
                bool mediterraneanByDistribute = cfg.Bind("Features", "Worldgen.MediterraneanByDistribute", true,
                    "自动判定依据之一：主题分布 = Birth（引擎里全库唯一，原版地中海主题 id=1 即 Birth 分布）。").Value;
                bool mediterraneanByPlanetType = cfg.Bind("Features", "Worldgen.MediterraneanByPlanetType", true,
                    "自动判定依据之一：主题的 PlanetType = Ocean（引擎侧「地中海类型」= Ocean 星球）。").Value;
                int rareVeinMinType = cfg.Bind("Features", "Worldgen.RareVeinMinType", (int)EVeinType.Fireice,
                    "稀有矿脉的类型下限（EVeinType 数值）：>=8（Fireice）为原版珍奇矿；普通矿 Iron=1..Oil=7 永不删除。").Value;
                string rareVeinProducts = cfg.Bind("Features", "Worldgen.RareVeinProducts", "1011,1012,1013,1014,1016,6180",
                    "按产物 item 判定稀有矿（设计 §6.2 的 6 种：陨铁/金伯利/分形硅/光栅石/单极磁石/天然铜）；与类型判定取并集。").Value;
                string mediterraneanNameKeywords = cfg.Bind("Features", "Worldgen.MediterraneanNameKeywords", "地中海,mediterranean",
                    "主题名关键词（DisplayName/Name/SID 任一命中即视为地中海类型）。").Value;
                RareVeinPolicy.Configure(onlyMediterraneanRareVeins, rareVeinMinType, mediterraneanByDistribute,
                    mediterraneanByPlanetType, mediterraneanThemes, rareVeinProducts, mediterraneanNameKeywords);

                if (!Enabled)
                {
                    Plugin.Log.LogInfo("[Worldgen] 已禁用（EnableWorldgen=false），不安装任何补丁。");
                    return;
                }

                // P0：存档标记。本 MOD 的固定 6 轨档必须能在读档时被识别并重建同样布局，
                // 否则 GameData.Import 里 ImportRuntimeData 找不到非 4 轨的 astroId → 字节流错位坏档。
                bool saveFlagReady = WorldgenSaveFlag.InstallPatches(harmony);
                if (!saveFlagReady)
                {
                    // 没有标记就不能安全地生成 6 轨档（存盘后读不回来）→ 宁可关闭固定开局星系。
                    Plugin.Log.LogError("[Worldgen] 存档标记补丁未就绪 → 自动关闭固定开局星系（§6.3）；矿脉改造仍生效。");
                    BirthGalaxy.Configure(false, themeOverrides, moveAsterBelt);
                }

                VeinRule[] table = WorldgenRules.Get(_tableName);
                Plugin.Log.LogInfo(string.Format(
                    "[Worldgen] 安装中：Table={0}（{1}）Mode={2} Verbose={3}",
                    _tableName, WorldgenRules.Describe(table), _replaceMode ? "Replace" : "AddOnly", Verbose));
                Plugin.Log.LogInfo("[Worldgen] 稀有矿过滤（§6.2）：" + RareVeinPolicy.DescribeConfig());

                MethodInfo createGalaxy = null;
                try
                {
                    // v0.10.35 实际签名：public static GalaxyData CreateGalaxy(GameDesc gameDesc)
                    createGalaxy = AccessTools.Method(typeof(UniverseGen), "CreateGalaxy",
                        new Type[1] { typeof(GameDesc) });
                    if (createGalaxy == null)
                    {
                        createGalaxy = AccessTools.Method(typeof(UniverseGen), "CreateGalaxy");
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[Worldgen] 反射查找 CreateGalaxy 失败：" + ex.Message);
                }
                if (createGalaxy == null)
                {
                    Plugin.Log.LogError("[Worldgen] 找不到 UniverseGen.CreateGalaxy，新宇宙识别补丁未安装（本特性全部失效）。");
                    return;
                }
                MethodInfo galaxyPrefix = AccessTools.Method(typeof(WorldgenPatches), "CreateGalaxyPrefix");
                MethodInfo galaxyPostfix = AccessTools.Method(typeof(WorldgenPatches), "CreateGalaxyPostfix");
                if (galaxyPostfix == null)
                {
                    Plugin.Log.LogError("[Worldgen] 找不到补丁方法 WorldgenPatches.CreateGalaxyPostfix，安装中止。");
                    return;
                }
                harmony.Patch(createGalaxy,
                    prefix: galaxyPrefix == null ? null : new HarmonyMethod(galaxyPrefix),
                    postfix: new HarmonyMethod(galaxyPostfix));

                // 读档 vs 开新档判定：读档时游戏也会走 UniverseGen.CreateGalaxy（用存档 GameDesc 重建星系），
                // 必须跳过布局/矿脉改造，否则旧存档行星数据与新布局不匹配会卡在「等待宇宙重启」。
                try
                {
                    MethodInfo import = AccessTools.Method(typeof(GameData), "Import",
                        new Type[1] { typeof(System.IO.BinaryReader) });
                    MethodInfo newGame = AccessTools.Method(typeof(GameData), "NewGame",
                        new Type[1] { typeof(GameDesc) });
                    MethodInfo importPrefix = AccessTools.Method(typeof(WorldgenPatches), "ImportPrefix");
                    MethodInfo importPostfix = AccessTools.Method(typeof(WorldgenPatches), "ImportPostfix");
                    MethodInfo newGamePrefix = AccessTools.Method(typeof(WorldgenPatches), "NewGamePrefix");
                    if (import != null && importPrefix != null)
                    {
                        harmony.Patch(import,
                            prefix: new HarmonyMethod(importPrefix),
                            postfix: importPostfix == null ? null : new HarmonyMethod(importPostfix));
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[Worldgen] 找不到 GameMain.Import，读档判定退回调用栈探测。");
                    }
                    if (newGame != null && newGamePrefix != null)
                    {
                        harmony.Patch(newGame, prefix: new HarmonyMethod(newGamePrefix));
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[Worldgen] 找不到 GameMain.NewGame，开新档判定退回调用栈探测。");
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[Worldgen] 安装读档/新档判定补丁失败（退回调用栈探测）：" + ex.Message);
                }

                // v0.3.4：旧档星球改名清理。游戏在 GamePrefsData.EarlyRestore()/Restore() 里会把
                // 存档的 astroNameOverride 重新写回 PlanetData.overrideName，所以除了 GameData.Import
                // 后置之外，这两个钩子也要挂后置再清一次（否则旧名会「复活」）。
                try
                {
                    MethodInfo prefsEarly = AccessTools.Method(typeof(GamePrefsData), "EarlyRestore", new Type[0]);
                    MethodInfo prefsRestore = AccessTools.Method(typeof(GamePrefsData), "Restore", new Type[0]);
                    MethodInfo earlyPost = AccessTools.Method(typeof(WorldgenPatches), "PrefsEarlyRestorePostfix");
                    MethodInfo restorePost = AccessTools.Method(typeof(WorldgenPatches), "PrefsRestorePostfix");
                    bool earlyOk = prefsEarly != null && earlyPost != null;
                    bool restoreOk = prefsRestore != null && restorePost != null;
                    if (earlyOk)
                    {
                        harmony.Patch(prefsEarly, postfix: new HarmonyMethod(earlyPost));
                    }
                    if (restoreOk)
                    {
                        harmony.Patch(prefsRestore, postfix: new HarmonyMethod(restorePost));
                    }
                    if (earlyOk || restoreOk)
                    {
                        Plugin.Log.LogInfo(string.Format(
                            "[Worldgen] 旧档改名清理补丁已应用：EarlyRestore={0} Restore={1}", earlyOk, restoreOk));
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[Worldgen] 找不到 GamePrefsData.EarlyRestore/Restore，旧档改名清理只在 Import 后置执行一次。");
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[Worldgen] 安装旧档改名清理补丁失败（不影响加载）：" + ex.Message);
                }

                MethodInfo summarize = AccessTools.Method(typeof(PlanetData), "SummarizeVeinGroups", new Type[0]);
                if (summarize == null)
                {
                    Plugin.Log.LogError("[Worldgen] 找不到 PlanetData.SummarizeVeinGroups，矿脉注入补丁未安装。");
                    return;
                }
                MethodInfo summarizePrefix = AccessTools.Method(typeof(WorldgenPatches), "SummarizeVeinGroupsPrefix");
                MethodInfo summarizePostfix = AccessTools.Method(typeof(WorldgenPatches), "SummarizeVeinGroupsPostfix");
                if (summarizePrefix == null || summarizePostfix == null)
                {
                    Plugin.Log.LogError("[Worldgen] 找不到 SummarizeVeinGroups 的补丁方法，安装中止。");
                    return;
                }
                harmony.Patch(summarize,
                    prefix: new HarmonyMethod(summarizePrefix),
                    postfix: new HarmonyMethod(summarizePostfix));

                // §6.2 / §22.8⑦：工厂加载后的诊断校验（只读，不修改 factory 数据）。
                // 真正的稀有矿移除在生成阶段（SummarizeVeinGroups 前缀）完成——那时工厂还不存在，
                // 改的是 PlanetRawData.veinPool，PlanetFactory.Init 会整体拷进工厂并随存档持久化。
                // 挂 NotifyFactoryLoaded 只为实机核对「星球 id / theme / 是否地中海 / 移除 N 组 / factory 残留」。
                MethodInfo notifyFactoryLoaded = AccessTools.Method(typeof(PlanetData), "NotifyFactoryLoaded", new Type[0]);
                MethodInfo factoryLoadedPostfix = AccessTools.Method(typeof(WorldgenPatches), "NotifyFactoryLoadedPostfix");
                bool factoryDiagPatched = false;
                if (notifyFactoryLoaded == null || factoryLoadedPostfix == null)
                {
                    Plugin.Log.LogWarning("[Worldgen] 找不到 PlanetData.NotifyFactoryLoaded，工厂加载诊断日志未安装（稀有矿过滤仍在生成阶段生效）。");
                }
                else
                {
                    harmony.Patch(notifyFactoryLoaded, postfix: new HarmonyMethod(factoryLoadedPostfix));
                    factoryDiagPatched = true;
                }

                // 固定开局星系：StarGen.CreateStarPlanets 的 Postfix（只在 star.index==0 且正在生成新宇宙/读档重建时生效）。
                bool birthSystemPatched = false;
                if (fixedBirthSystem && saveFlagReady)
                {
                    MethodInfo createStarPlanets = AccessTools.Method(typeof(StarGen), "CreateStarPlanets",
                        new Type[3] { typeof(GalaxyData), typeof(StarData), typeof(GameDesc) });
                    MethodInfo starPostfix = AccessTools.Method(typeof(WorldgenPatches), "CreateStarPlanetsPostfix");
                    if (createStarPlanets == null || starPostfix == null)
                    {
                        Plugin.Log.LogError("[Worldgen] 找不到 StarGen.CreateStarPlanets 或其补丁方法，固定开局星系未启用（矿脉改造仍然生效）。");
                    }
                    else
                    {
                        harmony.Patch(createStarPlanets, postfix: new HarmonyMethod(starPostfix));
                        birthSystemPatched = true;
                        Plugin.Log.LogInfo("[Worldgen] 固定开局星系布局：" + BirthGalaxy.DescribeLayout());
                        if (!string.IsNullOrEmpty(themeOverrides))
                        {
                            Plugin.Log.LogInfo("[Worldgen] 主题覆盖配置：" + themeOverrides);
                        }
                    }
                }

                Plugin.Log.LogInfo(string.Format(
                    "[Worldgen] 补丁已应用：UniverseGen.CreateGalaxy + PlanetData.SummarizeVeinGroups{0}{1}。",
                    factoryDiagPatched ? " + PlanetData.NotifyFactoryLoaded（诊断）" : "",
                    birthSystemPatched ? " + StarGen.CreateStarPlanets" : ""));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] Install 失败：" + ex);
            }
        }

        // ================= 补丁回调 =================

        /// <summary>Prefix UniverseGen.CreateGalaxy：标记「正在生成新宇宙 / 正在按存档标记重建」。</summary>
        internal static void OnGalaxyCreationStarting()
        {
            // 调用方判定：优先用 GameMain.NewGame / GameMain.Import 前缀置的标记（确定性），
            // 没有标记时才退回调用栈探测（例如预览/沙盒等非常规入口）。
            _isSaveLoad = _callerKnown ? _isSaveLoad : DetectSaveLoadByCallStack();

            // P0：读档时不能一律跳过布局重建。存档尾部有本 MOD 的世界生成标记且 fixedLayout=1 时，
            // 必须重建与存档相同的固定 6 轨，否则 GameData.Import 里 ImportRuntimeData 找不到 astroId → 坏档。
            bool savedFixedLayout = _isSaveLoad && WorldgenSaveFlag.SavedFixedLayout;
            _rebuildSavedLayout = Enabled && savedFixedLayout;
            _generatingNewUniverse = Enabled && (!_isSaveLoad || _rebuildSavedLayout);

            if (Enabled && Verbose)
            {
                Plugin.Log.LogInfo("[Worldgen] CreateGalaxy 调用栈：" + DescribeCallStack()
                    + "；判定=" + (_isSaveLoad ? "读档" : "新宇宙")
                    + (_isSaveLoad ? ("；存档标记 fixedLayout=" + (savedFixedLayout ? 1 : 0)) : ""));
            }
            if (_isSaveLoad && Enabled)
            {
                if (_rebuildSavedLayout)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[Worldgen] 读档：检测到本 MOD 存档标记（homePlanetCount={0}）→ 按存档标记重建固定 6 轨（与新建档同一套 BirthGalaxy/主题解析）。"
                        + "当前配置 Table={1} Mode={2} ThemeOverrides=\"{3}\"；若改过配置，矿脉/主题可能与存档时不同（矿脉以存档工厂数据为准）。",
                        WorldgenSaveFlag.SavedHomePlanetCount, _tableName,
                        _replaceMode ? "Replace" : "AddOnly", _themeOverridesText));
                }
                else
                {
                    Plugin.Log.LogInfo("[Worldgen] 读取存档（GameMain.Import）：未检测到本 MOD 世界生成标记（原版旧档）→ 跳过开局星系重建、矿脉注入与稀有矿过滤（§16.1 旧档不补刷、不删不补），保持存档原样。");
                }
            }
            BirthGalaxy.OnNewUniverseStarting();
        }

        /// <summary>
        /// v0.10.35 实测：读档时 GameMain.Import 会先置 DSPGame.LoadFile="" 再调用 CreateGalaxy，
        /// 所以不能用 LoadFile 判断。这里看调用栈：Import（读档）→ 跳过；NewGame（开新档）→ 生效。
        /// </summary>
        private static bool DetectSaveLoadByCallStack()
        {
            try
            {
                var trace = new System.Diagnostics.StackTrace();
                for (int i = 0; i < trace.FrameCount && i < 10; i++)
                {
                    MethodBase method = trace.GetFrame(i).GetMethod();
                    if (method == null || method.DeclaringType != typeof(GameData))
                    {
                        continue;
                    }
                    if (method.Name == "Import")
                    {
                        return true;
                    }
                    if (method.Name == "NewGame")
                    {
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Worldgen] 调用栈判定失败（按新宇宙处理）：" + ex.Message);
            }
            return false;
        }

        /// <summary>调试用：把当前调用栈前若干帧拼成一行日志，用于定位 CreateGalaxy 的真实调用方。</summary>
        private static string DescribeCallStack()
        {
            try
            {
                var trace = new System.Diagnostics.StackTrace();
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < trace.FrameCount && i < 8; i++)
                {
                    MethodBase method = trace.GetFrame(i).GetMethod();
                    if (method == null)
                    {
                        continue;
                    }
                    if (sb.Length > 0)
                    {
                        sb.Append(" <- ");
                    }
                    sb.Append(method.DeclaringType == null ? "?" : method.DeclaringType.Name);
                    sb.Append('.');
                    sb.Append(method.Name);
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "(stack 不可用：" + ex.Message + ")";
            }
        }

        /// <summary>Postfix StarGen.CreateStarPlanets：母星系（star.index == 0）重建为 §6.3 的 6 轨。</summary>
        internal static void OnStarPlanetsCreated(StarData star, GameDesc gameDesc)
        {
            try
            {
                if (!Enabled || !_generatingNewUniverse || star == null || star.index != 0)
                {
                    return;
                }
                if (_rebuildSavedLayout)
                {
                    // 读档：即使当前 Worldgen.FixedBirthSystem=false 也必须重建（匹配存档形状），否则必坏档。
                    BirthGalaxy.RebuildForSavedLayout(star, gameDesc);
                }
                else
                {
                    BirthGalaxy.Rebuild(star, gameDesc);
                }
            }
            catch (Exception ex)
            {
                // 布局重建失败时保持原版 4 颗行星：矿脉改造仍按 birthPlanetId 生效，不影响开档。
                Plugin.Log.LogError("[Worldgen] 固定开局星系重建失败（已回退到原版布局）：" + ex);
            }
        }

        /// <summary>Postfix UniverseGen.CreateGalaxy：只在新建宇宙时置位标记。</summary>
        internal static void OnGalaxyCreated(GalaxyData galaxy)
        {
            try
            {
                _generatingNewUniverse = false;
                if (_isSaveLoad)
                {
                    // P0：读档时按存档标记决定是否重建固定 6 轨（重建在 CreateStarPlanets Postfix 里已完成）。
                    bool requestedRebuild = _rebuildSavedLayout;
                    bool rebuiltLayout = requestedRebuild && BirthGalaxy.LastRebuildSucceeded;
                    _rebuildSavedLayout = false;

                    // 读档不重跑 §6.5 规则表注入：出生星矿脉以存档里的工厂数据为准，避免与存档不一致。
                    // （_pendingUniverse=false 只关闭注入；稀有矿过滤由下面的 _pendingGalaxy 单独控制。）
                    _pendingUniverse = false;

                    // 本 MOD 存档：读档后落地/扫描会重新生成 raw（vanilla 矿脉），继续做稀有矿过滤，
                    // 让「稀有矿只在地中海」在读档后的星球上也成立；原版旧档（无标记）保持零影响（§16.1）。
                    bool continueRareFilter = WorldgenSaveFlag.SavedRareFilter && RareVeinPolicy.Enabled;
                    if (continueRareFilter && galaxy != null)
                    {
                        _pendingGalaxy = galaxy;
                        _pendingBirthPlanetId = galaxy.birthPlanetId;
                        Plugin.Log.LogInfo("[Worldgen] 读档：本 MOD 存档标记允许继续做稀有矿过滤（只删非地中海星球的稀有矿；不重新注入 §6.5 矿表，矿脉以存档为准）。");
                    }
                    else
                    {
                        _pendingGalaxy = null;
                    }
                    // 本档是否「本 MOD 世界生成的产物」：固定 6 轨重建过 或 保存时开启了稀有矿过滤。
                    ModWorldgenSaveOrigin = requestedRebuild || WorldgenSaveFlag.SavedRareFilter;
                    WorldgenSaveFlag.ClearAfterUse();
                    ResetRareState();

                    if (requestedRebuild)
                    {
                        if (rebuiltLayout)
                        {
                            Plugin.Log.LogInfo("[Worldgen] 读档：固定 6 轨布局已重建，等待存档 runtime/工厂数据导入。");
                        }
                        else
                        {
                            Plugin.Log.LogError("[Worldgen] 读档：固定 6 轨布局重建失败（主题解析/配置异常）→ 存档形状不匹配，读档可能失败；可用 Worldgen.ThemeOverrides 显式指定主题后重试。");
                        }
                    }
                    return;
                }
                if (!Enabled || galaxy == null)
                {
                    return;
                }
                _pendingGalaxy = galaxy;
                _pendingBirthPlanetId = galaxy.birthPlanetId;
                _injectionAttempts = 0;
                _pendingUniverse = true;
                ModWorldgenSaveOrigin = true;
                ResetRareState();

                if (Verbose)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[Worldgen] 检测到新宇宙：seed={0} birthPlanetId={1}（规则表 {2}，{3}）",
                        galaxy.seed, galaxy.birthPlanetId, _tableName, _replaceMode ? "Replace" : "AddOnly"));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] OnGalaxyCreated 失败：" + ex);
            }
        }

        /// <summary>
        /// Prefix PlanetData.SummarizeVeinGroups：聚合前改写 raw 矿脉池。这是本工程唯一被验证过的矿脉注入点
        /// （见 NOTES §2/§4.1）：此时工厂尚未创建，改的是 PlanetRawData.veinPool，
        /// 随后的 SummarizeVeinGroups / PlanetFactory.Init / 哈希 / 矿机 / 存档全部自动继承。
        ///  * 出生星球（地中海）：按 §6.5 规则表注入（原有逻辑）；
        ///  * 其他星球：§6.2 稀有矿只在地中海 → 移除稀有矿、保留普通矿（本阶段新增）。
        /// 只处理「本次会话新建的那个 GalaxyData 实例」里的星球；读档出来的星系是另一个实例，天然跳过。
        /// </summary>
        internal static void BeforeSummarizeVeinGroups(PlanetData planet)
        {
            try
            {
                if (!Enabled || planet == null)
                {
                    return;
                }

                // 新宇宙判据：GalaxyData 实例引用（读旧档会反序列化出另一个实例）→ 不在本次新宇宙的直接跳过。
                // 注意：本 MOD 存档读档后 _pendingGalaxy 也会指向该实例（允许继续稀有矿过滤），此时 _pendingUniverse=false。
                GalaxyData galaxy = planet.galaxy;
                GalaxyData pending = _pendingGalaxy;
                if (galaxy == null || pending == null || !ReferenceEquals(galaxy, pending))
                {
                    return;
                }

                // §6.2：非出生星球 —— 稀有矿只在「地中海类型」星球生成，其他星球在这里过滤 raw 池。
                if (planet.id != _pendingBirthPlanetId)
                {
                    TryFilterRareVeins(planet);
                    return;
                }

                // 出生星球（地中海）：§6.5 规则表注入（幂等 / 重试上限见 _pendingUniverse）。
                if (!_pendingUniverse)
                {
                    return;
                }

                PlanetRawData raw = planet.data;
                if (raw != null && HasInjectionMarker(raw))
                {
                    // 已经带着我们的矿脉了（幂等）；工厂创建后状态就已固化，可以停止跟踪。
                    if (planet.factory != null)
                    {
                        _pendingUniverse = false;
                    }
                    return;
                }

                if (_injectionAttempts >= MaxInjectionAttempts)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Worldgen] 出生星球 id={0} 已尝试注入 {1} 次仍未生效，停止重试。", planet.id, _injectionAttempts));
                    _pendingUniverse = false;
                    return;
                }

                _injectionAttempts++;
                InjectBirthPlanetVeins(planet);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] BeforeSummarizeVeinGroups 失败（已隔离，游戏继续）：" + ex);
            }
        }

        /// <summary>veinPool 里是否已有本 MOD 独有的矿脉产物（天然铜 6180）。</summary>
        private static bool HasInjectionMarker(PlanetRawData raw)
        {
            int cursor = raw.veinCursor;
            VeinData[] pool = raw.veinPool;
            if (pool == null)
            {
                return false;
            }
            if (cursor > pool.Length)
            {
                cursor = pool.Length;
            }
            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].productId == InjectionMarkerProductId)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Postfix PlanetData.SummarizeVeinGroups：打印汇总核对日志（只对刚注入的星球）。</summary>
        internal static void AfterSummarizeVeinGroups(PlanetData planet)
        {
            try
            {
                if (!_awaitSummaryLog || planet == null || planet.id != _awaitSummaryPlanetId)
                {
                    return;
                }
                _awaitSummaryLog = false;

                VeinGroup[] groups = planet.veinGroups;
                PlanetRawData raw = planet.data;
                if (groups == null || raw == null || raw.veinPool == null)
                {
                    Plugin.Log.LogWarning("[Worldgen] 汇总后 veinGroups / veinPool 为 null，无法核对。");
                    return;
                }

                // 按「产物 item」聚合（比按 EVeinType 更有信息量：天然铜与黄铜矿同属 Copper 类型，只能靠 productId 区分）
                SortedDictionary<int, long> amountByProduct = new SortedDictionary<int, long>();
                SortedDictionary<int, int> cellsByProduct = new SortedDictionary<int, int>();
                SortedDictionary<int, List<int>> groupsByProduct = new SortedDictionary<int, List<int>>();
                int cursor = raw.veinCursor;
                if (cursor > raw.veinPool.Length)
                {
                    cursor = raw.veinPool.Length;
                }
                for (int i = 1; i < cursor; i++)
                {
                    VeinData vein = raw.veinPool[i];
                    if (vein.amount <= 0)
                    {
                        continue;
                    }
                    int pid = vein.productId;
                    long amount;
                    amountByProduct.TryGetValue(pid, out amount);
                    amountByProduct[pid] = amount + vein.amount;
                    int cells;
                    cellsByProduct.TryGetValue(pid, out cells);
                    cellsByProduct[pid] = cells + 1;
                    List<int> gs;
                    if (!groupsByProduct.TryGetValue(pid, out gs))
                    {
                        gs = new List<int>(4);
                        groupsByProduct[pid] = gs;
                    }
                    int gidx = vein.groupIndex;
                    if (!gs.Contains(gidx))
                    {
                        gs.Add(gidx);
                    }
                }

                int nonEmptyGroups = 0;
                long groupTotal = 0L;
                for (int i = 1; i < groups.Length; i++)
                {
                    if (groups[i].isNull)
                    {
                        continue;
                    }
                    nonEmptyGroups++;
                    groupTotal += groups[i].amount;
                }

                StringBuilder sb = new StringBuilder();
                long productTotal = 0L;
                foreach (KeyValuePair<int, long> pair in amountByProduct)
                {
                    int cells;
                    cellsByProduct.TryGetValue(pair.Key, out cells);
                    List<int> gs = groupsByProduct[pair.Key];
                    productTotal += pair.Value;
                    if (sb.Length > 0)
                    {
                        sb.Append(" | ");
                    }
                    sb.Append("产物").Append(pair.Key).Append(" = ").Append(pair.Value.ToString("N0"))
                      .Append("（").Append(cells).Append(" 细胞 / ").Append(gs.Count).Append(" 组）");
                }
                sb.Append(" | 产物品类合计 ").Append(productTotal.ToString("N0"));

                Plugin.Log.LogInfo(string.Format(
                    "[Worldgen] 出生星球矿脉汇总：veinGroups {0} 组 / {1:N0}；veinPool {2} 细胞 → {3}",
                    nonEmptyGroups, groupTotal, cursor - 1, sb.ToString()));

                VeinRule[] expectedRules = WorldgenRules.Get(_tableName);
                int expectedCount = expectedRules == null ? 0 : expectedRules.Length;
                if (groupsByProduct.Count != expectedCount)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Worldgen] 产物品类数 {0} 与规则表条数 {1} 不一致（可能有个别规则被跳过，或被原版矿脉覆盖）。",
                        groupsByProduct.Count, expectedCount));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] AfterSummarizeVeinGroups 失败：" + ex);
            }
        }

        // ================= §6.2 稀有矿过滤（生成阶段）=================

        /// <summary>
        /// 非出生星球：在聚合前把 raw 池里的稀有矿去掉（普通矿保留）。幂等，可被反复调用。
        /// 地中海类型（非出生星球）保留其原版珍奇矿；本轮不复制 §6.5 矿表（设计参数，留待后续阶段）。
        /// 任何异常都不会让 raw 半改（两阶段提交在 RareVeinPolicy.FilterRaw 内）。
        /// </summary>
        private static void TryFilterRareVeins(PlanetData planet)
        {
            if (!RareVeinPolicy.Enabled)
            {
                return;
            }
            PlanetRawData raw = planet.data;
            if (raw == null || raw.veinPool == null)
            {
                return;
            }

            RareVeinPolicy.MedVerdict verdict = RareVeinPolicy.Evaluate(planet);
            if (verdict.Is)
            {
                LogRareStage(planet, verdict, null);
                return;
            }

            RareFilterStat stat;
            try
            {
                stat = RareVeinPolicy.FilterRaw(raw);
            }
            catch (Exception ex)
            {
                // 过滤失败时 raw 保持原样（FilterRaw 两阶段提交），稀有矿会留在该星球；只报错不崩。
                Plugin.Log.LogError("[Worldgen] 稀有矿过滤失败（raw 未改动，游戏继续）：" + ex);
                return;
            }
            if (stat == null || stat.OriginalCells == 0)
            {
                return;
            }

            lock (_rareStateLock)
            {
                RareFilterStat existing;
                if (_rareStats.TryGetValue(planet.id, out existing))
                {
                    existing.Merge(stat);
                    stat = existing;
                }
                else
                {
                    stat.RunCount = 1;
                    _rareStats[planet.id] = stat;
                }
            }
            LogRareStage(planet, verdict, stat);
        }

        /// <summary>生成阶段过滤日志：首次必打（有移除时），其余受 Verbose 控制，避免重算刷屏。</summary>
        private static void LogRareStage(PlanetData planet, RareVeinPolicy.MedVerdict verdict, RareFilterStat stat)
        {
            if (stat == null)
            {
                if (!Verbose)
                {
                    return;
                }
                bool firstMed;
                lock (_rareStateLock)
                {
                    firstMed = _rareStageLogged.Add(planet.id);
                }
                if (firstMed)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[Worldgen] 稀有矿过滤：星球 id={0} {1} 是否地中海=是（{2}）→ 保留珍奇矿（本轮不复制 §6.5 矿表）。",
                        planet.id, RareVeinPolicy.DescribePlanet(planet), verdict.Reason));
                }
                return;
            }

            bool first;
            lock (_rareStateLock)
            {
                first = _rareStageLogged.Add(planet.id);
            }
            if (!first && !Verbose)
            {
                return;
            }

            string message = string.Format(
                "[Worldgen] 稀有矿过滤（生成阶段）：星球 id={0} {1} 是否地中海=否（{2}）→ 移除稀有矿 {3} 组 / {4} 细胞 / {5:N0}；保留普通矿 {6} 组 / {7} 细胞。",
                planet.id, RareVeinPolicy.DescribePlanet(planet), verdict.Reason,
                stat.RemovedGroups, stat.RemovedCells, stat.RemovedAmount, stat.KeptGroups, stat.KeptCells);
            if (stat.RemovedCells == 0)
            {
                message += "（本次生成没有稀有矿，raw 未改动）";
            }
            if (first)
            {
                Plugin.Log.LogInfo(message);
            }
            else
            {
                Plugin.Log.LogInfo(message + "【重算第 " + stat.RunCount + " 次】");
            }

            if (Verbose && stat.RemovedByProduct.Count > 0)
            {
                Plugin.Log.LogInfo("[Worldgen] 稀有矿明细（已移除）：" + RareVeinPolicy.DescribeRemovedProducts(stat));
            }
        }

        /// <summary>
        /// Postfix PlanetData.NotifyFactoryLoaded（facting 完成、矿脉模型/哈希都已建好）：只读校验 + 诊断日志。
        /// 真正的移除在生成阶段完成（那时工厂还不存在）；这里不改任何 factory 数据，
        /// 只在「非地中海星球仍残留稀有矿」时告警（通常意味着该数据早于补丁生效，属旧档口径）。
        /// </summary>
        internal static void OnFactoryLoaded(PlanetData planet)
        {
            try
            {
                if (!Enabled || planet == null || planet.factory == null)
                {
                    return;
                }

                RareVeinPolicy.MedVerdict verdict = RareVeinPolicy.Evaluate(planet);
                int rareGroups;
                int rareCells;
                long rareAmount;
                int normalGroups;
                int normalCells;
                RareVeinPolicy.CountFactoryVeins(planet.factory.veinPool, planet.factory.veinCursor,
                    out rareGroups, out rareCells, out rareAmount, out normalGroups, out normalCells);

                GalaxyData galaxy = planet.galaxy;
                GalaxyData tracked = _pendingGalaxy;
                bool inNewUniverse = galaxy != null && tracked != null && ReferenceEquals(galaxy, tracked);
                if (!inNewUniverse)
                {
                    // 旧档 / 读档：完全不碰（§16.1），每个星球只提示一次，避免刷屏。
                    if (Verbose)
                    {
                        bool firstOther;
                        lock (_rareStateLock)
                        {
                            firstOther = _factoryLoggedOther.Add(planet.id);
                        }
                        if (firstOther)
                        {
                            Plugin.Log.LogInfo(string.Format(
                                "[Worldgen] 工厂加载：星球 id={0} {1} 不属于本次新宇宙（旧档/读档）→ 保持原样；factory 稀有矿 {2} 组 / {3} 细胞。",
                                planet.id, RareVeinPolicy.DescribePlanet(planet), rareGroups, rareCells));
                        }
                    }
                    return;
                }

                RareFilterStat stat = null;
                lock (_rareStateLock)
                {
                    _rareStats.TryGetValue(planet.id, out stat);
                }

                string action;
                if (!RareVeinPolicy.Enabled)
                {
                    action = "稀有矿过滤未启用";
                }
                else if (verdict.Is && planet.id == _pendingBirthPlanetId)
                {
                    action = _pendingUniverse
                        ? "出生星球：按 §6.5 注入规则表（珍奇矿允许，不参与过滤）"
                        : "出生星球（读档）：矿脉以存档为准，未重新注入 §6.5 矿表";
                }
                else if (verdict.Is)
                {
                    action = "地中海类型：保留珍奇矿（本轮不复制 §6.5 矿表）";
                }
                else if (stat != null && stat.RunCount > 0)
                {
                    action = string.Format("生成阶段已移除稀有矿 {0} 组 / {1} 细胞 / {2:N0}（过滤 {3} 次）",
                        stat.RemovedGroups, stat.RemovedCells, stat.RemovedAmount, stat.RunCount);
                }
                else
                {
                    action = "生成阶段未记录到过滤（可能为气态巨星或矿脉池为空）";
                }

                Plugin.Log.LogInfo(string.Format(
                    "[Worldgen] 工厂加载：星球 id={0} {1} 是否地中海={2}（{3}）→ {4}；factory 稀有矿 {5} 组 / {6} 细胞 / {7:N0}；普通矿 {8} 组 / {9} 细胞。",
                    planet.id, RareVeinPolicy.DescribePlanet(planet), verdict.Is ? "是" : "否", verdict.Reason,
                    action, rareGroups, rareCells, rareAmount, normalGroups, normalCells));

                if (RareVeinPolicy.Enabled && !verdict.Is && rareCells > 0 && planet.type != EPlanetType.Gas)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Worldgen] ⚠ 星球 id={0} 非地中海但 factory 仍有 {1} 组稀有矿：若为读档前旧生成结果属预期（§16.1 旧档不回溯）；新宇宙内出现请上报 Lead。",
                        planet.id, rareGroups));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] 工厂加载诊断失败（已隔离，游戏继续）：" + ex);
            }
        }

        /// <summary>开新宇宙 / 读档时清空稀有矿过滤统计（同一进程内第二次开档不会读到上一次的数）。</summary>
        private static void ResetRareState()
        {
            lock (_rareStateLock)
            {
                _rareStats.Clear();
                _rareStageLogged.Clear();
                _factoryLoggedOther.Clear();
            }
        }

        // ================= 注入实现 =================

        private static void InjectBirthPlanetVeins(PlanetData planet)
        {
            PlanetRawData raw = planet.data;
            if (raw == null || raw.veinPool == null)
            {
                Plugin.Log.LogError("[Worldgen] 出生星球 raw data / veinPool 为 null，放弃注入。");
                return;
            }
            if (planet.type == EPlanetType.Gas)
            {
                Plugin.Log.LogWarning("[Worldgen] 出生星球是气态巨星（异常状态），放弃注入。");
                _pendingUniverse = false;
                return;
            }

            VeinRule[] table = WorldgenRules.Get(_tableName);
            if (table == null || table.Length == 0)
            {
                Plugin.Log.LogError("[Worldgen] 规则表为空，放弃注入。");
                return;
            }

            // ---- 阶段 1：在内存里把所有细胞算好（此阶段绝不改动 raw data）----
            int oldCursor = raw.veinCursor;
            int droppedCells = 0;
            long droppedAmount = 0L;
            if (_replaceMode)
            {
                for (int i = 1; i < oldCursor; i++)
                {
                    if (raw.veinPool[i].amount > 0)
                    {
                        droppedCells++;
                        droppedAmount += raw.veinPool[i].amount;
                    }
                }
            }

            int startGroup = _replaceMode ? 0 : MaxGroupIndex(raw);
            System.Random rng = new System.Random(planet.seed ^ 0x4D44);
            List<VeinData> pending = new List<VeinData>(256);
            StringBuilder detail = new StringBuilder();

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

                long baseAmount = rule.AmountPerGroup / rule.CellsPerGroup;
                long remainder = rule.AmountPerGroup % rule.CellsPerGroup;

                for (int g = 0; g < rule.Groups; g++)
                {
                    groupCursor++;
                    Vector3 anchor = PickAnchor(planet, rule, g);

                    int groupCells = 0;
                    for (int c = 0; c < rule.CellsPerGroup; c++)
                    {
                        long amount = baseAmount + (c == 0 ? remainder : 0L);
                        if (amount < 1L)
                        {
                            amount = 1L; // 引擎侧有 amount 下限概念（原版最小 20），这里不追求精确下限
                        }

                        Vector3 pos = FindLandPosition(planet, raw, rng, anchor, rule.NearLanding ? NearLandingSpread : FarSpread);

                        VeinData vein = default(VeinData);
                        vein.type = veinType;
                        vein.groupIndex = (short)groupCursor;
                        vein.amount = (int)amount;
                        vein.productId = rule.ProductId;
                        vein.modelIndex = (short)(modelBase + (modelCount > 0 ? rng.Next(modelCount) : 0));
                        vein.pos = pos;

                        try
                        {
                            raw.EraseVegetableAtPoint(pos);
                        }
                        catch
                        {
                            // 植被清理是观感优化，失败不影响矿脉
                        }

                        pending.Add(vein);
                        groupCells++;
                    }

                    if (Verbose)
                    {
                        detail.AppendFormat("[{0} {1}组#{2} 产物{3} 细胞{4} 储量{5:N0}]",
                            rule.Label, r, g, rule.ProductId, groupCells, rule.AmountPerGroup);
                    }
                }
            }

            if (pending.Count == 0)
            {
                Plugin.Log.LogError("[Worldgen] 一个细胞都没生成（规则全部无效），放弃注入以保护存档。");
                return;
            }

            // ---- 阶段 2：提交（到这里几乎不可能再失败）----
            if (_replaceMode)
            {
                raw.veinCursor = 1;
            }
            for (int i = 0; i < pending.Count; i++)
            {
                raw.AddVeinData(pending[i]);
            }

            _awaitSummaryPlanetId = planet.id;
            _awaitSummaryLog = true;

            long keptAmount = 0L;
            if (!_replaceMode)
            {
                for (int i = 1; i < oldCursor; i++)
                {
                    keptAmount += raw.veinPool[i].amount;
                }
            }

            Plugin.Log.LogInfo(string.Format(
                "[Worldgen] 出生星球 id={0} seed={1} 注入完成：{2} 组 / {3} 细胞，总储量 {4:N0}"
                + "；模式={5}；丢弃原版 {6} 细胞 / {7:N0} 储量；保留原版 {8:N0} 储量。",
                planet.id, planet.seed, groupCursor - startGroup, pending.Count,
                SumPendingAmount(pending), _replaceMode ? "Replace" : "AddOnly",
                droppedCells, droppedAmount, keptAmount));

            if (Verbose && detail.Length > 0)
            {
                Plugin.Log.LogInfo("[Worldgen] 明细：" + detail.ToString());
            }
        }

        private static long SumPendingAmount(List<VeinData> pending)
        {
            long total = 0L;
            for (int i = 0; i < pending.Count; i++)
            {
                total += pending[i].amount;
            }
            return total;
        }

        private static int MaxGroupIndex(PlanetRawData raw)
        {
            int max = 0;
            int cursor = raw.veinCursor;
            for (int i = 1; i < cursor; i++)
            {
                int groupIndex = raw.veinPool[i].groupIndex;
                if (groupIndex > max)
                {
                    max = groupIndex;
                }
            }
            return max;
        }

        /// <summary>近出生点的规则用原版出生点坐标做锚方向；其余返回零向量（纯随机落点）。</summary>
        private static Vector3 PickAnchor(PlanetData planet, VeinRule rule, int groupOrdinal)
        {
            if (!rule.NearLanding)
            {
                return Vector3.zero;
            }

            Vector3 anchor;
            if (rule.ProductId == WorldgenRules.ItemNaturalCopper)
            {
                anchor = planet.birthResourcePoint1;
            }
            else if (rule.ProductId == WorldgenRules.ItemMeteoricIron)
            {
                anchor = planet.birthResourcePoint0;
            }
            else
            {
                anchor = planet.birthPoint;
            }

            if (anchor.sqrMagnitude < 1e-6f)
            {
                anchor = planet.birthPoint;
            }
            if (anchor.sqrMagnitude < 1e-6f)
            {
                return Vector3.zero;
            }

            // 同矿种的第 2 组绕出生点旋开 24°，避免两组细胞完全重叠
            return RotateAround(anchor, groupOrdinal * 24f);
        }

        /// <summary>
        /// 在星球表面找一个「陆地」落点（与原版 GenerateVeins 同判据：有水的星球要求 h >= planet.radius），
        /// 最多 256 次；全部失败时退回「高度最高的候选」，保证不崩。
        /// </summary>
        private static Vector3 FindLandPosition(PlanetData planet, PlanetRawData raw, System.Random rng,
            Vector3 anchorDir, float spread)
        {
            Vector3 best = Vector3.zero;
            float bestHeight = float.MinValue;

            for (int attempt = 0; attempt < MaxPositionAttempts; attempt++)
            {
                Vector3 dir;
                if (anchorDir.sqrMagnitude > 1e-6f)
                {
                    dir = anchorDir.normalized + new Vector3(
                        NextSpread(rng, spread), NextSpread(rng, spread), NextSpread(rng, spread));
                }
                else
                {
                    dir = RandomUnit(rng);
                }

                if (dir.sqrMagnitude < 1e-6f)
                {
                    continue;
                }

                float height = raw.QueryHeight(dir);
                if (height > bestHeight)
                {
                    bestHeight = height;
                    best = dir.normalized * height;
                }

                bool isLand = planet.waterItemId == 0 || height >= planet.radius;
                if (isLand && height > 1f)
                {
                    return dir.normalized * height;
                }
            }

            if (bestHeight == float.MinValue)
            {
                // 极端兜底：出生点方向 × 半径
                Vector3 fallback = planet.birthPoint.sqrMagnitude > 1e-6f
                    ? planet.birthPoint.normalized
                    : Vector3.up;
                return fallback * planet.radius;
            }
            return best;
        }

        private static float NextSpread(System.Random rng, float spread)
        {
            if (spread <= 0f)
            {
                return 0f;
            }
            return (float)(rng.NextDouble() * 2.0 - 1.0) * spread;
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

        private static Vector3 RotateAround(Vector3 dir, float degrees)
        {
            if (Math.Abs(degrees) < 0.01f || dir.sqrMagnitude < 1e-6f)
            {
                return dir;
            }
            Vector3 axis = Vector3.Cross(dir.normalized, Vector3.up);
            if (axis.sqrMagnitude < 1e-4f)
            {
                axis = Vector3.Cross(dir.normalized, Vector3.right);
            }
            if (axis.sqrMagnitude < 1e-4f)
            {
                return dir;
            }
            return Quaternion.AngleAxis(degrees, axis.normalized) * dir;
        }
    }
}
