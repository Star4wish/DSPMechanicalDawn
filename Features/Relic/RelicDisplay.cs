using System;
using UnityEngine;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// 遗迹「可见性」修复（v0.3.5，用户第 2 轮反馈第 8 项：实体存在但模型不可见）。
    ///
    /// ===== 根因（反编译证据：Features/Worldgen/_scratch/GameFull.cs）=====
    /// PlanetModelingManager.LoadingPlanetFactoryMain 分阶段加载工厂：
    ///   stage 4（:551120-551137）遍历 entityPool，对每个实体调用
    ///       factory.CreateEntityDisplayComponents(l)      → gpuiManager.AddModel(...) → entityPool[id].modelId
    ///     这一步负责「模型实例 / 小地图块 / 碰撞 / 音频」；
    ///   stage 8（:551191-551208）先 cargoTraffic.CreateRenderingBatches()、gpuiManager.SyncAllGPUBuffer()，
    ///     然后才 factory.LocalizeEntities() → planet.NotifyFactoryLoaded()。
    /// 而遗迹是在 NotifyFactoryLoaded 的 Harmony Postfix 里才写进 entityPool 的 ——
    /// 此时 stage 4 早已跑完、GPU instance buffer 也已同步过，所以：
    ///   · modelId 恒为 0（没有任何渲染实例）→ 模型永不显示；
    ///   · 与「纬度 90°/88.6°」「LookRotation 在极点退化」无关（极点旋转本身是合法的）。
    ///
    /// 注入时把 planet.factoryLoaded 临时置 false 只是绕开 CreateEntityLogicComponents 末尾
    /// `if (desc.isPowerConsumer &amp;&amp; planet.factoryLoaded) planet.factoryModel.RefreshPowerConsumers()`
    /// 在非活跃星球上的 NRE；而 AddEntityDataWithComponents（:209093）
    /// `if (planet.factoryLoaded || factingCompletedStage >= 4) CreateEntityDisplayComponents(num)`
    /// 正是因为这次临时置 false 被跳过 —— 两个现象同源。
    ///
    /// ===== 修复 =====
    /// 注入成功后显式补建显示端：
    ///   factory.CreateEntityDisplayComponents(eid)  +  GameMain.gpuiManager.SyncAllGPUBuffer()
    /// 另提供 RepairAll：旧档里「实体在、modelId=0」的遗迹在工厂加载时自愈（不新增实体、不动标志位）。
    /// 写入存档后，下次工厂加载会照常走 stage 4 自动建模，无需再修。
    /// </summary>
    internal static class RelicDisplay
    {
        /// <summary>
        /// 确保 entityId 的实体具备显示端。返回 true = modelId != 0（可见）。
        /// <paramref name="detail"/> 输出诊断串（写日志用）。
        /// </summary>
        internal static bool EnsureVisible(PlanetData planet, int eid, out string detail)
        {
            detail = null;
            if (planet == null)
            {
                detail = "planet 为空";
                return false;
            }
            PlanetFactory factory = planet.factory;
            if (factory == null || factory.entityPool == null || eid <= 0 || eid >= factory.entityPool.Length)
            {
                detail = "工厂未就绪或 entityId 越界";
                return false;
            }
            if (factory.entityPool[eid].id != eid)
            {
                detail = "entityPool 槽位已失效（id 不匹配）";
                return false;
            }

            int modelIndex = factory.entityPool[eid].modelIndex;
            if (modelIndex > 0 && factory.entityPool[eid].modelId != 0)
            {
                detail = "modelId=" + factory.entityPool[eid].modelId + "（已有显示端，无需补建）";
                return true;
            }

            // prefabDesc 缺失是另一种「永远不可见」：模型资产没加载/索引越界。
            // AddEntityDataWithComponents 在这种情况下会在 :209084 提前 return，逻辑端也不会建 —— 必须明确报出来。
            ModelProto modelProto = null;
            try
            {
                if (LDB.models != null && LDB.models.modelArray != null &&
                    modelIndex > 0 && modelIndex < LDB.models.modelArray.Length)
                {
                    modelProto = LDB.models.modelArray[modelIndex];
                }
            }
            catch (Exception ex)
            {
                detail = "取 ModelProto 失败：" + ex.Message;
                return false;
            }
            if (modelProto == null || modelProto.prefabDesc == null)
            {
                detail = string.Format("模型 {0} 缺失 prefabDesc（模型资产未加载或索引非法），无法建显示端", modelIndex);
                return false;
            }

            if (planet.factoryModel == null)
            {
                detail = "planet.factoryModel 未创建（显示端未初始化）";
                return false;
            }

            // 清掉可能残留的半建 id，保证 AddModel 拿到干净槽位。
            factory.entityPool[eid].modelId = 0;
            factory.entityPool[eid].mmblockId = 0;
            factory.entityPool[eid].colliderId = 0;
            factory.entityPool[eid].audioId = 0;

            string warning = null;
            try
            {
                factory.CreateEntityDisplayComponents(eid);
            }
            catch (Exception ex)
            {
                // 显示端内部顺序：AddModel → 小地图 → 碰撞 → 音频。
                // 即使后半段（如 PlanetAudio 未初始化）抛异常，modelId 通常已经拿到，不要因此放弃。
                warning = string.Format("CreateEntityDisplayComponents 异常（已忽略后半段）：{0}: {1}",
                    ex.GetType().Name, ex.Message);
            }

            // stage 8 的 SyncAllGPUBuffer 在我们注入之前就跑完了，
            // 新增的实例必须再同步一次 instance buffer，否则渲染端读到的还是旧 buffer。
            try
            {
                GPUInstancingManager gpui = GameMain.gpuiManager;
                if (gpui != null)
                {
                    gpui.SyncAllGPUBuffer();
                }
            }
            catch (Exception ex)
            {
                warning = (warning == null ? "" : warning + "；") + "SyncAllGPUBuffer 异常：" + ex.Message;
            }

            // 电力覆盖层（仅 isPowerConsumer 有意义；失败不影响可见性）。
            try
            {
                if (modelProto.prefabDesc.isPowerConsumer)
                {
                    planet.factoryModel.RefreshPowerConsumers();
                }
            }
            catch
            {
            }

            int newModelId = factory.entityPool[eid].modelId;
            if (newModelId == 0)
            {
                detail = string.Format("AddModel 返回 0（modelIndex={0}，渲染器缺失/lodCounts=0）{1}",
                    modelIndex, warning == null ? "" : "；" + warning);
                return false;
            }

            detail = string.Format("modelId={0}（补建成功）{1}", newModelId, warning == null ? "" : "；" + warning);
            return true;
        }

        /// <summary>
        /// 旧档自愈：把本星球上「遗迹实体已存在但 modelId=0」的实体补建显示端。
        /// 不新增实体、不改标志位、不移动位置。每次工厂加载结束后调用一次。
        /// </summary>
        internal static int RepairAll(PlanetData planet)
        {
            int repaired = 0;
            try
            {
                PlanetFactory factory = planet == null ? null : planet.factory;
                if (factory == null || factory.entityPool == null || RuinRegistry.All.Count == 0)
                {
                    return 0;
                }

                int n = Math.Min(factory.entityCursor, factory.entityPool.Length);
                for (int i = 1; i < n; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id != i)
                    {
                        continue;
                    }
                    if (!IsRelicProto(e.protoId))
                    {
                        continue;
                    }
                    if (e.modelId != 0)
                    {
                        continue; // 已正常渲染
                    }

                    string detail;
                    bool ok = EnsureVisible(planet, e.id, out detail);
                    float lat = 0f;
                    try
                    {
                        Vector3 dir = e.pos.normalized;
                        lat = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * 57.29578f;
                    }
                    catch
                    {
                    }
                    if (ok)
                    {
                        repaired++;
                        Plugin.Log.LogInfo(string.Format(
                            "[Relic] 旧档模型自愈：星球 {0}(theme={1}) 实体 entityId={2} proto={3} 纬度={4:F1}° → {5}",
                            planet.displayName, planet.theme, e.id, e.protoId, lat, detail));
                    }
                    else
                    {
                        Plugin.Log.LogWarning(string.Format(
                            "[Relic] 旧档模型自愈失败：星球 {0}(theme={1}) 实体 entityId={2} proto={3} 纬度={4:F1}° → {5}",
                            planet.displayName, planet.theme, e.id, e.protoId, lat, detail));
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 旧档模型自愈扫描异常（已隔离）：" + ex.Message);
            }
            return repaired;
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
    }
}
