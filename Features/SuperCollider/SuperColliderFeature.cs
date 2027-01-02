using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using DSPCore;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.SuperCollider
{
    /// <summary>
    /// 超导粒子对撞机 Mk.II（2717）特性入口（FeatureRegistry 反射调用 Install / OnLoadingFinished）。
    ///
    /// 做法（最小侵入）：
    /// 1. Mk.I（原版 2310 / 模型 69）：只写 workEnergyPerTick=36MW / idleEnergyPerTick=1.5MW，
    ///    不改它的 recipeType / isAssembler / speed（它本来就是原生 Particle 对撞机）。
    /// 2. Mk.II（2717 / 模型 711）：assemblerRecipeType=27、isAssembler=true、assemblerSpeed=3×、
    ///    workEnergyPerTick=108MW / idleEnergyPerTick=3MW，并克隆 lodMaterials 染成深紫-青超导色。
    ///    → PlanetFactory 建机器时会创建 AssemblerComponent（PrefabDesc.isAssembler 的唯一判据 = assemblerRecipeType != None）。
    ///    → SetRecipe 后置把 recipeType 27 改写成 Particle(5) 以获得原版对撞机输出上限（productCounts*19）。
    /// 3. 可配置「缩放对撞机」（Features/ShrinkParticleCollider，默认开）：把 Mk.I/Mk.II 的 3D 模型统一 0.65×。
    ///
    /// 安全护栏：
    /// - 2717 的 PrefabDesc 若与 2310 共享同一引用则跳过（避免改写原版对撞机）。
    /// - 缩放模型时每个模型索引只缩一次（ScaledModels），且克隆 Mesh 时用 Dictionary&lt;Mesh,Mesh&gt; 去重、
    ///     绝不原地改任何仍被其它模型引用的 Mesh；ColliderData/Pose 结构体先拷贝数组再改。
    /// - 材质着色始终 Object.Instantiate 克隆，绝不碰模型 69 的原材质。
    /// </summary>
    internal static class SuperColliderFeature
    {
        private const string Tag = "[SuperCollider]";

        private static ConfigEntry<bool> _shrinkEnabled;
        private static readonly HashSet<int> ScaledModels = new HashSet<int>();
        private static IDisposable _recipeTypeMatcher;
        private static bool _lodMaterialsTinted;

        private static readonly Color SuperColliderBodyColor = new Color(0.55f, 0.42f, 0.95f, 1f);
        private static readonly Color SuperColliderTintColor = new Color(0.42f, 0.62f, 0.95f, 0.45f);

        internal static void Install(Harmony harmony)
        {
            try
            {
                if (Plugin.Instance != null && Plugin.Instance.Config != null)
                {
                    _shrinkEnabled = Plugin.Instance.Config.Bind<bool>(
                        "Features", "ShrinkParticleCollider", true,
                        "把超导粒子对撞机 Mk.I/Mk.II（2310/2717）的 3D 模型统一缩放 0.65×（缩小占地视觉）。关闭则保持原尺寸。");
                }
                else
                {
                    _shrinkEnabled = null; // 配置不可用时按默认开启处理（OnLoadingFinished 里 null 视为 true）。
                    Plugin.Log.LogWarning(Tag + " Plugin.Instance.Config 不可用，ShrinkParticleCollider 回退为默认开启。");
                }

                if (_recipeTypeMatcher != null)
                {
                    _recipeTypeMatcher.Dispose();
                    _recipeTypeMatcher = null;
                }
                _recipeTypeMatcher = Plugin.Mod.RegisterRecipeTypeMatcher(
                    (ERecipeType)SuperColliderConsts.CustomRecipeType,
                    rt => (byte)rt == SuperColliderConsts.CustomRecipeType
                        || (byte)rt == SuperColliderConsts.ParticleRecipeType);

                Plugin.Log.LogInfo(string.Format(
                    "{0} 已挂载：Mk.II 2717 接受 Type={1} 专属配方 + 原版 Particle({2}) 配方；缩放={3}。",
                    Tag, SuperColliderConsts.CustomRecipeType, SuperColliderConsts.ParticleRecipeType,
                    _shrinkEnabled == null || _shrinkEnabled.Value ? "开" : "关"));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " Install 失败（已隔离）：" + e);
            }
        }

        internal static void OnLoadingFinished()
        {
            try
            {
                ItemProto mk1Item = LDB.items != null ? LDB.items.Select(SuperColliderConsts.VanillaColliderItemId) : null;
                ItemProto mk2Item = LDB.items != null ? LDB.items.Select(SuperColliderConsts.ItemId) : null;
                ModelProto mk1Model = LDB.models != null ? LDB.models.Select(SuperColliderConsts.VanillaColliderModelId) : null;
                ModelProto mk2Model = LDB.models != null ? LDB.models.Select(SuperColliderConsts.ModelId) : null;

                PrefabDesc mk1ItemDesc = mk1Item != null ? mk1Item.prefabDesc : null;
                PrefabDesc mk1ModelDesc = mk1Model != null ? mk1Model.prefabDesc : null;
                PrefabDesc mk1Indexed = GetIndexedDesc(SuperColliderConsts.VanillaColliderModelId);

                PrefabDesc mk2ItemDesc = mk2Item != null ? mk2Item.prefabDesc : null;
                PrefabDesc mk2ModelDesc = mk2Model != null ? mk2Model.prefabDesc : null;
                PrefabDesc mk2Indexed = GetIndexedDesc(SuperColliderConsts.ModelId);

                // Mk.I（2310）：只写能耗，不改 recipeType/isAssembler/speed。
                foreach (PrefabDesc d in DistinctPrefabs(mk1ItemDesc, mk1ModelDesc, mk1Indexed))
                {
                    d.workEnergyPerTick = SuperColliderConsts.Mk1WorkEnergyPerTick;
                    d.idleEnergyPerTick = SuperColliderConsts.Mk1IdleEnergyPerTick;
                }

                // Mk.II（2717）：装配器化 + 能耗 + 材质着色。共享护栏：不改写原版对撞机。
                if (IsSharedWithVanilla(mk2ItemDesc, mk1ItemDesc, mk1ModelDesc, mk1Indexed))
                {
                    Plugin.Log.LogWarning(Tag + " 2717 的 PrefabDesc 与 2310 共享同一引用，跳过 Mk.II 配置（避免改写原版对撞机）。");
                }
                else
                {
                    foreach (PrefabDesc d in DistinctPrefabs(mk2ItemDesc, mk2ModelDesc, mk2Indexed))
                    {
                        d.assemblerRecipeType = (ERecipeType)SuperColliderConsts.CustomRecipeType;
                        d.isAssembler = true;
                        d.assemblerSpeed = SuperColliderConsts.Mk2Speed;
                        d.workEnergyPerTick = SuperColliderConsts.Mk2WorkEnergyPerTick;
                        d.idleEnergyPerTick = SuperColliderConsts.Mk2IdleEnergyPerTick;
                    }
                    TintLodMaterialsOnce(mk2ItemDesc);
                }

                bool shrink = _shrinkEnabled == null || _shrinkEnabled.Value;
                if (shrink)
                {
                    ScaleModelOnce(SuperColliderConsts.VanillaColliderModelId, mk1ItemDesc, mk1ModelDesc, mk1Indexed, SuperColliderConsts.ShrinkScale);
                    ScaleModelOnce(SuperColliderConsts.ModelId, mk2ItemDesc, mk2ModelDesc, mk2Indexed, SuperColliderConsts.ShrinkScale);
                }

                Plugin.Log.LogInfo(string.Format(
                    "{0} 配置完成：Mk.I 2310（模型69）能耗 {1}J/tick（{2:0.#} MW）/{3}J/tick；" +
                    "Mk.II 2717（模型711）Type={4} 速度{5}× 能耗{6}J/tick（{7:0.#} MW）；缩放={8}。",
                    Tag, SuperColliderConsts.Mk1WorkEnergyPerTick, SuperColliderConsts.Mk1WorkEnergyPerTick * 60.0 / 1e6,
                    SuperColliderConsts.Mk1IdleEnergyPerTick, SuperColliderConsts.CustomRecipeType,
                    SuperColliderConsts.Mk2Speed / 10000.0, SuperColliderConsts.Mk2WorkEnergyPerTick,
                    SuperColliderConsts.Mk2WorkEnergyPerTick * 60.0 / 1e6, shrink ? "开" : "关"));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " OnLoadingFinished 失败（已隔离）：" + e);
            }
        }

        /// <summary>
        /// 把一个模型索引对应的 PrefabDesc 引用集合统一缩放一次。
        /// - <see cref="ScaledModels"/> 保证每个 modelIndex 最多缩一次；
        /// - 对传入的 3 个 PrefabDesc 引用做引用去重，两个引用指向同一对象也只处理一次；
        /// - 克隆 Mesh 用 <see cref="Dictionary{Mesh, Mesh}"/> 去重，保留共享关系、绝不原地改仍被别的模型引用的 Mesh。
        /// </summary>
        private static void ScaleModelOnce(int modelIndex, PrefabDesc itemDesc, PrefabDesc modelDesc, PrefabDesc indexedDesc, float scale)
        {
            if (!ScaledModels.Add(modelIndex))
            {
                return;
            }
            try
            {
                List<PrefabDesc> descs = DistinctPrefabs(itemDesc, modelDesc, indexedDesc);
                Dictionary<Mesh, Mesh> meshMap = new Dictionary<Mesh, Mesh>();
                Dictionary<VertaBuffer, VertaBuffer> vertaMap = new Dictionary<VertaBuffer, VertaBuffer>();
                for (int i = 0; i < descs.Count; i++)
                {
                    ScaleMeshes(descs[i], scale, meshMap);
                    ScaleVertas(descs[i], scale, vertaMap);
                    ScaleColliders(descs[i], scale);
                    ScalePoses(descs[i], scale); // 必须在 ScaleColliders 之后，以缩放后的 buildCollider 为基准收敛分拣器挂点
                    ScaleScalars(descs[i], scale);
                }
                string sampleInfo = "";
                if (descs.Count > 0)
                {
                    PrefabDesc d0 = descs[0];
                    string s0 = d0.slotPoses != null && d0.slotPoses.Length > 0 ? d0.slotPoses[0].position.ToString("F2") : "none";
                    string s1 = d0.slotPoses != null && d0.slotPoses.Length > 1 ? d0.slotPoses[1].position.ToString("F2") : "none";
                    sampleInfo = string.Format(" buildCollider.ext={0} slot0={1} slot1={2}", d0.buildCollider.ext.ToString("F2"), s0, s1);
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 模型 {1} 已缩放 {2:0.##}×（PrefabDesc 去重 {3} 份；Mesh 克隆 {4} 份；VertaBuffer 克隆 {5} 份；{6}）。",
                    Tag, modelIndex, scale, descs.Count, meshMap.Count, vertaMap.Count, sampleInfo.Trim()));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 缩放模型 " + modelIndex + " 失败（已隔离）：" + e);
            }
        }

        private static void ScaleVertas(PrefabDesc d, float scale, Dictionary<VertaBuffer, VertaBuffer> vertaMap)
        {
            if (d.lodVertas != null)
            {
                VertaBuffer[] arr = (VertaBuffer[])d.lodVertas.Clone();
                for (int i = 0; i < arr.Length; i++)
                {
                    arr[i] = CloneScaledVerta(arr[i], scale, vertaMap);
                }
                d.lodVertas = arr;
            }
            if (d.starmapVerta != null)
            {
                d.starmapVerta = CloneScaledVerta(d.starmapVerta, scale, vertaMap);
            }
        }

        private static VertaBuffer CloneScaledVerta(VertaBuffer src, float scale, Dictionary<VertaBuffer, VertaBuffer> map)
        {
            if (src == null || src.dataLength <= 0 || src.vertexSize < 3 || src.vertexCount <= 0 || src.frameCount <= 0)
            {
                return src;
            }
            VertaBuffer existing;
            if (map.TryGetValue(src, out existing))
            {
                return existing;
            }

            float[] buf = null;
            if (src.data != null && src.data.Length == src.dataLength)
            {
                buf = (float[])src.data.Clone();
            }
            else if (src.cbuffer != null && src.cbuffer.count >= src.dataLength)
            {
                buf = new float[src.dataLength];
                src.cbuffer.GetData(buf, 0, 0, src.dataLength);
            }
            if (buf == null)
            {
                Plugin.Log.LogWarning(Tag + " VertaBuffer 无可读 CPU/GPU 数据，跳过缩放。");
                return src;
            }

            int stride = src.vertexSize; // V=3, VN=6, VNT=9, VNTC=10（仅前 3 个分量是顶点位置）
            for (int i = 0; i + 2 < buf.Length; i += stride)
            {
                buf[i] *= scale;
                buf[i + 1] *= scale;
                buf[i + 2] *= scale;
            }

            VertaBuffer clone = new VertaBuffer();
            clone.Expand(src.vertexType, src.vertexCount, src.frameCount);
            Array.Copy(buf, clone.data, buf.Length);
            clone.SetBufferData();
            map[src] = clone;
            return clone;
        }

        private static void ScaleMeshes(PrefabDesc d, float scale, Dictionary<Mesh, Mesh> meshMap)
        {
            d.mesh = CloneScaledMesh(d.mesh, scale, meshMap);
            if (d.meshes != null)
            {
                Mesh[] arr = (Mesh[])d.meshes.Clone();
                for (int i = 0; i < arr.Length; i++)
                {
                    arr[i] = CloneScaledMesh(arr[i], scale, meshMap);
                }
                d.meshes = arr;
            }
            if (d.lodMeshes != null)
            {
                Mesh[] arr = (Mesh[])d.lodMeshes.Clone();
                for (int i = 0; i < arr.Length; i++)
                {
                    arr[i] = CloneScaledMesh(arr[i], scale, meshMap);
                }
                d.lodMeshes = arr;
            }
            d.physCollider = CloneScaledMesh(d.physCollider, scale, meshMap);
            d.meshCollider = CloneScaledMesh(d.meshCollider, scale, meshMap);
            d.starmapMesh = CloneScaledMesh(d.starmapMesh, scale, meshMap);
        }

        private static Mesh CloneScaledMesh(Mesh src, float scale, Dictionary<Mesh, Mesh> map)
        {
            if (src == null)
            {
                return null;
            }
            Mesh existing;
            if (map.TryGetValue(src, out existing))
            {
                return existing;
            }
            Mesh clone = UnityEngine.Object.Instantiate(src);
            Vector3[] verts = clone.vertices;
            for (int i = 0; i < verts.Length; i++)
            {
                verts[i] *= scale;
            }
            clone.vertices = verts;
            clone.RecalculateBounds();
            map[src] = clone;
            return clone;
        }

        private static void ScaleColliders(PrefabDesc d, float scale)
        {
            if (d.colliders != null)
            {
                ColliderData[] arr = (ColliderData[])d.colliders.Clone();
                for (int i = 0; i < arr.Length; i++)
                {
                    arr[i].pos *= scale;
                    arr[i].ext *= scale;
                    arr[i].radius *= scale;
                }
                d.colliders = arr;
            }
            ColliderData bc = d.buildCollider;
            bc.pos *= scale;
            bc.ext *= scale;
            bc.radius *= scale;
            d.buildCollider = bc;
            if (d.buildColliders != null)
            {
                ColliderData[] arr = (ColliderData[])d.buildColliders.Clone();
                for (int i = 0; i < arr.Length; i++)
                {
                    arr[i].pos *= scale;
                    arr[i].ext *= scale;
                    arr[i].radius *= scale;
                }
                d.buildColliders = arr;
            }
        }

        private static void ScalePoses(PrefabDesc d, float scale)
        {
            // 保证分拣器插槽距离缩放后的 buildCollider 外边界内缩 >= 0.90 m，
            // 使外侧合法传送带与插槽间距 >= 0.90+0.40 = 1.30 m > BuildTool_Inserter 的 0.88 格距阈值（避免「距离太近」）。
            const float MinSlotInsetFromColliderEdge = 0.90f;
            float cx = d.buildCollider.pos.x;
            float cz = d.buildCollider.pos.z;
            float ex = d.buildCollider.ext.x;
            float ez = d.buildCollider.ext.z;

            if (d.slotPoses != null)
            {
                Pose[] arr = (Pose[])d.slotPoses.Clone();
                for (int i = 0; i < arr.Length; i++)
                {
                    Pose p = arr[i];
                    // 保留原始 Y 高度以对齐地面/传送带接口
                    p.position.x *= scale;
                    p.position.z *= scale;

                    Vector3 fwd = p.rotation * Vector3.forward;
                    fwd.y = 0f;
                    if (fwd.sqrMagnitude > 1e-4f)
                    {
                        fwd.Normalize();
                        float faceDist = Mathf.Abs(fwd.x) * ex + Mathf.Abs(fwd.z) * ez;
                        float curProj = (p.position.x - cx) * fwd.x + (p.position.z - cz) * fwd.z;
                        float maxProj = Mathf.Max(0.25f, faceDist - MinSlotInsetFromColliderEdge);
                        if (curProj > maxProj)
                        {
                            float pull = curProj - maxProj;
                            p.position.x -= fwd.x * pull;
                            p.position.z -= fwd.z * pull;
                        }
                    }
                    arr[i] = p;
                }
                d.slotPoses = arr;
            }
            if (d.portPoses != null && d.portPoses.Length > 0)
            {
                Pose[] arr = (Pose[])d.portPoses.Clone();
                for (int i = 0; i < arr.Length; i++)
                {
                    Pose p = arr[i];
                    p.position.x *= scale;
                    p.position.z *= scale;
                    arr[i] = p;
                }
                d.portPoses = arr;
            }
        }

        private static void ScaleScalars(PrefabDesc d, float scale)
        {
            d.roughRadius *= scale;
            d.roughWidth *= scale;
            d.roughHeight *= scale;
            d.dragBuildDist *= scale;
            d.blueprintBoxSize *= scale;
            d.restoreTerrainCheckRadius *= scale;
            d.powerPoint *= scale;
            d.barHeight *= scale;
            d.barWidth *= scale;
            d.buildingGizmoCenter *= scale;
            d.buildingGizmoExt *= scale;
            d.selectCenter *= scale;
            d.selectSize *= scale;
            if (d.landPoints != null && d.landPoints.Length > 0)
            {
                Vector3[] lp = (Vector3[])d.landPoints.Clone();
                for (int i = 0; i < lp.Length; i++) lp[i] *= scale;
                d.landPoints = lp;
            }
            if (d.waterPoints != null && d.waterPoints.Length > 0)
            {
                Vector3[] wp = (Vector3[])d.waterPoints.Clone();
                for (int i = 0; i < wp.Length; i++) wp[i] *= scale;
                d.waterPoints = wp;
            }
        }

        /// <summary>克隆 2717 的 lodMaterials 并染成深紫-青超导色（只做一次；始终克隆、绝不动模型 69 的原材质）。</summary>
        private static void TintLodMaterialsOnce(PrefabDesc desc)
        {
            if (_lodMaterialsTinted)
            {
                return;
            }
            if (desc == null || desc.lodMaterials == null || desc.lodMaterials.Length == 0)
            {
                Plugin.Log.LogWarning(Tag + " 2717 无 lodMaterials，跳过材质着色。");
                return;
            }
            _lodMaterialsTinted = true;
            try
            {
                Material[][] src = desc.lodMaterials;
                Material[][] cloned = new Material[src.Length][];
                for (int i = 0; i < src.Length; i++)
                {
                    if (src[i] == null)
                    {
                        continue;
                    }
                    cloned[i] = new Material[src[i].Length];
                    for (int j = 0; j < src[i].Length; j++)
                    {
                        Material m = src[i][j];
                        if (m == null)
                        {
                            continue;
                        }
                        Material c = UnityEngine.Object.Instantiate(m); // 克隆，绝不改模型 69 的原材质
                        c.name = "MD_SuperCollider_lod" + i + "_" + j;
                        if (c.HasProperty("_Color"))
                        {
                            c.SetColor("_Color", SuperColliderBodyColor);
                        }
                        if (c.HasProperty("_TintColor"))
                        {
                            c.SetColor("_TintColor", SuperColliderTintColor);
                        }
                        cloned[i][j] = c;
                    }
                }
                desc.lodMaterials = cloned;
                Plugin.Log.LogInfo(Tag + " 2717 lodMaterials 已克隆并着色（深紫-青超导色；未触碰模型 69 的原材质）。");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(Tag + " 克隆/着色 lodMaterials 失败（已隔离）：" + e);
            }
        }

        private static PrefabDesc GetIndexedDesc(int modelIndex)
        {
            try
            {
                if (PlanetFactory.PrefabDescByModelIndex != null
                    && modelIndex > 0 && modelIndex < PlanetFactory.PrefabDescByModelIndex.Length)
                {
                    return PlanetFactory.PrefabDescByModelIndex[modelIndex];
                }
            }
            catch
            {
                // 护栏本身失败按 null 处理。
            }
            return null;
        }

        private static List<PrefabDesc> DistinctPrefabs(params PrefabDesc[] descs)
        {
            HashSet<PrefabDesc> seen = new HashSet<PrefabDesc>();
            List<PrefabDesc> list = new List<PrefabDesc>();
            for (int i = 0; i < descs.Length; i++)
            {
                PrefabDesc d = descs[i];
                if (d != null && seen.Add(d))
                {
                    list.Add(d);
                }
            }
            return list;
        }

        private static bool IsSharedWithVanilla(PrefabDesc mk2, PrefabDesc mk1Item, PrefabDesc mk1Model, PrefabDesc mk1Indexed)
        {
            if (mk2 == null)
            {
                return false;
            }
            if (mk1Item != null && ReferenceEquals(mk2, mk1Item))
            {
                return true;
            }
            if (mk1Model != null && ReferenceEquals(mk2, mk1Model))
            {
                return true;
            }
            if (mk1Indexed != null && ReferenceEquals(mk2, mk1Indexed))
            {
                return true;
            }
            return false;
        }
    }
}
