using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>设计文档 §6.3 固定开局星系的 6 条轨道（顺序即 star.planets 下标）。</summary>
    internal enum BirthTrack
    {
        Lava = 0,
        GasGiant = 1,
        Mediterranean = 2,
        Moon = 3,
        IceWorld = 4,
        Hurricane = 5,
    }

    /// <summary>一条轨道的布局定义（全部是引擎侧真实参数）。</summary>
    internal struct BirthTrackDef
    {
        public BirthTrack Track;
        public string Label;
        public int OrbitIndex;
        public bool IsMoonOfMediterranean;
        public bool GasGiant;
    }

    /// <summary>
    /// §6.3 固定开局星系：把母星系重建为文档规定的 6 条轨道。
    ///
    /// 只在「新宇宙」生效：由 WorldgenFeature 在 UniverseGen.CreateGalaxy 执行期间置位标记，
    /// 并对 StarGen.CreateStarPlanets 挂 Postfix（star.index == 0 时重建）。
    ///
    /// 为什么可以「事后重建」而不是重写生成器（引擎事实，行号见 NOTES.md）：
    ///  * 行星绝对 id = star.id * 100 + index + 1（StarData.astroId => id * 100），
    ///    所以改母星系的行星数量**不会平移**其他恒星/行星的 id；
    ///  * PlanetGen.CreatePlanet 自己写 galaxy.astrosData[id]（id/type/parentId/uRadius），
    ///    所以新建的星球无需手工补 astrosData；
    ///  * UniverseGen 在全部 CreateStarPlanets 之后才 UpdatePoses / 扫描 birthPlanetId，
    ///    因此 Postfix 里替换 star.planets 完全赶得上。
    ///
    /// 已知偏差（见 NOTES.md §7）：原版在此之前已按旧布局算好小行星带与 Dark Fog 轨道
    /// （star.asterBelt1/2*、star.hiveAstroOrbits），本类只把会与行星重叠的小行星带挪开，
    /// Dark Fog 轨道保持原样（不影响玩家可见的星球/矿脉）。
    /// </summary>
    internal static class BirthGalaxy
    {
        internal const int TrackCount = 6;

        /// <summary>地中海（第 3 轨）的 planet.number；月球用 orbitAround 指向它。</summary>
        private const int MediterraneanNumber = 3;

        /// <summary>小行星带外移到的空闲轨道序号（我们的行星只用到 1..5）。</summary>
        private const int RelocatedBeltOrbitIndex = 6;

        private static readonly BirthTrackDef[] Tracks = new BirthTrackDef[TrackCount]
        {
            new BirthTrackDef { Track = BirthTrack.Lava,          Label = "熔岩",     OrbitIndex = 1, IsMoonOfMediterranean = false, GasGiant = false },
            new BirthTrackDef { Track = BirthTrack.GasGiant,      Label = "气态巨星", OrbitIndex = 2, IsMoonOfMediterranean = false, GasGiant = true  },
            new BirthTrackDef { Track = BirthTrack.Mediterranean, Label = "地中海",   OrbitIndex = 3, IsMoonOfMediterranean = false, GasGiant = false },
            new BirthTrackDef { Track = BirthTrack.Moon,          Label = "月球",     OrbitIndex = 1, IsMoonOfMediterranean = true,  GasGiant = false },
            new BirthTrackDef { Track = BirthTrack.IceWorld,      Label = "极寒冻土", OrbitIndex = 4, IsMoonOfMediterranean = false, GasGiant = false },
            new BirthTrackDef { Track = BirthTrack.Hurricane,     Label = "飓风石林", OrbitIndex = 5, IsMoonOfMediterranean = false, GasGiant = false },
        };

        // ---- 配置（由 WorldgenFeature.Install 写入）----
        internal static bool Enabled;
        private static string _themeOverrides = "";
        private static bool _moveAsterBelt = true;

        private static bool _done;
        private static bool _catalogLogged;

        // ---- P0：本 MOD 存档的读档重建（见 WorldgenSaveFlag / IMPLEMENTATION-读档重建.md）----
        /// <summary>本会话最近一次「固定 6 轨重建」是否成功（写存档标记时用它判断 fixedLayout）。</summary>
        internal static bool LastRebuildSucceeded;

        /// <summary>本会话最近一次重建的行星数（成功时 = TrackCount）。</summary>
        internal static int LastRebuiltPlanetCount;

        /// <summary>本会话最近一次重建是否由读档标记强制触发（当前 Enabled=false 也会重建，保证匹配存档）。</summary>
        internal static bool LastRebuildWasForced;

        internal static void Configure(bool enabled, string themeOverrides, bool moveAsterBelt)
        {
            Enabled = enabled;
            _themeOverrides = themeOverrides ?? "";
            _moveAsterBelt = moveAsterBelt;
        }

        /// <summary>
        /// 每次 CreateGalaxy 开始时调用（开新档与读档都走）：清掉「已重建」标记与上次重建结果，
        /// 保证同一进程内第二次开档/读档都会重新判定并重建。
        /// </summary>
        internal static void OnNewUniverseStarting()
        {
            _done = false;
            LastRebuildSucceeded = false;
            LastRebuiltPlanetCount = 0;
            LastRebuildWasForced = false;
        }

        /// <summary>供日志/NOTES 使用的布局摘要。</summary>
        internal static string DescribeLayout()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Tracks.Length; i++)
            {
                BirthTrackDef d = Tracks[i];
                if (sb.Length > 0)
                {
                    sb.Append(" | ");
                }
                sb.Append(i + 1).Append(':').Append(d.Label);
                sb.Append(d.IsMoonOfMediterranean ? "(地中海卫星,orbit " : "(orbit ");
                sb.Append(d.OrbitIndex).Append(')');
                if (d.GasGiant)
                {
                    sb.Append("[Gas]");
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 重建母星系的行星表。调用点：StarGen.CreateStarPlanets 的 Postfix，且仅在
        /// 「本次会话正在生成新宇宙」且 star.index == 0 时。任何异常都必须由调用者隔离。
        /// </summary>
        internal static void Rebuild(StarData star, GameDesc gameDesc)
        {
            RebuildInternal(star, gameDesc, false);
        }

        /// <summary>
        /// 读档用：按存档标记强制重建固定 6 轨。即使当前 Worldgen.FixedBirthSystem=false 也要重建——
        /// 存档里的 runtime 数据是 6 轨形状，少建两颗行星会让 ImportRuntimeData 找不到 astroId 而字节错位坏档。
        /// </summary>
        internal static void RebuildForSavedLayout(StarData star, GameDesc gameDesc)
        {
            RebuildInternal(star, gameDesc, true);
        }

        private static void RebuildInternal(StarData star, GameDesc gameDesc, bool forceForSavedLayout)
        {
            LastRebuildSucceeded = false;
            LastRebuildWasForced = forceForSavedLayout;
            if ((!forceForSavedLayout && !Enabled) || _done)
            {
                return;
            }
            if (star == null || star.galaxy == null || star.index != 0)
            {
                return;
            }
            GalaxyData galaxy = star.galaxy;
            // DSPGame.GameDesc 在部分加载路径上可能还没赋值，此时用 CreateGalaxy/CreateStarPlanets 传进来的那份。
            GameDesc desc = DSPGame.GameDesc ?? gameDesc;
            if (desc == null)
            {
                Plugin.Log.LogWarning("[Worldgen] DSPGame.GameDesc 为 null，跳过固定开局星系重建（保持原版布局）。");
                return;
            }
            if (LDB.themes == null || LDB.themes.dataArray == null)
            {
                Plugin.Log.LogWarning("[Worldgen] LDB.themes 未就绪，跳过固定开局星系重建（保持原版布局）。");
                return;
            }

            _done = true;

            int oldPlanetCount = star.planetCount;
            int savedHabitableCount = galaxy.habitableCount;
            float oldBelt1Orbit = star.asterBelt1OrbitIndex;
            float oldBelt1Radius = star.asterBelt1Radius;
            float oldBelt2Orbit = star.asterBelt2OrbitIndex;
            float oldBelt2Radius = star.asterBelt2Radius;

            if (!_catalogLogged)
            {
                _catalogLogged = true;
                LogThemeCatalog(galaxy.starCount);
            }

            int[] themeIds = ResolveThemes();

            // 主题解析不全时**不做任何改动**：出生星必须落在 Distribute==Birth 主题上，
            // 否则 CreateGalaxy 末尾的 birthPlanetId 扫描取不到值，Assert.Positive 会让新档直接崩。
            for (int i = 0; i < TrackCount; i++)
            {
                if (themeIds[i] <= 0)
                {
                    Plugin.Log.LogError(string.Format(
                        "[Worldgen] 第 {0} 轨（{1}）主题解析失败 → 放弃固定开局星系，保持原版布局（矿脉改造不受影响）。可用 Features/Worldgen.ThemeOverrides 显式指定主题 id。",
                        i + 1, Tracks[i].Label));
                    return;
                }
            }

            DotNet35Random rng = new DotNet35Random(star.seed ^ 0x4D44_0007);

            // 失败回滚所需的旧状态（CreatePlanet 会改写 astrosData[101..106]，一并备份）
            PlanetData[] oldPlanets = star.planets;
            AstroData[] astroBackup = new AstroData[TrackCount];
            for (int i = 0; i < TrackCount; i++)
            {
                astroBackup[i] = galaxy.astrosData[star.astroId + i + 1];
            }

            PlanetData[] fresh = new PlanetData[TrackCount];
            string[] themeNames = new string[TrackCount];
            try
            {
                // 先整体换掉行星表：避免主题去重循环读到旧星球（SetPlanetTheme 会遍历 star.planets[j], j < index）。
                // 同时把 planetCount 逐步放开，CreatePlanet 找「母星」时只看已建好的星球。
                star.planets = fresh;
                star.planetCount = 0;

                for (int i = 0; i < TrackCount; i++)
                {
                    BirthTrackDef def = Tracks[i];
                    star.planetCount = i;
                    int infoSeed = rng.Next();
                    int genSeed = rng.Next();
                    int orbitAround = def.IsMoonOfMediterranean ? MediterraneanNumber : 0;

                    PlanetData planet = PlanetGen.CreatePlanet(
                        galaxy, star, desc, null, i, orbitAround, def.OrbitIndex, i + 1,
                        def.GasGiant, infoSeed, genSeed);

                    if (planet == null)
                    {
                        throw new InvalidOperationException("PlanetGen.CreatePlanet 返回 null（轨道 " + (i + 1) + "）");
                    }

                    fresh[i] = planet;
                    int themeSeed = rng.Next();
                    if (!ApplyTheme(planet, themeIds[i], themeSeed))
                    {
                        throw new InvalidOperationException(
                            "主题 " + themeIds[i] + " 应用失败（轨道 " + (i + 1) + "）");
                    }
                    themeNames[i] = DescribeTheme(planet.theme);
                }

                star.planetCount = TrackCount;

                // CreatePlanet 里「母星系 orbitIndex==1 的卫星」会被强制成 Ocean 并 habitableCount++，
                // 而我们把该卫星改成了月球（Desert/Ice）。这里把 habitableCount 还原成原版水平，避免影响后续恒星的宜居度偏置。
                galaxy.habitableCount = savedHabitableCount;

                if (_moveAsterBelt)
                {
                    // 原版按旧布局算的小行星带可能正好落在新行星轨道上 → 外移到空闲轨道，内带关闭。
                    star.asterBelt1OrbitIndex = 0f;
                    star.asterBelt1Radius = 0f;
                    star.asterBelt2OrbitIndex = RelocatedBeltOrbitIndex;
                    star.asterBelt2Radius = StarGen.orbitRadius[RelocatedBeltOrbitIndex] * star.orbitScaler;
                }
            }
            catch (Exception)
            {
                // 回滚到原版布局：宁可少一个特性，也不能让新档崩在 CreateGalaxy 的 birthPlanetId 断言上。
                star.planets = oldPlanets;
                star.planetCount = oldPlanetCount;
                galaxy.habitableCount = savedHabitableCount;
                star.asterBelt1OrbitIndex = oldBelt1Orbit;
                star.asterBelt1Radius = oldBelt1Radius;
                star.asterBelt2OrbitIndex = oldBelt2Orbit;
                star.asterBelt2Radius = oldBelt2Radius;
                for (int i = 0; i < TrackCount; i++)
                {
                    galaxy.astrosData[star.astroId + i + 1] = astroBackup[i];
                }
                throw;
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < TrackCount; i++)
            {
                if (sb.Length > 0)
                {
                    sb.Append(" | ");
                }
                PlanetData p = fresh[i];
                sb.Append(i + 1).Append(':').Append(Tracks[i].Label)
                  .Append(" id=").Append(p.id)
                  .Append(" type=").Append(p.type)
                  .Append(" orbit=").Append(p.orbitIndex)
                  .Append(p.orbitAround > 0 ? "(卫星)" : "")
                  .Append(" theme=").Append(themeNames[i]);
            }

            Plugin.Log.LogInfo(string.Format(
                "[Worldgen] 固定开局星系重建完成：{0} 轨（原版 {1} 颗 → {2} 颗）；小行星带 旧 {3}/{4} → 新 0/{5}。",
                TrackCount, oldPlanetCount, star.planetCount, (int)oldBelt1Orbit, (int)oldBelt2Orbit,
                _moveAsterBelt ? RelocatedBeltOrbitIndex.ToString() : "不变"));
            Plugin.Log.LogInfo("[Worldgen] 轨道明细：" + sb.ToString());

            int birthId = 0;
            for (int i = 0; i < TrackCount; i++)
            {
                if (Tracks[i].Track == BirthTrack.Mediterranean)
                {
                    birthId = fresh[i].id;
                    break;
                }
            }
            if (VerboseCheck(birthId, galaxy))
            {
                Plugin.Log.LogInfo(string.Format(
                    "[Worldgen] 出生星球（地中海）id={0}；galaxy.birthPlanetId 会在 CreateGalaxy 末尾按「Birth 分布主题」重新扫描确定。",
                    birthId));
            }

            LastRebuildSucceeded = true;
            LastRebuiltPlanetCount = star.planetCount;
            if (forceForSavedLayout)
            {
                Plugin.Log.LogInfo(string.Format(
                    "[Worldgen] 读档：按存档标记重建固定 6 轨完成（当前 ThemeOverrides=\"{0}\"；若改过主题/矿表配置，星球主题与矿脉可能与存档时不同——矿脉以存档工厂数据为准）。",
                    _themeOverrides));
            }
        }

        private static bool VerboseCheck(int birthId, GalaxyData galaxy)
        {
            return birthId > 0 && galaxy != null;
        }

        // ================= 主题解析 =================

        private static void LogThemeCatalog(int starCount)
        {
            ThemeProto[] all = LDB.themes.dataArray;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < all.Length; i++)
            {
                ThemeProto t = all[i];
                if (t == null)
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append(" | ");
                }
                sb.Append(t.ID).Append(':').Append(t.DisplayName)
                  .Append('(').Append(t.PlanetType).Append(',')
                  .Append(t.Distribute).Append(",T=").Append(t.Temperature.ToString("0.##"))
                  .Append(",常见矿=").Append(CountCommonVeinTypes(t))
                  .Append(",稀有矿=").Append(t.RareVeins == null ? 0 : t.RareVeins.Length)
                  .Append(')');
            }
            Plugin.Log.LogInfo(string.Format("[Worldgen] 主题表（LDB.themes，{0} 条，星数 {1}）：{2}",
                all.Length, starCount, sb.ToString()));
        }

        private static int[] ResolveThemes()
        {
            int[] result = new int[TrackCount];
            Dictionary<BirthTrack, int> overrides = ParseOverrides(_themeOverrides);
            HashSet<int> used = new HashSet<int>();
            for (int i = 0; i < TrackCount; i++)
            {
                BirthTrackDef def = Tracks[i];
                int forced;
                if (overrides.TryGetValue(def.Track, out forced) && LDB.themes.Exist(forced))
                {
                    result[i] = forced;
                    used.Add(forced);
                    Plugin.Log.LogInfo(string.Format("[Worldgen] 第 {0} 轨（{1}）使用配置覆盖主题 {2}。",
                        i + 1, def.Label, forced));
                    continue;
                }
                int id = FindTheme(def.Track, used);
                if (id <= 0)
                {
                    Plugin.Log.LogError(string.Format(
                        "[Worldgen] 第 {0} 轨（{1}）找不到合适主题，将保留引擎自选主题。", i + 1, def.Label));
                }
                else
                {
                    Plugin.Log.LogInfo(string.Format("[Worldgen] 第 {0} 轨（{1}）主题 → {2}（{3}）",
                        i + 1, def.Label, id, ThemeName(id)));
                }
                result[i] = id;
                if (id > 0)
                {
                    used.Add(id);
                }
            }
            return result;
        }

        /// <summary>日志用：主题 ID → 「键/译名」。</summary>
        private static string ThemeName(int themeId)
        {
            try
            {
                ThemeProto t = LDB.themes.Select(themeId);
                if (t == null)
                {
                    return "?";
                }
                string tr;
                try
                {
                    tr = t.DisplayName.Translate();
                }
                catch
                {
                    tr = "?";
                }
                return t.DisplayName + "/" + tr;
            }
            catch
            {
                return "?";
            }
        }

        /// <summary>
        /// v0.3.4：清理 0.3.2/0.3.3 遗留的星球改名。
        /// 旧版本用 <c>PlanetData.overrideName</c> 把 5/6 号星改成「极寒冻土 / 飓风石林」，
        /// 改名值会随存档持久化（`GamePrefsData.astroNameOverride`），且游戏在 `EarlyRestore()/Restore()`
        /// 里会把它重新写回 `PlanetData.overrideName`（displayName getter 优先取 overrideName）。
        /// 因此这里同时清两处：星球对象上的 overrideName + prefs 字典里的键；两个 Restore 钩子后置都会再调一次本方法。
        /// </summary>
        internal static void ClearLegacyDisplayNames(GalaxyData galaxy, GamePrefsData prefs = null)
        {
            if (galaxy == null || galaxy.stars == null)
            {
                return;
            }
            string[] legacyNames = new string[] { "极寒冻土", "飓风石林" };
            int cleared = 0;
            int prefsCleared = 0;
            for (int s = 0; s < galaxy.stars.Length; s++)
            {
                StarData star = galaxy.stars[s];
                if (star == null || star.planets == null)
                {
                    continue;
                }
                for (int p = 0; p < star.planets.Length; p++)
                {
                    PlanetData planet = star.planets[p];
                    if (planet == null || string.IsNullOrEmpty(planet.overrideName))
                    {
                        continue;
                    }
                    string old = planet.overrideName.Trim();
                    if (Array.IndexOf(legacyNames, old) < 0)
                    {
                        continue;
                    }
                    planet.overrideName = string.Empty;
                    cleared++;
                    Plugin.Log.LogInfo(string.Format(
                        "[Worldgen] 清除旧档星球改名：planet {0}「{1}」→「{2}」（0.3.4 起不做改名）",
                        planet.id, old, planet.name));
                    if (prefs != null && prefs.astroNameOverride != null && prefs.astroNameOverride.Remove(planet.id))
                    {
                        prefsCleared++;
                    }
                }
            }
            if (cleared > 0)
            {
                Plugin.Log.LogInfo(string.Format("[Worldgen] 旧档遗留星球改名清理完成：{0} 处（prefs 同步删除 {1} 条）", cleared, prefsCleared));
            }
        }

        private static Dictionary<BirthTrack, int> ParseOverrides(string text)
        {
            Dictionary<BirthTrack, int> map = new Dictionary<BirthTrack, int>();
            if (string.IsNullOrEmpty(text))
            {
                return map;
            }
            string[] parts = text.Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim();
                int eq = s.IndexOf('=');
                if (eq <= 0 || eq == s.Length - 1)
                {
                    continue;
                }
                string role = s.Substring(0, eq).Trim();
                int id;
                if (!int.TryParse(s.Substring(eq + 1).Trim(), out id) || id <= 0)
                {
                    continue;
                }
                BirthTrack track;
                if (TryParseTrack(role, out track))
                {
                    map[track] = id;
                }
            }
            return map;
        }

        private static bool TryParseTrack(string role, out BirthTrack track)
        {
            track = BirthTrack.Lava;
            switch (role.ToLowerInvariant())
            {
                case "lava": track = BirthTrack.Lava; return true;
                case "gas":
                case "gasgiant": track = BirthTrack.GasGiant; return true;
                case "mediterranean":
                case "med": track = BirthTrack.Mediterranean; return true;
                case "moon": track = BirthTrack.Moon; return true;
                case "ice":
                case "iceworld": track = BirthTrack.IceWorld; return true;
                case "hurricane": track = BirthTrack.Hurricane; return true;
                default: return false;
            }
        }

        private static int FindTheme(BirthTrack track, HashSet<int> used)
        {
            ThemeProto[] all = LDB.themes.dataArray;
            int bestId = 0;
            int bestScore = int.MinValue;
            for (int i = 0; i < all.Length; i++)
            {
                ThemeProto t = all[i];
                if (t == null || used.Contains(t.ID))
                {
                    continue;
                }
                int score = ScoreTheme(track, t);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestId = t.ID;
                }
            }
            if (bestScore <= 0)
            {
                return 0;
            }
            return bestId;
        }

        /// <summary>角色 → 主题打分（&gt;0 才合格）。名称关键词优先，其次星球类型/稀有分布/温度。</summary>
        private static int ScoreTheme(BirthTrack track, ThemeProto t)
        {
            int score = 0;
            bool nameHit = NameContains(t, Keywords(track));
            if (nameHit)
            {
                score += 1000;
            }
            if (t.Distribute == EThemeDistribute.Default)
            {
                score += 60;
            }
            else if (t.Distribute == EThemeDistribute.Interstellar)
            {
                score += 20;
            }

            switch (track)
            {
                case BirthTrack.Mediterranean:
                    // 出生主题在引擎里是「Distribute == Birth」，全库唯一，直取。
                    return t.Distribute == EThemeDistribute.Birth ? 5000 : int.MinValue;

                case BirthTrack.GasGiant:
                    if (t.PlanetType != EPlanetType.Gas)
                    {
                        return int.MinValue;
                    }
                    score += 200;
                    if (ContainsItem(t.GasItems, WorldgenRules.ItemMeteoricIron))
                    {
                        score += 400; // 文档：第 2 轨可燃冰矿脉→陨铁（可燃冰在 MOD 里复用为陨铁 1011）
                    }
                    return score;

                case BirthTrack.Lava:
                    if (t.PlanetType != EPlanetType.Vocano)
                    {
                        return int.MinValue;
                    }
                    score += 200;
                    score += (int)Math.Round(t.Temperature * 10f); // 越热越像熔岩
                    score += CountCommonVeinTypes(t) >= 5 ? 80 : 0;
                    return score;

                case BirthTrack.IceWorld:
                    if (t.PlanetType != EPlanetType.Ice)
                    {
                        return int.MinValue;
                    }
                    score += 200;
                    score += (int)Math.Round(-t.Temperature * 10f); // 越冷越像极寒冻土
                    score += CountCommonVeinTypes(t) >= 5 ? 80 : 0;
                    // v0.3.4：显式优先「极寒冻土」（实测主题 24）。名称可能是原键或译名，两者都认；
                    // 找不到时退回「其它 Ice 主题」的评分，不阻断开局。
                    if (NameExact(t, "极寒冻土"))
                    {
                        score += 6000;
                    }
                    return score;

                case BirthTrack.Moon:
                    if (t.PlanetType != EPlanetType.Desert)
                    {
                        return int.MinValue;
                    }
                    score += 150;
                    score += CountCommonVeinTypes(t) >= 5 ? 120 : 0; // 文档：5 种普通矿
                    score += t.RareVeins != null && t.RareVeins.Length == 0 ? 60 : 0;
                    return score;

                case BirthTrack.Hurricane:
                    if (t.PlanetType != EPlanetType.Desert)
                    {
                        return int.MinValue;
                    }
                    score += 150;
                    if (t.Distribute == EThemeDistribute.Rare)
                    {
                        score += 400; // 「稀有分布」= 遗迹/石林这类特殊主题
                    }
                    score += CountCommonVeinTypes(t) >= 5 ? 120 : 0;
                    score += t.RareVeins != null && t.RareVeins.Length == 0 ? 60 : 0;
                    // v0.3.4：显式优先「飓风石林」（实测主题 19）；找不到时退回 Desert 评分兜底。
                    if (NameExact(t, "飓风石林"))
                    {
                        score += 6000;
                    }
                    return score;
            }
            return int.MinValue;
        }

        /// <summary>
        /// 主题名精确匹配（原键 DisplayName 或 .Translate() 译名任一相等即命中）。
        /// v0.3.4 用它给冰原/石林做显式优先：游戏更新会改译名但 DisplayName 键也可能同步改，两者都查最稳。
        /// </summary>
        private static bool NameExact(ThemeProto t, string target)
        {
            if (t == null || string.IsNullOrEmpty(target))
            {
                return false;
            }
            string dn = t.DisplayName ?? string.Empty;
            if (string.Equals(dn, target, StringComparison.Ordinal))
            {
                return true;
            }
            try
            {
                return string.Equals(dn.Translate(), target, StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        private static string[] Keywords(BirthTrack track)
        {
            switch (track)
            {
                case BirthTrack.Lava:
                    return new string[] { "熔岩", "火山", "lava", "volcan" };
                case BirthTrack.GasGiant:
                    return new string[] { "气态巨星", "气态", "gas giant", "gasgiant" };
                case BirthTrack.Mediterranean:
                    return new string[] { "地中海", "mediterranean" };
                case BirthTrack.Moon:
                    return new string[] { "月球", "卫星", "moon", "lunar" };
                case BirthTrack.IceWorld:
                    return new string[] { "极寒", "冻土", "冰原", "寒", "ice field", "gelisol", "frozen", "ice" };
                case BirthTrack.Hurricane:
                    return new string[] { "飓风", "石林", "hurricane", "stone forest" };
            }
            return new string[0];
        }

        private static bool NameContains(ThemeProto t, string[] keywords)
        {
            if (keywords == null || keywords.Length == 0)
            {
                return false;
            }
            string dn = t.DisplayName ?? "";
            string nm = t.Name ?? "";
            string sid = t.SID ?? "";
            // v0.3.3：游戏更新后 ThemeProto.DisplayName 仍是旧键名（如「红土荒漠」），
            // `.Translate()` 后才是当前中文名（实测 17=黑石盐滩、19=飓风石林、24=极寒冻土）。
            // 因此匹配目标 = 原字段 + 本地化译名，且空关键字跳过。
            string haystack = dn + "\u0001" + nm + "\u0001" + sid;
            try
            {
                haystack = haystack + "\u0001" + dn.Translate() + "\u0001" + nm.Translate();
            }
            catch
            {
                // 本地化表未就绪时退回原字段
            }
            for (int i = 0; i < keywords.Length; i++)
            {
                string k = keywords[i];
                if (!string.IsNullOrEmpty(k) && haystack.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>VeinSpot 里「非零的普通矿类型数」（含原油；用于判断原版 5 矿主题）。</summary>
        private static int CountCommonVeinTypes(ThemeProto t)
        {
            if (t.VeinSpot == null)
            {
                return 0;
            }
            int count = 0;
            for (int i = 1; i < t.VeinSpot.Length && i <= (int)EVeinType.Oil; i++)
            {
                if (t.VeinSpot[i] > 0)
                {
                    count++;
                }
            }
            return count;
        }

        private static bool ContainsItem(int[] items, int itemId)
        {
            if (items == null)
            {
                return false;
            }
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] == itemId)
                {
                    return true;
                }
            }
            return false;
        }

        private static string DescribeTheme(int themeId)
        {
            ThemeProto t = LDB.themes.Select(themeId);
            return t == null ? themeId.ToString() : (themeId + "(" + t.DisplayName + "/" + t.PlanetType + ")");
        }

        // ================= 主题应用 =================

        /// <summary>
        /// 把指定主题「强制」应用到星球上：逐字段复刻 PlanetGen.SetPlanetTheme 的赋值部分
        /// （原方法只会从「允许池」里挑，无法指定具体主题）。
        /// 返回 false 表示主题不存在，星球保持引擎自选结果。
        /// </summary>
        private static bool ApplyTheme(PlanetData planet, int themeId, int themeSeed)
        {
            ThemeProto theme = LDB.themes.Select(themeId);
            if (theme == null)
            {
                return false;
            }
            DotNet35Random rng = new DotNet35Random(themeSeed);

            planet.theme = themeId;
            planet.algoId = 0;
            if (theme.Algos != null && theme.Algos.Length != 0)
            {
                planet.algoId = theme.Algos[(int)(rng.NextDouble() * theme.Algos.Length) % theme.Algos.Length];
                planet.mod_x = (double)theme.ModX.x + rng.NextDouble() * (double)(theme.ModX.y - theme.ModX.x);
                planet.mod_y = (double)theme.ModY.x + rng.NextDouble() * (double)(theme.ModY.y - theme.ModY.x);
            }
            planet.style = themeSeed % 60;
            planet.type = theme.PlanetType;
            planet.ionHeight = theme.IonHeight;
            planet.windStrength = theme.Wind;
            planet.waterHeight = theme.WaterHeight;
            planet.waterItemId = theme.WaterItemId;
            planet.levelized = theme.UseHeightForBuild;
            planet.iceFlag = theme.IceFlag;

            if (planet.type == EPlanetType.Gas && theme.GasItems != null && theme.GasSpeeds != null)
            {
                int itemCount = theme.GasItems.Length;
                int speedCount = theme.GasSpeeds.Length;
                int pairCount = Math.Min(itemCount, speedCount);
                int[] gasItems = new int[itemCount];
                float[] gasSpeeds = new float[speedCount];
                float[] gasHeat = new float[itemCount];
                double totalHeat = 0.0;
                for (int i = 0; i < itemCount; i++)
                {
                    gasItems[i] = theme.GasItems[i];
                }
                DotNet35Random gasRng = new DotNet35Random(themeSeed);
                for (int i = 0; i < speedCount; i++)
                {
                    float speed = theme.GasSpeeds[i];
                    speed *= (float)gasRng.NextDouble() * 0.19090915f + 0.9090909f;
                    speed *= PlanetGen.gasCoef;
                    gasSpeeds[i] = speed * Mathf.Pow(planet.star.resourceCoef, 0.3f);
                }
                for (int i = 0; i < pairCount; i++)
                {
                    ItemProto item = LDB.items.Select(gasItems[i]);
                    gasHeat[i] = item == null ? 0f : item.HeatValue;
                    totalHeat += (double)(gasHeat[i] * gasSpeeds[i]);
                }
                planet.gasItems = gasItems;
                planet.gasSpeeds = gasSpeeds;
                planet.gasHeatValues = gasHeat;
                planet.gasTotalHeat = totalHeat;
            }
            return true;
        }
    }
}
