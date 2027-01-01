using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using BepInEx.Configuration;
using DSPMechDawn.Data;
using DSPMechDawn.Features.RecipePicker;
using DSPMechDawn.Features.RecipeTabs;
using DSPMechDawn.Features.DroneMiningBase;
using DSPMechDawn.Features.Relic;
using UnityEngine;
using DSPMechDawn.Features.MassDriver;
using DSPMechDawn.Features.Editor;

namespace DSPMechDawn
{
    /// <summary>
    /// 开发期命令通道（默认开启，仅本地开发用；发布前可关）。
    /// 工作方式：MOD 每秒轮询开发目录下的 devcmd.txt，逐行执行命令，
    /// 结果追加到同目录 devout.txt 并删除命令文件。这样没有鼠标/键盘也能实机验证：
    /// 截图、给物品、解锁科技、放置建筑、导出 LDB 内容、打印电网出力等。
    /// 命令（每行一条，参数用空格分隔）：
    ///   shot [绝对路径]
    ///   pos
    ///   dump [绝对路径]
    ///   give &lt;itemId&gt; &lt;count&gt;
    ///   unlockall
    ///   unlocktech &lt;techId&gt;
    ///   place &lt;itemId&gt; [朝向偏移角度]
    ///   placepre &lt;itemId&gt;            （放置但保留为预建造，用来验证建造链路）
    ///   item &lt;itemId&gt;
    ///   recipe &lt;recipeId&gt;
    ///   tech &lt;techId&gt;
    ///   power
    ///   entities [数量]
    /// </summary>
    internal static class DevConsole
    {
        /// <summary>
        /// 开发目录（命令通道 / 截图 / LDB 导出的落盘位置）。解析优先级：
        /// ① 配置 [Dev] DevDir；② 环境变量 MECHDAWN_DEV_DIR；③ 插件目录下 _dev（跨机器可用，自动创建）。
        /// 早期版本把路径硬编码成某台机器的 C:\XCM\DSP MOD\_analysis，换机后命令通道静默失效；
        /// 现在默认落在插件自己的目录里，脚本按 DLL 所在位置即可定位，不再依赖工作区路径。
        /// </summary>
        internal static string DevDir { get; private set; }

        /// <summary>命令通道是否启用（发布默认 false：不轮询 devcmd、不创建/写入 _dev 输出）。</summary>
        internal static bool Enabled { get { return enabledEntry != null && enabledEntry.Value; } }

        internal static string CommandPath { get { return Path.Combine(DevDir, "devcmd.txt"); } }

        internal static string OutputPath { get { return Path.Combine(DevDir, "devout.txt"); } }

        private static ConfigEntry<bool> enabledEntry;
        private static ConfigEntry<string> devDirEntry;
        private static string autoTestScript;
        private static bool autoTestDone;
        private static int autoTestDelay;
        private static readonly List<string> autoTestQueue = new List<string>();
        private static int autoTestWaitFrames;
        private static bool autoTestStarted;
        private static float nextPoll;

        // loadplanet 分帧加载状态（Load()/LoadFactory() 都是异步，不能同帧连调）
        private static int _pendingPlanetLoadId;
        private static int _pendingPlanetLoadStage;
        private static float _pendingPlanetLoadStartedAt;

        // openplanet 分帧状态：必须先进入星图视图，UIPlanetDetail 才会保持打开
        private static int _pendingPlanetDetailId;

        /// <summary>诊断用：FactorySystem.GameTick(long,bool) 的 Postfix 触发计数（单线程/非并行路径）。</summary>
        private static long _gameTickPostfixCount;

        /// <summary>诊断用：GameLogic.FactorySystemFacilityGameTick_Parallel 的 Postfix 触发计数（默认多线程路径）。</summary>
        private static long _factoryTickParallelCount;

        private static void GameTickProbePostfix()
        {
            System.Threading.Interlocked.Increment(ref _gameTickPostfixCount);
        }

        private static void FactoryTickParallelProbePostfix()
        {
            System.Threading.Interlocked.Increment(ref _factoryTickParallelCount);
        }

        /// <summary>
        /// 〔0.18.0〕调试探针改为按需挂载：只有 [Dev] EnableDevConsole=true 时才给工厂更新打计数补丁。
        /// 之前这两个探针带 [HarmonyPatch] 特性，会随 PatchAll 无条件生效，发布包里也在每帧计数。
        /// 本机默认开启多线程工厂更新，此时走的是 GameLogic.FactorySystemFacilityGameTick_Parallel，
        /// 串行 FactorySystem.GameTick 不会被调用（实测计数恒 0），所以两条路径都要探。
        /// </summary>
        internal static void InstallProbes(Harmony harmony)
        {
            if (!Enabled || harmony == null)
            {
                return;
            }
            try
            {
                MethodInfo serial = AccessTools.Method(typeof(FactorySystem), "GameTick", new Type[] { typeof(long), typeof(bool) });
                MethodInfo parallel = AccessTools.Method(typeof(GameLogic), "FactorySystemFacilityGameTick_Parallel", new Type[] { typeof(int), typeof(int) });
                MethodInfo serialPost = typeof(DevConsole).GetMethod(nameof(GameTickProbePostfix), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo parallelPost = typeof(DevConsole).GetMethod(nameof(FactoryTickParallelProbePostfix), BindingFlags.Static | BindingFlags.NonPublic);
                if (serial == null || parallel == null || serialPost == null || parallelPost == null)
                {
                    Plugin.Log.LogWarning("[Dev] 工厂更新调试探针：反射取方法失败，跳过。");
                    return;
                }
                harmony.Patch(serial, postfix: new HarmonyMethod(serialPost));
                harmony.Patch(parallel, postfix: new HarmonyMethod(parallelPost));
                Plugin.Log.LogInfo("[Dev] 工厂更新调试探针已挂载（串行 + 并行）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Dev] 工厂更新调试探针挂载失败：" + ex.Message);
            }
        }

        internal static void Init(ConfigFile config)
        {
            enabledEntry = config.Bind("Dev", "EnableDevConsole", false,
                "开发期命令通道：读取开发目录下的 devcmd.txt 执行调试命令。仅开发自测用；发布/正常游玩请保持 false（默认 false，不创建/写入 _dev 输出）。");
            devDirEntry = config.Bind("Dev", "DevDir", string.Empty,
                "开发期命令通道目录（留空 = 环境变量 MECHDAWN_DEV_DIR，再留空 = 插件目录下 _dev）。");
            DevDir = ResolveDevDir(devDirEntry.Value);
            if (enabledEntry.Value)
            {
                try
                {
                    Directory.CreateDirectory(DevDir);
                    Plugin.Log.LogInfo("[Dev] 命令通道目录：" + DevDir);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[Dev] 无法创建命令通道目录 " + DevDir + "：" + ex.Message);
                }
            }

            ConfigEntry<bool> backgroundEntry = config.Bind("Dev", "RunInBackground", false,
                "开发期：强制 Application.runInBackground=true，窗口失焦时游戏主循环仍然推进（无人值守自动化测试必需）。发布默认 false。");
            autoTestScript = config.Bind("Dev", "AutoTestScript", string.Empty,
                "开发期无人值守自测：载入存档约 10 秒后自动执行本字符串里的命令（分号分隔，例如 \"dronepaste 6 63;slingautotest 201\"），结果写入 LogOutput。留空 = 不执行。").Value;
            if (backgroundEntry.Value)
            {
                UnityEngine.Application.runInBackground = true;
                Plugin.Log.LogInfo("[Dev] 已开启后台运行（Application.runInBackground=true），失焦不暂停。");
            }
        }

        private static string ResolveDevDir(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured.Trim();
            }
            string env = Environment.GetEnvironmentVariable("MECHDAWN_DEV_DIR");
            if (!string.IsNullOrWhiteSpace(env))
            {
                return env.Trim();
            }
            string pluginDir = null;
            try
            {
                pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            }
            catch
            {
            }
            if (string.IsNullOrEmpty(pluginDir))
            {
                pluginDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BepInEx", "plugins", "DSP-MechDawn");
            }
            return Path.Combine(pluginDir, "_dev");
        }

        internal static void Tick()
        {
            if (enabledEntry == null || !enabledEntry.Value)
            {
                return;
            }
            TickAutoTestScript();
            float now = Time.realtimeSinceStartup;
            if (now < nextPoll)
            {
                TickAutoTests();
                return;
            }
            nextPoll = now + 1f;
            TickAutoTests();
            ProcessPendingPlanetLoad();
            ProcessPendingPlanetDetail();
            if (!File.Exists(CommandPath))
            {
                return;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(CommandPath, Encoding.UTF8);
                File.Delete(CommandPath);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Dev] 读取命令文件失败：" + ex.Message);
                return;
            }

            StringBuilder output = new StringBuilder();
            output.AppendLine("===== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            foreach (string raw in lines)
            {
                string line = (raw ?? string.Empty).Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                {
                    continue;
                }
                output.AppendLine("> " + line);
                try
                {
                    Execute(line, output);
                }
                catch (Exception ex)
                {
                    output.AppendLine("  [异常] " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            output.AppendLine();
            try
            {
                File.AppendAllText(OutputPath, output.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Dev] 写结果失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 〔0.9.0〕开发期无人值守自测：载入存档约 10 秒后自动执行 [Dev] AutoTestScript 里的命令。
        /// 命令用分号分隔；支持 `wait N`（等待 N 秒）作为顺序执行节拍，例如：
        /// "openui slingshot;slingui;wait 12;closeui;slingautotest 201"。
        /// </summary>
        private static void TickAutoTestScript()
        {
            if (string.IsNullOrEmpty(autoTestScript))
            {
                return;
            }
            if (!autoTestStarted)
            {
                try
                {
                    if (GameMain.data == null || !GameMain.isRunning || UIRoot.instance == null || UIRoot.instance.uiGame == null)
                    {
                        return;
                    }
                }
                catch
                {
                    return;
                }
                autoTestDelay++;
                if (autoTestDelay < 600)
                {
                    return;
                }
                autoTestStarted = true;
                string[] tokens = autoTestScript.Split(new char[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < tokens.Length; i++)
                {
                    string t = (tokens[i] ?? string.Empty).Trim();
                    if (t.Length > 0)
                    {
                        autoTestQueue.Add(t);
                    }
                }
                Plugin.Log.LogInfo("[AutoTest] 队列启动，共 " + autoTestQueue.Count + " 条命令");
            }
            if (autoTestDone)
            {
                return;
            }
            if (autoTestWaitFrames > 0)
            {
                autoTestWaitFrames--;
                return;
            }
            StringBuilder batch = new StringBuilder();
            batch.AppendLine("===== AutoTestScript " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====");
            while (autoTestQueue.Count > 0)
            {
                string line = autoTestQueue[0];
                autoTestQueue.RemoveAt(0);
                if (line.StartsWith("wait ", StringComparison.OrdinalIgnoreCase))
                {
                    int seconds;
                    if (int.TryParse(line.Substring(5).Trim(), out seconds))
                    {
                        autoTestWaitFrames = Math.Max(1, seconds * 60);
                        batch.AppendLine(".. wait " + seconds + "s");
                    }
                    break;
                }
                batch.AppendLine("> " + line);
                try
                {
                    Execute(line, batch);
                }
                catch (Exception e)
                {
                    batch.AppendLine("  [异常] " + e.GetType().Name + ": " + e.Message);
                }
            }
            if (autoTestQueue.Count == 0)
            {
                autoTestDone = true;
                batch.AppendLine("===== AutoTestScript 执行完毕 =====");
            }
            string text = batch.ToString();
            if (text.Trim().Length == 0)
            {
                return;
            }
            try
            {
                Plugin.Log.LogInfo("[AutoTest]\n" + text);
            }
            catch
            {
            }
            try
            {
                File.AppendAllText(OutputPath, text, new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[AutoTest] 写结果失败：" + e.Message);
            }
        }

        /// <summary>v1.13 图标自检：确认反射写入的 Sprite 真的落到了原型实例上（比截图更早暴露问题）。</summary>
        private static void DumpIcons(StringBuilder output)
        {
            output.AppendLine(string.Format(
                "[图标] 统计：物品 {0} / 科技 {1} / 配方 {2} / 缺图 {3}",
                CustomIcons.AppliedItems, CustomIcons.AppliedTechs, CustomIcons.AppliedRecipes, CustomIcons.MissingFiles));
            int[] itemSamples = new int[] { 6100, 6104, 6107, 6189, 2705, 2710, 1011 };
            foreach (int id in itemSamples)
            {
                ItemProto item = LDB.items.Select(id);
                if (item == null)
                {
                    continue;
                }
                UnityEngine.Sprite s = item.iconSprite;
                output.AppendLine(string.Format("  物品 {0} = {1} (tex {2})",
                    id,
                    s == null ? "null" : s.name,
                    s == null || s.texture == null ? "-" : s.texture.name));
            }
            int[] techSamples = new int[] { 1905, 1910, 1965 };
            foreach (int id in techSamples)
            {
                TechProto tech = LDB.techs.Select(id);
                if (tech == null)
                {
                    continue;
                }
                UnityEngine.Sprite s = tech.iconSprite;
                output.AppendLine(string.Format("  科技 {0} = {1}", id, s == null ? "null" : s.name));
            }
        }

        /// <summary>0.3.2 母星系自检：6 轨 name/display/orbit/type/theme/factoryLoaded + 遗迹实体数与经纬度。</summary>
        private static void DumpSolar(StringBuilder output)
        {
            GameData data = GameMain.data;
            if (data == null || data.galaxy == null)
            {
                output.AppendLine("  未进入游戏");
                return;
            }
            GalaxyData galaxy = data.galaxy;
            StarData star = galaxy.StarById(galaxy.birthStarId);
            if (star == null)
            {
                output.AppendLine("  找不到母星（birthStarId=" + galaxy.birthStarId + "）");
                return;
            }
            output.AppendLine(string.Format(
                "  母星系 #{0} {1}：行星 {2} 颗（birthPlanetId={3}）",
                star.id, star.displayName, star.planetCount, galaxy.birthPlanetId));
            for (int i = 0; i < star.planetCount; i++)
            {
                PlanetData planet = star.planets[i];
                if (planet == null)
                {
                    continue;
                }
                int furnaceCount = 0;   // protoId 2713
                int hubCount = 0;       // protoId 6007
                int relicProto = 0;
                Vector3 relicPos = Vector3.zero;
                if (planet.factory != null && planet.factory.entityPool != null)
                {
                    int n = Mathf.Min(planet.factory.entityCursor, planet.factory.entityPool.Length);
                    for (int j = 1; j < n; j++)
                    {
                        EntityData e = planet.factory.entityPool[j];
                        if (e.id == 0)
                        {
                            continue;
                        }
                        if (e.protoId == 2713)
                        {
                            furnaceCount++;
                        }
                        else if (e.protoId == 6007)
                        {
                            hubCount++;
                        }
                        else
                        {
                            continue;
                        }
                        if (relicProto == 0)
                        {
                            relicProto = e.protoId;
                            relicPos = e.pos;
                        }
                    }
                }
                ThemeProto theme = null;
                try
                {
                    theme = LDB.themes.Select(planet.theme);
                }
                catch
                {
                }
                string relicInfo = string.Empty;
                if (relicProto != 0)
                {
                    Vector3 n = relicPos.normalized;
                    float lat = Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) * 57.29578f;
                    float lon = Mathf.Atan2(n.x, n.z) * 57.29578f;
                    relicInfo = string.Format(
                        " 首个遗迹=proto{0} pos=({1:F1},{2:F1},{3:F1}) alt={4:F1} lat={5:F1}° lon={6:F1}°",
                        relicProto, relicPos.x, relicPos.y, relicPos.z, relicPos.magnitude, lat, lon);
                }
                output.AppendLine(string.Format(
                    "  {0}: id={1} name={2} display={3} orbit={4}{5} type={6} theme={7}({8}) factoryLoaded={9} 2713={10} 6007={11}{12}",
                    i + 1, planet.id, planet.name, planet.displayName, planet.orbitIndex,
                    planet.orbitAround > 0 ? "(卫星)" : string.Empty, planet.type, planet.theme,
                    theme == null ? "?" : theme.DisplayName, planet.factoryLoaded, furnaceCount, hubCount, relicInfo));
            }
        }

        /// <summary>0.3.2 遗迹自检：本会话注入数、模板、存档标志位。</summary>
        private static void DumpRelic(StringBuilder output)
        {
            output.AppendLine("  [Relic] 本会话注入 = " + RelicFeature.InjectedThisSession);
            List<RuinTemplate> all = RuinRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                output.AppendLine("  模板 " + RuinRegistry.Describe(all[i]));
            }
            try
            {
                output.AppendLine("  标志位：" + RelicSaveFlags.Describe());
            }
            catch (Exception ex)
            {
                output.AppendLine("  标志位读取失败：" + ex.Message);
            }
        }

        /// <summary>0.3.2 矿脉自检：按采矿产物 ID 查矿脉名与图标（验证 1011 陨铁图标/矿簇是否生效）。</summary>
        private static void DumpVein(string[] parts, StringBuilder output)
        {
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：vein <采矿产物ID>（如 vein 1011）");
                return;
            }
            int miningItem = int.Parse(parts[1]);
            if (LDB.veins == null || LDB.veins.dataArray == null)
            {
                output.AppendLine("  LDB.veins 未就绪");
                return;
            }
            int found = 0;
            foreach (VeinProto vein in LDB.veins.dataArray)
            {
                if (vein == null || vein.MiningItem != miningItem)
                {
                    continue;
                }
                found++;
                UnityEngine.Sprite s1 = vein.iconSprite;
                UnityEngine.Sprite s80 = vein.iconSprite80px;
                output.AppendLine(string.Format(
                    "  vein#{0} Name={1} name={2} MiningItem={3} iconPath={4} sprite={5} sprite80={6} desc={7}",
                    vein.ID, vein.Name, vein.name, vein.MiningItem, vein.IconPath,
                    s1 == null ? "null" : s1.name, s80 == null ? "null" : s80.name, vein.Description));
            }
            if (found == 0)
            {
                output.AppendLine("  没有采矿产物为 " + miningItem + " 的矿脉");
            }
        }

        /// <summary>0.3.2 程序化选中科技（无鼠标实机验证科技树图标/坐标/解锁链）。</summary>
        private static void SelectTech(string[] parts, StringBuilder output)
        {
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：selecttech <科技ID>（如 selecttech 1905）");
                return;
            }
            if (UIRoot.instance == null || UIRoot.instance.uiGame == null)
            {
                output.AppendLine("  游戏 UI 未就绪");
                return;
            }
            int techId = int.Parse(parts[1]);
            try
            {
                UITechTree tree = UIRoot.instance.uiGame.techTree;
                if (!tree.active)
                {
                    UIRoot.instance.uiGame.OpenTechTree();
                }
                tree.SelectTech(techId);
                TechProto tech = LDB.techs.Select(techId);
                output.AppendLine(string.Format("  已选中科技 {0}（{1}），页面={2}",
                    techId, tech == null ? "不存在" : tech.name, tree.page));
            }
            catch (Exception ex)
            {
                output.AppendLine("  选中科技失败：" + ex.Message);
            }
        }

        /// <summary>0.3.2 程序化打开 UI（截图取证用）。</summary>
        /// <summary>〔0.4.1〕在指定星球（工厂已加载）上完整建造建筑：buildatp &lt;planetId&gt; &lt;itemId&gt; &lt;latDeg&gt; [lonDeg]</summary>
        private static void BuildAtPlanet(string[] parts, StringBuilder output)
        {
            if (parts.Length < 4 || GameMain.data == null || GameMain.data.galaxy == null)
            {
                output.AppendLine("  用法：buildatp <planetId> <itemId> <latDeg> [lonDeg]");
                return;
            }
            int planetId, itemId;
            float lat, lon = 0f;
            if (!int.TryParse(parts[1], out planetId) || !int.TryParse(parts[2], out itemId) || !float.TryParse(parts[3], out lat))
            {
                output.AppendLine("  参数解析失败");
                return;
            }
            if (parts.Length > 4)
            {
                float.TryParse(parts[4], out lon);
            }
            PlanetData planet = GameMain.data.galaxy.PlanetById(planetId);
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  星球工厂未加载：" + planetId);
                return;
            }
            ItemProto proto = LDB.items.Select(itemId);
            if (proto == null)
            {
                output.AppendLine("  物品不存在：" + itemId);
                return;
            }
            float latR = lat * Mathf.Deg2Rad;
            float lonR = lon * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(latR) * Mathf.Sin(lonR), Mathf.Sin(latR), Mathf.Cos(latR) * Mathf.Cos(lonR));
            float height = planet.radius;
            try
            {
                float modified = planet.data.QueryModifiedHeight(dir * planet.radius);
                if (modified > 1f && modified < planet.radius * 3f)
                {
                    height = modified;
                }
            }
            catch
            {
            }
            Vector3 pos = dir * (height + 0.3f);
            Quaternion rot = Quaternion.LookRotation(Vector3.forward, dir);
            PlanetFactory factory = planet.factory;
            PrebuildData prebuild = default(PrebuildData);
            prebuild.protoId = (short)itemId;
            prebuild.modelIndex = (short)proto.ModelIndex;
            prebuild.pos = pos;
            prebuild.rot = rot;
            prebuild.pos2 = pos;
            prebuild.rot2 = rot;
            prebuild.itemRequired = 1;
            prebuild.id = 0;
            int prebuildId = factory.AddPrebuildDataWithComponents(prebuild);
            output.AppendLine("  预建造 " + itemId + " @ " + planet.displayName + " -> prebuildId=" + prebuildId);
            if (prebuildId <= 0)
            {
                return;
            }
            try
            {
                factory.BuildFinally(GameMain.mainPlayer, prebuildId, true, true);
                output.AppendLine("  BuildFinally 完成（planet=" + planet.id + "）");
            }
            catch (Exception ex)
            {
                output.AppendLine("  BuildFinally 异常：" + ex.GetType().Name + " " + ex.Message);
            }
        }

        /// <summary>〔0.4.1〕把 2706 的投递目标设为指定塔：mdtarget &lt;stationId&gt;</summary>
        private static void SetMassDriverTarget(string[] parts, StringBuilder output)
        {
            int stationId = 0;
            if (parts.Length > 1)
            {
                int.TryParse(parts[1], out stationId);
            }
            if (stationId <= 0)
            {
                output.AppendLine("  用法：mdtarget <stationId>");
                return;
            }
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上");
                return;
            }
            PlanetFactory factory = planet.factory;
            FactorySystem fs = factory.factorySystem;
            for (int i = 1; i < fs.ejectorCursor; i++)
            {
                EjectorComponent ej = fs.ejectorPool[i];
                if (ej.id != i || ej.entityId <= 0 || ej.entityId >= factory.entityPool.Length)
                {
                    continue;
                }
                if (factory.entityPool[ej.entityId].protoId != 2706)
                {
                    continue;
                }
                DriverState st;
                if (!MassDriverCore.TryGetState(factory, ej.entityId, out st) || st == null)
                {
                    output.AppendLine("  找不到状态");
                    return;
                }
                GalacticTransport gt = GameMain.data.galacticTransport;
                StationComponent target = (stationId < gt.stationCursor) ? gt.stationPool[stationId] : null;
                if (target == null || target.id != stationId)
                {
                    output.AppendLine("  塔不存在：" + stationId);
                    return;
                }
                st.TargetStationId = stationId;
                st.TargetPlanetId = target.planetId;
                output.AppendLine("  已设目标：塔 station " + stationId + " @ 星球 " + target.planetId);
                return;
            }
            output.AppendLine("  本星球没有 2706");
        }
        /// <summary>〔0.4.1〕切换到建造模式并手持指定物品（不放置，只看预览）。用法：hold 2710</summary>
        private static void HoldBuildItem(string[] parts, StringBuilder output)
        {
            int itemId = 0;
            if (parts.Length > 1)
            {
                int.TryParse(parts[1], out itemId);
            }
            if (itemId <= 0 || LDB.items.Select(itemId) == null)
            {
                output.AppendLine("  用法：hold <itemId>（示例：hold 2710）");
                return;
            }
            Player mainPlayer = GameMain.mainPlayer;
            if (mainPlayer == null || mainPlayer.controller == null)
            {
                output.AppendLine("  玩家未就绪");
                return;
            }
            // 走游戏自己的入口：先把手持物品换掉，再把命令切到 Build（游戏会据此设置 cmd.mode）。
            if (mainPlayer.inhandItemId > 0)
            {
                mainPlayer.SetHandItems(0, 0);
            }
            mainPlayer.SetHandItems(itemId, 0);
            mainPlayer.controller.cmd.type = ECommand.Build;
            mainPlayer.controller.cmd.stage = 0;
            output.AppendLine("  已切换到建造模式，手持 " + itemId + "（" + LDB.items.Select(itemId).name + "）");
        }
        /// <summary>〔0.4.1〕强制发起一次 2706 投递飞行（调试用；会临时把货物设为能量矩阵×10）。</summary>
        private static void ForceMassDriverFlight(StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  当前没有本地星球工厂");
                return;
            }
            PlanetFactory factory = planet.factory;
            FactorySystem fs = factory.factorySystem;
            for (int i = 1; i < fs.ejectorCursor; i++)
            {
                EjectorComponent ej = fs.ejectorPool[i];
                if (ej.id != i || ej.entityId <= 0 || ej.entityId >= factory.entityPool.Length)
                {
                    continue;
                }
                if (factory.entityPool[ej.entityId].protoId != 2706)
                {
                    continue;
                }
                DriverState st;
                if (!MassDriverCore.TryGetState(factory, ej.entityId, out st) || st == null)
                {
                    output.AppendLine("  找不到 2706 的状态记录（先让它跑一帧）");
                    return;
                }
                if (GameMain.data == null || GameMain.data.galacticTransport == null)
                {
                    output.AppendLine("  银河物流系统未就绪");
                    return;
                }
                GalacticTransport gt = GameMain.data.galacticTransport;
                StationComponent target = null;
                // 优先用窗口里选中的目标（可以是别的星球，用于验证跨星球再入）。
                if (st.TargetStationId > 0 && st.TargetStationId < gt.stationCursor)
                {
                    StationComponent picked = gt.stationPool[st.TargetStationId];
                    if (picked != null && picked.id == st.TargetStationId && picked.isStellar && !picked.isCollector)
                    {
                        target = picked;
                    }
                }
                if (target == null)
                {
                    for (int k = 1; k < gt.stationCursor; k++)
                    {
                        StationComponent s = gt.stationPool[k];
                        if (s != null && s.id == k && s.isStellar && !s.isCollector && s.planetId == planet.id)
                        {
                            target = s;
                            break;
                        }
                    }
                }
                if (target == null)
                {
                    output.AppendLine("  本星球没有星际物流塔，无法演示同星球投递");
                    return;
                }
                // 选一个目标塔真的能收的物品（取它第一个非空槽位），避免"落地但没槽位"的假失败。
                int probeItem = 6001;
                if (target.storage != null)
                {
                    for (int k = 0; k < target.storage.Length; k++)
                    {
                        if (target.storage[k].itemId > 0)
                        {
                            probeItem = target.storage[k].itemId;
                            break;
                        }
                    }
                }
                st.CargoItemId = probeItem;
                st.CargoCount = 10;
                st.CargoInc = 0;
                bool ok = MassDriverFlight.TryDeliver(factory, st, target, 10);
                output.AppendLine("  mdflight: " + (ok
                    ? ("已排队跨星球投递 能量矩阵×10 → 塔 station " + target.id)
                    : "同星球瞬时交付（0.8.6 起不生成货物实体）；跨星球请在驱动器窗口选他星塔后正式发射"));
                return;
            }
            output.AppendLine("  本星球没有 2706 质量驱动器");
        }
        /// <summary>〔0.4.1〕打开本星球第一台 2706 的弹射器窗口（调试/验证用）。</summary>
        private static void OpenFirstMassDriver(StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  当前没有本地星球工厂");
                return;
            }
            PlanetFactory factory = planet.factory;
            FactorySystem fs = factory.factorySystem;
            for (int i = 1; i < fs.ejectorCursor; i++)
            {
                EjectorComponent ej = fs.ejectorPool[i];
                if (ej.id != i || ej.entityId <= 0 || ej.entityId >= factory.entityPool.Length)
                {
                    continue;
                }
                if (factory.entityPool[ej.entityId].protoId != 2706)
                {
                    continue;
                }
                UIRoot.instance.uiGame.ejectorWindow.ejectorId = i;
                UIRoot.instance.uiGame.ejectorWindow._Open();
                output.AppendLine("  已打开 2706 质量驱动器窗口：ejectorId=" + i + " entity=" + ej.entityId);
                return;
            }
            output.AppendLine("  本星球没有 2706 质量驱动器");
        }
        /// <summary>〔0.8.6〕打开本星球第一座 2715 引力弹弓的弹射器窗口。</summary>
        private static void OpenFirstSlingshot(StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  当前没有本地星球工厂");
                return;
            }
            PlanetFactory factory = planet.factory;
            FactorySystem fs = factory.factorySystem;
            for (int i = 1; i < fs.ejectorCursor; i++)
            {
                EjectorComponent ej = fs.ejectorPool[i];
                if (ej.id != i || ej.entityId <= 0 || ej.entityId >= factory.entityPool.Length)
                {
                    continue;
                }
                if (factory.entityPool[ej.entityId].protoId != 2715)
                {
                    continue;
                }
                UIRoot.instance.uiGame.ejectorWindow.ejectorId = i;
                UIRoot.instance.uiGame.ejectorWindow._Open();
                output.AppendLine("  已打开 2715 引力弹弓窗口：ejectorId=" + i + " entity=" + ej.entityId);
                return;
            }
            output.AppendLine("  本星球没有 2715 引力弹弓（先 build 2715）");
        }

        /// <summary>〔UI 验收辅助〕按 ejectorId 打开弹射器窗口，用于验证 2706→2311 切换时窗口归属恢复。</summary>
        private static void OpenEjectorWindowById(string[] parts, StringBuilder output)
        {
            int ejectorId;
            if (parts == null || parts.Length < 2 || !int.TryParse(parts[1], out ejectorId) || ejectorId <= 0)
            {
                output.AppendLine("  用法：mdview <ejectorId>（如 mdview 2）");
                return;
            }
            UIRoot root = UIRoot.instance;
            if (root == null || root.uiGame == null || root.uiGame.ejectorWindow == null) { output.AppendLine("  游戏 UI 未就绪"); return; }
            UIEjectorWindow win = root.uiGame.ejectorWindow;
            if (win.active) win._Close();
            win.ejectorId = ejectorId;
            win._Open();
            output.AppendLine("  已请求打开 ejectorId=" + ejectorId + " 的弹射器窗口（窗口类=" + win.GetType().Name + "）");
        }

        /// <summary>打开无人机采矿基站的原版战场分析基站窗口（按实体 id 或自动找本星球第一座 2714）。</summary>
        private static void OpenBattleBaseWindow(string[] parts, StringBuilder output)
        {
            if (UIRoot.instance == null || UIRoot.instance.uiGame == null || UIRoot.instance.uiGame.battleBaseWindow == null)
            {
                output.AppendLine("  游戏 UI 未就绪（先进入游戏）");
                return;
            }
            if (GameMain.localPlanet == null || GameMain.localPlanet.factory == null)
            {
                output.AppendLine("  当前不在地面星球");
                return;
            }
            PlanetFactory factory = GameMain.localPlanet.factory;
            int entityId = 0;
            if (parts.Length > 1)
            {
                int.TryParse(parts[1], out entityId);
            }
            if (entityId <= 0)
            {
                for (int i = 1; i < factory.entityCursor; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id == i && e.protoId == (short)Features.DroneMiningBase.DroneMiningBaseConsts.ItemId && e.battleBaseId > 0)
                    {
                        entityId = i;
                        break;
                    }
                }
            }
            if (entityId <= 0)
            {
                output.AppendLine("  本星球没有无人机采矿基站（2714）");
                return;
            }
            int baseId = factory.entityPool[entityId].battleBaseId;
            if (baseId <= 0)
            {
                output.AppendLine("  实体 " + entityId + " 没有战斗基地组件（battleBaseId=0）");
                return;
            }
            try
            {
                UIBattleBaseWindow window = UIRoot.instance.uiGame.battleBaseWindow;
                window.battleBaseId = baseId;
                window._Open();
                output.AppendLine(string.Format("  已打开无人机采矿基站窗口：eid={0} battleBaseId={1}", entityId, baseId));
            }
            catch (Exception ex)
            {
                output.AppendLine("  打开基站窗口失败：" + ex.Message);
            }
        }

        /// <summary>关闭可能互相遮挡的窗口（合成器/物品选择器/质量驱动器），便于单独截图取证。</summary>
        private static void CloseUi(StringBuilder output)
        {
            if (UIRoot.instance == null || UIRoot.instance.uiGame == null)
            {
                output.AppendLine("  游戏 UI 未就绪");
                return;
            }
            try
            {
                var ui = UIRoot.instance.uiGame;
                if (ui.replicator != null && ui.replicator.active)
                {
                    ui.replicator._Close();
                    output.AppendLine("  已关闭合成器窗口");
                }
                if (ui.itemPicker != null && ui.itemPicker.active)
                {
                    ui.itemPicker._Close();
                    output.AppendLine("  已关闭物品选择器");
                }
                if (ui.ejectorWindow != null && ui.ejectorWindow.active)
                {
                    ui.ejectorWindow._Close();
                    output.AppendLine("  已关闭质量驱动器窗口");
                }
                if (ui.battleBaseWindow != null && ui.battleBaseWindow.active)
                {
                    ui.battleBaseWindow._Close();
                    output.AppendLine("  已关闭战场分析基站窗口");
                }
                output.AppendLine("  closeui 完成");
            }
            catch (Exception ex)
            {
                output.AppendLine("  closeui 失败：" + ex.Message);
            }
        }

        private static void OpenUi(string[] parts, StringBuilder output)
        {
            if (UIRoot.instance == null || UIRoot.instance.uiGame == null)
            {
                output.AppendLine("  游戏 UI 未就绪");
                return;
            }
            string which = (parts.Length > 1 ? parts[1] : "tech").ToLowerInvariant();
            try
            {
                switch (which)
                {
                    case "tech":
                        UIRoot.instance.uiGame.OpenTechTree();
                        break;
                    case "inventory":
                        UIRoot.instance.uiGame.inventoryWindow._Open();
                        break;
                    case "replicator":
                        UIRoot.instance.uiGame.replicator._Open();
                        break;
                    case "itempicker":
                        // 〔0.4.1〕物品选择器（物流塔/分拣器筛选同一个窗口），用于验证 MOD 页签。
                        UIRoot.instance.uiGame.itemPicker._Open();
                        break;
                    case "ejector":
                        // 〔0.4.1〕打开本星球第一台 2706 质量驱动器的窗口（验证终点选择面板）。
                        OpenFirstMassDriver(output);
                        break;
                    case "slingshot":
                        // 〔0.8.6〕打开本星球第一座 2715 引力弹弓的弹射器窗口（目标星系/行星/弹射按钮）。
                        OpenFirstSlingshot(output);
                        break;
                    default:
                        output.AppendLine("  用法：openui tech|inventory|replicator|itempicker|ejector");
                        return;
                }
                output.AppendLine("  已请求打开 UI：" + which);
            }
            catch (Exception ex)
            {
                output.AppendLine("  打开 UI 失败：" + ex.Message);
            }
        }

        /// <summary>0.3.2 查本地化实际文本（游戏更新后键名 → 中文名会变，用它校准）。</summary>
        /// <summary>0.3.4 配方隔离自检：4 座自建建筑的 assemblerRecipeType 与「该类型下可显示的配方数」。</summary>
        private static void DumpBuildingRecipeTypes(StringBuilder output)
        {
            output.AppendLine("  [配方隔离] 建筑 → assemblerRecipeType / 该类型配方数（GridIndex>=1101 可显示）");
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                ItemProto item = LDB.items.Select(def.Id);
                if (item == null || item.prefabDesc == null)
                {
                    output.AppendLine(string.Format("  {0}：未找到或 prefabDesc 为空", def.Id));
                    continue;
                }
                int type = (byte)item.prefabDesc.assemblerRecipeType;
                int total = 0;
                int visible = 0;
                foreach (RecipeProto r in LDB.recipes.dataArray)
                {
                    if (r == null || (byte)r.Type != type)
                    {
                        continue;
                    }
                    total++;
                    if (r.GridIndex >= 1101)
                    {
                        visible++;
                    }
                }
                output.AppendLine(string.Format("  {0}（{1}）type={2} 配方={3} 可显示={4}",
                    def.Id, item.name, type, total, visible));
            }
            output.AppendLine("  说明：2705→21 物质重组炉；2713→20 元素熔炉；配方已并入原版制造台(4)/熔炉(1)/化工厂(2)");
        }

        /// <summary>建造菜单分类/槽位自检：分类名、占用槽位、空闲槽、BuildBarTool 第二行伪位、本 MOD 建筑 BuildIndex。</summary>
        private static void DumpBuildMenu(StringBuilder output)
        {
            try
            {
                if (UIRoot.instance == null || UIRoot.instance.uiGame == null || UIRoot.instance.uiGame.buildMenu == null)
                {
                    output.AppendLine("  建造菜单未就绪（先进入游戏）");
                    return;
                }
                UIBuildMenu menu = UIRoot.instance.uiGame.buildMenu;
                FieldInfo protosField = AccessTools.Field(typeof(UIBuildMenu), "protos");
                ItemProto[,] protos = protosField != null ? (protosField.GetValue(null) as ItemProto[,]) : null;
                output.AppendLine("  [建造菜单分类]（BuildIndex = 分类*100 + 槽位 0..12；UI 只认槽位<=12）");
                for (int cat = 1; cat < menu.categoryTips.Length && cat <= 9; cat++)
                {
                    var tip = menu.categoryTips[cat];
                    string name = tip != null ? tip.text : "";
                    StringBuilder used = new StringBuilder();
                    StringBuilder free = new StringBuilder();
                    for (int idx = 0; idx <= 12; idx++)
                    {
                        ItemProto proto = protos != null ? protos[cat, idx] : null;
                        if (proto != null)
                        {
                            used.Append(string.Format(" [{0}]{1}/{2}", idx, proto.ID, proto.name));
                        }
                        else
                        {
                            free.Append(idx).Append(',');
                        }
                    }
                    output.AppendLine(string.Format("  cat{0} 「{1}」占用:{2}", cat, name, used.Length > 0 ? used.ToString() : "（空）"));
                    if (free.Length > 0)
                    {
                        output.AppendLine("      空闲槽: " + free.ToString().TrimEnd(','));
                    }
                }
                output.AppendLine("  [BuildBarTool 第二行伪位：BuildIndex%100 在 20..32 的物品]");
                StringBuilder pseudo = new StringBuilder();
                for (int i = 0; i < LDB.items.dataArray.Length; i++)
                {
                    ItemProto it = LDB.items.dataArray[i];
                    if (it == null)
                    {
                        continue;
                    }
                    int bi = it.BuildIndex;
                    int slot = bi % 100;
                    if (bi >= 120 && slot >= 20 && slot <= 32)
                    {
                        pseudo.Append(string.Format(" cat{0}.{1}={2}/{3}", bi / 100, slot - 20, it.ID, it.name));
                    }
                }
                output.AppendLine(pseudo.Length > 0 ? " " + pseudo.ToString().Trim() : "  （无）");
                output.AppendLine("  [本 MOD 建筑 / 参考物品 BuildIndex]");
                int[] ids = new int[] { 2705, 2706, 2710, 2711, 2713, 6007 };
                for (int i = 0; i < ids.Length; i++)
                {
                    ItemProto it = LDB.items.Select(ids[i]);
                    output.AppendLine(string.Format("  {0} {1} BuildIndex={2}（cat{3} idx{4}）",
                        ids[i], it != null ? it.name : "?", it != null ? it.BuildIndex : -1,
                        it != null ? it.BuildIndex / 100 : -1, it != null ? it.BuildIndex % 100 : -1));
                }
            }
            catch (Exception e)
            {
                output.AppendLine("  建造菜单自检失败：" + e);
            }
        }

        /// <summary>「熔炼/制造」两个自定义页签自检：清单条数、页签是否注入。</summary>
        private static void DumpSmeltTab(StringBuilder output)
        {
            output.AppendLine("  [自定义页签] Enabled=" + RecipeTabsFeature.Enabled
                + " 页签=「" + RecipeTabsFeature.SmeltTabLabel + "」「" + RecipeTabsFeature.CraftTabLabel + "」");
            output.AppendLine("  页签按钮已注入=" + RecipeTabUi.TabInjected);
            List<RecipeProto> smeltAll = SmeltRecipeClassifier.CollectSmelt(true);
            List<RecipeProto> smeltUnlocked = SmeltRecipeClassifier.CollectSmelt(false);
            List<RecipeProto> craftAll = SmeltRecipeClassifier.CollectCraft(true);
            List<RecipeProto> craftUnlocked = SmeltRecipeClassifier.CollectCraft(false);
            output.AppendLine(string.Format("  熔炼页清单 {0} 条（沙盒全量）/ {1} 条（已解锁）；制造页清单 {2} / {3}；单页上限 {4} 格",
                smeltAll.Count, smeltUnlocked.Count, craftAll.Count, craftUnlocked.Count, RecipeTabUi.MaxSlots));
            if (smeltAll.Count > RecipeTabUi.MaxSlots || craftAll.Count > RecipeTabUi.MaxSlots)
            {
                output.AppendLine("  [警告] 有页签超过单页上限，超出部分不会显示");
            }
            output.AppendLine("  熔炼页 ID（运行期）：" + JoinRecipeIds(smeltAll, 110));
            output.AppendLine("  制造页 ID（运行期）：" + JoinRecipeIds(craftAll, 110));
        }

        private static string JoinRecipeIds(List<RecipeProto> list, int max)
        {
            StringBuilder ids = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0)
                {
                    ids.Append(',');
                }
                ids.Append(list[i].ID);
                if (i >= max - 1)
                {
                    ids.Append("...");
                    break;
                }
            }
            return ids.ToString();
        }

        private static void TranslateKey(string text, StringBuilder output)
        {
            if (string.IsNullOrEmpty(text))
            {
                output.AppendLine("  用法：tr <键或原文>");
                return;
            }
            try
            {
                output.AppendLine("  「" + text + "」→「" + text.Translate() + "」");
            }
            catch (Exception ex)
            {
                output.AppendLine("  翻译失败：" + ex.Message);
            }
        }

        /// <summary>0.3.2 主题自检：ID / DisplayName 键 / 译名 / 类型 / 分布 / 常见矿数。</summary>
        private static void DumpThemes(StringBuilder output)
        {
            if (LDB.themes == null || LDB.themes.dataArray == null)
            {
                output.AppendLine("  LDB.themes 未就绪");
                return;
            }
            ThemeProto[] themes = LDB.themes.dataArray;
            output.AppendLine("  主题总数=" + themes.Length);
            foreach (ThemeProto t in themes)
            {
                if (t == null)
                {
                    continue;
                }
                string dn;
                try
                {
                    dn = t.DisplayName.Translate();
                }
                catch
                {
                    dn = "?";
                }
                string nm;
                try
                {
                    nm = t.Name.Translate();
                }
                catch
                {
                    nm = "?";
                }
                output.AppendLine(string.Format(
                    "  {0}: DisplayNameKey={1} →「{2}」 NameKey={3} →「{4}」 type={5} dist={6} T={7:0.##} 常见矿={8} 稀有矿={9}",
                    t.ID, t.DisplayName, dn, t.Name, nm, t.PlanetType, t.Distribute, t.Temperature,
                    CountThemeCommonVeins(t), t.RareVeins == null ? 0 : t.RareVeins.Length));
            }
        }

        private static int CountThemeCommonVeins(ThemeProto t)
        {
            if (t == null || t.VeinSpot == null)
            {
                return 0;
            }
            int count = 0;
            for (int i = 1; i < t.VeinSpot.Length && i <= 7; i++)
            {
                if (t.VeinSpot[i] > 0)
                {
                    count++;
                }
            }
            return count;
        }

        private static void Execute(string line, StringBuilder output)        {
            string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string command = parts[0].ToLowerInvariant();
            string rest = line.Substring(line.IndexOf(command, StringComparison.OrdinalIgnoreCase) + command.Length).Trim().Trim('"');
            switch (command)
            {
                case "shot":
                    Shot(rest, output);
                    break;
                case "pos":
                    DumpPosition(output);
                    break;
                case "dump":
                    DumpLdb(string.IsNullOrEmpty(rest) ? null : rest, output);
                    break;
                case "edump":
                    EditorCommands.Dump(rest, output);
                    break;
                case "estatus":
                    EditorCommands.Status(output);
                    break;
                case "eapply":
                    EditorCommands.Reapply(output);
                    break;
                case "icons":
                    DumpIcons(output);
                    break;
                case "give":
                    Give(parts, output);
                    break;
                case "unlockall":
                    UnlockAll(output);
                    break;
                case "unlockalltech":
                    UnlockAllTech(output);
                    break;
                case "unlocktech":
                    UnlockTech(parts, output);
                    break;
                case "place":
                    Place(parts, output, false);
                    break;
                case "placepre":
                    Place(parts, output, true);
                    break;
                case "build":
                    BuildAtPlayer(parts, output);
                    break;
                case "gen":
                    DumpGenerators(output);
                    break;
                case "fuel":
                    FuelEntity(parts, output);
                    break;
                case "insert":
                    InsertIntoEntity(parts, output);
                    break;
                case "setrecipe":
                    SetEntityRecipe(parts, output);
                    break;
                case "assembler":
                    DumpEntityAssembler(parts, output);
                    break;
                case "reformer":
                    DumpReformer(parts, output);
                    break;
                case "pick":
                    PickFromEntity(parts, output);
                    break;
                case "ejector":
                    DumpEntityEjector(parts, output);
                    break;
                case "ejectorbit":
                    SetEjectorOrbit(parts, output);
                    break;
                case "item":
                    DumpItemArg(parts, output);
                    break;
                case "recipe":
                    DumpRecipeArg(parts, output);
                    break;
                case "tech":
                    DumpTechArg(parts, output);
                    break;
                case "power":
                    DumpPower(output);
                    break;
                case "entities":
                    DumpEntities(parts, output);
                    break;
                case "stations":
                    DumpStations(parts, output);
                    break;
                case "stationslot":
                    SetStationSlot(parts, output);
                    break;
                case "drivers":
                    DumpDrivers(output);
                    break;
                case "gamestate":
                    DumpGameState(output);
                    break;
                case "solar":
                    DumpSolar(output);
                    break;
                case "relic":
                    DumpRelic(output);
                    break;
                case "vein":
                    DumpVein(parts, output);
                    break;
                case "themes":
                    DumpThemes(output);
                    break;
                case "openbattle":
                    OpenBattleBaseWindow(parts, output);
                    break;
                case "openui":
                    OpenUi(parts, output);
                    break;
                case "closeui":
                    CloseUi(output);
                    break;
                case "tr":
                    TranslateKey(rest, output);
                    break;
                case "selecttech":
                    SelectTech(parts, output);
                    break;
                case "btypes":
                    DumpBuildingRecipeTypes(output);
                    break;
                case "smelt":
                    DumpSmeltTab(output);
                    break;
                case "recipepages":
                    RecipePickerDiag.DumpReplicator(output);
                    break;
                case "auditrecipes":
                    RecipePickerDiag.AuditRecipes(output);
                    break;
                case "uitab":
                    {
                        int page = 1;
                        if (parts.Length > 1)
                        {
                            int.TryParse(parts[1], out page);
                        }
                        output.AppendLine(RecipeTabUi.SelectPage(page));
                    }
                    break;
                case "dronebase":
                    {
                        StringBuilder sbDrone = new StringBuilder();
                        DroneMiningBaseCore.Dump(sbDrone, parts.Length > 1 && parts[1] == "v");
                        sbDrone.Append(Features.DroneMiningBase.DroneMiningBaseVisual.Describe());
                        output.Append(sbDrone.ToString());
                    }
                    break;
                case "droneveins":
                    // 〔0.9.1〕逐基站列出周边矿脉与"未选中原因"，排查光栅石等稀有矿采不到。
                    DroneVeinScan(parts, output);
                    break;
                case "dronecraft":
                    // 〔0.9.1〕打印建造无人机组件与 craft 实体状态，排查无人机不可见。
                    DroneCraftInfo(parts, output);
                    break;
                case "dronebasereset":
                    DroneMiningBaseCore.ResetSession();
                    output.AppendLine("  已清空无人机采矿基站状态缓存（下一逻辑帧会重新扫描）");
                    break;
                case "dronecopy":
                    // 〔0.8.6〕复现 shift+左键复制建筑设置：CopyFromFactoryObject -> GenerateBuildPreviews
                    // -> prebuild.parameters -> BuildFinally，用于定位 200 格仓储的参数数组越界崩溃。
                    DroneCopyBuild(parts, output);
                    break;
                case "dronebans":
                    // 〔0.8.6〕设置第一个无人机采矿基站的仓储 bans（自动化容量分隔），验证滑条不再被强制归零。
                    DroneSetBans(parts, output);
                    break;
                case "dronefilter":
                    // 〔0.8.6〕把第一个无人机采矿基站改成过滤仓储并写入过滤（复现 200 格过滤复制崩溃用）。
                    DroneSetFilters(parts, output);
                    break;
                case "dronepaste":
                    // 〔0.8.6〕模拟 Ctrl+V 粘贴建筑设置到已存在的 2714（复现 200 格粘贴越界崩溃）。
                    DronePasteSettings(parts, output);
                    break;
                case "dronestorage":
                    // 〔0.8.6〕打印无人机采矿基站仓储状态（type/bans/过滤格/库存物品）。
                    DroneStorageInfo(parts, output);
                    break;
                case "droneclear":
                    // 〔0.9.1〕清空无人机采矿基站仓储，用于验证"仓储已满 → 无人机停飞/不可见"。
                    DroneClearStorage(parts, output);
                    break;
                case "tpbase":
                    // 〔0.8.6〕把玩家传送到指定实体正上方 1.5 m 并置 Walk（验收引力弹弓/基站触发距离用）。
                    TeleportToEntity(parts, output);
                    break;
                case "droneview":
                    // 〔0.9.1〕把镜头定位到基站侧上方并朝向基站，供截图确认无人机实体是否可见。
                    DroneView(parts, output);
                    break;
                case "dronerender":
                    // 〔0.9.1〕运行期切换无人机 GPU 渲染态覆盖（A/B 验证可见性）：dronerender [stage] [anim]
                    {
                        int st = parts.Length > 1 ? int.Parse(parts[1]) : 2;
                        int an = parts.Length > 2 ? int.Parse(parts[2]) : 2;
                        output.AppendLine(Features.DroneMiningBase.DroneMiningBaseVisual.SetRenderStageForDev(st, an));
                    }
                    break;
                case "prebdump":
                    // 〔0.8.6〕导出预建造池（排查建造无人机自动施工时 ApplyPrebuildParametersToEntity 崩溃）。
                    DumpPrebuilds(parts, output);
                    break;
                case "prebbuild":
                    // 〔0.8.6〕强制完成指定预建造（可先清 itemRequired），用于复现施工落地崩溃。
                    BuildPrebuild(parts, output);
                    break;
                case "prebbuildall":
                    // 〔0.8.6〕强制完成所有匹配 proto 的预建造（逐个 BuildFinally，复现批量施工崩溃）。
                    BuildAllPrebuilds(parts, output);
                    break;
                case "sling":
                    output.Append(Features.Slingshot.SlingshotDiag.DumpStatus());
                    break;
                case "slingbuildings":
                    output.Append(Features.Slingshot.SlingshotDiag.DumpBuildings());
                    break;
                case "slingvoyage":
                    output.Append(Features.Slingshot.SlingshotDiag.DumpVoyage());
                    break;
                case "slingenergy":
                    // 〔0.11.0〕弹弓能耗/电网诊断（1 GW/光年、发射前校验、预扣、掉电状态）。
                    output.Append(Features.Slingshot.SlingshotDiag.DumpEnergy());
                    break;
                case "infiniteres":
                    // 〔0.11.0〕无限资源模式验证：infiniteres [倍率=100]；无参数时只打印当前值。测试后请恢复为 1。
                    {
                        GameData gd = GameMain.data;
                        if (gd == null || gd.gameDesc == null)
                        {
                            output.AppendLine("  [infiniteres] GameData/GameDesc 未就绪");
                        }
                        else if (parts.Length > 1)
                        {
                            float mult = float.Parse(parts[1]);
                            gd.gameDesc.resourceMultiplier = mult;
                            output.AppendLine("  [infiniteres] resourceMultiplier=" + mult
                                + " isInfiniteResource=" + gd.gameDesc.isInfiniteResource
                                + "（仅实机验证用；测试后恢复 1）");
                        }
                        else
                        {
                            output.AppendLine("  [infiniteres] resourceMultiplier="
                                + gd.gameDesc.resourceMultiplier
                                + " isInfiniteResource=" + gd.gameDesc.isInfiniteResource);
                        }
                    }
                    break;
                case "slingtargets":
                    output.Append(Features.Slingshot.SlingshotDiag.DumpTargets());
                    break;
                case "slingtarget":
                    {
                        int targetPlanet = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                        output.AppendLine(Features.Slingshot.SlingshotDiag.SetTarget(targetPlanet));
                    }
                    break;
                case "slinglaunch":
                    {
                        int launchPlanet = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                        output.AppendLine(Features.Slingshot.SlingshotDiag.Launch(launchPlanet));
                    }
                    break;
                case "slingabort":
                    output.AppendLine(Features.Slingshot.SlingshotDiag.AbortVoyage());
                    break;
                case "slingui":
                    output.Append(Features.Slingshot.SlingshotDiag.DumpUI());
                    break;
                case "slingcomboopen":
                    // 〔0.10.0〕脚本化打开「目标星系」下拉（无鼠标键鼠环境下截图验收分页/滚动）。
                    output.AppendLine(Features.Slingshot.SlingshotWindow.DebugOpenStarCombo());
                    break;
                case "slingcomboscroll":
                    {
                        int rows = parts.Length > 1 ? int.Parse(parts[1]) : 6;
                        output.AppendLine(Features.Slingshot.SlingshotWindow.DebugScrollStarCombo(rows));
                    }
                    break;
                case "slingcomboscrollp":
                    {
                        int rows = parts.Length > 1 ? int.Parse(parts[1]) : 6;
                        output.AppendLine(Features.Slingshot.SlingshotWindow.DebugScrollPlanetCombo(rows));
                    }
                    break;
                case "slingcombodump":
                    // 〔0.10.0〕遍历自建窗口全部 Text 的诊断（font/cull/color/父链/屏幕坐标），排查下拉文字不可见。
                    output.Append(Features.Slingshot.SlingshotWindow.DebugDumpTexts());
                    break;
                case "slingautotest":
                    // 〔0.8.6〕自驱动验收：传送到 2715 旁 → 设目标 → 发射 → 每 0.5s 把航行阶段写入 LogOutput。
                    output.AppendLine(StartSlingshotAutoTest(parts));
                    break;
                case "buildatp":
                    // 〔0.4.1〕在指定星球的已加载工厂上完整建造一个建筑（跨星球投递测试用）。
                    BuildAtPlanet(parts, output);
                    break;
                case "mdtarget":
                    // 〔0.4.1〕把 2706 的投递目标直接设为指定物流塔。
                    SetMassDriverTarget(parts, output);
                    break;
                case "hold":
                    // 〔0.4.1〕切到建造模式并手持指定物品（验证 2710 极点吸附预览用）。
                    HoldBuildItem(parts, output);
                    break;
                case "mdflight":
                    // 〔0.4.1〕强制生成一个投递飞行包裹（同星球），用于验证抛物线动画/落地入库。
                    ForceMassDriverFlight(output);
                    break;
                case "picker":
                    output.Append(RecipePickerPageUi.Describe());
                    RecipePickerDiag.DumpPicker(output);
                    break;
                case "pickerplan":
                    // 〔0.13.0〕机器配方选择器页签规划（页签=GridIndex 千位、无子页）：pickerplan [filter=4]。
                    {
                        int filter = parts.Length > 1 ? int.Parse(parts[1]) : 4;
                        output.Append(RecipePickerPageUi.DumpPlan(filter));
                    }
                    break;
                case "pickeropen":
                    {
                        int filter = 1;
                        if (parts.Length > 1)
                        {
                            int.TryParse(parts[1], out filter);
                        }
                        RecipePickerDiag.OpenPicker(output, filter);
                    }
                    break;
                case "pickerclose":
                    RecipePickerDiag.ClosePicker(output);
                    break;
                case "jumptest":
                    {
                        int recipeId = 0;
                        if (parts.Length > 1)
                        {
                            int.TryParse(parts[1], out recipeId);
                        }
                        if (recipeId <= 0)
                        {
                            output.AppendLine("  用法：jumptest <运行期配方ID>");
                        }
                        else
                        {
                            RecipePickerDiag.JumpTest(output, recipeId);
                        }
                    }
                    break;
                case "tabs":
                    if (!RecipeTabsFeature.Enabled)
                    {
                        output.AppendLine("  [熔炼页] 已禁用（Features/EnableRecipeTabs=false）");
                    }
                    else if (UIRoot.instance == null || UIRoot.instance.uiGame == null || UIRoot.instance.uiGame.replicator == null)
                    {
                        output.AppendLine("  游戏 UI 未就绪（先进入游戏）");
                    }
                    else
                    {
                        // 不要求窗口已经 active：openui 与 tabs 常在同一批命令里同帧执行，
                        // 窗口 active 要下一帧才为 true。这里直接请求打开，再靠 AfterRefresh 手动填格。
                        try
                        {
                            if (!UIRoot.instance.uiGame.replicator.active)
                            {
                                UIRoot.instance.uiGame.replicator._Open();
                                output.AppendLine("  已请求打开合成窗口（若本次输出全 0，请 2 秒后再执行一次 tabs）");
                            }
                        }
                        catch (Exception ex)
                        {
                            output.AppendLine("  打开合成窗口失败：" + ex.Message);
                        }
                        output.Append(RecipeTabUi.DiagnosePages());
                    }
                    break;
                case "openplanet":
                    OpenPlanetDetail(parts, output);
                    break;
                case "closeplanet":
                    if (UIRoot.instance != null && UIRoot.instance.uiGame != null)
                    {
                        UIRoot.instance.uiGame.SetPlanetDetail(null);
                        output.AppendLine("  已关闭星球详情。");
                    }
                    break;
                case "openstorage":
                    OpenStorageWindow(parts, output);
                    break;
                case "ruininfo":
                    DumpRuinInfo(parts, output);
                    break;
                case "mdinfo":
                    DumpMassDrivers(output);
                    break;
                case "mdpanel":
                    output.Append(MassDriverWindow.DumpUIState());
                    break;
                case "mdinfoall":
                    DumpAllMassDrivers(output);
                    break;
                case "mdtest":
                    TestMassDriverDelivery(parts, output);
                    break;
                case "mdselect":
                    SelectMassDriverTarget(parts, output);
                    break;
                case "mdplanet":
                    SetMassDriverPlanet(parts, output);
                    break;
                case "mdfire":
                    ForceMassDriverReady(parts, output);
                    break;
                case "mdtrash":
                    DumpMassDriverTrash(output);
                    break;
                case "mdgoto":
                    GotoMassDriver(parts, output);
                    break;
                case "mdview":
                    OpenEjectorWindowById(parts, output);
                    break;
                case "newgame":
                    StartNewGame(parts, output);
                    break;
                case "uipage":
                    {
                        int n = 1;
                        if (parts.Length > 1)
                        {
                            int.TryParse(parts[1], out n);
                        }
                        output.AppendLine(RecipeTabUi.SelectSubPage(n));
                    }
                    break;
                case "pickertab":
                    {
                        int n = 1;
                        if (parts.Length > 1)
                        {
                            int.TryParse(parts[1], out n);
                        }
                        output.AppendLine(RecipePickerPageUi.SelectTab(n));
                    }
                    break;
                case "pickerpage":
                    {
                        int n = 1;
                        if (parts.Length > 1)
                        {
                            int.TryParse(parts[1], out n);
                        }
                        output.AppendLine(RecipePickerPageUi.SelectSubPage(n));
                    }
                    break;
                case "dumptabs":
                    output.AppendLine(RecipeTabUi.DumpAll());
                    break;
                case "machinepicker":
                    output.AppendLine(RecipePickerPageUi.DumpMachines());
                    break;
                case "buildmenu":
                    {
                        StringBuilder sbMenu = new StringBuilder();
                        DumpBuildMenu(sbMenu);
                        output.Append(sbMenu.ToString());
                    }
                    break;
                case "relicmodel":
                    {
                        StringBuilder sbModels = new StringBuilder();
                        DSPMechDawn.Features.Relic.RelicDiagnostics.DumpModels(sbModels);
                        output.Append(sbModels.ToString());
                    }
                    break;
                case "relicgoto":
                    DSPMechDawn.Features.Relic.RelicDiagnostics.RequestGoto(parts, output);
                    break;
                case "veins":
                    {
                        StringBuilder sbVeins = new StringBuilder();
                        DSPMechDawn.Features.Worldgen.VeinDiag.Dump(sbVeins);
                        output.Append(sbVeins.ToString());
                    }
                    break;
                case "loadplanet":
                    LoadPlanetFactory(parts, output);
                    break;
                case "tickdebug":
                    output.AppendLine(string.Format(
                        "  GameTick(long,bool) 后缀触发={0}，FactorySystemFacilityGameTick_Parallel 后缀触发={1}，GameMain.gameTick={2}",
                        System.Threading.Interlocked.Read(ref _gameTickPostfixCount),
                        System.Threading.Interlocked.Read(ref _factoryTickParallelCount),
                        GameMain.gameTick));
                    break;
                case "save":
                    SaveGame(parts, output);
                    break;
                case "load":
                    LoadGame(parts, output);
                    break;
                case "remove":
                    RemoveEntity(parts, output);
                    break;
                case "station":
                    CreateStation(parts, output);
                    break;
                case "guardtest":
                    GuardTest(parts, output);
                    break;
                case "placeat":
                    PlaceAtLatitude(parts, output);
                    break;
                default:
                    output.AppendLine("  [未知命令] " + command);
                    break;
            }
        }

        private static void Shot(string rest, StringBuilder output)
        {
            string path = !string.IsNullOrEmpty(rest)
                ? rest
                : Path.Combine(DevDir, "shot_" + DateTime.Now.ToString("HHmmss") + ".png");
            ScreenCapture.CaptureScreenshot(path);
            output.AppendLine("  截图：" + path);
            Plugin.Log.LogInfo("[Dev] 截图：" + path);
        }

        private static void DumpPosition(StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null)
            {
                output.AppendLine("  当前没有所在星球（可能在主菜单）。");
                return;
            }
            Player player = GameMain.mainPlayer;
            output.AppendLine("  planet id=" + planet.id + " radius=" + planet.radius + " type=" + planet.type);
            if (player != null)
            {
                output.AppendLine("  player.position=" + player.position + " |position|=" + player.position.magnitude);
            }
            output.AppendLine("  factory.entityCount=" + (planet.factory != null ? planet.factory.entityCount : 0));
        }

        private static void DumpLdb(string path, StringBuilder output)
        {
            if (string.IsNullOrEmpty(path))
            {
                path = Path.Combine(DevDir, "ldb_dump.txt");
            }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("items=" + LDB.items.dataArray.Length + " recipes=" + LDB.recipes.dataArray.Length
                + " techs=" + LDB.techs.dataArray.Length + " models=" + LDB.models.dataArray.Length);
            sb.AppendLine();
            sb.AppendLine("[材料/物品 6100-6197]");
            for (int id = 6100; id <= 6197; id++)
            {
                ItemProto proto = LDB.items.Select(id);
                if (proto == null)
                {
                    continue;
                }
                sb.AppendLine(string.Format("{0} | {1} | {2} | fluid={3} stack={4} type={5} grid={6} icon={7}",
                    id, proto.Name, proto.name, proto.IsFluid, proto.StackSize, proto.Type, proto.GridIndex, proto.IconPath));
            }
            sb.AppendLine();
            sb.AppendLine("[建筑 2705-2715]");
            foreach (int id in new int[] { 2705, 2706, 2710, 2711, 2713, 2714, 2715 })
            {
                ItemProto proto = LDB.items.Select(id);
                if (proto == null)
                {
                    sb.AppendLine(id + " | 缺失");
                    continue;
                }
                PrefabDesc desc = proto.prefabDesc;
                sb.AppendLine(string.Format(
                    "{0} | {1} | model={2} buildIndex={3} preTech={4} isEntity={5} isAssembler={6} recipeType={7} isPowerGen={8} workEnergy/tick={9} heat={10}",
                    id, proto.Name, proto.ModelIndex, proto.BuildIndex, proto.PreTechOverride, proto.IsEntity,
                    desc != null && desc.isAssembler, desc != null ? desc.assemblerRecipeType.ToString() : "null",
                    desc != null && desc.isPowerGen, desc != null ? desc.workEnergyPerTick : 0, proto.HeatValue));
            }
            sb.AppendLine();
            sb.AppendLine("[配方 46xxx 与编辑]");
            for (int i = 0; i < LDB.recipes.dataArray.Length; i++)
            {
                RecipeProto recipe = LDB.recipes.dataArray[i];
                if (recipe == null)
                {
                    continue;
                }
                int docId = recipe.ID;
                bool isOurs = docId != recipe.ID;
                if (!isOurs && recipe.ID > 200)
                {
                    continue;
                }
                sb.AppendLine(string.Format("{0} | {1} | type={2} time={3} hand={4} grid={5} in={6} out={7}",
                    recipe.ID, recipe.Name, recipe.Type, recipe.TimeSpend, recipe.Handcraft, recipe.GridIndex,
                    JoinIds(recipe.Items, recipe.ItemCounts), JoinIds(recipe.Results, recipe.ResultCounts)));
            }
            sb.AppendLine();
            sb.AppendLine("[科技 19xx]");
            foreach (TechDef def in GeneratedTechs.All)
            {
                TechProto tech = LDB.techs.Select(def.Id);
                if (tech == null)
                {
                    sb.AppendLine(def.Id + " | 缺失");
                    continue;
                }
                sb.AppendLine(string.Format("{0} | {1} | hash={2} pre=[{3}] unlock={4} hidden={5} labTech={6} items=[{7}] pts=[{8}] pos=({9},{10})",
                    def.Id, tech.Name, tech.HashNeeded, JoinInts(tech.PreTechs), tech.UnlockRecipes != null ? tech.UnlockRecipes.Length : 0,
                    tech.IsHiddenTech, tech.IsLabTech, JoinInts(tech.Items), JoinInts(tech.ItemPoints), tech.Position.x, tech.Position.y));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            output.AppendLine("  已导出 LDB 摘要：" + path);
        }

        private static void Give(string[] parts, StringBuilder output)
        {
            if (parts.Length < 3)
            {
                output.AppendLine("  用法：give <itemId> <count>");
                return;
            }
            int itemId = int.Parse(parts[1]);
            int count = int.Parse(parts[2]);
            Player player = GameMain.mainPlayer;
            int added = player.TryAddItemToPackage(itemId, count, 0, true);
            output.AppendLine(string.Format("  give {0} x{1} -> added={2}", itemId, count, added));
        }

        private static void UnlockAll(StringBuilder output)
        {
            int ok = 0;
            foreach (TechDef def in GeneratedTechs.All)
            {
                try
                {
                    GameMain.history.UnlockTech(def.Id);
                    ok++;
                }
                catch (Exception ex)
                {
                    output.AppendLine("  unlocktech " + def.Id + " 失败：" + ex.Message);
                }
            }
            output.AppendLine("  unlockall：解锁 " + ok + "/" + GeneratedTechs.All.Length + " 项机械黎明科技");
        }

        /// <summary>
        /// 开发期：解锁 LDB 里的**全部科技**（原版 + 本 MOD），用于无人值守的配方 UI 验收
        /// （只看已解锁配方，才能确认「配方页/选择器里哪些配方真的可见」）。
        /// 只影响当前测试档，不是正式玩法入口。
        /// </summary>
        private static void UnlockAllTech(StringBuilder output)
        {
            if (GameMain.history == null || LDB.techs == null || LDB.techs.dataArray == null)
            {
                output.AppendLine("  科技数据未就绪（先进入存档）");
                return;
            }
            int ok = 0;
            int failed = 0;
            foreach (TechProto tech in LDB.techs.dataArray)
            {
                if (tech == null)
                {
                    continue;
                }
                try
                {
                    GameMain.history.UnlockTech(tech.ID);
                    ok++;
                }
                catch
                {
                    failed++;
                }
            }
            output.AppendLine(string.Format("  unlockalltech：解锁 {0} 项（失败 {1}），科技总数 {2}",
                ok, failed, LDB.techs.dataArray.Length));
        }

        private static void UnlockTech(string[] parts, StringBuilder output)
        {
            int techId = int.Parse(parts[1]);
            GameMain.history.UnlockTech(techId);
            output.AppendLine("  unlocktech " + techId + " 完成");
        }

        private static void Place(string[] parts, StringBuilder output, bool prebuildOnly)
        {
            int itemId = int.Parse(parts[1]);
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法放置。");
                return;
            }
            ItemProto proto = LDB.items.Select(itemId);
            if (proto == null)
            {
                output.AppendLine("  物品不存在：" + itemId);
                return;
            }
            PlanetFactory factory = planet.factory;
            Player player = GameMain.mainPlayer;

            // 以玩家当前位置的法线方向取星球表面一点；尽量用地图高度修正。
            Vector3 dir = player.position.normalized;
            float height = planet.radius;
            try
            {
                float modified = planet.data.QueryModifiedHeight(dir * planet.radius);
                if (modified > 1f && modified < planet.radius * 3f)
                {
                    height = modified;
                }
            }
            catch
            {
            }
            Vector3 pos = dir * (height + 0.3f);
            Quaternion rot = Quaternion.LookRotation(Vector3.forward, dir);

            output.AppendLine(string.Format("  放置 {0}（{1}）pos={2} |pos|={3} radius={4}", itemId, proto.Name, pos, pos.magnitude, planet.radius));

            if (!prebuildOnly)
            {
                EntityData entity = default;
                entity.protoId = (short)itemId;
                entity.modelIndex = (short)proto.ModelIndex;
                entity.pos = pos;
                entity.rot = rot;
                entity.alt = pos.magnitude;
                entity.tilt = 0;
                entity.localized = true;
                int eid = factory.AddEntityDataWithComponents(entity, 0);
                output.AppendLine("  AddEntityDataWithComponents -> entityId=" + eid
                    + (eid > 0 ? " protoId=" + factory.entityPool[eid].protoId + " modelIndex=" + factory.entityPool[eid].modelIndex : string.Empty));
                return;
            }

            PrebuildData prebuild = default;
            prebuild.protoId = (short)itemId;
            prebuild.modelIndex = (short)proto.ModelIndex;
            prebuild.pos = pos;
            prebuild.rot = rot;
            prebuild.pos2 = pos;
            prebuild.rot2 = rot;
            prebuild.itemRequired = 1;
            prebuild.id = 0;
            int prebuildId = factory.AddPrebuildDataWithComponents(prebuild);
            output.AppendLine("  AddPrebuildDataWithComponents -> prebuildId=" + prebuildId);
        }

        /// <summary>
        /// 走完整建造链路：预建造 -> PlanetFactory.BuildFinally，才会创建运行期组件（如发电组件）。
        /// </summary>
        private static void BuildAtPlayer(string[] parts, StringBuilder output)
        {
            int itemId = int.Parse(parts[1]);
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法放置。");
                return;
            }
            ItemProto proto = LDB.items.Select(itemId);
            if (proto == null)
            {
                output.AppendLine("  物品不存在：" + itemId);
                return;
            }
            PlanetFactory factory = planet.factory;
            Player player = GameMain.mainPlayer;

            Vector3 dir = player.position.normalized;
            float height = planet.radius;
            try
            {
                float modified = planet.data.QueryModifiedHeight(dir * planet.radius);
                if (modified > 1f && modified < planet.radius * 3f)
                {
                    height = modified;
                }
            }
            catch
            {
            }
            Vector3 pos = dir * (height + 0.3f);
            Quaternion rot = Quaternion.LookRotation(Vector3.forward, dir);
            if (parts.Length > 2)
            {
                float tilt = float.Parse(parts[2]);
                rot = rot * Quaternion.Euler(tilt, 0f, 0f);
                output.AppendLine("  旋转附加仰角=" + tilt + "°");
            }

            PrebuildData prebuild = default;
            prebuild.protoId = (short)itemId;
            prebuild.modelIndex = (short)proto.ModelIndex;
            prebuild.pos = pos;
            prebuild.rot = rot;
            prebuild.pos2 = pos;
            prebuild.rot2 = rot;
            prebuild.itemRequired = 1;
            prebuild.id = 0;

            int beforeCursor = factory.entityCursor;
            int prebuildId = factory.AddPrebuildDataWithComponents(prebuild);
            output.AppendLine("  预建造 pos=" + pos + " |pos|=" + pos.magnitude + " -> prebuildId=" + prebuildId);
            if (prebuildId <= 0)
            {
                output.AppendLine("  预建造失败，终止。");
                return;
            }

            bool built = false;
            try
            {
                output.AppendLine("  建造前诊断：player=" + (player != null) + " controller=" + (player != null && player.controller != null) + " actionBuild=" + (player != null && player.controller != null && player.controller.actionBuild != null) + " history=" + (GameMain.history != null) + " localPlanet=" + (GameMain.localPlanet != null));
                bool flatten = parts.Length <= 3 || parts[3] != "nf";
                factory.BuildFinally(player, prebuildId, true, flatten);
                built = true;
            }
            catch (Exception ex)
            {
                output.AppendLine("  BuildFinally 异常：" + ex.GetType().Name + " " + ex.Message);
                output.AppendLine(ex.ToString());
                output.AppendLine("  尝试兜底手动建造链路（跳过原版收尾里的场景/统计通知）……");
                try
                {
                    EntityData fallback = default(EntityData);
                    fallback.protoId = (short)itemId;
                    fallback.modelIndex = (short)proto.ModelIndex;
                    fallback.pos = pos;
                    fallback.rot = rot;
                    fallback.alt = pos.magnitude;
                    fallback.tilt = 0f;
                    fallback.localized = true;
                    int fallbackId = factory.AddEntityDataWithComponents(fallback, prebuildId);
                    output.AppendLine("  兜底步骤1 AddEntityDataWithComponents -> eid=" + fallbackId);
                    if (fallbackId > 0)
                    {
                        try
                        {
                            player.controller.actionBuild.NotifyBuilt(-prebuildId, fallbackId);
                            output.AppendLine("  兜底步骤2 NotifyBuilt ok");
                        }
                        catch (Exception e2)
                        {
                            output.AppendLine("  兜底步骤2 NotifyBuilt 异常：" + e2.GetType().Name + " " + e2.Message);
                        }
                        try
                        {
                            factory.RemovePrebuildWithComponents(prebuildId);
                            output.AppendLine("  兜底步骤3 RemovePrebuild ok");
                        }
                        catch (Exception e3)
                        {
                            output.AppendLine("  兜底步骤3 RemovePrebuild 异常：" + e3.GetType().Name + " " + e3.Message);
                        }
                        try
                        {
                            GameMain.history.MarkItemBuilt(itemId);
                            output.AppendLine("  兜底步骤4 MarkItemBuilt ok");
                        }
                        catch (Exception e4)
                        {
                            output.AppendLine("  兜底步骤4 MarkItemBuilt 异常：" + e4.GetType().Name + " " + e4.Message);
                        }
                    }
                    output.AppendLine("  兜底建造完成：entityCursor " + beforeCursor + " -> " + factory.entityCursor);
                }
                catch (Exception e5)
                {
                    output.AppendLine("  兜底链路异常：" + e5);
                    return;
                }
            }
            if (built)
            {
                output.AppendLine("  BuildFinally 完成：entityCursor " + beforeCursor + " -> " + factory.entityCursor);
            }
            for (int i = beforeCursor; i < factory.entityCursor; i++)
            {
                EntityData entity = factory.entityPool[i];
                if (entity.id != i)
                {
                    continue;
                }
                output.AppendLine(string.Format(
                    "  eid={0} protoId={1} model={2} assembler={3} powerGen={4} ejector={5} inserter={6} miner={7}",
                    entity.id, entity.protoId, entity.modelIndex, entity.assemblerId, entity.powerGenId,
                    entity.ejectorId, entity.inserterId, entity.minerId));
            }
        }

        /// <summary>
        /// 〔0.8.6〕复现 shift+左键「复制建筑设置」的完整落地链路：
        ///   BuildingParameters.CopyFromFactoryObject（= 原版 shift 复制）
        ///   → BuildingParameters.template.GenerateBuildPreviews（原版生成建造预览，内部 ToParamsArray）
        ///   → PrebuildData.InitParametersArray(preview.paramCount) + 拷贝参数
        ///   → PlanetFactory.BuildFinally（原版落地，内部 ApplyPrebuildParametersToEntity）
        /// 用来稳定复现 200 格仓储建筑的参数数组越界，不需要鼠标注入。
        /// </summary>
        private static void DroneCopyBuild(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法复现。");
                return;
            }
            PlanetFactory factory = planet.factory;
            Player player = GameMain.mainPlayer;

            int sourceEid = 0;
            if (parts.Length > 1)
            {
                int.TryParse(parts[1], out sourceEid);
            }
            if (sourceEid <= 0)
            {
                for (int i = 1; i < factory.entityCursor; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id == i && e.protoId == (short)DroneMiningBaseConsts.ItemId)
                    {
                        sourceEid = i;
                        break;
                    }
                }
            }
            if (sourceEid <= 0)
            {
                output.AppendLine("  找不到无人机采矿基站（先 place 2714，或 dronecopy <源eid>）");
                return;
            }

            BuildingParameters bp = default(BuildingParameters);
            bool copied = false;
            try
            {
                copied = bp.CopyFromFactoryObject(sourceEid, factory, true, false);
            }
            catch (Exception e)
            {
                output.AppendLine("  CopyFromFactoryObject 异常：" + e);
                return;
            }
            output.AppendLine(string.Format("  复制源 eid={0} -> ok={1} type={2} itemId={3} model={4} recipe={5} filter={6} yaw={7:0.0}",
                sourceEid, copied, bp.type, bp.itemId, bp.modelIndex, bp.recipeId, bp.filterId, bp.yaw));

            int[] rawParams = null;
            int rawCount = 0;
            bp.ToParamsArray(ref rawParams, ref rawCount);
            output.AppendLine("  ToParamsArray（复制模板）：len=" + (rawParams == null ? -1 : rawParams.Length) + " paramCount=" + rawCount
                + " head=[" + JoinInts(rawParams, 0, 8) + "]");

            BuildingParameters.template = bp;
            List<BuildPreview> previews = new List<BuildPreview>();
            try
            {
                BuildingParameters.template.GenerateBuildPreviews(previews);
            }
            catch (Exception e)
            {
                output.AppendLine("  GenerateBuildPreviews 异常：" + e);
                return;
            }
            int pvCount = 0;
            int[] pvParams = null;
            if (previews.Count > 0)
            {
                pvCount = previews[0].paramCount;
                pvParams = previews[0].parameters;
            }
            output.AppendLine("  GenerateBuildPreviews：count=" + previews.Count + " paramCount=" + pvCount
                + " len=" + (pvParams == null ? -1 : pvParams.Length)
                + " head=[" + JoinInts(pvParams, 0, 8) + "]");

            ItemProto proto = LDB.items.Select(DroneMiningBaseConsts.ItemId);
            if (proto == null)
            {
                output.AppendLine("  物品 2714 不存在");
                return;
            }
            Vector3 dir = player.position.normalized;
            float height = planet.radius;
            try
            {
                float modified = planet.data.QueryModifiedHeight(dir * planet.radius);
                if (modified > 1f && modified < planet.radius * 3f)
                {
                    height = modified;
                }
            }
            catch
            {
            }
            float offsetMeters = parts.Length > 2 ? float.Parse(parts[2]) : 18f;
            Vector3 tangent = Vector3.Cross(dir, Vector3.up);
            if (tangent.sqrMagnitude < 0.01f)
            {
                tangent = Vector3.Cross(dir, Vector3.right);
            }
            tangent = tangent.normalized;
            Vector3 pos = (dir * height + tangent * offsetMeters).normalized * (height + 0.3f);
            Quaternion rot = Quaternion.LookRotation(Vector3.forward, dir);
            output.AppendLine("  复制建造位置：距玩家 " + offsetMeters + "m pos=" + pos + " |pos|=" + pos.magnitude);

            PrebuildData prebuild = default(PrebuildData);
            prebuild.protoId = (short)DroneMiningBaseConsts.ItemId;
            prebuild.modelIndex = (short)proto.ModelIndex;
            prebuild.pos = pos;
            prebuild.rot = rot;
            prebuild.pos2 = pos;
            prebuild.rot2 = rot;
            prebuild.itemRequired = 1;
            prebuild.recipeId = bp.recipeId;
            prebuild.filterId = bp.filterId;
            prebuild.content = bp.content;
            prebuild.InitParametersArray(pvCount);
            for (int i = 0; i < pvCount; i++)
            {
                prebuild.parameters[i] = pvParams[i];
            }
            int prebuildId = factory.AddPrebuildDataWithComponents(prebuild);
            output.AppendLine("  预建造 prebuildId=" + prebuildId + " prebuild.paramCount=" + pvCount);
            if (prebuildId <= 0)
            {
                output.AppendLine("  预建造失败，终止。");
                return;
            }

            int beforeCursor = factory.entityCursor;
            try
            {
                factory.BuildFinally(player, prebuildId, true, true);
                output.AppendLine("  BuildFinally 返回（未抛异常）entityCursor " + beforeCursor + " -> " + factory.entityCursor);
            }
            catch (Exception e)
            {
                output.AppendLine("  BuildFinally 抛出异常：" + e.GetType().Name + " " + e.Message);
                output.AppendLine(e.ToString());
            }
            for (int i = beforeCursor; i < factory.entityCursor; i++)
            {
                EntityData entity = factory.entityPool[i];
                if (entity.id != i)
                {
                    continue;
                }
                output.AppendLine(string.Format("  新实体 eid={0} proto={1} storageId={2} battleBaseId={3}",
                    entity.id, entity.protoId, entity.storageId, entity.battleBaseId));
            }
        }

        private static string JoinInts(int[] arr, int from, int count)
        {
            if (arr == null)
            {
                return "null";
            }
            StringBuilder sb = new StringBuilder();
            int end = Mathf.Min(arr.Length, from + count);
            for (int i = from; i < end; i++)
            {
                if (sb.Length > 0)
                {
                    sb.Append(',');
                }
                sb.Append(arr[i]);
            }
            return sb.ToString();
        }

        /// <summary>〔0.8.6〕设置第一个 2714 基站的仓储 bans，并打印前后值（验证不被强制归零）。</summary>
        private static void DroneSetBans(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            int bans = parts.Length > 1 ? int.Parse(parts[1]) : 50;
            PlanetFactory factory = planet.factory;
            for (int i = 1; i < factory.entityCursor; i++)
            {
                EntityData e = factory.entityPool[i];
                if (e.id != i || e.protoId != (short)DroneMiningBaseConsts.ItemId)
                {
                    continue;
                }
                StorageComponent storage = factory.factoryStorage.storagePool[e.storageId];
                if (storage == null)
                {
                    output.AppendLine("  实体 " + i + " 没有仓储组件");
                    return;
                }
                int before = storage.bans;
                storage.SetBans(bans);
                output.AppendLine(string.Format("  eid={0} storage={1} 格 bans: {2} -> {3}（滑条值应为 size-bans={4}）",
                    i, storage.size, before, storage.bans, storage.size - storage.bans));
                return;
            }
            output.AppendLine("  找不到无人机采矿基站（先 place 2714）");
        }

        /// <summary>〔0.8.6〕导出预建造池：id/protoId/itemRequired/参数数组长度与头部值。</summary>
        private static void DumpPrebuilds(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            PlanetFactory factory = planet.factory;
            int filter = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            PrebuildData[] pool = factory.prebuildPool;
            int cursor = factory.prebuildCursor;
            int count = 0;
            for (int i = 1; i < cursor && i < pool.Length; i++)
            {
                PrebuildData pb = pool[i];
                if (pb.id != i || pb.isDestroyed)
                {
                    continue;
                }
                if (filter > 0 && pb.protoId != (short)filter)
                {
                    continue;
                }
                count++;
                output.AppendLine(string.Format(
                    "  prebuild id={0} proto={1} model={2} itemRequired={3} paramCount={4} len={5} head=[{6}] pos=({7:0.0},{8:0.0},{9:0.0})",
                    i, pb.protoId, pb.modelIndex, pb.itemRequired, pb.paramCount,
                    pb.parameters == null ? -1 : pb.parameters.Length,
                    JoinInts(pb.parameters, 0, 8),
                    pb.pos.x, pb.pos.y, pb.pos.z));
            }
            output.AppendLine("  预建造总数（筛选后）=" + count + "，prebuildCursor=" + cursor);
        }

        /// <summary>〔0.8.6〕强制完成指定预建造：prebbuild &lt;id&gt; [force]（force=把 itemRequired 清 0）。</summary>
        private static void BuildPrebuild(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            PlanetFactory factory = planet.factory;
            int id = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            bool force = parts.Length > 2 && parts[2] == "force";
            PrebuildData[] pool = factory.prebuildPool;
            if (id <= 0 || id >= pool.Length || pool[id].id != id)
            {
                output.AppendLine("  预建造不存在：" + id);
                return;
            }
            PrebuildData pb = pool[id];
            output.AppendLine(string.Format("  目标 prebuild id={0} proto={1} itemRequired={2} paramCount={3} len={4} head=[{5}]",
                id, pb.protoId, pb.itemRequired, pb.paramCount, pb.parameters == null ? -1 : pb.parameters.Length,
                JoinInts(pb.parameters, 0, 8)));
            if (force)
            {
                pb.itemRequired = 0;
                pool[id] = pb;
                output.AppendLine("  已把 itemRequired 清 0。");
            }
            int beforeCursor = factory.entityCursor;
            try
            {
                factory.BuildFinally(GameMain.mainPlayer, id);
                output.AppendLine("  BuildFinally 返回 entityCursor " + beforeCursor + " -> " + factory.entityCursor);
            }
            catch (Exception e)
            {
                output.AppendLine("  BuildFinally 抛异常：" + e.GetType().Name + " " + e.Message);
                output.AppendLine(e.ToString());
            }
        }

        /// <summary>〔0.8.6〕逐个 BuildFinally 所有匹配 proto 的预建造（模拟建造无人机施工顺序）。</summary>
        private static void BuildAllPrebuilds(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            PlanetFactory factory = planet.factory;
            int proto = parts.Length > 1 ? int.Parse(parts[1]) : DroneMiningBaseConsts.ItemId;
            int built = 0;
            int failed = 0;
            PrebuildData[] pool = factory.prebuildPool;
            int cursor = factory.prebuildCursor;
            for (int i = 1; i < cursor && i < pool.Length; i++)
            {
                PrebuildData pb = pool[i];
                if (pb.id != i || pb.isDestroyed || pb.protoId != (short)proto)
                {
                    continue;
                }
                pb.itemRequired = 0;
                pool[i] = pb;
                output.AppendLine(string.Format("  build prebuild id={0} proto={1} paramCount={2} len={3} head=[{4}]",
                    i, pb.protoId, pb.paramCount, pb.parameters == null ? -1 : pb.parameters.Length, JoinInts(pb.parameters, 0, 8)));
                try
                {
                    factory.BuildFinally(GameMain.mainPlayer, i);
                    built++;
                }
                catch (Exception e)
                {
                    failed++;
                    output.AppendLine("    异常：" + e.GetType().Name + " " + e.Message);
                }
            }
            output.AppendLine("  prebbuildall 完成：built=" + built + " failed=" + failed);
        }

        /// <summary>〔0.8.6〕把第一个 2714 基站改成过滤仓储并写入前 N 格过滤（复现过滤模式复制崩溃）。</summary>
        private static void DroneSetFilters(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            int itemId = parts.Length > 1 ? int.Parse(parts[1]) : 1001;
            int count = parts.Length > 2 ? int.Parse(parts[2]) : 60;
            if (LDB.items.Select(itemId) == null)
            {
                output.AppendLine("  物品不存在：" + itemId);
                return;
            }
            PlanetFactory factory = planet.factory;
            for (int i = 1; i < factory.entityCursor; i++)
            {
                EntityData e = factory.entityPool[i];
                if (e.id != i || e.protoId != (short)DroneMiningBaseConsts.ItemId || e.storageId <= 0)
                {
                    continue;
                }
                StorageComponent storage = factory.factoryStorage.storagePool[e.storageId];
                if (storage == null)
                {
                    continue;
                }
                storage.type = EStorageType.Filtered;
                int n = Math.Min(count, Math.Min(storage.size, 60));
                for (int j = 0; j < n; j++)
                {
                    storage.SetFilter(j, itemId);
                }
                storage.NotifyStorageChange();
                output.AppendLine(string.Format("  eid={0} storage={1} 格 -> type=Filtered，前 {2} 格过滤={3}({4})",
                    i, storage.size, n, itemId, LDB.items.Select(itemId).name));
                return;
            }
            output.AppendLine("  找不到无人机采矿基站（先 place 2714）");
        }

        /// <summary>〔0.8.6〕模拟 Ctrl+V：从源建筑复制设置，粘贴到已存在的 2714。</summary>
        private static void DronePasteSettings(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            PlanetFactory factory = planet.factory;
            int sourceEid = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            if (sourceEid <= 0)
            {
                sourceEid = FindFirstDroneBase(factory);
            }
            int targetEid = parts.Length > 2 ? int.Parse(parts[2]) : 0;
            if (targetEid <= 0 || targetEid == sourceEid)
            {
                for (int i = 1; i < factory.entityCursor; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id == i && e.protoId == (short)DroneMiningBaseConsts.ItemId && i != sourceEid)
                    {
                        targetEid = i;
                        break;
                    }
                }
            }
            if (sourceEid <= 0 || targetEid <= 0)
            {
                output.AppendLine("  需要至少两个无人机采矿基站（源/目标）；先 place 2714 后再试。");
                return;
            }
            BuildingParameters bp = default(BuildingParameters);
            bool copied = bp.CopyFromFactoryObject(sourceEid, factory, true, false);
            output.AppendLine(string.Format("  复制源 eid={0} -> ok={1} type={2} itemId={3} mode0(bans)={4} mode1={5} 参数长度={6}",
                sourceEid, copied, bp.type, bp.itemId, bp.mode0, bp.mode1, bp.parameters == null ? -1 : bp.parameters.Length));
            bool ok = false;
            try
            {
                ok = bp.PasteToFactoryObject(targetEid, factory);
                output.AppendLine("  PasteToFactoryObject -> " + ok);
            }
            catch (Exception e)
            {
                output.AppendLine("  PasteToFactoryObject 抛异常：" + e.GetType().Name + " " + e.Message);
                output.AppendLine(e.ToString());
            }
            AppendStorageLine(factory, targetEid, output);
        }

        /// <summary>〔0.8.6〕打印指定/全部 2714 基站的仓储状态。</summary>
        private static void DroneStorageInfo(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            PlanetFactory factory = planet.factory;
            int eid = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            if (eid > 0)
            {
                AppendStorageLine(factory, eid, output);
                return;
            }
            int count = 0;
            for (int i = 1; i < factory.entityCursor; i++)
            {
                EntityData e = factory.entityPool[i];
                if (e.id == i && e.protoId == (short)DroneMiningBaseConsts.ItemId)
                {
                    AppendStorageLine(factory, i, output);
                    count++;
                }
            }
            output.AppendLine("  共 " + count + " 座无人机采矿基站");
        }

        private static void AppendStorageLine(PlanetFactory factory, int eid, StringBuilder output)
        {
            if (eid <= 0 || eid >= factory.entityPool.Length || factory.entityPool[eid].id != eid)
            {
                output.AppendLine("  实体不存在：" + eid);
                return;
            }
            EntityData e = factory.entityPool[eid];
            if (e.storageId <= 0 || factory.factoryStorage == null)
            {
                output.AppendLine("  eid=" + eid + " 没有仓储组件");
                return;
            }
            StorageComponent storage = factory.factoryStorage.storagePool[e.storageId];
            if (storage == null)
            {
                output.AppendLine("  eid=" + eid + " 仓储组件为空");
                return;
            }
            int filterCount = 0;
            StringBuilder items = new StringBuilder();
            for (int i = 0; i < storage.size; i++)
            {
                if (storage.grids[i].filter > 0)
                {
                    filterCount++;
                    if (filterCount <= 4)
                    {
                        items.Append(storage.grids[i].filter).Append(' ');
                    }
                }
            }
            output.AppendLine(string.Format("  eid={0} storage={1} 格 type={2} bans={3} 过滤格={4}（样例 {5}） 物品格={6}",
                eid, storage.size, storage.type, storage.bans, filterCount, items.ToString().Trim(), CountNonEmpty(storage)));
        }

        private static int CountNonEmpty(StorageComponent storage)
        {
            int n = 0;
            for (int i = 0; i < storage.size; i++)
            {
                if (storage.grids[i].itemId > 0 && storage.grids[i].count > 0)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>
        /// 〔0.9.1〕诊断：把每座无人机采矿基站周边（默认 100 m）的矿脉全量列出，
        /// 并给出"为什么没被选中"的原因（productId 无效 / amount &lt; 1000 / 超出半径）。
        /// 用于排查用户反馈"地中海的光栅石采不到"。
        /// 用法：droneveins [半径=100] [v]
        /// </summary>
        private static void DroneVeinScan(string[] parts, StringBuilder output)
        {
            float radius = 100f;
            if (parts.Length > 1)
            {
                float.TryParse(parts[1], out radius);
            }
            bool verbose = parts.Length > 2 && parts[2] == "v";
            GameData data = GameMain.data;
            if (data == null || data.factories == null)
            {
                output.AppendLine("  [droneveins] GameData/工厂为空");
                return;
            }
            int baseCount = 0;
            for (int fi = 0; fi < data.factories.Length; fi++)
            {
                PlanetFactory factory = data.factories[fi];
                if (factory == null || factory.planet == null || !factory.planet.factoryLoaded)
                {
                    continue;
                }
                if (factory.defenseSystem == null || factory.defenseSystem.battleBases == null)
                {
                    continue;
                }
                var pool = factory.defenseSystem.battleBases;
                if (pool.buffer == null)
                {
                    continue;
                }
                for (int bi = 1; bi < pool.cursor; bi++)
                {
                    BattleBaseComponent bb = pool.buffer[bi];
                    if (bb == null || bb.id != bi || bb.entityId <= 0)
                    {
                        continue;
                    }
                    EntityData entity = factory.entityPool[bb.entityId];
                    if (entity.id != bb.entityId || entity.protoId != (short)DroneMiningBaseConsts.ItemId)
                    {
                        continue;
                    }
                    baseCount++;
                    Vector3 center = entity.pos;
                    float rangeSqr = radius * radius;
                    int inRange = 0;
                    int excludedProduct = 0;
                    int excludedAmount = 0;
                    int usable = 0;
                    string firstExcluded = null;
                    var groups = new Dictionary<int, List<int>>();
                    for (int vi = 1; vi < factory.veinCursor && vi < factory.veinPool.Length; vi++)
                    {
                        VeinData v = factory.veinPool[vi];
                        if (v.id != vi)
                        {
                            continue;
                        }
                        float dx = v.pos.x - center.x;
                        float dy = v.pos.y - center.y;
                        float dz = v.pos.z - center.z;
                        if (dx * dx + dy * dy + dz * dz > rangeSqr)
                        {
                            continue;
                        }
                        inRange++;
                        string reason = null;
                        if (v.productId <= 0)
                        {
                            excludedProduct++;
                            reason = "productId<=0";
                        }
                        else if (v.amount < DroneMiningBaseConsts.MinVeinAmount)
                        {
                            excludedAmount++;
                            reason = "amount<" + DroneMiningBaseConsts.MinVeinAmount;
                        }
                        if (reason != null)
                        {
                            if (firstExcluded == null)
                            {
                                firstExcluded = "vein=" + vi + " type=" + v.type + " product=" + v.productId
                                    + "(" + ItemName(v.productId) + ") amount=" + v.amount
                                    + " 排除:" + reason;
                            }
                            continue;
                        }
                        usable++;
                        List<int> list;
                        if (!groups.TryGetValue(v.productId, out list))
                        {
                            list = new List<int>();
                            groups[v.productId] = list;
                        }
                        list.Add(vi);
                    }
                    output.AppendLine(string.Format(
                        "  [基站] 行星={0}({1}) eid={2} 半径={3}m 范围内矿脉={4} 可用={5} 排除(productId)={6} 排除(amount)={7} 全星球矿脉={8}",
                        factory.planet.id, factory.planet.displayName, bb.entityId, radius,
                        inRange, usable, excludedProduct, excludedAmount, factory.veinCursor));
                    if (firstExcluded != null)
                    {
                        output.AppendLine("    首个被排除： " + firstExcluded);
                    }
                    foreach (KeyValuePair<int, List<int>> kv in groups)
                    {
                        List<int> list = kv.Value;
                        int min = int.MaxValue;
                        int max = 0;
                        long total = 0L;
                        int nearest = list[0];
                        float nearestSqr = float.MaxValue;
                        for (int k = 0; k < list.Count; k++)
                        {
                            VeinData v = factory.veinPool[list[k]];
                            if (v.amount < min)
                            {
                                min = v.amount;
                            }
                            if (v.amount > max)
                            {
                                max = v.amount;
                            }
                            total += v.amount;
                            float dSqr = (v.pos - center).sqrMagnitude;
                            if (dSqr < nearestSqr)
                            {
                                nearestSqr = dSqr;
                                nearest = list[k];
                            }
                        }
                        output.AppendLine(string.Format(
                            "    矿种 {0}({1})：可用矿点={2} 总储量={3} 单点 {4}~{5} 最近 vein={6} 距离={7:0.0}m",
                            ItemName(kv.Key), kv.Key, list.Count, total, min, max,
                            nearest, Mathf.Sqrt(nearestSqr)));
                    }
                    if (groups.Count == 0)
                    {
                        output.AppendLine("    ⚠ 该基站范围内没有满足条件的矿点（会比较 base.ProductName 与日志'范围内无可用矿点'）。");
                    }
                    if (verbose)
                    {
                        for (int vi = 1; vi < factory.veinCursor && vi < factory.veinPool.Length; vi++)
                        {
                            VeinData v = factory.veinPool[vi];
                            if (v.id != vi)
                            {
                                continue;
                            }
                            float dx = v.pos.x - center.x;
                            float dy = v.pos.y - center.y;
                            float dz = v.pos.z - center.z;
                            if (dx * dx + dy * dy + dz * dz > rangeSqr)
                            {
                                continue;
                            }
                            output.AppendLine(string.Format(
                                "      vein={0} type={1} product={2}({3}) amount={4} 距离={5:0.0}m",
                                vi, v.type, v.productId, ItemName(v.productId), v.amount, Mathf.Sqrt(dx * dx + dy * dy + dz * dz)));
                        }
                    }
                }
            }
            output.AppendLine("  [droneveins] 共扫描 " + baseCount + " 座无人机采矿基站");
        }

        /// <summary>item id → 显示名（找不到时回退 id）。</summary>
        private static string ItemName(int itemId)
        {
            if (itemId <= 0)
            {
                return "-";
            }
            ItemProto proto = LDB.items.Select(itemId);
            return proto != null ? proto.name : ("#" + itemId);
        }

        /// <summary>
        /// 〔0.9.1〕诊断：打印无人机采矿基站的建造无人机组件 + craft 实体状态，
        /// 用于排查"逻辑在采矿但看不到无人机实体"（craft 是否被创建/是否 idle 不渲染/位置是否被覆写）。
        /// 用法：dronecraft [eid]
        /// </summary>
        private static void DroneCraftInfo(string[] parts, StringBuilder output)
        {
            int wantEid = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            PlanetFactory factory = planet.factory;
            ConstructionSystem cs = factory.constructionSystem;
            if (cs == null)
            {
                output.AppendLine("  factory.constructionSystem 为空");
                return;
            }
            output.AppendLine("  [dronecraft] 行星=" + planet.id + "(" + planet.displayName + ")")
                ;
            output.AppendLine("  constructionModules.cursor=" + (cs.constructionModules != null ? cs.constructionModules.cursor : -1)
                + " drones.cursor=" + (cs.drones != null ? cs.drones.cursor : -1)
                + " craftCursor=" + factory.craftCursor
                + " veinCursor=" + factory.veinCursor);
            int baseCount = 0;
            for (int bi = 1; bi < factory.entityCursor; bi++)
            {
                EntityData entity = factory.entityPool[bi];
                if (entity.id != bi || entity.protoId != (short)DroneMiningBaseConsts.ItemId)
                {
                    continue;
                }
                if (wantEid > 0 && wantEid != bi)
                {
                    continue;
                }
                baseCount++;
                ConstructionModuleComponent cm = FindConstructionModule(cs, bi);
                output.AppendLine(string.Format("  [基站] eid={0} storageId={1} module={2}",
                    bi, entity.storageId, cm != null ? cm.id.ToString() : "无"));
                if (cm == null)
                {
                    output.AppendLine("    ⚠ 找不到 ConstructionModuleComponent（建造无人机组件未创建？）");
                    continue;
                }
                output.AppendLine(string.Format(
                    "    module: droneCount={0} alive={1} idle={2} baseEjectPos={3} buildRange={4:0.0}",
                    cm.droneCount, cm.droneAliveCount, cm.droneIdleCount, cm.baseEjectPos.ToString(), cm.baseBuildRange));
                if (cs.drones == null || cs.drones.buffer == null)
                {
                    output.AppendLine("    drones 池为空");
                    continue;
                }
                int owned = 0;
                int stage0 = 0;
                int stageNonZero = 0;
                int craftOk = 0;
                int samples = 0;
                for (int di = 1; di < cs.drones.cursor && di < cs.drones.buffer.Length; di++)
                {
                    DroneComponent d = cs.drones.buffer[di];
                    if (d.id != di || d.owner != cm.id)
                    {
                        continue;
                    }
                    owned++;
                    if (d.stage == 0)
                    {
                        stage0++;
                    }
                    else
                    {
                        stageNonZero++;
                    }
                    if (d.craftId > 0 && d.craftId < factory.craftCursor)
                    {
                        craftOk++;
                    }
                    if (samples < 12)
                    {
                        samples++;
                        string craftText = "craft=无";
                        if (d.craftId > 0 && d.craftId < factory.craftCursor)
                        {
                            CraftData c = factory.craftPool[d.craftId];
                            craftText = string.Format(
                                "craft={0} proto={1}/{2} protoId={3} modelId={4} dynamic={5} stateFlags=0x{6:X2} pos=({7:0.0},{8:0.0},{9:0.0}) rotEuler=({10:0.0},{11:0.0},{12:0.0})",
                                d.craftId, c.id, c.protoId, c.prototype, c.modelId, c.dynamic, c.stateFlags,
                                c.pos.x, c.pos.y, c.pos.z,
                                c.rot.eulerAngles.x, c.rot.eulerAngles.y, c.rot.eulerAngles.z);
                        }
                        output.AppendLine(string.Format(
                            "    drone={0} craftId={1} owner={2} stage={3} movement={4} targetObject={5} progress={6:0.00} 位置targetPos={7} {8}",
                            di, d.craftId, d.owner, d.stage, d.movement, d.targetObjectId, d.progress,
                            d.targetPos.ToString("0.0"), craftText));
                    }
                }
                output.AppendLine(string.Format(
                    "    drone 汇总：归属={0} stage0(idle)={1} stage!=0={2} 有craftId={3}",
                    owned, stage0, stageNonZero, craftOk));
            }
            if (baseCount == 0)
            {
                output.AppendLine("  ⚠ 本星球没有找到无人机采矿基站（或指定 eid 不是基站）");
            }
            output.AppendLine("  " + DroneMiningBaseVisual.Describe());
        }

        private static ConstructionModuleComponent FindConstructionModule(ConstructionSystem cs, int entityId)
        {
            if (cs == null || cs.constructionModules == null || cs.constructionModules.buffer == null)
            {
                return null;
            }
            for (int i = 1; i < cs.constructionModules.cursor && i < cs.constructionModules.buffer.Length; i++)
            {
                ConstructionModuleComponent cm = cs.constructionModules.buffer[i];
                if (cm != null && cm.id == i && cm.entityId == entityId)
                {
                    return cm;
                }
            }
            return null;
        }

        /// <summary>
        /// 〔0.9.1〕清空指定（默认全部）2714 基站的仓储并重置采矿状态。
        /// 用途：验证"仓储已满 → 视觉无人机停飞"（用户看不到无人机的直接诱因之一）。
        /// 用法：droneclear [eid]
        /// </summary>
        private static void DroneClearStorage(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            PlanetFactory factory = planet.factory;
            int wantEid = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            int bases = 0;
            long removed = 0L;
            for (int i = 1; i < factory.entityCursor; i++)
            {
                EntityData e = factory.entityPool[i];
                if (e.id != i || e.protoId != (short)DroneMiningBaseConsts.ItemId)
                {
                    continue;
                }
                if (wantEid > 0 && wantEid != i)
                {
                    continue;
                }
                bases++;
                if (e.storageId <= 0 || factory.factoryStorage == null)
                {
                    continue;
                }
                StorageComponent storage = factory.factoryStorage.storagePool[e.storageId];
                if (storage == null || storage.grids == null)
                {
                    continue;
                }
                for (int g = 0; g < storage.size && g < storage.grids.Length; g++)
                {
                    int count = storage.grids[g].count;
                    if (count > 0)
                    {
                        removed += count;
                    }
                    storage.grids[g].itemId = 0;
                    storage.grids[g].count = 0;
                    storage.grids[g].inc = 0;
                }
                storage.searchStart = 0;
                storage.lastFullItem = -1;
                storage.lastEmptyItem = -1;
                storage.changed = true;
                storage.NotifyStorageChange();
            }
            DroneMiningBaseCore.ResetSession();
            output.AppendLine("  [droneclear] 清空 " + bases + " 座基站仓储，共移除 " + removed
                + " 个物品；已重置采矿状态，下一逻辑帧重新扫描");
        }

        private static int FindFirstDroneBase(PlanetFactory factory)
        {
            for (int i = 1; i < factory.entityCursor; i++)
            {
                if (factory.entityPool[i].id == i && factory.entityPool[i].protoId == (short)DroneMiningBaseConsts.ItemId)
                {
                    return i;
                }
            }
            return 0;
        }

        /// <summary>
        /// 〔0.9.1〕把玩家摆到基站侧上方并让角色朝向基站（第三人称镜头会跟着看过去），
        /// 供 `shot` 截图确认无人机实体是否可见。用法：droneview [eid=首个2714] [up=15] [dist=45]
        /// </summary>
        private static void DroneView(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            PlanetFactory factory = planet != null ? planet.factory : null;
            Player player = GameMain.mainPlayer;
            if (planet == null || factory == null || player == null)
            {
                output.AppendLine("  droneview：不在星球/没有玩家");
                return;
            }
            int eid = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            if (eid <= 0)
            {
                eid = FindFirstDroneBase(factory);
            }
            float up = parts.Length > 2 ? float.Parse(parts[2]) : 15f;
            float dist = parts.Length > 3 ? float.Parse(parts[3]) : 45f;
            if (eid <= 0 || eid >= factory.entityPool.Length || factory.entityPool[eid].id != eid)
            {
                output.AppendLine("  droneview：找不到基站 eid=" + eid);
                return;
            }
            Vector3 basePos = factory.entityPool[eid].pos;
            Vector3 normal = basePos.normalized;
            Vector3 tangent = Vector3.Cross(normal, Vector3.up);
            if (tangent.sqrMagnitude < 0.01f)
            {
                tangent = Vector3.Cross(normal, Vector3.right);
            }
            tangent = tangent.normalized;
            Vector3 eye = basePos + normal * up + tangent * dist;
            Vector3 lookDir = (basePos + normal * 2f - eye).normalized;
            try
            {
                player.uPosition = planet.uPosition + Maths.QRotateLF(planet.runtimeRotation,
                    new VectorLF3(eye.x, eye.y, eye.z));
                player.transform.localPosition = eye;
                player.uVelocity = VectorLF3.zero;
                player.uRotation = Quaternion.LookRotation(lookDir, normal);
                player.movementState = EMovementState.Walk;
                player.warpState = 0f;
                player.warpCommand = false;
                output.AppendLine(string.Format(
                    "  droneview：eid={0} eye=({1:0.0},{2:0.0},{3:0.0}) 看向基站，up={4:0.0}m dist={5:0.0}m",
                    eid, eye.x, eye.y, eye.z, up, dist));
                Plugin.Log.LogInfo("[DroneView] eid=" + eid + " eye=" + eye.ToString());
            }
            catch (Exception e)
            {
                output.AppendLine("  droneview 异常：" + e.Message);
            }
        }

        /// <summary>〔0.8.6〕把玩家传送到指定实体正上方（本地坐标），并同步 uPosition / 运动状态。</summary>
        private static void TeleportToEntity(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球/没有玩家，无法传送。");
                return;
            }
            int eid = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            float up = parts.Length > 2 ? float.Parse(parts[2]) : 1.5f;
            output.AppendLine("  " + TeleportPlayerNearEntity(planet.factory, eid, up));
        }

        /// <summary>传送玩家到实体上方（供 tpbase / slingautotest 共用），返回结果文案。</summary>
        private static string TeleportPlayerNearEntity(PlanetFactory factory, int eid, float up, float horizontal = 0f)
        {
            PlanetData planet = GameMain.localPlanet;
            Player player = GameMain.mainPlayer;
            if (planet == null || factory == null || player == null)
            {
                return "无法传送（缺星球/工厂/玩家）";
            }
            if (eid <= 0 || eid >= factory.entityPool.Length || factory.entityPool[eid].id != eid)
            {
                return "实体不存在：" + eid;
            }
            Vector3 basePos = factory.entityPool[eid].pos;
            Vector3 normal = basePos.normalized;
            Vector3 targetPos = basePos + normal * up;
            if (Mathf.Abs(horizontal) > 0.01f)
            {
                Vector3 tangent = Vector3.Cross(normal, Vector3.up);
                if (tangent.sqrMagnitude < 0.01f)
                {
                    tangent = Vector3.Cross(normal, Vector3.right);
                }
                targetPos += tangent.normalized * horizontal;
                targetPos = targetPos.normalized * (basePos.magnitude + up);
            }
            try
            {
                player.uPosition = planet.uPosition + Maths.QRotateLF(planet.runtimeRotation,
                    new VectorLF3(targetPos.x, targetPos.y, targetPos.z));
                player.transform.localPosition = targetPos;
                player.uVelocity = VectorLF3.zero;
                player.uRotation = Quaternion.LookRotation(Vector3.forward, targetPos.normalized);
                player.movementState = EMovementState.Walk;
                player.warpState = 0f;
                player.warpCommand = false;
                string msg = string.Format(
                    "已传送到 eid={0} 上方 {1:0.0}m：localPos=({2:0.00},{3:0.00},{4:0.00}) uPos=({5:0.0},{6:0.0},{7:0.0})",
                    eid, up, targetPos.x, targetPos.y, targetPos.z,
                    player.uPosition.x, player.uPosition.y, player.uPosition.z);
                Plugin.Log.LogInfo("[SlingTest] " + msg);
                return msg;
            }
            catch (Exception e)
            {
                return "传送异常：" + e;
            }
        }

        private static bool slingAutoActive;
        private static int slingAutoFrames;
        private static int slingAutoLogCountdown;

        /// <summary>〔0.8.6〕自驱动验收：传送 → 设目标 → 发射，之后每 0.5s 把航行阶段写入 LogOutput。</summary>
        private static string StartSlingshotAutoTest(string[] parts)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                return "slingautotest：不在星球上";
            }
            PlanetFactory factory = planet.factory;
            int eid = 0;
            for (int i = 1; i < factory.entityCursor; i++)
            {
                EntityData e = factory.entityPool[i];
                if (e.id == i && e.protoId == 2715)
                {
                    eid = i;
                    break;
                }
            }
            if (eid <= 0)
            {
                return "slingautotest：本星球没有 2715（先 build 2715）";
            }
            int targetPlanet = parts.Length > 1 ? int.Parse(parts[1]) : 201;
            string tele = TeleportPlayerNearEntity(factory, eid, 1.0f, 3.0f);
            string set = Features.Slingshot.SlingshotDiag.SetTarget(targetPlanet);
            string launch = Features.Slingshot.SlingshotDiag.Launch(targetPlanet);
            slingAutoActive = true;
            slingAutoFrames = 0;
            slingAutoLogCountdown = 0;
            Plugin.Log.LogInfo("[SlingTest] 启动：eid=" + eid + " target=" + targetPlanet
                + "\n  teleport: " + tele + "\n  setTarget: " + set + "\n  launch: " + launch);
            return "slingautotest 已启动：eid=" + eid + " target=" + targetPlanet
                + "\n  " + tele + "\n  " + set + "\n  " + launch;
        }

        private static void TickAutoTests()
        {
            if (!slingAutoActive)
            {
                return;
            }
            slingAutoFrames++;
            if (slingAutoFrames > 60 * 240)
            {
                slingAutoActive = false;
                Plugin.Log.LogInfo("[SlingTest] 超时 240s，自动结束");
                return;
            }
            slingAutoLogCountdown--;
            if (slingAutoLogCountdown > 0)
            {
                return;
            }
            slingAutoLogCountdown = 30; // 约 0.5 s
            try
            {
                Plugin.Log.LogInfo("[SlingTest] t=" + (slingAutoFrames / 60f).ToString("0.0") + "s\n"
                    + Features.Slingshot.SlingshotDiag.DumpVoyage()
                    + Features.Slingshot.SlingshotDiag.DumpStatus());
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[SlingTest] 采样异常：" + e.Message);
            }
        }

        private static void FuelEntity(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null || planet.factory.powerSystem == null)
            {
                output.AppendLine("  当前星球没有电网。");
                return;
            }
            int entityId = int.Parse(parts[1]);
            int itemId = int.Parse(parts[2]);
            int count = parts.Length > 3 ? int.Parse(parts[3]) : 10;
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor || factory.entityPool[entityId].id != entityId)
            {
                output.AppendLine("  实体不存在：" + entityId);
                return;
            }
            int genId = factory.entityPool[entityId].powerGenId;
            if (genId <= 0)
            {
                output.AppendLine("  该实体不是发电机（powerGenId=0）。");
                return;
            }
            PowerSystem system = factory.powerSystem;
            system.genPool[genId].SetNewFuel(itemId, (short)count, 0);
            output.AppendLine(string.Format("  已注入燃料 gen[{0}] fuelId={1} fuelCount={2} capacity={3}",
                genId, system.genPool[genId].fuelId, system.genPool[genId].fuelCount,
                system.currentGeneratorCapacities[genId]));
        }

        private static void InsertIntoEntity(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            int entityId = int.Parse(parts[1]);
            int itemId = int.Parse(parts[2]);
            int count = parts.Length > 3 ? int.Parse(parts[3]) : 1;
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor || factory.entityPool[entityId].id != entityId)
            {
                output.AppendLine("  实体不存在：" + entityId);
                return;
            }
            byte remainInc;
            int inserted = factory.InsertInto(entityId, 0, itemId, (byte)count, 1, out remainInc);
            output.AppendLine(string.Format("  InsertInto eid={0} item={1} x{2} -> 插入={3} remainInc={4}",
                entityId, itemId, count, inserted, remainInc));
        }

        private static void SetEntityRecipe(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            int entityId = int.Parse(parts[1]);
            int rawRecipeId = int.Parse(parts[2]);
            int recipeId = ResolveRecipeIdArg(rawRecipeId);
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor || factory.entityPool[entityId].id != entityId)
            {
                output.AppendLine("  实体不存在：" + entityId);
                return;
            }
            int assemblerId = factory.entityPool[entityId].assemblerId;
            if (assemblerId <= 0)
            {
                output.AppendLine("  该实体不是装配器（assemblerId=0）。");
                return;
            }
            RecipeProto recipe = LDB.recipes.Select(recipeId);
            if (recipe == null)
            {
                output.AppendLine("  配方不存在：" + recipeId);
                return;
            }
            ref AssemblerComponent assembler = ref factory.factorySystem.assemblerPool[assemblerId];
            assembler.SetRecipe(recipeId, factory.entitySignPool);
            output.AppendLine(string.Format("  SetRecipe eid={0} assembler={1} recipe={2}({3}) type={4} time={5} -> recipeId={6}",
                entityId, assemblerId, recipeId, recipe.name, recipe.Type, recipe.TimeSpend, assembler.recipeId));
        }

        private static void DumpEntityAssembler(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            int entityId = int.Parse(parts[1]);
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor || factory.entityPool[entityId].id != entityId)
            {
                output.AppendLine("  实体不存在：" + entityId);
                return;
            }
            int assemblerId = factory.entityPool[entityId].assemblerId;
            if (assemblerId <= 0)
            {
                output.AppendLine("  该实体不是装配器（assemblerId=0）。");
                return;
            }
            ref AssemblerComponent assembler = ref factory.factorySystem.assemblerPool[assemblerId];
            RecipeProto recipe = assembler.recipeId > 0 ? LDB.recipes.Select(assembler.recipeId) : null;
            output.AppendLine(string.Format(
                "  诊断：assembler.entityId={0} assembler.id={1} poolSlotAssemblerId={2} pcId={3} gameTick={4} planetId={5} factoryEntityCursor={6}",
                assembler.entityId, assembler.id, factory.entityPool[entityId].assemblerId, assembler.pcId,
                GameMain.gameTick, planet.id, factory.entityCursor));
            output.AppendLine(string.Format(
                "  assembler[{0}] eid={1} recipeId={2}({3}) speed={4} extraSpeed={5} time={6} extraTime={7} cycleCount={8} extraCycleCount={9}",
                assemblerId, entityId, assembler.recipeId, recipe != null ? recipe.name : "-",
                assembler.speed, assembler.extraSpeed, assembler.time, assembler.extraTime,
                assembler.cycleCount, assembler.extraCycleCount));
            output.AppendLine("  needs=[" + JoinInts(assembler.needs) + "] served=[" + JoinInts(assembler.served)
                + "] produced=[" + JoinInts(assembler.produced) + "]");
        }

        private static void DumpReformer(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            int entityId = int.Parse(parts[1]);
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor || factory.entityPool[entityId].id != entityId)
            {
                output.AppendLine("  实体不存在：" + entityId);
                return;
            }
            if (factory.entityPool[entityId].protoId != 2705)
            {
                output.AppendLine("  该实体不是 2705 物质重组炉（protoId=" + factory.entityPool[entityId].protoId + "）。");
                return;
            }
            DSPMechDawn.Features.MaterialReformer.ReformerState state;
            if (!DSPMechDawn.Features.MaterialReformer.MaterialReformerStateStore.TryGet(factory.factorySystem, entityId, out state))
            {
                output.AppendLine("  2705 实体暂无状态（未投过料/未 tick）。");
                return;
            }
            output.AppendLine(string.Format(
                "  reformer eid={0} status={1} 输入={2} 核心={3} 输出={4} 进度={5}/{6} 累计={7:F1} 上次输入={8} 上次输出={9}",
                entityId, state.Status, state.InputTotal, state.CoreCount, state.OutputTotal,
                state.Progress, DSPMechDawn.Features.MaterialReformer.MaterialReformerConfig.CorePerBatch,
                state.Accumulator, state.LastInputId, state.LastOutputId));
            StringBuilder input = new StringBuilder();
            foreach (KeyValuePair<int, int> kv in state.Input)
            {
                input.Append(kv.Key + "x" + kv.Value + " ");
            }
            StringBuilder outp = new StringBuilder();
            foreach (KeyValuePair<int, int> kv in state.Output)
            {
                outp.Append(kv.Key + "x" + kv.Value + " ");
            }
            output.AppendLine("  输入缓冲：" + input);
            output.AppendLine("  输出缓冲：" + outp);
        }

        private static void PickFromEntity(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            int entityId = int.Parse(parts[1]);
            int count = parts.Length > 2 ? int.Parse(parts[2]) : 1;
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor || factory.entityPool[entityId].id != entityId)
            {
                output.AppendLine("  实体不存在：" + entityId);
                return;
            }
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                byte stack;
                byte inc;
                int itemId = factory.PickFrom(entityId, 0, 0, null, out stack, out inc);
                if (itemId <= 0)
                {
                    break;
                }
                total++;
                ItemProto proto = LDB.items.Select(itemId);
                output.AppendLine("  取出：" + itemId + "(" + (proto != null ? proto.name : "?") + ")x" + stack);
            }
            output.AppendLine("  取出合计：" + total + "/" + count);
        }

        private static void DumpEntityEjector(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            int entityId = int.Parse(parts[1]);
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor || factory.entityPool[entityId].id != entityId)
            {
                output.AppendLine("  实体不存在：" + entityId);
                return;
            }
            ref EntityData ent = ref factory.entityPool[entityId];
            int ejectorId = ent.ejectorId;
            if (ejectorId <= 0)
            {
                output.AppendLine("  该实体不是弹射器（ejectorId=0）。");
                return;
            }
            ref EjectorComponent ej = ref factory.factorySystem.ejectorPool[ejectorId];
            output.AppendLine(string.Format(
                "  ejector[{0}] eid={1} pcId={2} direction={3} time={4} chargeSpend={5} coldSpend={6} bulletId={7} bulletCount={8} bulletInc={9}",
                ejectorId, entityId, ej.pcId, ej.direction, ej.time, ej.chargeSpend, ej.coldSpend,
                ej.bulletId, ej.bulletCount, ej.bulletInc));
            output.AppendLine(string.Format(
                "  orbitId={0} findingOrbitId={1} runtimeOrbitId={2} fired={3} autoOrbit={4} targetState={5} localDir={6}",
                ej.orbitId, ej.findingOrbitId, ej.runtimeOrbitId, ej.fired, ej.autoOrbit, ej.targetState, ej.localDir.ToString("F3")));
            PowerConsumerComponent pc = default(PowerConsumerComponent);
            if (ej.pcId > 0 && ej.pcId < factory.powerSystem.consumerCursor)
            {
                pc = factory.powerSystem.consumerPool[ej.pcId];
            }
            output.AppendLine(string.Format(
                "  power: pcId={0} networkId={1} requiredEnergy={2} workEnergyPerTick={3} idleEnergyPerTick={4}",
                pc.id, pc.networkId, pc.requiredEnergy, pc.workEnergyPerTick, pc.idleEnergyPerTick));
            if (GameMain.data != null && GameMain.data.dysonSpheres != null && planet.star != null)
            {
                DysonSphere sphere = GameMain.data.dysonSpheres[planet.star.index];
                if (sphere == null)
                {
                    output.AppendLine("  dysonSphere=null（没有戴森云轨道，弹射器无法找轨道）");
                }
                else
                {
                    output.AppendLine("  dysonSphere=存在 star=" + sphere.starData.name
                        + " defOrbitRadius=" + sphere.defOrbitRadius.ToString("F0")
                        + " minOrbitRadius=" + sphere.minOrbitRadius.ToString("F0")
                        + " maxOrbitRadius=" + sphere.maxOrbitRadius.ToString("F0"));
                    DysonSwarm swarm = sphere.swarm;
                    if (swarm != null)
                    {
                        output.AppendLine("  swarm.orbitCursor=" + swarm.orbitCursor + " orbitCapacity=" + swarm.orbitCapacity);
                        int limit = Math.Min(swarm.orbitCursor, swarm.orbits != null ? swarm.orbits.Length : 0);
                        for (int i = 1; i < limit; i++)
                        {
                            SailOrbit orbit = swarm.orbits[i];
                            output.AppendLine("    orbit[" + i + "] id=" + orbit.id + " enabled=" + orbit.enabled
                                + " radius=" + orbit.radius.ToString("F0"));
                        }
                    }
                }
            }
        }

        private static void SetEjectorOrbit(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上，无法操作。");
                return;
            }
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：ejectorbit <entityId> [orbitId]（0 = 恢复 autoOrbit）");
                return;
            }
            int entityId = int.Parse(parts[1]);
            int orbitId = parts.Length > 2 ? int.Parse(parts[2]) : 0;
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor || factory.entityPool[entityId].id != entityId)
            {
                output.AppendLine("  实体不存在：" + entityId);
                return;
            }
            int ejectorId = factory.entityPool[entityId].ejectorId;
            if (ejectorId <= 0)
            {
                output.AppendLine("  该实体不是弹射器（ejectorId=0）。");
                return;
            }
            ref EjectorComponent ej = ref factory.factorySystem.ejectorPool[ejectorId];
            // SetOrbit 是原版公开入口（EjectorComponent.SetOrbit），会同时写 orbitId/findingOrbitId/runtimeOrbitId 并处理正在充能的状态；
            // needFindNextOrbit 是 private 字段，直接赋值会 FieldAccessException。
            ej.autoOrbit = orbitId == 0;
            ej.SetOrbit(orbitId);
            output.AppendLine("  已设置 ejector[" + ejectorId + "] orbitId=" + ej.orbitId
                + " runtimeOrbitId=" + ej.runtimeOrbitId + " autoOrbit=" + ej.autoOrbit);
        }

        private static void DumpDrivers(StringBuilder output)
        {
            output.AppendLine("  gameTick=" + (GameMain.gameTick) + " planet=" + (GameMain.localPlanet != null ? GameMain.localPlanet.id : 0));
            Type core = typeof(DSPMechDawn.Features.MassDriver.MassDriverCore);
            FieldInfo statesField = core.GetField("States", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (statesField == null)
            {
                output.AppendLine("  找不到 MassDriverCore.States 字段");
                return;
            }
            System.Collections.IDictionary states = statesField.GetValue(null) as System.Collections.IDictionary;
            if (states == null)
            {
                output.AppendLine("  States 为空");
                return;
            }
            output.AppendLine("  driver 状态数=" + states.Count);
            int shown = 0;
            foreach (System.Collections.DictionaryEntry entry in states)
            {
                if (shown >= 10)
                {
                    break;
                }
                shown++;
                object st = entry.Value;
                output.AppendLine(string.Format(
                    "  key={0} eid={1} planet={2} ejector={3} cargo={4}x{5} sail={6} readyTick={7} pending={8} status={9} launchTick={10}",
                    entry.Key, FieldValue(st, "EntityId"), FieldValue(st, "PlanetId"), FieldValue(st, "EjectorId"),
                    FieldValue(st, "CargoItemId"), FieldValue(st, "CargoCount"), FieldValue(st, "SailCount"),
                    FieldValue(st, "ReadyTick"), FieldValue(st, "LaunchPending"), FieldValue(st, "Status"),
                    FieldValue(st, "LaunchTick")));
            }
        }

        private static object FieldValue(object target, string name)
        {
            if (target == null)
            {
                return "-";
            }
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return field == null ? "-" : field.GetValue(target);
        }

        private static void DumpGameState(StringBuilder output)
        {
            output.AppendLine("  isMenuDemo=" + DSPGame.IsMenuDemo + " GameMain.isNull=" + GameMain.isNull);
            output.AppendLine("  GameMain.data=" + (GameMain.data != null) + " gameTick=" + GameMain.gameTick);
            output.AppendLine("  isRunning=" + GameMain.isRunning + " isPaused=" + GameMain.isPaused
                + " isFullscreenPaused=" + GameMain.isFullscreenPaused
                + " timeScale=" + UnityEngine.Time.timeScale.ToString("F2")
                + " loadErrored=" + GameMain.loadErrored + " isLoading=" + GameMain.isLoading);
            if (GameMain.data != null)
            {
                output.AppendLine("  data.factoryCount=" + GameMain.data.factoryCount
                    + " localLoadedPlanetFactory=" + (GameMain.data.localLoadedPlanetFactory != null)
                    + " factories[0]=" + (GameMain.data.factories != null && GameMain.data.factories.Length > 0 && GameMain.data.factories[0] != null));
            }
            output.AppendLine("  localStar=" + (GameMain.localStar != null ? GameMain.localStar.id.ToString() : "null")
                + " localPlanet=" + (GameMain.localPlanet != null ? GameMain.localPlanet.id.ToString() : "null"));
            if (GameMain.data != null)
            {
                output.AppendLine("  galaxy=" + (GameMain.data.galaxy != null ? GameMain.data.galaxy.starCount.ToString() + " stars" : "null"));
                output.AppendLine("  mainPlayer=" + (GameMain.mainPlayer != null));
                if (GameMain.mainPlayer != null)
                {
                    output.AppendLine("  player.position=" + GameMain.mainPlayer.position.ToString("F2")
                        + " planetId=" + GameMain.mainPlayer.planetId);
                }
            }
            if (GameMain.localPlanet != null)
            {
                PlanetData planet = GameMain.localPlanet;
                output.AppendLine("  planet.factoryLoaded=" + planet.factoryLoaded + " factory=" + (planet.factory != null));
            }
            UIRoot root = UIRoot.instance;
            if (root != null)
            {
                output.AppendLine("  UIRoot.uiMainMenu.active=" + (root.uiMainMenu != null && root.uiMainMenu.active)
                    + " uiGame=" + (root.uiGame != null));
            }
        }

        /// <summary>
        /// 开新档（用于验证世界生成/遗迹等「只影响新宇宙」的特性）。
        /// 与 UIGalaxySelect 的流程一致：GameDesc.SetForNewGame(UniverseGen.algoVersion, seed, starCount, 1, 1f)
        /// → DSPGame.StartGameSkipPrologue(desc)（跳过开场演出，直接进 GameLoader）。
        /// </summary>
        private static void StartNewGame(string[] parts, StringBuilder output)
        {
            // 主菜单也能开新档：DSPGame.StartGameSkipPrologue 只写静态字段 + CreateLoader，
            // 不依赖 GameMain.instance（GameFull.cs:349010-349025），所以这里不能用
            // 「GameMain.instance == null」当守卫（否则主菜单执行必然失败）。
            if (DSPGame.Game != null)
            {
                output.AppendLine("  当前已在一局游戏中；newgame 会 EndGame 后重开（如需保留请先 save）。");
            }
            int seed = parts.Length > 1 ? int.Parse(parts[1]) : 12345678;
            int starCount = parts.Length > 2 ? int.Parse(parts[2]) : 64;
            float resourceMultiplier = parts.Length > 3 ? float.Parse(parts[3]) : 1f;
            GameDesc desc = new GameDesc();
            desc.SetForNewGame(UniverseGen.algoVersion, seed, starCount, 1, resourceMultiplier);
            output.AppendLine(string.Format(
                "  开新档：seed={0} starCount={1} resourceMultiplier={2}x（algo={3}）→ StartGameSkipPrologue",
                seed, starCount, resourceMultiplier, UniverseGen.algoVersion));
            DSPGame.StartGameSkipPrologue(desc);
        }

        /// <summary>
        /// 开发期：强制载入某个星球的工厂（异步），用于在不飞过去的前提下验证
        /// 「工厂首次加载」触发的特性（§19 遗迹注入 / 矿脉相关补丁）。
        /// </summary>
        private static PlanetData FindPlanetArg(string[] parts, int argIndex, StringBuilder output)
        {
            if (GameMain.data == null || GameMain.data.galaxy == null)
            {
                output.AppendLine("  银河系未就绪（先开一局）。");
                return null;
            }
            if (parts.Length > argIndex)
            {
                int id;
                if (!int.TryParse(parts[argIndex], out id))
                {
                    output.AppendLine("  星球 id 不是整数：" + parts[argIndex]);
                    return null;
                }
                PlanetData p = GameMain.data.galaxy.PlanetById(id);
                if (p == null)
                {
                    output.AppendLine("  星球不存在：" + id);
                }
                return p;
            }
            return GameMain.localPlanet;
        }

        private static void OpenPlanetDetail(string[] parts, StringBuilder output)
        {
            PlanetData planet = FindPlanetArg(parts, 1, output);
            if (planet == null)
            {
                return;
            }
            try
            {
                UIGame uiGame = UIRoot.instance.uiGame;
                if (uiGame == null || uiGame.starmap == null)
                {
                    output.AppendLine("  星图未就绪，无法打开星球详情。");
                    return;
                }
                if (!uiGame.starmap.active)
                {
                    uiGame.OpenStarmapWithCurrentLocation();
                }
                _pendingPlanetDetailId = planet.id;
                ThemeProto theme = LDB.themes != null ? LDB.themes.Select(planet.theme) : null;
                output.AppendLine(string.Format(
                    "  已请求打开星球详情：id={0} name={1} type={2} theme={3}({4}) windStrength={5} （期望飓风石林=8；等待星图淡入后显示）",
                    planet.id, planet.displayName, planet.type, planet.theme,
                    theme != null ? theme.displayName : "?", planet.windStrength));
            }
            catch (Exception ex)
            {
                output.AppendLine("  打开星球详情失败：" + ex.Message);
            }
        }

        /// <summary>等待星图淡入稳定后再显示 UIPlanetDetail，避免其 Update 因不在星图中立即关闭。</summary>
        private static void ProcessPendingPlanetDetail()
        {
            if (_pendingPlanetDetailId <= 0)
            {
                return;
            }
            UIGame uiGame = UIRoot.instance.uiGame;
            if (GameMain.data == null || GameMain.data.galaxy == null || uiGame == null || uiGame.starmap == null)
            {
                return;
            }
            PlanetData planet = GameMain.data.galaxy.PlanetById(_pendingPlanetDetailId);
            if (planet == null)
            {
                ResetPendingPlanetDetail();
                return;
            }
            if (!uiGame.starmap.active)
            {
                return;
            }
            try
            {
                // UIGame._Update 每帧用 starmap.focusPlanet / viewPlanet 覆盖 planetDetail，
                // 仅调用 SetPlanetDetail 会被下一帧改回默认星球，因此必须同时设置星图焦点。
                UIStarmapPlanet focus = null;
                if (uiGame.starmap.planetUIs != null)
                {
                    for (int i = 0; i < uiGame.starmap.planetUIs.Length; i++)
                    {
                        UIStarmapPlanet candidate = uiGame.starmap.planetUIs[i];
                        if (candidate != null && candidate.planet != null && candidate.planet.id == planet.id)
                        {
                            focus = candidate;
                            break;
                        }
                    }
                }
                uiGame.starmap.focusPlanet = focus;
                uiGame.starmap.focusStar = null;
                uiGame.starmap.focusHive = null;
                uiGame.starmap.viewPlanet = planet;
                uiGame.starmap.viewStar = null;
                uiGame.SetPlanetDetail(planet);
                AppendDevLog("[Dev] 星图已打开，星球详情已显示：id=" + planet.id + " windStrength=" + planet.windStrength + "（截图应显示风能利用率 800%）");
            }
            catch (Exception ex)
            {
                AppendDevLog("[Dev] 星球详情显示失败：" + ex.Message);
            }
            ResetPendingPlanetDetail();
        }

        private static void ResetPendingPlanetDetail()
        {
            _pendingPlanetDetailId = 0;
        }

        private static void OpenStorageWindow(string[] parts, StringBuilder output)
        {
            if (GameMain.localPlanet == null || GameMain.localPlanet.factory == null)
            {
                output.AppendLine("  本地星球工厂未就绪。");
                return;
            }
            PlanetFactory factory = GameMain.localPlanet.factory;
            int eid = -1;
            if (parts.Length > 1)
            {
                int.TryParse(parts[1], out eid);
            }
            if (eid <= 0)
            {
                int n = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
                for (int i = 1; i < n; i++)
                {
                    if (factory.entityPool[i].id == i && factory.entityPool[i].protoId == 2101)
                    {
                        eid = i;
                        break;
                    }
                }
            }
            int sid = -1;
            if (eid > 0 && eid < factory.entityPool.Length)
            {
                sid = factory.entityPool[eid].storageId;
                if (sid <= 0)
                {
                    for (int i = 1; i < factory.factoryStorage.storageCursor; i++)
                    {
                        StorageComponent s = factory.factoryStorage.storagePool[i];
                        if (s != null && s.entityId == eid)
                        {
                            sid = i;
                            break;
                        }
                    }
                }
            }
            if (sid <= 0)
            {
                output.AppendLine("  没找到可打开的仓储实体（可先 openstorage <eid>，或该星球没有小型储物仓）。");
                return;
            }
            try
            {
                UIStorageWindow w = UIRoot.instance.uiGame.storageWindow;
                w.factory = factory;
                w.factoryStorage = factory.factoryStorage;
                w.player = GameMain.mainPlayer;
                w.history = GameMain.history;
                w.storageId = sid;
                w._Open();
                output.AppendLine(string.Format("  已打开仓储窗口：eid={0} storageId={1}", eid, sid));
            }
            catch (Exception ex)
            {
                output.AppendLine("  打开仓储窗口失败：" + ex.Message);
            }
        }

        private static void DumpRuinInfo(string[] parts, StringBuilder output)
        {
            PlanetData planet = FindPlanetArg(parts, 1, output);
            if (planet == null)
            {
                return;
            }
            ThemeProto theme = LDB.themes != null ? LDB.themes.Select(planet.theme) : null;
            output.AppendLine(string.Format(
                "  星球 id={0} name={1} theme={2}({3}) windStrength={4} factoryLoaded={5}",
                planet.id, planet.displayName, planet.theme, theme != null ? theme.displayName : "?",
                planet.windStrength, planet.factoryLoaded));
            if (planet.factory == null)
            {
                output.AppendLine("  工厂未加载：先 loadplanet " + planet.id);
                return;
            }
            PlanetFactory factory = planet.factory;
            int n = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
            int anchorEid = -1;
            for (int i = 1; i < n; i++)
            {
                EntityData e = factory.entityPool[i];
                if (e.id != i)
                {
                    continue;
                }
                if (e.protoId == 2705 && anchorEid < 0)
                {
                    anchorEid = i;
                }
                if (e.protoId == 2101 || e.protoId == 2705 || e.protoId == 6007 || e.protoId == 2713)
                {
                    output.AppendLine(string.Format(
                        "    proto={0} eid={1} pos=({2:F1},{3:F1},{4:F1}) storageId={5}",
                        e.protoId, i, e.pos.x, e.pos.y, e.pos.z, e.storageId));
                }
            }
            output.AppendLine(anchorEid > 0 ? "    找到锚点建筑 2705。" : "    未找到 2705。");
        }

        /// <summary>实机验收：列出本星球全部 2706 的货舱/目标/状态。</summary>
        private static void DumpMassDrivers(StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上/工厂未加载。");
                return;
            }
            PlanetFactory factory = planet.factory;
            int n = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
            int found = 0;
            for (int i = 1; i < n; i++)
            {
                EntityData e = factory.entityPool[i];
                if (e.id != i || e.protoId != 2706)
                {
                    continue;
                }
                found++;
                DriverState st;
                if (!MassDriverCore.TryGetState(factory, i, out st) || st == null)
                {
                    output.AppendLine("  2706 eid=" + i + " 状态尚未注册。");
                    continue;
                }
                bool fired = false;
                float animTime = 0f;
                uint signType = 0u;
                int ejectorId = factory.entityPool[i].ejectorId;
                if (factory.entitySignPool != null && i < factory.entitySignPool.Length)
                {
                    signType = factory.entitySignPool[i].signType;
                }
                if (ejectorId > 0 && factory.factorySystem != null
                    && factory.factorySystem.ejectorPool != null
                    && ejectorId < factory.factorySystem.ejectorPool.Length
                    && factory.factorySystem.ejectorPool[ejectorId].id == ejectorId)
                {
                    fired = factory.factorySystem.ejectorPool[ejectorId].fired;
                    if (factory.entityAnimPool != null && i < factory.entityAnimPool.Length)
                    {
                        animTime = factory.entityAnimPool[i].time;
                    }
                }
                output.AppendLine(string.Format(
                    "  2706 eid={0} 货物={1} x{2} 手选目标=station {3}@planet {4} 上次解析=station {5}@planet {6} 状态={7} 已发射={8} fired={9} anim.time={10:0.00} signType={11}",
                    i, MassDriverConsts.ItemName(st.CargoItemId), st.CargoCount,
                    st.TargetStationId, st.TargetPlanetId,
                    st.LastResolvedStationId, st.LastResolvedPlanetId, st.Status, st.LaunchCount,
                    fired, animTime, signType));
            }
            output.AppendLine("  本星球 2706 数量=" + found);
        }

        /// <summary>诊断：打印所有已加载工厂里的 2706（不依赖本地星球）。</summary>
        private static void DumpAllMassDrivers(StringBuilder output)
        {
            if (GameMain.data == null || GameMain.data.factories == null)
            {
                output.AppendLine("  GameData 未就绪");
                return;
            }
            int total = 0;
            for (int f = 0; f < GameMain.data.factoryCount && f < GameMain.data.factories.Length; f++)
            {
                PlanetFactory factory = GameMain.data.factories[f];
                if (factory == null || factory.planet == null || factory.entityPool == null)
                {
                    continue;
                }
                int n = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
                for (int i = 1; i < n; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id != i || e.protoId != 2706)
                    {
                        continue;
                    }
                    total++;
                    DriverState st;
                    string cargo = "未注册";
                    string target = "-";
                    if (MassDriverCore.TryGetState(factory, i, out st) && st != null)
                    {
                        cargo = MassDriverConsts.ItemName(st.CargoItemId) + " x" + st.CargoCount;
                        target = "station " + st.TargetStationId + "@planet " + st.TargetPlanetId;
                    }
                    output.AppendLine("  planet=" + factory.planet.id + " entity=" + i
                        + " 货物=" + cargo + " 目标=" + target);
                }
            }
            output.AppendLine("  全部已加载工厂 2706 数量=" + total);
        }

        /// <summary>诊断：不切换本地星球，直接对指定 2706 触发一次投递测试。</summary>
        private static void TestMassDriverDelivery(string[] parts, StringBuilder output)
        {
            if (parts.Length < 4)
            {
                output.AppendLine("  用法：mdtest <driverPlanetId> <entityId> <targetStationId> [count]");
                return;
            }
            int driverPlanetId, entityId, stationId, count = 100;
            if (!int.TryParse(parts[1], out driverPlanetId) || !int.TryParse(parts[2], out entityId)
                || !int.TryParse(parts[3], out stationId))
            {
                output.AppendLine("  参数解析失败");
                return;
            }
            if (parts.Length > 4)
            {
                int.TryParse(parts[4], out count);
            }
            PlanetFactory driverFactory = null;
            if (GameMain.data != null && GameMain.data.factories != null)
            {
                for (int i = 0; i < GameMain.data.factoryCount && i < GameMain.data.factories.Length; i++)
                {
                    PlanetFactory f = GameMain.data.factories[i];
                    if (f != null && f.planet != null && f.planet.id == driverPlanetId)
                    {
                        driverFactory = f;
                        break;
                    }
                }
            }
            if (driverFactory == null)
            {
                output.AppendLine("  找不到驱动器工厂：planet=" + driverPlanetId);
                return;
            }
            DriverState st = MassDriverCore.TryRegister(driverFactory, entityId);
            if (st == null)
            {
                output.AppendLine("  2706 状态注册失败：entity=" + entityId);
                return;
            }
            StationComponent target = null;
            if (GameMain.data.galacticTransport != null && GameMain.data.galacticTransport.stationPool != null)
            {
                GalacticTransport gt = GameMain.data.galacticTransport;
                for (int i = 1; i < gt.stationCursor && i < gt.stationPool.Length; i++)
                {
                    if (gt.stationPool[i] != null && gt.stationPool[i].id == stationId)
                    {
                        target = gt.stationPool[i];
                        break;
                    }
                }
            }
            if (target == null)
            {
                output.AppendLine("  目标塔不存在：" + stationId);
                return;
            }
            int itemId = 6001;
            if (target.storage != null)
            {
                for (int i = 0; i < target.storage.Length; i++)
                {
                    if (target.storage[i].itemId > 0)
                    {
                        itemId = target.storage[i].itemId;
                        break;
                    }
                }
            }
            st.CargoItemId = itemId;
            st.CargoCount = Mathf.Max(count, 1);
            st.CargoInc = 0;
            bool queued = MassDriverFlight.TryDeliver(driverFactory, st, target, count);
            output.AppendLine("  mdtest: driver planet=" + driverPlanetId + " eid=" + entityId
                + " target=" + stationId + "@planet " + target.planetId
                + (queued ? " → 已排跨星球队列" : " → 同星球瞬时交付（不排队）"));
        }

        /// <summary>实机验收：直接设某台 2706 的手选目标（mdselect &lt;entityId&gt; &lt;stationId&gt;；0=自动）。</summary>
        private static void SelectMassDriverTarget(string[] parts, StringBuilder output)
        {
            if (parts.Length < 3)
            {
                output.AppendLine("  用法：mdselect <2706 entityId> <stationId>（0=自动选择）");
                return;
            }
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上/工厂未加载。");
                return;
            }
            int entityId, stationId;
            if (!int.TryParse(parts[1], out entityId) || !int.TryParse(parts[2], out stationId))
            {
                output.AppendLine("  参数解析失败");
                return;
            }
            PlanetFactory factory = planet.factory;
            if (entityId <= 0 || entityId >= factory.entityCursor
                || factory.entityPool[entityId].id != entityId
                || factory.entityPool[entityId].protoId != 2706)
            {
                output.AppendLine("  实体不是有效 2706：" + entityId);
                return;
            }
            DriverState st = MassDriverCore.TryRegister(factory, entityId);
            if (st == null)
            {
                output.AppendLine("  2706 状态注册失败。");
                return;
            }
            if (stationId <= 0)
            {
                st.TargetStationId = 0;
                st.TargetPlanetId = 0;
                output.AppendLine("  已切换为自动选择。");
                return;
            }
            GalacticTransport gt = GameMain.data != null ? GameMain.data.galacticTransport : null;
            StationComponent station = gt != null && gt.stationPool != null && stationId < gt.stationPool.Length
                ? gt.stationPool[stationId] : null;
            if (station == null || station.id != stationId || station.isCollector)
            {
                output.AppendLine("  目标塔无效：" + stationId);
                return;
            }
            st.TargetStationId = stationId;
            st.TargetPlanetId = station.planetId;
            output.AppendLine(string.Format("  已手选目标：2706 eid={0} → station {1}@planet {2}",
                entityId, stationId, station.planetId));
        }

        /// <summary>实机验收：只设置 2706 的目标星球，目标塔回到自动选择（mdplanet &lt;eid&gt; &lt;planetId&gt;）。</summary>
        private static void SetMassDriverPlanet(string[] parts, StringBuilder output)
        {
            if (parts.Length < 3)
            {
                output.AppendLine("  用法：mdplanet <2706 entityId> <planetId>");
                return;
            }
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上/工厂未加载。");
                return;
            }
            int entityId, planetId;
            if (!int.TryParse(parts[1], out entityId) || !int.TryParse(parts[2], out planetId))
            {
                output.AppendLine("  参数解析失败");
                return;
            }
            DriverState st = MassDriverCore.TryRegister(planet.factory, entityId);
            if (st == null)
            {
                output.AppendLine("  2706 状态注册失败。");
                return;
            }
            st.TargetPlanetId = planetId;
            st.TargetStationId = 0;
            output.AppendLine("  已设置目标星球=" + planetId + "，目标塔=自动选择");
        }

        /// <summary>实机验收：把指定 2706 的冷却清零，下一次逻辑帧立即尝试发射。</summary>
        private static void ForceMassDriverReady(string[] parts, StringBuilder output)
        {
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：mdfire <2706 entityId>");
                return;
            }
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上/工厂未加载。");
                return;
            }
            int entityId;
            if (!int.TryParse(parts[1], out entityId))
            {
                output.AppendLine("  参数解析失败");
                return;
            }
            DriverState st = MassDriverCore.TryRegister(planet.factory, entityId);
            if (st == null)
            {
                output.AppendLine("  2706 状态注册失败。");
                return;
            }
            st.ReadyTick = 0;
            output.AppendLine("  已清零 2706 eid=" + entityId + " 的发射冷却");
        }

        /// <summary>实机验收：打印当前 TrashSystem 里 2706 投递包裹的位置。</summary>
        private static void DumpMassDriverTrash(StringBuilder output)
        {
            if (GameMain.data == null || GameMain.data.trashSystem == null || GameMain.data.trashSystem.container == null)
            {
                output.AppendLine("  TrashSystem 未就绪。");
                return;
            }
            TrashContainer container = GameMain.data.trashSystem.container;
            int n = container.trashCursor;
            output.AppendLine("  TrashSystem cursor=" + n);
            for (int i = 0; i < n; i++)
            {
                TrashObject obj = container.trashObjPool[i];
                if (obj.item == 0)
                {
                    continue;
                }
                TrashData data = container.trashDataPool[i];
                output.AppendLine(string.Format(
                    "  trash[{0}] item={1} count={2} uPos=({3:F1},{4:F1},{5:F1}) lPos=({6:F1},{7:F1},{8:F1}) rPos=({11:F1},{12:F1},{13:F1}) land={9} life={10}",
                    i, obj.item, obj.count, data.uPos.x, data.uPos.y, data.uPos.z,
                    data.lPos.x, data.lPos.y, data.lPos.z, data.landPlanetId, data.life, obj.rPos.x, obj.rPos.y, obj.rPos.z));
            }
        }

        /// <summary>实机验收：把机甲传送到本星球 2706 旁，便于截图确认转向/炮口动画。</summary>
        private static void GotoMassDriver(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null || GameMain.mainPlayer == null)
            {
                output.AppendLine("  不在星球上/玩家未就绪。");
                return;
            }
            int eid = 0;
            if (parts.Length > 1)
            {
                int.TryParse(parts[1], out eid);
            }
            PlanetFactory factory = planet.factory;
            if (eid <= 0 || eid >= factory.entityCursor || factory.entityPool[eid].id != eid
                || factory.entityPool[eid].protoId != 2706)
            {
                int n = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
                eid = 0;
                for (int i = 1; i < n; i++)
                {
                    if (factory.entityPool[i].id == i && factory.entityPool[i].protoId == 2706)
                    {
                        eid = i;
                        break;
                    }
                }
            }
            if (eid <= 0)
            {
                output.AppendLine("  本星球没有 2706。");
                return;
            }
            Vector3 targetPos = factory.entityPool[eid].pos;
            Vector3 up = targetPos.sqrMagnitude > 1e-6f ? targetPos.normalized : Vector3.up;
            Vector3 tangent = Vector3.Cross(up, Vector3.up);
            if (tangent.sqrMagnitude < 1e-4f)
            {
                tangent = Vector3.Cross(up, Vector3.right);
            }
            tangent.Normalize();
            Vector3 standDir = (TargetDir(tangent, up, 12f)).normalized;
            float height = planet.realRadius;
            try
            {
                float h = planet.data.QueryModifiedHeight(standDir * planet.radius);
                if (h > 1f && h < planet.radius * 3f)
                {
                    height = h;
                }
            }
            catch
            {
            }
            Vector3 standPos = standDir * (height + 2f);
            Player player = GameMain.mainPlayer;
            player.transform.localPosition = standPos;
            player.transform.localRotation = Quaternion.LookRotation((targetPos - standPos).normalized, standDir);
            player.uPosition = planet.uPosition + (VectorLF3)(planet.runtimeRotation * standPos);
            player.uVelocity = VectorLF3.zero;
            player.planetId = planet.id;
            output.AppendLine(string.Format("  已传送到 2706 eid={0} 旁：entity=({1:F1},{2:F1},{3:F1}) 机甲=({4:F1},{5:F1},{6:F1})",
                eid, targetPos.x, targetPos.y, targetPos.z, standPos.x, standPos.y, standPos.z));
        }

        private static Vector3 TargetDir(Vector3 tangent, Vector3 up, float meters)
        {
            return up + tangent * (meters / Mathf.Max(1f, 202f));
        }

        private static void LoadPlanetFactory(string[] parts, StringBuilder output)
        {
            if (GameMain.data == null || GameMain.data.galaxy == null)
            {
                output.AppendLine("  银河系未就绪（先开一局）。");
                return;
            }
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：loadplanet <planetId>");
                return;
            }
            int planetId;
            if (!int.TryParse(parts[1], out planetId))
            {
                output.AppendLine("  星球 id 不是整数：" + parts[1]);
                return;
            }
            PlanetData planet = GameMain.data.galaxy.PlanetById(planetId);
            if (planet == null)
            {
                output.AppendLine("  星球不存在：" + planetId);
                return;
            }
            output.AppendLine(string.Format(
                "  目标星球：id={0} name={1} type={2} star={3} orbitIndex={4} theme={5} loaded={6} loading={7} factoryLoaded={8}",
                planet.id, planet.displayName, planet.type, planet.star == null ? -1 : planet.star.id,
                planet.orbitIndex, planet.theme, planet.loaded, planet.loading, planet.factoryLoaded));

            // 重要：PlanetData.Load()/LoadFactory() 都是**异步请求**。
            //   Load()        → PlanetModelingManager.RequestLoadPlanet（建模线程建 bodyObject）
            //   LoadFactory() → 第一行 bodyObject.SetActive(true)  —— bodyObject 还没建好时直接 NRE
            // 因此这里只登记请求，由 Tick() 每秒推进：等 loaded=true 再请求 factory，等 factoryLoaded=true 收尾。
            _pendingPlanetLoadId = planetId;
            _pendingPlanetLoadStage = 1;
            _pendingPlanetLoadStartedAt = Time.realtimeSinceStartup;
            if (!planet.loaded && !planet.loading)
            {
                try
                {
                    planet.Load();
                }
                catch (Exception ex)
                {
                    output.AppendLine("  [异常] 请求加载星球建模失败：" + ex.Message);
                    ResetPendingPlanetLoad();
                    return;
                }
            }
            output.AppendLine("  已登记分帧加载：等 planet.loaded 后自动请求 LoadFactory（约 5–30 秒，完成后日志会写结果并触发 NotifyFactoryLoaded → 遗迹迁移）。");
            Plugin.Log.LogInfo(string.Format("[Dev] 登记分帧载入星球 {0}（id={1}）。", planet.displayName, planet.id));
        }

        /// <summary>分帧推进 loadplanet 请求（Tick 每秒调用）。</summary>
        private static void ProcessPendingPlanetLoad()
        {
            if (_pendingPlanetLoadId <= 0)
            {
                return;
            }
            try
            {
                PlanetData planet = GameMain.data == null || GameMain.data.galaxy == null
                    ? null
                    : GameMain.data.galaxy.PlanetById(_pendingPlanetLoadId);
                if (planet == null)
                {
                    AppendDevLog("[Dev] 分帧加载中止：星球已不存在 " + _pendingPlanetLoadId);
                    ResetPendingPlanetLoad();
                    return;
                }
                if (Time.realtimeSinceStartup - _pendingPlanetLoadStartedAt > 180f)
                {
                    AppendDevLog(string.Format("[Dev] 分帧加载超时（180s）：planet {0} loaded={1} factoryLoaded={2}",
                        planet.id, planet.loaded, planet.factoryLoaded));
                    ResetPendingPlanetLoad();
                    return;
                }
                if (_pendingPlanetLoadStage == 1)
                {
                    if (!planet.loaded)
                    {
                        if (!planet.loading)
                        {
                            planet.Load();
                        }
                        return;
                    }
                    _pendingPlanetLoadStage = 2;
                    AppendDevLog(string.Format("[Dev] 星球 {0}（{1}）建模完成（loaded=true），请求加载工厂…",
                        planet.id, planet.displayName));
                }
                if (_pendingPlanetLoadStage == 2)
                {
                    if (planet.factoryLoaded)
                    {
                        AppendDevLog(string.Format("[Dev] 星球 {0}（{1}）工厂加载完成（factoryLoaded=true），遗迹迁移应已触发。",
                            planet.id, planet.displayName));
                        ResetPendingPlanetLoad();
                        return;
                    }
                    if (planet.bodyObject != null && !planet.factoryLoading)
                    {
                        planet.LoadFactory();
                    }
                }
            }
            catch (Exception ex)
            {
                AppendDevLog("[Dev] 分帧加载异常：" + ex.GetType().Name + ": " + ex.Message);
                Plugin.Log.LogWarning("[Dev] 分帧加载星球工厂失败：" + ex);
                ResetPendingPlanetLoad();
            }
        }

        private static void ResetPendingPlanetLoad()
        {
            _pendingPlanetLoadId = 0;
            _pendingPlanetLoadStage = 0;
            _pendingPlanetLoadStartedAt = 0f;
        }

        private static void AppendDevLog(string line)
        {
            try
            {
                File.AppendAllText(OutputPath, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Dev] 写分帧日志失败：" + ex.Message);
            }
        }

        private static void DumpStations(string[] parts, StringBuilder output)
        {            int limit = parts.Length > 1 ? int.Parse(parts[1]) : 12;
            GalacticTransport transport = GameMain.data != null ? GameMain.data.galacticTransport : null;
            if (transport == null || transport.stationPool == null)
            {
                output.AppendLine("  星际物流系统未初始化。");
                return;
            }
            int shown = 0;
            for (int i = 1; i < transport.stationCursor && shown < limit; i++)
            {
                StationComponent station = transport.stationPool[i];
                if (station == null || station.id != i)
                {
                    continue;
                }
                shown++;
                output.AppendLine(string.Format(
                    "  station[{0}] eid={1} planet={2} stellar={3} collector={4} storage={5}",
                    i, station.entityId, station.planetId, station.isStellar, station.isCollector,
                    station.storage != null ? station.storage.Length : 0));
                if (station.storage == null)
                {
                    continue;
                }
                int slotLimit = Math.Min(station.storage.Length, 6);
                for (int s = 0; s < slotLimit; s++)
                {
                    StationStore store = station.storage[s];
                    if (store.itemId == 0 && store.max == 0)
                    {
                        continue;
                    }
                    ItemProto item = store.itemId > 0 ? LDB.items.Select(store.itemId) : null;
                    output.AppendLine(string.Format("    slot[{0}] item={1}({2}) count={3} max={4} lo={5} ro={6}",
                        s, store.itemId, item != null ? item.name : "-", store.count, store.max,
                        store.localOrder, store.remoteOrder));
                }
            }
            output.AppendLine("  共显示 " + shown + " 座（stationCursor=" + transport.stationCursor + "）");
        }

        private static void SetStationSlot(string[] parts, StringBuilder output)
        {
            GalacticTransport transport = GameMain.data != null ? GameMain.data.galacticTransport : null;
            if (transport == null || transport.stationPool == null)
            {
                output.AppendLine("  星际物流系统未初始化。");
                return;
            }
            int stationId = int.Parse(parts[1]);
            int slot = int.Parse(parts[2]);
            int itemId = int.Parse(parts[3]);
            int max = parts.Length > 4 ? int.Parse(parts[4]) : 1000;
            int count = parts.Length > 5 ? int.Parse(parts[5]) : 0;
            StationComponent station = transport.stationPool[stationId];
            if (station == null || station.id != stationId)
            {
                output.AppendLine("  物流塔不存在：" + stationId);
                return;
            }
            if (station.storage == null || slot < 0 || slot >= station.storage.Length)
            {
                output.AppendLine("  槽位越界：slot=" + slot);
                return;
            }
            StationStore store = station.storage[slot];
            store.itemId = itemId;
            store.count = count;
            store.inc = 0;
            store.localOrder = 0;
            store.remoteOrder = 0;
            store.max = max;
            station.storage[slot] = store;
            ItemProto proto = itemId > 0 ? LDB.items.Select(itemId) : null;
            output.AppendLine(string.Format("  已设置 station[{0}] slot[{1}] item={2}({3}) count={4} max={5}",
                stationId, slot, itemId, proto != null ? proto.name : "-", count, max));
        }

        private static void DumpGenerators(StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null || planet.factory.powerSystem == null)
            {
                output.AppendLine("  当前星球没有电网。");
                return;
            }
            PowerSystem system = planet.factory.powerSystem;
            output.AppendLine("  genCursor=" + system.genCursor + " genPoolLen=" + system.genPool.Length);
            int shown = 0;
            for (int i = 1; i < system.genCursor && shown < 40; i++)
            {
                PowerGeneratorComponent generator = system.genPool[i];
                if (generator.id != i)
                {
                    continue;
                }
                EntityData entity = planet.factory.entityPool[generator.entityId];
                ItemProto proto = LDB.items.Select(entity.protoId);
                output.AppendLine(string.Format(
                    "  gen[{0}] eid={1} protoId={2}({3}) fuelId={4} fuelCount={5} fuelMask={6} genEnergyPerTick={7} capacity={8}",
                    i, generator.entityId, entity.protoId, proto != null ? proto.name : "?",
                    generator.fuelId, generator.fuelCount, generator.fuelMask,
                    generator.genEnergyPerTick, system.currentGeneratorCapacities[i]));
                shown++;
            }
        }

        private static void DumpItemArg(string[] parts, StringBuilder output)
        {
            int id = int.Parse(parts[1]);
            ItemProto proto = LDB.items.Select(id);
            if (proto == null)
            {
                output.AppendLine("  物品不存在：" + id);
                return;
            }
            PrefabDesc desc = proto.prefabDesc;
            output.AppendLine(string.Format(
                "  {0} | Name={1} name={2} desc={3} type={4} stack={5} grid={6} icon={7} isEntity={8} model={9} buildIndex={10} heat={11}",
                id, proto.Name, proto.name, proto.Description, proto.Type, proto.StackSize, proto.GridIndex, proto.IconPath,
                proto.IsEntity, proto.ModelIndex, proto.BuildIndex, proto.HeatValue));
            // 0.3.2：陨铁改造需要核对燃料/矿簇/描述字段是否真的被清零（只改文本不算改完）。
            output.AppendLine(string.Format(
                "  fuel: fuelType={0} reactorInc={1} descFields=[{2}] miningFrom={3}",
                proto.FuelType, proto.ReactorInc,
                proto.DescFields == null ? string.Empty : string.Join(",", Array.ConvertAll(proto.DescFields, v => v.ToString())),
                proto.MiningFrom));
            if (desc != null)
            {
                output.AppendLine(string.Format(
                    "  prefabDesc: isAssembler={0} recipeType={1} isPowerGen={2} workEnergyPerTick={3} maxExcEnergy={4} isBelt={5} isInserter={6} isSplitter={7}",
                    desc.isAssembler, desc.assemblerRecipeType, desc.isPowerGen, desc.workEnergyPerTick, desc.maxExcEnergy,
                    desc.isBelt, desc.isInserter, desc.isSplitter));
                output.AppendLine(string.Format(
                    "  power: genEnergyPerTick={0} fuelMask={1} useFuelPerTick={2} idleEnergyPerTick={3} multiLevel={4}",
                    desc.genEnergyPerTick, desc.fuelMask, desc.useFuelPerTick, desc.idleEnergyPerTick, desc.multiLevel));
            }
        }

        /// <summary>开发命令里允许写数据表逻辑配方 ID，自动映射到本次加载的运行期 ID（如 StableProtoIds.tsv 重映射）。</summary>
        private static int ResolveRecipeIdArg(int id)
        {
            return Injector.ResolveRecipeId(id);
        }

        private static void DumpRecipeArg(string[] parts, StringBuilder output)
        {
            int rawId = int.Parse(parts[1]);
            int id = ResolveRecipeIdArg(rawId);
            RecipeProto recipe = LDB.recipes.Select(id);
            if (recipe == null)
            {
                output.AppendLine("  配方不存在：" + rawId + (id != rawId ? "（映射后 " + id + "）" : string.Empty));
                return;
            }
            string preTechStr = recipe.preTech != null ? recipe.preTech.ID.ToString() : "null";
            string unlockedStr = (GameMain.history != null && GameMain.history.recipeUnlocked != null)
                ? GameMain.history.RecipeUnlocked(id).ToString()
                : "n/a";
            output.AppendLine(string.Format("  {0}（文档 ID {1}） | {2} type={3} time={4} hand={5} nonProductive={6} grid={7} preTech={8} unlocked={9}",
                id, id, recipe.Name, recipe.Type, recipe.TimeSpend, recipe.Handcraft, recipe.NonProductive, recipe.GridIndex, preTechStr, unlockedStr));
            output.AppendLine("  in: " + JoinIds(recipe.Items, recipe.ItemCounts));
            output.AppendLine("  out: " + JoinIds(recipe.Results, recipe.ResultCounts));
        }

        private static void DumpTechArg(string[] parts, StringBuilder output)
        {
            int id = int.Parse(parts[1]);
            TechProto tech = LDB.techs.Select(id);
            if (tech == null)
            {
                output.AppendLine("  科技不存在：" + id);
                return;
            }
            string postIds = string.Empty;
            if (tech.postTechArray != null && tech.postTechArray.Length > 0)
            {
                int[] arr = new int[tech.postTechArray.Length];
                for (int i = 0; i < arr.Length; i++)
                {
                    arr[i] = tech.postTechArray[i] != null ? tech.postTechArray[i].ID : 0;
                }
                postIds = JoinInts(arr);
            }
            output.AppendLine(string.Format("  {0} | {1} | {2} | hash={3} pre=[{4}] unlock=[{5}] post=[{12}] pos=({6},{7}) hidden={8} published={13} obsolete={14} labTech={9} items=[{10}] pts=[{11}]",
                id, tech.Name, tech.Desc, tech.HashNeeded, JoinInts(tech.PreTechs), JoinInts(tech.UnlockRecipes),
                tech.Position.x, tech.Position.y, tech.IsHiddenTech, tech.IsLabTech,
                JoinInts(tech.Items), JoinInts(tech.ItemPoints), postIds, tech.Published, tech.IsObsolete));
        }

        private static void DumpPower(StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null || planet.factory.powerSystem == null)
            {
                output.AppendLine("  当前星球没有电网。");
                return;
            }
            PowerSystem power = planet.factory.powerSystem;
            output.AppendLine(string.Format("  genPool={0} netPool={1} networkServes/Generates 数组长度={2}/{3}",
                power.genPool.Length, power.netPool.Length, power.networkServes.Length, power.networkGenerates.Length));
            try
            {
                int netCount = Math.Min(power.netPool.Length, 8);
                for (int i = 1; i < netCount; i++)
                {
                    PowerNetwork net = power.netPool[i];
                    if (net == null)
                    {
                        continue;
                    }
                    output.AppendLine(string.Format("  net#{0}: capacity={1} required={2} served={3} consumerRatio={4:F3} generatorRatio={5:F3}",
                        i, net.energyCapacity, net.energyRequired, net.energyServed, net.consumerRatio, net.generaterRatio));
                }
            }
            catch (Exception ex)
            {
                output.AppendLine("  读取电网详情失败：" + ex.Message);
            }
        }

        private static void DumpEntities(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            PlanetFactory factory = planet.factory;
            int limit = parts.Length > 1 ? int.Parse(parts[1]) : 30;
            int printed = 0;
            for (int i = 1; i < factory.entityPool.Length && printed < limit; i++)
            {
                EntityData entity = factory.entityPool[i];
                if (entity.id != i)
                {
                    continue;
                }
                output.AppendLine(string.Format("  eid={0} protoId={1}({2}) model={3} pos={4} |pos|={5}",
                    i, entity.protoId, LDB.items.Select(entity.protoId)?.Name, entity.modelIndex, entity.pos, entity.pos.magnitude));
                printed++;
            }
            output.AppendLine("  entityCount=" + factory.entityCount);
        }

        private static string JoinIds(int[] ids, int[] counts)
        {
            if (ids == null)
            {
                return "-";
            }
            List<string> parts = new List<string>();
            for (int i = 0; i < ids.Length; i++)
            {
                int count = counts != null && i < counts.Length ? counts[i] : 1;
                parts.Add(ids[i] + "x" + count);
            }
            return string.Join(",", parts.ToArray());
        }

        private static string JoinInts(int[] values)
        {
            if (values == null || values.Length == 0)
            {
                return string.Empty;
            }
            return string.Join(",", Array.ConvertAll(values, v => v.ToString()));
        }

        // ------------------------------------------------------------------ 存档/拆除/物流塔（开发期）

        /// <summary>开发期：直接存档到指定名字（不含 .dsv），用于验证存档段（2705/2706/遗迹标志）。</summary>
        private static void SaveGame(string[] parts, StringBuilder output)
        {
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：save <存档名>");
                return;
            }
            string name = parts[1];
            try
            {
                bool ok = GameSave.SaveCurrentGame(name);
                output.AppendLine("  SaveCurrentGame(" + name + ") -> " + ok);
                Plugin.Log.LogWarning("[Dev] 已存盘：" + name + " ok=" + ok);
            }
            catch (Exception ex)
            {
                output.AppendLine("  存档异常：" + ex);
            }
        }

        /// <summary>开发期：载入指定存档（不含 .dsv）。仅在主菜单有效——游戏内直接 StartGame 会卡在
        /// GameMain.isNull（引擎不支持热读档）；游戏内请用 [Dev] AutoLoadSave=名字 后重启游戏。</summary>
        private static void LoadGame(string[] parts, StringBuilder output)
        {
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：load <存档名>");
                return;
            }
            string name = parts[1];
            if (GameMain.instance != null && GameMain.data != null && GameMain.data.galaxy != null)
            {
                output.AppendLine("  游戏内直接读档不受引擎支持（会卡在 GameMain.isNull）。");
                output.AppendLine("  请改用：[Dev] AutoLoadSave=" + name + "，然后重启游戏（dev-loop restart）。");
                return;
            }
            try
            {
                GameDesc desc = GameSave.LoadGameDesc(name);
                if (desc == null)
                {
                    output.AppendLine("  找不到存档：" + name);
                    return;
                }
                DSPGame.WillEnableSandboxTools = desc.isSandboxMode;
                DSPGame.LoadWithGoalLevel = desc.goalLevel;
                DSPGame.StartGame(name);
                output.AppendLine("  已请求载入存档：" + name);
                Plugin.Log.LogWarning("[Dev] 已请求读档：" + name);
            }
            catch (Exception ex)
            {
                output.AppendLine("  读档异常：" + ex);
            }
        }

        /// <summary>开发期：拆除实体（走引擎 RemoveEntityWithComponents，会触发各特性的拆除返还补丁）。</summary>
        private static void RemoveEntity(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：remove <entityId> [0|1]（1=返还原版物品，默认 1）");
                return;
            }
            int eid = int.Parse(parts[1]);
            bool returnItems = parts.Length <= 2 || parts[2] != "0";
            PlanetFactory factory = planet.factory;
            if (eid <= 0 || eid >= factory.entityCursor || factory.entityPool[eid].id != eid)
            {
                output.AppendLine("  实体不存在：" + eid);
                return;
            }
            factory.RemoveEntityWithComponents(eid, returnItems);
            output.AppendLine("  已拆除 eid=" + eid + "（returnItems=" + returnItems + "）");
        }

        /// <summary>
        /// 开发期：按纬度/经度求地表方向（度）。0=赤道，90=北极，-90=南极。
        /// </summary>
        private static Vector3 DirFromLatLon(float latDeg, float lonDeg)
        {
            // 纬度：0=赤道，+90=北极，-90=南极（Unity 中 up=(0,1,0) 指向北极，绕 X 轴旋转 90° 得赤道）。
            return Quaternion.Euler(90f - latDeg, lonDeg, 0f) * Vector3.up;
        }

        /// <summary>
        /// 开发期：直接调用极点建造规则（PoleRules.EvaluateBatch，生产代码同一入口），
        /// 用合成 BuildPreview 在指定纬度判定是否会被拦截。用来在无人值守下验证 §11.5.3 的判定逻辑。
        /// 说明：真正 UI 路径还额外验证了 8 个补丁点挂载（启动日志）；本命令验证「规则→条件码」这一半。
        /// </summary>
        private static void GuardTest(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            if (parts.Length < 3)
            {
                output.AppendLine("  用法：guardtest <itemId> <latDeg> [lonDeg]");
                return;
            }
            int itemId = int.Parse(parts[1]);
            float lat = float.Parse(parts[2]);
            float lon = parts.Length > 3 ? float.Parse(parts[3]) : 0f;
            ItemProto item = LDB.items.Select(itemId);
            if (item == null)
            {
                output.AppendLine("  物品不存在：" + itemId);
                return;
            }
            Vector3 dir = DirFromLatLon(lat, lon);
            BuildPreview bp = new BuildPreview();
            bp.item = item;
            bp.desc = item.prefabDesc;
            bp.lpos = dir * planet.radius;
            bp.lrot = Quaternion.LookRotation(Vector3.forward, dir);
            bp.condition = EBuildCondition.Ok;
            List<BuildPreview> previews = new List<BuildPreview> { bp };
            bool blocked = false;
            try
            {
                blocked = Features.PowerPlants.PoleRules.EvaluateBatch(
                    previews, planet.factory, "guardtest", null);
            }
            catch (Exception ex)
            {
                output.AppendLine("  规则调用异常：" + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            output.AppendLine(string.Format(
                "  guardtest item={0}({1}) lat={2} dir.y={3:F5} → blocked={4} condition={5}",
                itemId, item.name, lat, dir.y, blocked, bp.condition));
        }

        /// <summary>
        /// 开发期：在指定纬度真实建一个实体（与 place 相同的 AddEntityDataWithComponents 路径），
        /// 用来构造「极点已有 2711」等场景；不经过 UI 建造条件检查（与 place/build 一致）。
        /// </summary>
        private static void PlaceAtLatitude(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            if (parts.Length < 3)
            {
                output.AppendLine("  用法：placeat <itemId> <latDeg> [lonDeg]");
                return;
            }
            int itemId = int.Parse(parts[1]);
            float lat = float.Parse(parts[2]);
            float lon = parts.Length > 3 ? float.Parse(parts[3]) : 0f;
            ItemProto item = LDB.items.Select(itemId);
            if (item == null)
            {
                output.AppendLine("  物品不存在：" + itemId);
                return;
            }
            Vector3 dir = DirFromLatLon(lat, lon);
            float height = planet.radius;
            try
            {
                float modified = planet.data.QueryModifiedHeight(dir * planet.radius);
                if (modified > 1f && modified < planet.radius * 3f)
                {
                    height = modified;
                }
            }
            catch
            {
            }
            Vector3 pos = dir * (height + 0.3f);
            EntityData entity = default;
            entity.protoId = (short)itemId;
            entity.modelIndex = (short)item.ModelIndex;
            entity.pos = pos;
            entity.rot = Quaternion.LookRotation(Vector3.forward, dir);
            entity.alt = pos.magnitude;
            entity.tilt = 0;
            entity.localized = true;
            int eid = planet.factory.AddEntityDataWithComponents(entity, 0);
            output.AppendLine(string.Format("  placeat item={0}({1}) lat={2} → eid={3} pos={4} |pos|={5}",
                itemId, item.name, lat, eid, pos, pos.magnitude));
        }
        /// <summary>
        /// 开发期：给已建出的物流塔实体补建 StationComponent。
        /// DevConsole 的 build 直接 AddEntityDataWithComponents，不会走引擎正常建造链路的 NewStationComponent，
        /// 导致塔没有 id/gid、无法作为 2706 目标或配置槽位；此命令补上，便于无人值守验证。
        /// </summary>
        private static void CreateStation(string[] parts, StringBuilder output)
        {
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                output.AppendLine("  不在星球上。");
                return;
            }
            if (parts.Length < 2)
            {
                output.AppendLine("  用法：station <entityId>");
                return;
            }
            int eid = int.Parse(parts[1]);
            PlanetFactory factory = planet.factory;
            if (eid <= 0 || eid >= factory.entityCursor || factory.entityPool[eid].id != eid)
            {
                output.AppendLine("  实体不存在：" + eid);
                return;
            }
            if (factory.entityPool[eid].stationId > 0)
            {
                output.AppendLine("  该实体已有 stationId=" + factory.entityPool[eid].stationId);
                return;
            }
            ItemProto item = LDB.items.Select(factory.entityPool[eid].protoId);
            if (item == null || item.prefabDesc == null || !(item.prefabDesc.isStellarStation || item.prefabDesc.isCollectStation || item.prefabDesc.stationMaxItemKinds > 0))
            {
                output.AppendLine("  该实体不是物流塔（protoId=" + (item != null ? item.ID : 0) + "）。");
                return;
            }
            int pcId = 0;
            PowerSystem power = factory.powerSystem;
            if (power != null && power.consumerPool != null)
            {
                for (int i = 1; i < power.consumerCursor; i++)
                {
                    if (power.consumerPool[i].entityId == eid)
                    {
                        pcId = i;
                        break;
                    }
                }
            }
            StationComponent station = factory.transport.NewStationComponent(eid, pcId, item.prefabDesc);
            if (station == null)
            {
                output.AppendLine("  NewStationComponent 返回 null（pcId=" + pcId + "）。");
                return;
            }
            output.AppendLine(string.Format("  已补建物流塔：eid={0} stationId={1} gid={2} stellar={3} storage={4}",
                eid, station.id, station.gid, station.isStellar, station.storage != null ? station.storage.Length : 0));
        }
    }
}
