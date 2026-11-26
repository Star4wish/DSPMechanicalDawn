using System;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// 遗迹「可见性」实机诊断（v0.3.5，用户第 2 轮反馈第 8 项）。
    ///
    /// 提供两个能力（由 DevConsole 转调，Core/DevConsole.cs 不归本特性维护）：
    ///   · <see cref="DumpModels"/>    —— 列出台上所有已加载工厂里的遗迹实体：
    ///        entityId / protoId / modelIndex / modelId（=0 即「实体在但模型没建」）/ 经纬度；
    ///   · <see cref="RequestGoto"/>   —— 把机甲送到某星球的遗迹旁拍截图（无人值守验证必需：
    ///        本机鼠标注入无效，无法手动飞过去）。
    ///
    /// 传送为什么需要「先离场再重载工厂」：FactoryModel.Init()/Free() 都会调用全局
    /// GPUInstancingManager.Reset() 清空所有实例（GameFull.cs:295651-295652 / 295697-295698），
    /// 而 EntityData 数据在 PlanetFactory.UnloadDisplay 里只是把 modelId 归零（:208034-208091），
    /// 所以「UnloadFactory → LoadFactory」= 数据保留、按 stage 4 重新建模型，正好也是玩家真正飞过去时的路径。
    /// </summary>
    internal static class RelicDiagnostics
    {
        // ---- 传送请求状态机 ----
        private const int StageNone = 0;
        private const int StageWaitLoaded = 1;
        private const int StageWaitFactory = 2;

        private static int _pendingPlanetId;
        private static int _pendingStage;
        private static float _pendingLat = float.NaN;
        private static float _pendingLon = float.NaN;

        /// <summary>DevConsole `relicmodel`：列出所有已加载工厂里的遗迹实体与显示端状态。</summary>
        internal static void DumpModels(StringBuilder output)
        {
            if (output == null)
            {
                return;
            }
            output.AppendLine("  [遗迹模型自检]");
            // 顺便把 DSPGame 引导状态打出来：主菜单直接 newgame 会在 GameLoader.FixedUpdate 里 NRE
            // （GameFull.cs:349331-349347 frame==1/3），这里用最小字段集判断引擎当前是否具备开局条件。
            try
            {
                output.AppendLine(string.Format(
                    "    引导状态：GameMain.isNull={0} DSPGame.Game={1} SkipPrologue={2} LoadFile=\"{3}\" LoadDemoIndex={4} IsMenuDemo={5} GameDesc={6}",
                    GameMain.isNull, DSPGame.Game != null, DSPGame.SkipPrologue, DSPGame.LoadFile,
                    DSPGame.LoadDemoIndex, DSPGame.IsMenuDemo, DSPGame.GameDesc != null));
            }
            catch (Exception ex)
            {
                output.AppendLine("    引导状态读取失败：" + ex.Message);
            }
            try
            {
                // DSPGame.instance / gamePrefab 都是私有的；GameLoader.FixedUpdate frame==1 用它们创建 GameMain。
                FieldInfo instField = typeof(DSPGame).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
                object inst = instField == null ? null : instField.GetValue(null);
                bool prefabNull = true;
                if (inst != null)
                {
                    FieldInfo prefabField = typeof(DSPGame).GetField("gamePrefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    object prefab = prefabField == null ? null : prefabField.GetValue(inst);
                    prefabNull = prefab == null;
                }
                output.AppendLine(string.Format("    DSPGame.instance={0} gamePrefab={1}",
                    inst != null, prefabNull ? "null" : "ok"));
            }
            catch (Exception ex)
            {
                output.AppendLine("    DSPGame.instance 反射读取失败：" + ex.Message);
            }
            if (GameMain.data == null || GameMain.data.galaxy == null)
            {
                output.AppendLine("    银河系未就绪（先在游戏里）。");
                return;
            }

            int planets = 0;
            int relics = 0;
            GalaxyData galaxy = GameMain.data.galaxy;
            StarData[] stars = galaxy.stars;
            if (stars == null)
            {
                output.AppendLine("    galaxy.stars 为空。");
                return;
            }
            for (int s = 0; s < stars.Length; s++)
            {
                StarData star = stars[s];
                if (star == null || star.planets == null)
                {
                    continue;
                }
                for (int p = 0; p < star.planets.Length; p++)
                {
                    PlanetData planet = star.planets[p];
                    if (planet == null || planet.factory == null || planet.factory.entityPool == null)
                    {
                        continue;
                    }
                    planets++;
                    PlanetFactory factory = planet.factory;
                    int n = Math.Min(factory.entityCursor, factory.entityPool.Length);
                    for (int k = 1; k < n; k++)
                    {
                        EntityData e = factory.entityPool[k];
                        if (e.id != k || !IsRelicProto(e.protoId))
                        {
                            continue;
                        }
                        relics++;
                        float lat;
                        float lon;
                        RelicDisplayLatLon(e.pos, out lat, out lon);
                        output.AppendLine(string.Format(
                            "    星球 {0}(id={1} theme={2} factoryLoaded={3}) 实体 entityId={4} proto={5} 模型={6} modelId={7} {8} 纬度={9:F2}° 经度={10:F2}°",
                            planet.displayName, planet.id, planet.theme, planet.factoryLoaded,
                            e.id, e.protoId, e.modelIndex, e.modelId,
                            e.modelId != 0 ? "→ 有模型（可见）" : "→ 无模型（不可见）", lat, lon));
                    }
                }
            }
            output.AppendLine(string.Format("  统计：已加载工厂星球 {0} 颗，遗迹实体 {1} 座。", planets, relics));
            if (relics == 0)
            {
                output.AppendLine("  提示：先 `loadplanet <id>` 让 105/106 的工厂加载，遗迹才会被注入/建模型。");
            }
        }

        /// <summary>
        /// DevConsole `relicgoto &lt;planetId&gt; [lat] [lon]`：把机甲送到遗迹旁（无 lat/lon 时自动找该星球遗迹实体）。
        /// </summary>
        internal static void RequestGoto(string[] parts, StringBuilder output)
        {
            if (output == null)
            {
                return;
            }
            output.AppendLine("  [遗迹传送]");
            if (GameMain.data == null || GameMain.data.galaxy == null || GameMain.mainPlayer == null)
            {
                output.AppendLine("    游戏未就绪。");
                return;
            }
            if (parts == null || parts.Length < 2)
            {
                output.AppendLine("    用法：relicgoto <planetId> [lat] [lon]");
                return;
            }
            int planetId;
            if (!int.TryParse(parts[1], out planetId))
            {
                output.AppendLine("    星球 id 不是整数：" + parts[1]);
                return;
            }
            PlanetData planet = GameMain.data.galaxy.PlanetById(planetId);
            if (planet == null)
            {
                output.AppendLine("    星球不存在：" + planetId);
                return;
            }

            _pendingPlanetId = planetId;
            _pendingStage = StageNone;
            _pendingLat = float.NaN;
            _pendingLon = float.NaN;
            if (parts.Length > 2)
            {
                float lat;
                if (float.TryParse(parts[2], out lat))
                {
                    _pendingLat = lat;
                }
            }
            if (parts.Length > 3)
            {
                float lon;
                if (float.TryParse(parts[3], out lon))
                {
                    _pendingLon = lon;
                }
            }

            output.AppendLine(string.Format("    目标：{0}(id={1}) loaded={2} factoryLoaded={3}",
                planet.displayName, planet.id, planet.loaded, planet.factoryLoaded));

            if (!planet.loaded)
            {
                _pendingStage = StageWaitLoaded;
                try
                {
                    planet.Load();
                }
                catch (Exception ex)
                {
                    output.AppendLine("    请求星球建模失败：" + ex.Message);
                    Reset();
                    return;
                }
                output.AppendLine("    已请求星球建模，建模完成后自动切过去并重载工厂（约 5–30 秒）。");
                return;
            }

            BeginArrive(planet, output);
        }

        /// <summary>PlanetData.NotifyLoaded Postfix（由 RelicPatches 转调）。</summary>
        internal static void OnPlanetLoaded(PlanetData planet)
        {
            if (planet == null || _pendingStage != StageWaitLoaded || planet.id != _pendingPlanetId)
            {
                return;
            }
            StringBuilder output = new StringBuilder();
            output.AppendLine("  [遗迹传送]");
            try
            {
                BeginArrive(planet, output);
            }
            catch (Exception ex)
            {
                output.AppendLine("    切星球失败：" + ex.Message);
                Reset();
            }
            AppendDevLog(output.ToString());
        }

        /// <summary>PlanetData.NotifyFactoryLoaded Postfix（由 RelicPatches 转调，在遗迹注入/自愈之后）。</summary>
        internal static void OnPlanetFactoryLoaded(PlanetData planet)
        {
            if (planet == null || _pendingStage != StageWaitFactory || planet.id != _pendingPlanetId)
            {
                return;
            }
            StringBuilder output = new StringBuilder();
            output.AppendLine("  [遗迹传送]");
            try
            {
                PlacePlayerAtRelic(planet, output);
            }
            catch (Exception ex)
            {
                output.AppendLine("    放置机甲失败：" + ex.Message);
            }
            Reset();
            AppendDevLog(output.ToString());
        }

        private static void BeginArrive(PlanetData planet, StringBuilder output)
        {
            // 切 local 星球：引擎会 Unload 旧星球的工厂（清空全局 GPUI 实例），所以下面必须重载目标星球工厂，
            // 让 stage 4 重新给所有实体（含遗迹）建模型 —— 这正是玩家真正飞过去时的路径。
            GameMain.data.ArrivePlanet(planet);
            output.AppendLine("    已切到 " + planet.displayName + "，重载工厂以重建显示端…");
            _pendingStage = StageWaitFactory;
            try
            {
                if (planet.factoryLoaded || planet.factoryLoading)
                {
                    planet.UnloadFactory();
                }
                planet.LoadFactory();
            }
            catch (Exception ex)
            {
                output.AppendLine("    LoadFactory 失败：" + ex.Message);
                Reset();
            }
        }

        private static void PlacePlayerAtRelic(PlanetData planet, StringBuilder output)
        {
            float height;
            Vector3 dir = PickTargetDir(planet, out height);
            if (dir.sqrMagnitude < 1e-6f)
            {
                output.AppendLine("    该星球没有遗迹实体，也没给经纬度：放弃传送（请先 loadplanet 触发注入）。");
                return;
            }
            float radius = planet.realRadius > 1f ? planet.realRadius : planet.radius;
            if (radius < 1f)
            {
                radius = 200f;
            }

            // 站在遗迹旁 7 米、上方 2.5 米，面朝遗迹：第三人称相机在机甲背后，正好把遗迹框进画面。
            float standAngle = 7f / radius;
            Vector3 standDir = TangentOffset(dir, standAngle);
            float standHeight = QueryHeight(planet, standDir);
            if (standHeight < 1f)
            {
                standHeight = height;
            }
            Vector3 relicPos = dir * height;
            Vector3 standPos = standDir * (standHeight + 2.5f);
            Vector3 forward = relicPos - standPos;
            if (forward.sqrMagnitude < 1e-4f)
            {
                forward = standDir;
            }
            Quaternion rot = Quaternion.LookRotation(forward.normalized, standDir);

            Player player = GameMain.mainPlayer;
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

            float lat;
            float lon;
            RelicDisplayLatLon(relicPos, out lat, out lon);
            output.AppendLine(string.Format(
                "    已传送到 {0}(id={1}) 遗迹旁：遗迹 纬度={2:F2}° 经度={3:F2}° |pos|={4:F1}，机甲站位 |pos|={5:F1}（相距约 7 米）。现在可以 `shot` 截图。",
                planet.displayName, planet.id, lat, lon, relicPos.magnitude, standPos.magnitude));
            Plugin.Log.LogInfo(string.Format(
                "[Relic] 传送完成：星球 {0}(id={1}) 遗迹 纬度={2:F2}° 经度={3:F2}°，机甲 |pos|={4:F1}。",
                planet.displayName, planet.id, lat, lon, standPos.magnitude));
        }

        /// <summary>目标点：优先用遗迹实体位置；其次用请求里的经纬度；都没有则失败。</summary>
        private static Vector3 PickTargetDir(PlanetData planet, out float height)
        {
            height = planet.realRadius > 1f ? planet.realRadius : planet.radius;
            PlanetFactory factory = planet.factory;
            if (factory != null && factory.entityPool != null)
            {
                int n = Math.Min(factory.entityCursor, factory.entityPool.Length);
                for (int i = 1; i < n; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id != i || !IsRelicProto(e.protoId))
                    {
                        continue;
                    }
                    height = e.pos.magnitude;
                    return e.pos.normalized;
                }
            }
            if (!float.IsNaN(_pendingLat))
            {
                float latRad = _pendingLat * Mathf.Deg2Rad;
                float lonRad = (float.IsNaN(_pendingLon) ? 0f : _pendingLon) * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(
                    Mathf.Cos(latRad) * Mathf.Sin(lonRad),
                    Mathf.Sin(latRad),
                    Mathf.Cos(latRad) * Mathf.Cos(lonRad));
                float h = QueryHeight(planet, dir);
                height = h > 1f ? h : height;
                return dir;
            }
            return Vector3.zero;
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

        /// <summary>在 dir 的切平面里挪一个角度（球面切线方向移动）。</summary>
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

        private static bool IsRelicProto(short protoId)
        {
            for (int i = 0; i < RuinRegistry.All.Count; i++)
            {
                if (RuinRegistry.All[i].ProtoId == protoId)
                {
                    return true;
                }
            }
            return false;
        }

        private static void RelicDisplayLatLon(Vector3 pos, out float lat, out float lon)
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

        private static void Reset()
        {
            _pendingPlanetId = 0;
            _pendingStage = StageNone;
            _pendingLat = float.NaN;
            _pendingLon = float.NaN;
        }

        /// <summary>把结果追加到 DevConsole 的输出文件（自己写文件，避免改 Core/DevConsole.cs）。</summary>
        private static void AppendDevLog(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            try
            {
                Plugin.Log.LogInfo(text.Replace("\r", "").Replace("\n", " | "));
            }
            catch
            {
            }
        }
    }
}
