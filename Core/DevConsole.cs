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

        internal static string CommandPath { get { return Path.Combine(DevDir, "devcmd.txt"); } }

        internal static string OutputPath { get { return Path.Combine(DevDir, "devout.txt"); } }

        private static ConfigEntry<bool> enabledEntry;
        private static ConfigEntry<string> devDirEntry;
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

        [HarmonyPatch(typeof(FactorySystem), "GameTick", new Type[] { typeof(long), typeof(bool) })]
        private static class DebugGameTickProbe
        {
            [HarmonyPostfix]
            private static void Postfix(long time)
            {
                System.Threading.Interlocked.Increment(ref _gameTickPostfixCount);
            }
        }

        /// <summary>
        /// 本机默认开启多线程工厂更新，此时走的是 GameLogic.FactorySystemFacilityGameTick_Parallel，
        /// 串行 FactorySystem.GameTick 不会被调用（实测计数恒 0），所以两条路径都要探。
        /// </summary>
        [HarmonyPatch(typeof(GameLogic), "FactorySystemFacilityGameTick_Parallel", new Type[] { typeof(int), typeof(int) })]
        private static class DebugFactoryTickParallelProbe
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                System.Threading.Interlocked.Increment(ref _factoryTickParallelCount);
            }
        }

        internal static void Init(ConfigFile config)
        {
            enabledEntry = config.Bind("Dev", "EnableDevConsole", true,
                "开发期命令通道：读取开发目录下的 devcmd.txt 执行调试命令。仅开发自测用。");
            devDirEntry = config.Bind("Dev", "DevDir", string.Empty,
                "开发期命令通道目录（留空 = 环境变量 MECHDAWN_DEV_DIR，再留空 = 插件目录下 _dev）。");
            DevDir = ResolveDevDir(devDirEntry.Value);
            try
            {
                Directory.CreateDirectory(DevDir);
                Plugin.Log.LogInfo("[Dev] 命令通道目录：" + DevDir);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Dev] 无法创建命令通道目录 " + DevDir + "：" + ex.Message);
            }

            ConfigEntry<bool> backgroundEntry = config.Bind("Dev", "RunInBackground", true,
                "开发期：强制 Application.runInBackground=true，窗口失焦时游戏主循环仍然推进（无人值守自动化测试必需）。");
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
            float now = Time.realtimeSinceStartup;
            if (now < nextPoll)
            {
                return;
            }
            nextPoll = now + 1f;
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

        /// <summary>v1.13 图标自检：确认反射写入的 Sprite 真的落到了原型实例上（比截图更早暴露问题）。</summary>
        private static void DumpIcons(StringBuilder output)
        {
            output.AppendLine(string.Format(
                "[图标] 统计：物品 {0} / 科技 {1} / 配方 {2} / 缺图 {3}",
                CustomIcons.AppliedItems, CustomIcons.AppliedTechs, CustomIcons.AppliedRecipes, CustomIcons.MissingFiles));
            int[] itemSamples = new int[] { 6100, 6104, 6107, 6189, 2701, 2710, 1011 };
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
            output.AppendLine("  说明〔0.4.0〕：2701–2704 已删除（仅保留 BuildIndex=0 旧档兼容壳，type 应为 0）；2705→21 物质重组炉；2713→20 元素熔炉；配方已并入原版制造台(4)/熔炉(1)/化工厂(2)");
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
                        output.Append(sbDrone.ToString());
                    }
                    break;
                case "dronebasereset":
                    DroneMiningBaseCore.ResetSession();
                    output.AppendLine("  已清空无人机采矿基站状态缓存（下一逻辑帧会重新扫描）");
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
            sb.AppendLine("[建筑 2701-2713]");
            foreach (int id in new int[] { 2701, 2702, 2703, 2704, 2705, 2706, 2710, 2711, 2713 })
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
                output.AppendLine(string.Format(
                    "  2706 eid={0} 货物={1} x{2} 手选目标=station {3}@planet {4} 上次解析=station {5}@planet {6} 状态={7} 已发射={8}",
                    i, MassDriverConsts.ItemName(st.CargoItemId), st.CargoCount,
                    st.TargetStationId, st.TargetPlanetId,
                    st.LastResolvedStationId, st.LastResolvedPlanetId, st.Status, st.LaunchCount));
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

        /// <summary>开发命令里允许写文档配方 ID（46xxx），自动映射到运行期 ID（8001–8999；当前用到 8213）。</summary>
        private static int ResolveRecipeIdArg(int id)
        {
            return id;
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
            output.AppendLine(string.Format("  {0}（文档 ID {1}） | {2} type={3} time={4} hand={5} nonProductive={6} grid={7}",
                id, id, recipe.Name, recipe.Type, recipe.TimeSpend, recipe.Handcraft, recipe.NonProductive, recipe.GridIndex));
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
            output.AppendLine(string.Format("  {0} | {1} | {2} | hash={3} pre=[{4}] unlock=[{5}] pos=({6},{7}) hidden={8} labTech={9} items=[{10}] pts=[{11}]",
                id, tech.Name, tech.Desc, tech.HashNeeded, JoinInts(tech.PreTechs), JoinInts(tech.UnlockRecipes),
                tech.Position.x, tech.Position.y, tech.IsHiddenTech, tech.IsLabTech,
                JoinInts(tech.Items), JoinInts(tech.ItemPoints)));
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

