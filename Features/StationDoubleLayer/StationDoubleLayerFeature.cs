using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.StationDoubleLayer
{
    /// <summary>
    /// 〔#5〕行星内（2103）与星际（2104）物流运输站在第 17 层（17 × 1.3333333f - 0.01f）增加
    /// 与第 1 层相同的 12 个进出口，共计 24 个传送带端口（对标 ProjectOrbitalRing）：
    ///   - 检测若已安装 OrbitalRing，自动跳过以避免双重 Transpiler 冲突；
    ///   - 扩展 PlanetFactory / BuildTool_Path / BuildTool_BlueprintPaste / BuildTool_Dismantle 的连接池步长 16 → 24；
    ///   - PlanetFactory.Export 写入版本号 offset +10000 并输出 24 槽连接池；
    ///   - PlanetFactory.Import 兼容读取旧 16 槽存档（读完 Entity 段原地从后向前解包 16 → 24）与新 24 槽存档；
    ///   - 旧档物流塔 StationComponent.slots 自动扩容 12 → 24（保留原有 0..11 槽数据）；
    ///   - 保留 SignData UnsafeIO.Write/Read 的 16 字节长度以及 SetEnemyCapacity(16)/SetRuinCapacity(16)；
    ///   - BuildingGizmo.portsGizmos 动态扩容、UISlotPicker 高层图标偏移、蓝图粘贴跳过 2103/2104 远距离报错。
    /// </summary>
    internal static class StationDoubleLayerFeature
    {
        private const string Tag = "[StationDoubleLayer]";
        internal const int ConnStride = 24;
        private const int VanillaConnStride = 16;
        private const int SaveVersionOffset = 10000;
        private const float Layer17Height = 17f * 1.3333333f - 0.01f;
        private const int LocalStationItemId = 2103;
        private const int InterstellarStationItemId = 2104;
        private const int BeltDistBypassTargetItemId = 2307;

        private static bool _disabledByConflict;
        private static bool _portsExpanded;
        private static FieldInfo _tmpConnField;

        [ThreadStatic]
        private static int _importStride;

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }

            if (DetectOrbitalRingConflict())
            {
                _disabledByConflict = true;
                Plugin.Log.LogWarning(Tag + " 检测到已安装 OrbitalRing 相关插件，自动跳过物流塔双层 24 端口补丁以避免双重 Transpiler 冲突。");
                return;
            }

            try
            {
                _tmpConnField = AccessTools.Field(typeof(BuildTool_Path), "tmp_conn");
                if (_tmpConnField == null)
                {
                    Plugin.Log.LogError(Tag + " 找不到字段 BuildTool_Path.tmp_conn，中止安装双层端口补丁。");
                    return;
                }

                HarmonyMethod strideTranspiler = new HarmonyMethod(
                    typeof(StationDoubleLayerFeature).GetMethod(nameof(ReplaceConnStrideTranspiler),
                        BindingFlags.Static | BindingFlags.NonPublic));

                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "SetEntityCapacity"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "SetPrebuildCapacity"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "CreateEntityLogicComponents"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "RemoveEntityWithComponents"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "AddPrebuildData"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "RemovePrebuildWithComponents"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "ReadObjectConn"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "WriteObjectConnDirect"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "ClearObjectConnDirect"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "ClearObjectConn", new[] { typeof(int) }), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "WriteObjectConn"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "ValidateConns"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "HandleObjectConnChangeWhenBuild"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "EnsureObjectConn"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(PlanetFactory), "KillEntityFinally"), strideTranspiler);

                MethodInfo pathDetermine = AccessTools.Method(typeof(BuildTool_Path), "DeterminePreviews");
                MethodInfo pathCheck = AccessTools.Method(typeof(BuildTool_Path), "CheckBuildConditions");
                MethodInfo pathCreate = AccessTools.Method(typeof(BuildTool_Path), "CreatePrebuilds");
                PatchStride(harmony, pathDetermine, strideTranspiler);
                PatchStride(harmony, pathCheck, new HarmonyMethod(
                    typeof(StationDoubleLayerFeature).GetMethod(nameof(BuildToolPathCheckConditionsStrideTranspiler),
                        BindingFlags.Static | BindingFlags.NonPublic)));
                PatchStride(harmony, pathCreate, strideTranspiler);

                HarmonyMethod ensureTmpConnPrefix = new HarmonyMethod(
                    typeof(StationDoubleLayerFeature).GetMethod(nameof(EnsureTmpConnCapacity),
                        BindingFlags.Static | BindingFlags.NonPublic));
                if (pathDetermine != null) harmony.Patch(pathDetermine, prefix: ensureTmpConnPrefix);
                if (pathCheck != null) harmony.Patch(pathCheck, prefix: ensureTmpConnPrefix);
                if (pathCreate != null) harmony.Patch(pathCreate, prefix: ensureTmpConnPrefix);

                PatchStride(harmony, AccessTools.Method(typeof(BuildTool_BlueprintPaste), "CreatePrebuilds"), strideTranspiler);
                PatchStride(harmony, AccessTools.Method(typeof(BuildTool_Dismantle), "DetermineMorePreviews"), strideTranspiler);

                MethodInfo exportMethod = AccessTools.Method(typeof(PlanetFactory), "Export", new[] { typeof(Stream), typeof(BinaryWriter) });
                if (exportMethod != null)
                {
                    harmony.Patch(exportMethod, transpiler: new HarmonyMethod(
                        typeof(StationDoubleLayerFeature).GetMethod(nameof(PlanetFactoryExportTranspiler),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }
                else
                {
                    Plugin.Log.LogError(Tag + " 找不到 PlanetFactory.Export(Stream, BinaryWriter)。");
                }

                MethodInfo importMethod = AccessTools.Method(typeof(PlanetFactory), "Import",
                    new[] { typeof(int), typeof(GameData), typeof(Stream), typeof(BinaryReader) });
                if (importMethod != null)
                {
                    harmony.Patch(importMethod, transpiler: new HarmonyMethod(
                        typeof(StationDoubleLayerFeature).GetMethod(nameof(PlanetFactoryImportTranspiler),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }
                else
                {
                    Plugin.Log.LogError(Tag + " 找不到 PlanetFactory.Import(int, GameData, Stream, BinaryReader)。");
                }

                MethodInfo transportImport = AccessTools.Method(typeof(PlanetTransport), "Import", new[] { typeof(BinaryReader) });
                if (transportImport != null)
                {
                    harmony.Patch(transportImport, postfix: new HarmonyMethod(
                        typeof(StationDoubleLayerFeature).GetMethod(nameof(PlanetTransportImportPostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }

                MethodInfo notifyLoaded = AccessTools.Method(typeof(PlanetData), "NotifyFactoryLoaded");
                if (notifyLoaded != null)
                {
                    harmony.Patch(notifyLoaded, postfix: new HarmonyMethod(
                        typeof(StationDoubleLayerFeature).GetMethod(nameof(NotifyFactoryLoadedPostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }

                MethodInfo setGizmo = AccessTools.Method(typeof(BuildingGizmo), "SetGizmoDesc");
                if (setGizmo != null)
                {
                    harmony.Patch(setGizmo, prefix: new HarmonyMethod(
                        typeof(StationDoubleLayerFeature).GetMethod(nameof(BuildingGizmoSetDescPrefix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }

                MethodInfo slotPickerUpdate = AccessTools.Method(typeof(UISlotPicker), "_OnUpdate");
                if (slotPickerUpdate != null)
                {
                    harmony.Patch(slotPickerUpdate, postfix: new HarmonyMethod(
                        typeof(StationDoubleLayerFeature).GetMethod(nameof(UISlotPickerOnUpdatePostfix),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }

                MethodInfo bpCheck = AccessTools.Method(typeof(BuildTool_BlueprintPaste), "CheckBuildConditions");
                if (bpCheck != null)
                {
                    harmony.Patch(bpCheck, transpiler: new HarmonyMethod(
                        typeof(StationDoubleLayerFeature).GetMethod(nameof(BlueprintPasteCheckConditionsTranspiler),
                            BindingFlags.Static | BindingFlags.NonPublic)));
                }

                Plugin.Log.LogInfo(Tag + " 补丁已装：连接池步长 16→24、存档无损 16↔24 升档、物流塔 slots 扩容、Gizmo/SlotPicker/蓝图粘贴适配。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 安装补丁失败（已隔离）：" + ex);
            }
        }

        internal static void OnLoadingFinished()
        {
            if (_disabledByConflict || _portsExpanded)
            {
                return;
            }
            _portsExpanded = true;
            try
            {
                int cPls = ExpandStationPorts(LocalStationItemId);
                int cIls = ExpandStationPorts(InterstellarStationItemId);
                Plugin.Log.LogInfo(string.Format(
                    "{0} 物流塔端口扩展完成：2103={1} 个端口、2104={2} 个端口，第 17 层高度={3:0.###}m。",
                    Tag, cPls, cIls, Layer17Height));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 扩展 2103/2104 端口失败：" + ex);
            }
        }

        private static bool DetectOrbitalRingConflict()
        {
            try
            {
                if (Chainloader.PluginInfos == null)
                {
                    return false;
                }
                foreach (KeyValuePair<string, BepInEx.PluginInfo> kv in Chainloader.PluginInfos)
                {
                    string key = kv.Key ?? "";
                    string guid = (kv.Value != null && kv.Value.Metadata != null && kv.Value.Metadata.GUID != null)
                        ? kv.Value.Metadata.GUID
                        : "";
                    if (key.IndexOf("OrbitalRing", StringComparison.OrdinalIgnoreCase) >= 0
                        || guid.IndexOf("OrbitalRing", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug(Tag + " 检测 OrbitalRing 冲突失败：" + ex.Message);
            }
            return false;
        }

        private static int ExpandStationPorts(int itemId)
        {
            ItemProto item = LDB.items != null ? LDB.items.Select(itemId) : null;
            if (item == null)
            {
                Plugin.Log.LogWarning(Tag + " 找不到物品原型 " + itemId);
                return 0;
            }

            List<PrefabDesc> targets = new List<PrefabDesc>(3);
            AddUnique(targets, item.prefabDesc);
            ModelProto model = LDB.models != null ? LDB.models.Select(item.ModelIndex) : null;
            if (model != null)
            {
                AddUnique(targets, model.prefabDesc);
            }
            if (PlanetFactory.PrefabDescByModelIndex != null
                && item.ModelIndex > 0 && item.ModelIndex < PlanetFactory.PrefabDescByModelIndex.Length)
            {
                AddUnique(targets, PlanetFactory.PrefabDescByModelIndex[item.ModelIndex]);
            }

            int finalCount = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                PrefabDesc desc = targets[i];
                if (desc.portPoses == null)
                {
                    continue;
                }
                if (desc.portPoses.Length == 12)
                {
                    Pose[] expanded = new Pose[ConnStride];
                    for (int p = 0; p < 12; p++)
                    {
                        Pose basePose = desc.portPoses[p];
                        expanded[p] = new Pose(basePose.position, basePose.rotation);
                        Vector3 upperPos = basePose.position;
                        upperPos.y = Layer17Height;
                        expanded[p + 12] = new Pose(upperPos, basePose.rotation);
                    }
                    desc.portPoses = expanded;
                }
                if (desc.portPoses.Length > finalCount)
                {
                    finalCount = desc.portPoses.Length;
                }
            }
            return finalCount;
        }

        private static void AddUnique(List<PrefabDesc> list, PrefabDesc desc)
        {
            if (desc == null)
            {
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], desc))
                {
                    return;
                }
            }
            list.Add(desc);
        }

        private static void PatchStride(Harmony harmony, MethodBase target, HarmonyMethod transpiler)
        {
            if (target == null)
            {
                Plugin.Log.LogError(Tag + " 目标方法缺失（null），跳过连接池步长补丁。");
                return;
            }
            harmony.Patch(target, transpiler: transpiler);
        }

        private static bool IsIntConst16(CodeInstruction instr)
        {
            if (instr == null)
            {
                return false;
            }
            if (instr.opcode == OpCodes.Ldc_I4_S || instr.opcode == OpCodes.Ldc_I4)
            {
                try
                {
                    return Convert.ToInt32(instr.operand) == VanillaConnStride;
                }
                catch
                {
                    return false;
                }
            }
            return false;
        }

        internal static IEnumerable<CodeInstruction> ReplaceConnStrideTranspiler(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            int replaced = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (IsIntConst16(list[i]))
                {
                    list[i].opcode = OpCodes.Ldc_I4_S;
                    list[i].operand = (sbyte)ConnStride;
                    replaced++;
                }
            }
            if (replaced == 0)
            {
                Plugin.Log.LogError(string.Format("{0} ReplaceConnStrideTranspiler 在 {1}.{2} 中匹配到 0 处 16！",
                    Tag, original != null && original.DeclaringType != null ? original.DeclaringType.Name : "?",
                    original != null ? original.Name : "?"));
            }
            return list;
        }

        private static void EnsureTmpConnCapacity(BuildTool_Path __instance)
        {
            if (__instance == null || _tmpConnField == null)
            {
                return;
            }
            int[] arr = _tmpConnField.GetValue(__instance) as int[];
            if (arr == null || arr.Length < ConnStride)
            {
                _tmpConnField.SetValue(__instance, new int[ConnStride]);
            }
        }

        /// <summary>
        /// BuildTool_Path.CheckBuildConditions 中除了 4 处连接池步长 16 外，还包含 3 处 EBuildCondition.TooSteep (枚举值=16)。
        /// 因此这里仅替换紧接 mul 或 Array.Copy 的 4 处连接池步长，绝不改动 TooSteep 枚举值。
        /// </summary>
        internal static IEnumerable<CodeInstruction> BuildToolPathCheckConditionsStrideTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            int replaced = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (!IsIntConst16(list[i]) || i + 1 >= list.Count)
                {
                    continue;
                }
                CodeInstruction next = list[i + 1];
                bool isConnStride = next.opcode == OpCodes.Mul;
                if (!isConnStride && next.opcode == OpCodes.Call)
                {
                    MethodInfo mi = next.operand as MethodInfo;
                    isConnStride = mi != null && mi.DeclaringType == typeof(Array) && mi.Name == "Copy";
                }
                if (isConnStride)
                {
                    list[i].opcode = OpCodes.Ldc_I4_S;
                    list[i].operand = (sbyte)ConnStride;
                    replaced++;
                }
            }
            if (replaced != 4)
            {
                Plugin.Log.LogError(string.Format(
                    "{0} BuildTool_Path.CheckBuildConditions 期望替换 4 处 conn stride，实际替换 {1} 处！",
                    Tag, replaced));
            }
            return list;
        }

        internal static IEnumerable<CodeInstruction> PlanetFactoryExportTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            MethodInfo bwWriteInt = AccessTools.Method(typeof(BinaryWriter), "Write", new[] { typeof(int) });
            MethodInfo pmEndData = AccessTools.Method(typeof(PerformanceMonitor), "EndData");

            bool versionPatched = false;
            int unsafeWriteIndex = -1;
            int entityEndIndex = -1;

            for (int i = 0; i < list.Count; i++)
            {
                if (!versionPatched && i + 1 < list.Count
                    && (list[i].opcode == OpCodes.Ldc_I4_S || list[i].opcode == OpCodes.Ldc_I4))
                {
                    int val = 0;
                    try { val = Convert.ToInt32(list[i].operand); } catch { }
                    if (val == 10 && list[i + 1].opcode == OpCodes.Callvirt
                        && (list[i + 1].operand as MethodInfo) == bwWriteInt)
                    {
                        list[i].opcode = OpCodes.Ldc_I4;
                        list[i].operand = 10 + SaveVersionOffset;
                        versionPatched = true;
                    }
                }
                if (unsafeWriteIndex < 0 && list[i].opcode == OpCodes.Call)
                {
                    MethodInfo mi = list[i].operand as MethodInfo;
                    if (mi != null && mi.DeclaringType == typeof(UnsafeIO) && mi.Name == "Write")
                    {
                        unsafeWriteIndex = i;
                    }
                }
                if (unsafeWriteIndex >= 0 && entityEndIndex < 0 && list[i].opcode == OpCodes.Call
                    && (list[i].operand as MethodInfo) == pmEndData)
                {
                    entityEndIndex = i;
                }
            }

            if (!versionPatched)
            {
                Plugin.Log.LogError(Tag + " PlanetFactory.Export 未找到版本号 ldc.i4.s 10 + BinaryWriter.Write(int)。");
            }
            if (unsafeWriteIndex < 0 || entityEndIndex < 0)
            {
                Plugin.Log.LogError(string.Format(
                    "{0} PlanetFactory.Export 未找到锚点（unsafeWrite={1}, entityEnd={2}），拒绝修改连接池步长以保护 SignData/ESaveDataEntry。",
                    Tag, unsafeWriteIndex, entityEndIndex));
                return list;
            }

            int replaced = 0;
            for (int i = unsafeWriteIndex + 1; i < entityEndIndex; i++)
            {
                if (IsIntConst16(list[i]))
                {
                    list[i].opcode = OpCodes.Ldc_I4_S;
                    list[i].operand = (sbyte)ConnStride;
                    replaced++;
                }
            }
            if (replaced != 5)
            {
                Plugin.Log.LogError(string.Format("{0} PlanetFactory.Export 期望替换 5 处 conn stride，实际替换 {1} 处！", Tag, replaced));
            }
            return list;
        }

        private static int BeginImportVersion(int rawVersion)
        {
            if (rawVersion >= SaveVersionOffset)
            {
                _importStride = ConnStride;
                return rawVersion - SaveVersionOffset;
            }
            _importStride = VanillaConnStride;
            return rawVersion;
        }

        private static int GetImportStride()
        {
            return _importStride == ConnStride ? ConnStride : VanillaConnStride;
        }

        private static void FinishImportConnPools(PlanetFactory factory)
        {
            if (_importStride != VanillaConnStride || factory == null)
            {
                return;
            }
            UnpackConnPoolInPlace(factory.entityConnPool, factory.entityCursor);
            UnpackConnPoolInPlace(factory.prebuildConnPool, factory.prebuildCursor);
        }

        private static void UnpackConnPoolInPlace(int[] pool, int cursor)
        {
            if (pool == null || cursor <= 1)
            {
                return;
            }
            int maxEntities = pool.Length / ConnStride;
            int limit = cursor < maxEntities ? cursor : maxEntities;
            for (int i = limit - 1; i >= 1; i--)
            {
                int dst = i * ConnStride;
                int src = i * VanillaConnStride;
                for (int s = ConnStride - 1; s >= VanillaConnStride; s--)
                {
                    pool[dst + s] = 0;
                }
                for (int s = VanillaConnStride - 1; s >= 0; s--)
                {
                    pool[dst + s] = pool[src + s];
                }
            }
            if (pool.Length >= ConnStride)
            {
                Array.Clear(pool, 0, ConnStride);
            }
        }

        internal static IEnumerable<CodeInstruction> PlanetFactoryImportTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            MethodInfo brReadInt = AccessTools.Method(typeof(BinaryReader), "ReadInt32");
            MethodInfo setEntityCap = AccessTools.Method(typeof(PlanetFactory), "SetEntityCapacity");
            MethodInfo pmEndData = AccessTools.Method(typeof(PerformanceMonitor), "EndData");
            MethodInfo beginVer = AccessTools.Method(typeof(StationDoubleLayerFeature), nameof(BeginImportVersion));
            MethodInfo getStride = AccessTools.Method(typeof(StationDoubleLayerFeature), nameof(GetImportStride));
            MethodInfo finishPools = AccessTools.Method(typeof(StationDoubleLayerFeature), nameof(FinishImportConnPools));

            int readVersionIdx = -1;
            int entityStartIdx = -1;
            int entityEndLoadIdx = -1;
            int entityEndCallIdx = -1;

            for (int i = 0; i < list.Count; i++)
            {
                if (readVersionIdx < 0 && list[i].opcode == OpCodes.Callvirt
                    && (list[i].operand as MethodInfo) == brReadInt)
                {
                    readVersionIdx = i;
                }
                if (entityStartIdx < 0 && list[i].opcode == OpCodes.Call
                    && (list[i].operand as MethodInfo) == setEntityCap)
                {
                    entityStartIdx = i;
                }
                if (entityStartIdx >= 0 && entityEndCallIdx < 0 && list[i].opcode == OpCodes.Call
                    && (list[i].operand as MethodInfo) == pmEndData)
                {
                    entityEndCallIdx = i;
                    entityEndLoadIdx = (i > 0) ? i - 1 : i;
                }
            }

            if (readVersionIdx < 0 || entityStartIdx < 0 || entityEndCallIdx < 0)
            {
                Plugin.Log.LogError(string.Format(
                    "{0} PlanetFactory.Import 定位锚点失败：readVer={1}, entityStart={2}, entityEnd={3}。",
                    Tag, readVersionIdx, entityStartIdx, entityEndCallIdx));
                return list;
            }

            // 先替换 Entity 区块内的 16（跳过 UnsafeIO.Read 前的字节长度 16）
            int replaced = 0;
            for (int i = entityStartIdx + 1; i < entityEndLoadIdx; i++)
            {
                if (!IsIntConst16(list[i]))
                {
                    continue;
                }
                if (i + 1 < list.Count && list[i + 1].opcode == OpCodes.Call)
                {
                    MethodInfo nextCall = list[i + 1].operand as MethodInfo;
                    if (nextCall != null && nextCall.DeclaringType == typeof(UnsafeIO) && nextCall.Name == "Read")
                    {
                        continue;
                    }
                }
                list[i].opcode = OpCodes.Call;
                list[i].operand = getStride;
                replaced++;
            }

            if (replaced != 11)
            {
                Plugin.Log.LogWarning(string.Format("{0} PlanetFactory.Import Entity 区块替换 {1} 处（预期 11 处）。", Tag, replaced));
            }

            // 从后往前插入，避免索引偏移
            // 1. 在 PerformanceMonitor.EndData(ESaveDataEntry.Entity) 前插入 FinishImportConnPools(this)，并继承原标签
            CodeInstruction endLoadInstr = list[entityEndLoadIdx];
            CodeInstruction ldArg0 = new CodeInstruction(OpCodes.Ldarg_0);
            if (endLoadInstr.labels != null && endLoadInstr.labels.Count > 0)
            {
                ldArg0.labels.AddRange(endLoadInstr.labels);
                endLoadInstr.labels.Clear();
            }
            list.Insert(entityEndLoadIdx, new CodeInstruction(OpCodes.Call, finishPools));
            list.Insert(entityEndLoadIdx, ldArg0);

            // 2. 在第一个 BinaryReader.ReadInt32() 后插入 BeginImportVersion(raw)
            list.Insert(readVersionIdx + 1, new CodeInstruction(OpCodes.Call, beginVer));

            return list;
        }

        private static void PlanetTransportImportPostfix(PlanetTransport __instance)
        {
            if (__instance == null || __instance.planet == null)
            {
                return;
            }
            UpgradeStationSlots(__instance.planet.factory);
        }

        private static void NotifyFactoryLoadedPostfix(PlanetData __instance)
        {
            if (__instance == null)
            {
                return;
            }
            UpgradeStationSlots(__instance.factory);
        }

        private static void UpgradeStationSlots(PlanetFactory factory)
        {
            if (_disabledByConflict || factory == null || factory.transport == null
                || factory.transport.stationPool == null || factory.entityPool == null)
            {
                return;
            }
            StationComponent[] pool = factory.transport.stationPool;
            int cursor = Math.Min(factory.transport.stationCursor, pool.Length);
            int upgraded = 0;
            for (int i = 1; i < cursor; i++)
            {
                StationComponent st = pool[i];
                if (st == null || st.id != i || st.entityId <= 0 || st.entityId >= factory.entityCursor)
                {
                    continue;
                }
                int protoId = factory.entityPool[st.entityId].protoId;
                if (protoId != LocalStationItemId && protoId != InterstellarStationItemId)
                {
                    continue;
                }
                if (st.slots != null && st.slots.Length < ConnStride)
                {
                    Array.Resize(ref st.slots, ConnStride);
                    upgraded++;
                }
            }
            if (upgraded > 0)
            {
                Plugin.Log.LogInfo(string.Format("{0} 已为旧档星球 {1} 的 {2} 座物流塔自动扩容 slots 12 → 24。",
                    Tag, factory.planet != null ? factory.planet.displayName : factory.planetId.ToString(), upgraded));
            }
        }

        private static void BuildingGizmoSetDescPrefix(BuildingGizmo __instance, BuildGizmoDesc _desc)
        {
            if (__instance == null || _desc == null || _desc.desc == null || _desc.desc.portPoses == null)
            {
                return;
            }
            int needed = _desc.desc.portPoses.Length;
            Transform[] current = __instance.portsGizmos;
            if (current == null || current.Length == 0 || current.Length >= needed)
            {
                return;
            }
            Transform[] expanded = new Transform[needed];
            Array.Copy(current, expanded, current.Length);
            for (int i = current.Length; i < needed; i++)
            {
                Transform src = current[i % current.Length];
                if (src == null)
                {
                    continue;
                }
                GameObject clone = UnityEngine.Object.Instantiate(src.gameObject, src.parent, false);
                clone.SetActive(false);
                expanded[i] = clone.transform;
            }
            __instance.portsGizmos = expanded;
        }

        private static void UISlotPickerOnUpdatePostfix(UISlotPicker __instance)
        {
            if (__instance == null || !__instance.active || __instance.rectTrans == null)
            {
                return;
            }
            if (__instance.position.sqrMagnitude > 45000f)
            {
                Vector2 pos = __instance.rectTrans.anchoredPosition;
                pos.y -= 50f;
                __instance.rectTrans.anchoredPosition = pos;
            }
        }

        private static bool IsDoubleLayerStation(int itemId)
        {
            return itemId == LocalStationItemId || itemId == InterstellarStationItemId;
        }

        internal static IEnumerable<CodeInstruction> BlueprintPasteCheckConditionsTranspiler(
            IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            MethodInfo isStation = AccessTools.Method(typeof(StationDoubleLayerFeature), nameof(IsDoubleLayerStation));
            List<int> hitIndices = new List<int>();

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].opcode == OpCodes.Ldc_I4)
                {
                    int val = 0;
                    try { val = Convert.ToInt32(list[i].operand); } catch { }
                    if (val == BeltDistBypassTargetItemId)
                    {
                        hitIndices.Add(i);
                    }
                }
            }

            if (hitIndices.Count != 2)
            {
                Plugin.Log.LogWarning(string.Format("{0} BlueprintPaste.CheckBuildConditions 期望找到 2 处 ldc.i4 2307，实际 {1} 处。",
                    Tag, hitIndices.Count));
            }

            // 从后往前插入，防止索引变化
            for (int h = hitIndices.Count - 1; h >= 0; h--)
            {
                int idx = hitIndices[h];
                Label? skipLabel = null;
                for (int j = idx - 1; j >= 0 && j >= idx - 25; j--)
                {
                    if ((list[j].opcode == OpCodes.Ble_Un || list[j].opcode == OpCodes.Ble_Un_S)
                        && list[j].operand is Label lbl)
                    {
                        skipLabel = lbl;
                        break;
                    }
                }
                if (!skipLabel.HasValue)
                {
                    Plugin.Log.LogError(Tag + " BlueprintPaste.CheckBuildConditions 在 ldc.i4 2307 前未找到 ble.un 跳过标签！");
                    continue;
                }

                Label notStationLabel = il.DefineLabel();
                CodeInstruction targetInstr = list[idx];
                CodeInstruction dupInstr = new CodeInstruction(OpCodes.Dup);
                if (targetInstr.labels != null && targetInstr.labels.Count > 0)
                {
                    dupInstr.labels.AddRange(targetInstr.labels);
                    targetInstr.labels.Clear();
                }
                targetInstr.labels.Add(notStationLabel);

                list.Insert(idx, new CodeInstruction(OpCodes.Br, skipLabel.Value));
                list.Insert(idx, new CodeInstruction(OpCodes.Pop));
                list.Insert(idx, new CodeInstruction(OpCodes.Brfalse, notStationLabel));
                list.Insert(idx, new CodeInstruction(OpCodes.Call, isStation));
                list.Insert(idx, dupInstr);
            }

            return list;
        }
    }
}
