using System;
using UnityEngine;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// 遗迹选点 + 实体注入。
    ///
    /// 时机硬约束（§19.3.1）：星球生成跑在后台线程，此时 PlanetFactory 不存在，
    /// 任何 AddEntityDataWithComponents 都会炸；唯一安全落点是「工厂首次加载完成」
    /// （Postfix PlanetData.NotifyFactoryLoaded）。本类只在那个时刻被调用。
    ///
    /// 选点抄自原版 GenBirthPoints（GameFull.cs:206677-206738）的思路：
    ///   · 以出生点方向为基准，在切平面里按黄金角螺旋扩散取候选方向；
    ///   · 用 PlanetGrid.SnapTo 吸附到建筑网格（原版 SnapTo 返回**单位方向向量**，不是位置）；
    ///   · 陆地判定用 QueryModifiedHeight(dir) 与 realRadius 同量纲直接比较（固体行星 scale=1）；
    ///   · 再查「不压实体 / 不压预建造 / 不压矿脉 / 离出生点有距离」，全部通过才落子。
    /// </summary>
    internal static class RelicPlacement
    {
        /// <summary>候选点尝试上限（螺旋扩散，越往后离出生点越远）。</summary>
        private const int MaxAttempts = 160;

        /// <summary>极点候选点数量（先极点本身，再极点附近螺旋，最大约 8.4°）。</summary>
        private const int PoleAttempts = 90;

        /// <summary>离已有实体的最小距离（米，实体中心距）。</summary>
        private const float MinEntityDist = 6f;

        /// <summary>离预建造的最小距离。</summary>
        private const float MinPrebuildDist = 6f;

        /// <summary>离矿脉中心的最小距离（避免压矿）。</summary>
        private const float MinVeinDist = 8f;

        /// <summary>离出生点的最小距离（避免堵住玩家的落地点）。</summary>
        private const float MinBirthDist = 30f;

        /// <summary>
        /// 往目标星球注入一座遗迹实体。返回注入数量（0 = 失败，<paramref name="reason"/> 说明原因）。
        /// 调用方负责「标志位 / 主题判定 / 前置降级」，这里只做几何与实体层的事。
        /// </summary>
        internal static int Inject(PlanetData planet, RuinTemplate t, out string reason)
        {
            reason = null;

            if (planet == null || planet.factory == null || planet.data == null)
            {
                reason = "工厂或地形数据未就绪";
                return 0;
            }
            if (t == null)
            {
                reason = "模板为空";
                return 0;
            }

            ItemProto proto = LDB.items.Select(t.ProtoId);
            if (proto == null)
            {
                reason = string.Format("物品 {0} 不存在（前置 MOD 未加载？）", t.ProtoId);
                return 0;
            }
            if (!proto.IsEntity)
            {
                reason = string.Format("物品 {0} 不是建筑（IsEntity=false），无法注入实体", t.ProtoId);
                return 0;
            }

            int modelIndex = t.ModelIndex > 0 ? t.ModelIndex : proto.ModelIndex;
            int wanted = Mathf.Max(1, t.Count);
            int injected = 0;

            for (int i = 0; i < wanted; i++)
            {
                int eid = TryPlaceOne(planet, t, proto, modelIndex, out reason);
                if (eid <= 0)
                {
                    break;
                }
                injected++;
                float lat = 0f;
                float lon = 0f;
                try
                {
                    Vector3 normalized = planet.factory.entityPool[eid].pos.normalized;
                    lat = Mathf.Asin(Mathf.Clamp(normalized.y, -1f, 1f)) * 57.29578f;
                    lon = Mathf.Atan2(normalized.x, normalized.z) * 57.29578f;
                }
                catch
                {
                }
                Plugin.Log.LogInfo(string.Format(
                    "[Relic] 已注入 {0}：entityId={1} 模型={2} 星球={3}(theme={4}) 位置纬度={5:F1}° 经度={6:F1}°（期望≈北极 +90°）",
                    t.Label, eid, modelIndex, planet.displayName, planet.theme, lat, lon));
            }

            return injected;
        }

        private static int TryPlaceOne(PlanetData planet, RuinTemplate t, ItemProto proto, int modelIndex, out string reason)
        {
            reason = null;

            // ---- 阶段 1：极点（v0.3.4 实机口径：遗迹落在北极点，肉眼可见、不挡出生地）----
            // 极点方向 = Vector3.up；切平面基用 up × forward（退化时换 up × right）。
            Vector3 poleDir = Vector3.up;
            Vector3 poleT1 = Vector3.Cross(poleDir, Vector3.forward);
            if (poleT1.sqrMagnitude < 1e-4f)
            {
                poleT1 = Vector3.Cross(poleDir, Vector3.right);
            }
            poleT1.Normalize();
            Vector3 poleT2 = Vector3.Cross(poleT1, poleDir).normalized;

            // ---- 阶段 2：出生点附近螺旋（极点放不下时的兜底，沿用原逻辑）----
            Vector3 baseDir;
            try
            {
                baseDir = planet.birthPoint.sqrMagnitude > 0.01f ? planet.birthPoint.normalized : Vector3.up;
            }
            catch
            {
                baseDir = Vector3.up;
            }

            // 切平面基（与 GenBirthPoints 同构）。
            Vector3 t1 = Vector3.Cross(baseDir, Vector3.up);
            if (t1.sqrMagnitude < 1e-4f)
            {
                t1 = Vector3.Cross(baseDir, Vector3.right);
            }
            t1.Normalize();
            Vector3 t2 = Vector3.Cross(t1, baseDir).normalized;

            // 0.8.3：若模板指定锚点建筑（如 2705），优先在它附近 8 m 环带选点。
            Vector3 anchorPos = Vector3.zero;
            bool hasAnchor = t.AnchorProtoId > 0 && TryFindAnchor(planet.factory, t.AnchorProtoId, out anchorPos);
            int anchorAttempts = hasAnchor ? 80 : 0;
            Vector3 anchorDir = hasAnchor ? anchorPos.normalized : Vector3.zero;
            Vector3 anchorT1 = Vector3.zero;
            Vector3 anchorT2 = Vector3.zero;
            if (hasAnchor)
            {
                anchorT1 = Vector3.Cross(anchorDir, Vector3.up);
                if (anchorT1.sqrMagnitude < 1e-4f)
                {
                    anchorT1 = Vector3.Cross(anchorDir, Vector3.right);
                }
                anchorT1.Normalize();
                anchorT2 = Vector3.Cross(anchorT1, anchorDir).normalized;
            }

            float bestHeight = 0f;
            int attempts = 0;
            int total = anchorAttempts + PoleAttempts + MaxAttempts;
            for (int a = 0; a < total; a++)
            {
                Vector3 center;
                Vector3 basis1;
                Vector3 basis2;
                float ring;
                if (a < anchorAttempts)
                {
                    // 锚点周围：8 m 起、每 8 个候选外扩 0.8 m；ring 是球心角（弧度）。
                    center = anchorDir;
                    basis1 = anchorT1;
                    basis2 = anchorT2;
                    ring = (8f + 0.8f * (a / 8)) / Mathf.Max(1f, planet.realRadius);
                }
                else if (a < anchorAttempts + PoleAttempts)
                {
                    int pa = a - anchorAttempts;
                    // 候选 0 = 极点本身；其后按 0.004 + 0.0016·i 弧度的半径螺旋扩散（最大约 8.4°）。
                    center = poleDir;
                    basis1 = poleT1;
                    basis2 = poleT2;
                    ring = (pa == 0) ? 0f : (0.004f + 0.0016f * pa);
                }
                else
                {
                    center = baseDir;
                    basis1 = t1;
                    basis2 = t2;
                    int k = a - anchorAttempts - PoleAttempts;
                    ring = 0.03f + 0.02f * (k / 10);
                }

                float ang = a * 2.3999631f; // 黄金角，保证螺旋均匀
                Vector3 dir = ring <= 0f
                    ? center
                    : (center + basis1 * (Mathf.Cos(ang) * ring) + basis2 * (Mathf.Sin(ang) * ring)).normalized;
                dir = SnapDir(planet, dir);

                float h;
                try
                {
                    h = planet.data.QueryModifiedHeight(dir);
                }
                catch (Exception ex)
                {
                    reason = "地形高度查询失败：" + ex.Message;
                    continue;
                }

                if (float.IsNaN(h) || h < 1f)
                {
                    continue;
                }

                // 陆地判定：原版 GenBirthPoints 用 realRadius + 0.2f 作为「基准球面以上就是陆地」。
                if (h < planet.realRadius + 0.2f)
                {
                    continue;
                }

                // 有水的星球再加一层水面安全边距（waterHeight 是相对半径的偏移）。
                if (planet.waterHeight > 0f && h < planet.realRadius + planet.waterHeight + 1f)
                {
                    continue;
                }

                bestHeight = h;
                attempts++;

                Vector3 pos = dir * (h + 0.3f);
                string clearReason;
                if (!IsClear(planet, pos, out clearReason))
                {
                    reason = clearReason;
                    continue;
                }

                EntityData entity = default(EntityData);
                entity.protoId = (short)t.ProtoId;
                entity.modelIndex = (short)modelIndex;
                entity.pos = pos;
                entity.rot = MakeRotation(dir);
                entity.tilt = 0f;
                entity.alt = pos.magnitude;
                entity.localized = true;

                // 非活跃星球此时还没有显示端（factoryModel/PowerSystemRenderer 未初始化），
                // CreateEntityLogicComponents 末尾的「if (desc.isPowerConsumer && planet.factoryLoaded)
                // plant.factoryModel.RefreshPowerConsumers()」会抛 NRE（实测栈：PowerSystemRenderer.RefreshPowerConsumers）。
                // 临时把 factoryLoaded 置 false 跳过这条纯显示刷新；逻辑端（powerSystem.AllocConsumer 等）不受影响，
                // 之后飞到该星球时显示端会重建。
                bool wasFactoryLoaded = planet.factoryLoaded;
                int eid;
                planet.factoryLoaded = false;
                try
                {
                    eid = planet.factory.AddEntityDataWithComponents(entity, 0);
                }
                finally
                {
                    planet.factoryLoaded = wasFactoryLoaded;
                }
                if (eid > 0)
                {
                    TryFillStorage(planet, eid, t);
                    // v0.3.5（用户第 2 轮反馈第 8 项）：注入发生在 stage 8「建模 + GPU buffer 同步」之后，
                    // 引擎的 stage 4 建模循环永远看不到这个新实体 —— 必须显式补建显示端，否则实体在、模型不渲染。
                    // 根因见 RelicDisplay.cs 头注释（GameFull.cs:551120-551208 / :209093）。
                    string displayDetail;
                    bool visible = RelicDisplay.EnsureVisible(planet, eid, out displayDetail);
                    if (visible)
                    {
                        Plugin.Log.LogInfo(string.Format(
                            "[Relic] 显示端补建成功：entityId={0} {1}", eid, displayDetail));
                    }
                    else
                    {
                        // 不阻断注入（实体/逻辑端已在，存档后可复用），但要留下明确告警供后续排查。
                        Plugin.Log.LogWarning(string.Format(
                            "[Relic] 显示端补建失败（实体已注入但模型可能不显示）：entityId={0} {1}", eid, displayDetail));
                    }
                    return eid;
                }

                // 极少数情况：模型 prefabDesc 缺失会让它提前 return（见 NOTES 反编译证据）。
                reason = "AddEntityDataWithComponents 返回 0（模型 prefabDesc 可能缺失）";
            }

            if (reason == null)
            {
                reason = attempts == 0
                    ? "没有找到合格的陆地网格点（主题星可能整颗是海/气巨）"
                    : "候选点全部被占用或高度不合格";
            }
            if (bestHeight > 0f)
            {
                reason += string.Format("（最佳候选高度 {0:F2}，realRadius={1:F2}）", bestHeight, planet.realRadius);
            }
            return 0;
        }

        /// <summary>按 protoId 找锚点实体位置（已建成/预建造都算）。</summary>
        private static bool TryFindAnchor(PlanetFactory factory, int protoId, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (factory == null || protoId <= 0)
            {
                return false;
            }
            try
            {
                if (factory.entityPool != null)
                {
                    int n = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
                    for (int i = 1; i < n; i++)
                    {
                        if (factory.entityPool[i].id != i || factory.entityPool[i].protoId != protoId)
                        {
                            continue;
                        }
                        pos = factory.entityPool[i].pos;
                        return true;
                    }
                }
                if (factory.prebuildPool != null)
                {
                    int n = Mathf.Min(factory.prebuildCursor, factory.prebuildPool.Length);
                    for (int i = 1; i < n; i++)
                    {
                        if (factory.prebuildPool[i].id != i || factory.prebuildPool[i].protoId != protoId)
                        {
                            continue;
                        }
                        pos = factory.prebuildPool[i].pos;
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 查找锚点建筑异常（退回极点）：" + ex.Message);
            }
            return false;
        }

        /// <summary>给仓库类遗迹写入初始物品（0.8.3：极寒冻土小仓库放 100 黎明之种）。</summary>
        private static void TryFillStorage(PlanetData planet, int eid, RuinTemplate t)
        {
            if (t == null || t.StorageItemId <= 0 || t.StorageItemCount <= 0)
            {
                return;
            }
            try
            {
                EntityData entity = planet.factory.entityPool[eid];
                StorageComponent storage = null;
                if (entity.storageId > 0)
                {
                    storage = planet.factory.factoryStorage.storagePool[entity.storageId];
                }
                if (storage == null && planet.factory.factoryStorage.storagePool != null)
                {
                    // 兜底：部分 prefab 的 EntityData.storageId 可能为 0，按 entityId 反查仓储组件。
                    StorageComponent[] pool = planet.factory.factoryStorage.storagePool;
                    for (int i = 1; i < planet.factory.factoryStorage.storageCursor && i < pool.Length; i++)
                    {
                        if (pool[i] != null && pool[i].entityId == eid)
                        {
                            storage = pool[i];
                            break;
                        }
                    }
                }
                if (storage == null)
                {
                    Plugin.Log.LogWarning(string.Format("[Relic] {0}：eid={1} 找不到 StorageComponent，仓储未填充。", t.Label, eid));
                    return;
                }
                int remainInc;
                int added = storage.AddItem(t.StorageItemId, t.StorageItemCount, 0, out remainInc);
                storage.NotifyStorageChange();
                Plugin.Log.LogInfo(string.Format(
                    "[Relic] {0}：eid={1} storageId={2} 已放入物品 {3} ×{4}（剩余未放入 {5}）",
                    t.Label, eid, entity.storageId, t.StorageItemId, added, t.StorageItemCount - added));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 填充仓库物品失败（遗迹本身保留）：" + ex.Message);
            }
        }

        /// <summary>
        /// 实体朝向：本地 +Y 对齐星球法线（与 Maths.SphericalRotation 同口径）。
        /// Quaternion.LookRotation(forward, up) 在 forward 与 up 共线时（dir≈世界 Z 轴）会得到无效旋转
        /// 并触发 Unity「Look rotation viewing vector is zero」——极点附近虽不会退化（dir≈up ⟂ forward），
        /// 但螺旋兜底点可能扫到 dir≈forward，这里统一兜底。
        /// </summary>
        private static Quaternion MakeRotation(Vector3 dir)
        {
            Vector3 up = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.up;
            Vector3 forward = Vector3.forward;
            if (Mathf.Abs(Vector3.Dot(forward, up)) > 0.9999f)
            {
                forward = Vector3.right;
            }
            return Quaternion.LookRotation(forward, up);
        }

        /// <summary>把方向吸附到建筑网格；SnapTo 可能对某些星球抛异常，失败就用原方向。</summary>
        private static Vector3 SnapDir(PlanetData planet, Vector3 dir)
        {
            try
            {
                // 注意：mainGrid 在 PlanetAuxData 上（GameFull.cs:205163 class PlanetAuxData → 205167 public PlanetGrid mainGrid），
                // PlanetData 只有 aux 字段（205875 public PlanetAuxData aux）。
                PlanetGrid grid = planet.aux == null ? null : planet.aux.mainGrid;
                if (grid != null)
                {
                    Vector3 snapped = grid.SnapTo(dir);
                    if (snapped.sqrMagnitude > 1e-6f)
                    {
                        return snapped.normalized;
                    }
                }
            }
            catch
            {
            }
            return dir;
        }

        /// <summary>注入前自查（§19.4.5 末段）：网格内、不压实体、不压预建造、离矿脉、离出生点。</summary>
        private static bool IsClear(PlanetData planet, Vector3 pos, out string reason)
        {
            reason = null;
            PlanetFactory factory = planet.factory;

            try
            {
                float minEntity2 = MinEntityDist * MinEntityDist;
                if (factory.entityPool != null)
                {
                    int n = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
                    for (int i = 1; i < n; i++)
                    {
                        EntityData e = factory.entityPool[i];
                        if (e.id == 0)
                        {
                            continue;
                        }
                        if ((e.pos - pos).sqrMagnitude < minEntity2)
                        {
                            reason = "压到已有实体 " + e.id;
                            return false;
                        }
                    }
                }

                float minPrebuild2 = MinPrebuildDist * MinPrebuildDist;
                if (factory.prebuildPool != null)
                {
                    int n = Mathf.Min(factory.prebuildCursor, factory.prebuildPool.Length);
                    for (int i = 1; i < n; i++)
                    {
                        PrebuildData p = factory.prebuildPool[i];
                        if (p.id == 0)
                        {
                            continue;
                        }
                        if ((p.pos - pos).sqrMagnitude < minPrebuild2)
                        {
                            reason = "压到预建造 " + p.id;
                            return false;
                        }
                    }
                }

                float minVein2 = MinVeinDist * MinVeinDist;
                if (factory.veinPool != null)
                {
                    int n = Mathf.Min(factory.veinCursor, factory.veinPool.Length);
                    for (int i = 1; i < n; i++)
                    {
                        VeinData v = factory.veinPool[i];
                        if (v.id == 0)
                        {
                            continue;
                        }
                        if ((v.pos - pos).sqrMagnitude < minVein2)
                        {
                            reason = "压到矿脉 " + v.id;
                            return false;
                        }
                    }
                }

                float minBirth2 = MinBirthDist * MinBirthDist;
                if ((planet.birthPoint - pos).sqrMagnitude < minBirth2)
                {
                    reason = "离出生点太近";
                    return false;
                }
            }
            catch (Exception ex)
            {
                // 自查失败不阻断注入（宁可刷出来也不要因为一次反射/空引用导致遗迹消失）。
                Plugin.Log.LogWarning("[Relic] 选点自查异常（继续注入）：" + ex.Message);
            }

            return true;
        }
    }
}
