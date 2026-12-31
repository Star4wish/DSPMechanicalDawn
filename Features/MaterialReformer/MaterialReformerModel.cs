using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 2705 物质重组炉（模型 704，克隆源 65 = 2303 制造台 Mk.I）自定义 3D 模型加载器：
    ///   - 从 Resources/models/material_reformer.obj 读取五子网格：chassis_silver / frame_navy / gold_trim / core_cyan / chamber_dark；
    ///   - 复用原版无 Verta 动画的 PBR Standard 材质模板，生成银白钛甲、深蓝结构框、金铜能量核、青色等离子环与暗色内腔五套独立材质；
    ///   - 仅写入 2705 独立深克隆的 PrefabDesc；由 MaterialReformerFeature 的 IsSharedWithSourcePrefab 护栏保证源模型 65 与原版 2303 不被改动。
    /// </summary>
    internal static class MaterialReformerModel
    {
        private const string Tag = "[物质重组炉/模型]";
        private const string RelativeObjPath = "Resources/models/material_reformer.obj";
        private static readonly string[] SubmeshOrder = new[]
        {
            "chassis_silver", "frame_navy", "gold_trim", "core_cyan", "chamber_dark"
        };

        internal const int ModelId = 704;
        internal const int SrcModelId = 65;

        private static bool _loaded;
        private static bool _failed;
        private static Mesh _cachedMesh;
        private static Material[] _cachedMaterials;

        internal static bool ApplyToPrefabDesc(PrefabDesc desc)
        {
            if (desc == null || _failed)
            {
                return false;
            }
            if (!_loaded)
            {
                if (!TryLoadAssets())
                {
                    _failed = true;
                    return false;
                }
                _loaded = true;
            }
            if (_cachedMesh == null || _cachedMaterials == null || _cachedMaterials.Length == 0)
            {
                return false;
            }
            if (ReferenceEquals(desc.mesh, _cachedMesh)
                && desc.lodCount == 1
                && desc.lodMeshes != null && desc.lodMeshes.Length > 0
                && ReferenceEquals(desc.lodMeshes[0], _cachedMesh))
            {
                return false; // 幂等
            }

            int subCount = _cachedMaterials.Length;
            desc.mesh = _cachedMesh;
            desc.meshes = new Mesh[] { _cachedMesh };
            desc.materials = (Material[])_cachedMaterials.Clone();
            desc.lodCount = 1;
            desc.lodMeshes = new Mesh[] { _cachedMesh };
            // 反编译确认 ObjectRenderer.Render 无条件索引 lodDistances[0..3]（即使 lodCount == 1），
            // 长度不足会抛 IndexOutOfRangeException，所以必须给满 4 个距离。
            desc.lodDistances = new float[] { 300f, 300f, 300f, 300f };
            desc.lodMaterials = new Material[][] { (Material[])_cachedMaterials.Clone() };
            desc.lodBlueprintMaterials = new Material[][] { new Material[subCount] };
            desc.lodSubmeshIgnores = new bool[][] { new bool[subCount] };
            desc.lodVertas = new VertaBuffer[] { null };

            Plugin.Log.LogInfo(string.Format(
                "{0} 已将物质重组炉自定义 3D 模型应用到 2705（verts={1}, submeshes={2}, bounds={3}）。",
                Tag, _cachedMesh.vertexCount, _cachedMesh.subMeshCount, _cachedMesh.bounds.size));
            return true;
        }

        private static bool TryLoadAssets()
        {
            try
            {
                string root = Plugin.ResourcesRoot;
                if (string.IsNullOrEmpty(root))
                {
                    Plugin.Log.LogWarning(Tag + " ResourcesRoot 为空，保持原版克隆模型。");
                    return false;
                }
                string objPath = Path.Combine(root, RelativeObjPath);
                if (!File.Exists(objPath))
                {
                    Plugin.Log.LogWarning(Tag + " 未找到模型文件：" + objPath + "，保持原版克隆模型。");
                    return false;
                }

                Mesh mesh = ParseObjToUnityMesh(objPath);
                if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0)
                {
                    Plugin.Log.LogWarning(Tag + " OBJ 解析结果为空，保持原版克隆模型。");
                    return false;
                }

                Material[] mats = BuildMaterials(mesh.subMeshCount);
                if (mats == null)
                {
                    Plugin.Log.LogWarning(Tag + " 未找到可用的原版静态 PBR Standard 材质模板，保持原版克隆模型。");
                    return false;
                }

                _cachedMesh = mesh;
                _cachedMaterials = mats;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 加载自定义模型失败（已回退原版克隆模型）：" + ex);
                return false;
            }
        }

        private static Material[] BuildMaterials(int submeshCount)
        {
            Material template = FindStaticPbrTemplate();
            if (template == null)
            {
                return null;
            }

            Texture2D silverTex = CreatePanelTexture(64, new Color32(210, 218, 228, 255), new Color32(148, 160, 176, 255));
            Texture2D silverMs = CreateSolidTexture(4, new Color32(180, 0, 0, 165));
            Texture2D navyTex = CreateSolidTexture(4, new Color32(36, 54, 82, 255));
            Texture2D navyMs = CreateSolidTexture(4, new Color32(195, 0, 0, 150));
            Texture2D goldTex = CreateSolidTexture(4, new Color32(232, 182, 76, 255));
            Texture2D goldMs = CreateSolidTexture(4, new Color32(235, 0, 0, 205));
            Texture2D cyanTex = CreateSolidTexture(4, new Color32(72, 228, 255, 255));
            Texture2D cyanMs = CreateSolidTexture(4, new Color32(180, 0, 0, 230));
            Texture2D darkTex = CreateSolidTexture(4, new Color32(14, 24, 38, 255));
            Texture2D darkMs = CreateSolidTexture(4, new Color32(60, 0, 0, 120));
            Texture2D whiteEm = CreateSolidTexture(4, new Color32(255, 255, 255, 255));
            Texture2D blackEm = CreateSolidTexture(4, new Color32(0, 0, 0, 255));

            Material matSilver = new Material(template);
            matSilver.name = "MR_SilverArmor";
            SetMat(matSilver, "_MainTex", silverTex);
            SetMat(matSilver, "_MS_Tex", silverMs);
            SetMat(matSilver, "_EmissionTex", blackEm);
            if (matSilver.HasProperty("_Color")) matSilver.SetColor("_Color", Color.white);
            if (matSilver.HasProperty("_EmissionColor")) matSilver.SetColor("_EmissionColor", Color.black);
            matSilver.DisableKeyword("ENABLE_VERTA");

            Material matNavy = new Material(template);
            matNavy.name = "MR_NavyFrame";
            SetMat(matNavy, "_MainTex", navyTex);
            SetMat(matNavy, "_MS_Tex", navyMs);
            SetMat(matNavy, "_EmissionTex", blackEm);
            if (matNavy.HasProperty("_Color")) matNavy.SetColor("_Color", Color.white);
            if (matNavy.HasProperty("_EmissionColor")) matNavy.SetColor("_EmissionColor", Color.black);
            matNavy.DisableKeyword("ENABLE_VERTA");

            Material matGold = new Material(template);
            matGold.name = "MR_GoldTrim";
            SetMat(matGold, "_MainTex", goldTex);
            SetMat(matGold, "_MS_Tex", goldMs);
            SetMat(matGold, "_EmissionTex", whiteEm);
            if (matGold.HasProperty("_Color")) matGold.SetColor("_Color", Color.white);
            if (matGold.HasProperty("_EmissionColor")) matGold.SetColor("_EmissionColor", new Color(0.24f, 0.15f, 0.03f, 1f));
            matGold.DisableKeyword("ENABLE_VERTA");

            Material matCyan = new Material(template);
            matCyan.name = "MR_CyanCore";
            SetMat(matCyan, "_MainTex", cyanTex);
            SetMat(matCyan, "_MS_Tex", cyanMs);
            SetMat(matCyan, "_EmissionTex", whiteEm);
            if (matCyan.HasProperty("_Color")) matCyan.SetColor("_Color", Color.white);
            if (matCyan.HasProperty("_EmissionColor")) matCyan.SetColor("_EmissionColor", new Color(0.45f, 1.65f, 2.25f, 1f));
            matCyan.DisableKeyword("ENABLE_VERTA");

            Material matDark = new Material(template);
            matDark.name = "MR_ChamberDark";
            SetMat(matDark, "_MainTex", darkTex);
            SetMat(matDark, "_MS_Tex", darkMs);
            SetMat(matDark, "_EmissionTex", whiteEm);
            if (matDark.HasProperty("_Color")) matDark.SetColor("_Color", Color.white);
            if (matDark.HasProperty("_EmissionColor")) matDark.SetColor("_EmissionColor", new Color(0.03f, 0.10f, 0.16f, 1f));
            matDark.DisableKeyword("ENABLE_VERTA");

            Material[] baseMats = new[] { matSilver, matNavy, matGold, matCyan, matDark };
            Material[] result = new Material[submeshCount];
            for (int i = 0; i < submeshCount; i++)
            {
                result[i] = i < baseMats.Length ? baseMats[i] : matSilver;
            }
            return result;
        }

        private static void SetMat(Material mat, string prop, Texture tex)
        {
            if (mat != null && tex != null && mat.HasProperty(prop))
            {
                mat.SetTexture(prop, tex);
            }
        }

        private static Material FindStaticPbrTemplate()
        {
            if (LDB.models == null || LDB.models.dataArray == null)
            {
                return null;
            }
            // 优先从常见静态建筑（储物仓 35 / 感应塔 44 / 太阳能板 53）找无 Verta 动画的 PBR Standard 材质
            int[] preferred = new[] { 35, 44, 53, 52, 46 };
            for (int p = 0; p < preferred.Length; p++)
            {
                ModelProto mp = LDB.models.Select(preferred[p]);
                Material hit = ExtractStaticPbrMaterial(mp);
                if (hit != null)
                {
                    return hit;
                }
            }
            ModelProto[] arr = LDB.models.dataArray;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] == null || arr[i].ID == ModelId || arr[i].ID == SrcModelId)
                {
                    continue;
                }
                Material hit = ExtractStaticPbrMaterial(arr[i]);
                if (hit != null)
                {
                    return hit;
                }
            }
            return null;
        }

        private static Material ExtractStaticPbrMaterial(ModelProto mp)
        {
            if (mp == null || mp.prefabDesc == null)
            {
                return null;
            }
            PrefabDesc d = mp.prefabDesc;
            if (d.lodCount <= 0 || d.lodMaterials == null || d.lodMaterials.Length == 0 || d.lodMaterials[0] == null)
            {
                return null;
            }
            if (d.lodVertas != null && d.lodVertas.Length > 0 && d.lodVertas[0] != null)
            {
                return null;
            }
            Material[] mats = d.lodMaterials[0];
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && m.shader != null && m.shader.name.IndexOf("PBR Standard", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return m;
                }
            }
            return null;
        }

        private static Texture2D CreateSolidTexture(int size, Color32 color)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = color;
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreatePanelTexture(int size, Color32 baseCol, Color32 seamCol)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool border = x < 2 || y < 2 || x >= size - 2 || y >= size - 2 || Math.Abs(x - size / 2) == 0 || Math.Abs(y - size / 2) == 0;
                    pixels[y * size + x] = border ? seamCol : baseCol;
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Mesh ParseObjToUnityMesh(string path)
        {
            List<Vector3> rawPos = new List<Vector3>(4096);
            List<Vector2> rawUv = new List<Vector2>(4096);
            List<Vector3> rawNorm = new List<Vector3>(4096);

            List<Vector3> outPos = new List<Vector3>(4096);
            List<Vector2> outUv = new List<Vector2>(4096);
            List<Vector3> outNorm = new List<Vector3>(4096);

            Dictionary<string, List<int>> submeshTris = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < SubmeshOrder.Length; i++)
            {
                submeshTris[SubmeshOrder[i]] = new List<int>(1024);
            }
            string currentMat = SubmeshOrder[0];

            string[] lines = File.ReadAllLines(path);
            for (int li = 0; li < lines.Length; li++)
            {
                string line = lines[li].Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }
                if (line.StartsWith("v ", StringComparison.Ordinal))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 4)
                    {
                        float x = ParseFloat(p[1]);
                        float y = ParseFloat(p[2]);
                        float z = ParseFloat(p[3]);
                        // 右手系 → Unity 左手系（X 取反）
                        rawPos.Add(new Vector3(-x, y, z));
                    }
                }
                else if (line.StartsWith("vt ", StringComparison.Ordinal))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 3)
                    {
                        rawUv.Add(new Vector2(ParseFloat(p[1]), ParseFloat(p[2])));
                    }
                }
                else if (line.StartsWith("vn ", StringComparison.Ordinal))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length >= 4)
                    {
                        rawNorm.Add(new Vector3(-ParseFloat(p[1]), ParseFloat(p[2]), ParseFloat(p[3])));
                    }
                }
                else if (line.StartsWith("usemtl ", StringComparison.Ordinal))
                {
                    string mat = line.Substring(7).Trim();
                    if (!submeshTris.ContainsKey(mat))
                    {
                        submeshTris[mat] = new List<int>(512);
                    }
                    currentMat = mat;
                }
                else if (line.StartsWith("f ", StringComparison.Ordinal))
                {
                    string[] p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length < 4)
                    {
                        continue;
                    }
                    List<int> tris;
                    if (!submeshTris.TryGetValue(currentMat, out tris))
                    {
                        tris = new List<int>(512);
                        submeshTris[currentMat] = tris;
                    }
                    int faceCount = p.Length - 1;
                    int[] faceVerts = new int[faceCount];
                    for (int k = 0; k < faceCount; k++)
                    {
                        string[] comps = p[k + 1].Split('/');
                        int vi = ParseIndex(comps[0], rawPos.Count);
                        int ti = comps.Length > 1 && comps[1].Length > 0 ? ParseIndex(comps[1], rawUv.Count) : -1;
                        int ni = comps.Length > 2 && comps[2].Length > 0 ? ParseIndex(comps[2], rawNorm.Count) : -1;

                        faceVerts[k] = outPos.Count;
                        outPos.Add(vi >= 0 && vi < rawPos.Count ? rawPos[vi] : Vector3.zero);
                        outUv.Add(ti >= 0 && ti < rawUv.Count ? rawUv[ti] : Vector2.zero);
                        outNorm.Add(ni >= 0 && ni < rawNorm.Count ? rawNorm[ni] : Vector3.up);
                    }
                    // X 轴翻转后反转三角绕序 (0, k+1, k) 保持外法线朝外
                    for (int k = 1; k < faceCount - 1; k++)
                    {
                        tris.Add(faceVerts[0]);
                        tris.Add(faceVerts[k + 1]);
                        tris.Add(faceVerts[k]);
                    }
                }
            }

            Mesh mesh = new Mesh();
            mesh.name = "MaterialReformer_Model";
            if (outPos.Count > 65535)
            {
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }
            mesh.SetVertices(outPos);
            mesh.SetUVs(0, outUv);
            mesh.SetNormals(outNorm);

            int activeSubs = 0;
            for (int i = 0; i < SubmeshOrder.Length; i++)
            {
                if (submeshTris[SubmeshOrder[i]].Count > 0)
                {
                    activeSubs++;
                }
            }
            mesh.subMeshCount = Math.Max(1, activeSubs);
            int subIdx = 0;
            for (int i = 0; i < SubmeshOrder.Length; i++)
            {
                List<int> list = submeshTris[SubmeshOrder[i]];
                if (list.Count > 0)
                {
                    mesh.SetTriangles(list, subIdx++);
                }
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh.UploadMeshData(false);
            return mesh;
        }

        private static float ParseFloat(string s)
        {
            float v;
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            return v;
        }

        private static int ParseIndex(string s, int count)
        {
            int idx;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx))
            {
                return -1;
            }
            return idx > 0 ? idx - 1 : count + idx;
        }
    }
}
