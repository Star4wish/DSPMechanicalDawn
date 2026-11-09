using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 2705 物质重组炉的全部 Harmony 补丁（由 Plugin.Awake 的 PatchAll 统一挂载）。
    ///
    /// 每个补丁都遵守两条铁律：
    /// 1. 配置开关 Features/EnableMaterialReformer 为 false 时，等价于补丁不存在（直接放行原逻辑）；
    /// 2. 任何异常都在补丁内部 try/catch 吞掉并放行原逻辑，绝不让本特性把工厂 tick / 存档搞崩。
    /// </summary>
    internal static class MaterialReformerPatches
    {
        private static void Warn(string where, Exception e)
        {
            try
            {
                Plugin.Log.LogError(MaterialReformerConsts.LogTag + " " + where + " 失败（已隔离，走原版逻辑）：" + e);
            }
            catch
            {
                // 日志本身失败也不能影响游戏
            }
        }

        // ────────────────────────────── 投料 ──────────────────────────────

        /// <summary>
        /// 实体投料重载（玩家手动塞料 / 部分逻辑调用）。
        /// 2705 没有配方 ⇒ 原版进到装配器分支后 recipeExecuteData == null 直接 return 0（不吃料）。
        /// </summary>
        [HarmonyPatch]
        internal static class PatchInsertIntoByEntity
        {
            // 带 out 参数的重载只能在运行时用 AccessTools 取（typeof(byte).MakeByRefType() 不是特性常量表达式）。
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(PlanetFactory), "InsertInto",
                    new Type[] { typeof(int), typeof(int), typeof(int), typeof(byte), typeof(byte), typeof(byte).MakeByRefType() });
            }

            private static bool Prefix(PlanetFactory __instance, int entityId, int itemId, byte itemCount, byte itemInc,
                ref byte remainInc, ref int __result)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null)
                    {
                        return true;
                    }
                    if (!MaterialReformerLogic.IsReformerEntity(__instance, entityId))
                    {
                        return true;
                    }
                    int accepted;
                    bool ok = MaterialReformerLogic.TryInsert(__instance, entityId, itemId, itemCount, out accepted);
                    __result = ok ? accepted : 0;
                    remainInc = ok ? (byte)0 : itemInc;
                    return false;
                }
                catch (Exception e)
                {
                    Warn("InsertInto(entityId)", e);
                    return true;
                }
            }
        }

        /// <summary>
        /// 注入器走的重载（ioTargetTypedId 高字节是 EFactoryIOTargetType，低 24 位是组件 id）。
        /// 2705 没有配方 ⇒ 原版 array2 == null 直接 return 0（注入器永远投不进去）。
        /// </summary>
        [HarmonyPatch]
        internal static class PatchInsertIntoByTypedId
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(PlanetFactory), "InsertInto",
                    new Type[] { typeof(uint), typeof(int), typeof(int), typeof(byte), typeof(byte), typeof(byte).MakeByRefType() });
            }

            private static bool Prefix(PlanetFactory __instance, uint ioTargetTypedId, int itemId, byte itemCount, byte itemInc,
                ref byte remainInc, ref int __result)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null)
                    {
                        return true;
                    }
                    if ((EFactoryIOTargetType)(ioTargetTypedId & 0xFF000000u) != EFactoryIOTargetType.Assembler)
                    {
                        return true;
                    }
                    int assemblerId = (int)(ioTargetTypedId & 0xFFFFFF);
                    FactorySystem fs = __instance.factorySystem;
                    if (fs == null || fs.assemblerPool == null || assemblerId <= 0 || assemblerId >= fs.assemblerCursor)
                    {
                        return true;
                    }
                    int entityId = fs.assemblerPool[assemblerId].entityId;
                    if (!MaterialReformerLogic.IsReformerEntity(__instance, entityId))
                    {
                        return true;
                    }
                    int accepted;
                    bool ok = MaterialReformerLogic.TryInsert(__instance, entityId, itemId, itemCount, out accepted);
                    __result = ok ? accepted : 0;
                    remainInc = ok ? (byte)0 : itemInc;
                    return false;
                }
                catch (Exception e)
                {
                    Warn("InsertInto(typedId)", e);
                    return true;
                }
            }
        }

        // ────────────────────────────── 取货 ──────────────────────────────

        /// <summary>实体取货重载：从 2705 的输出缓冲取 1 件。</summary>
        [HarmonyPatch]
        internal static class PatchPickFromByEntity
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(PlanetFactory), "PickFrom",
                    new Type[] { typeof(int), typeof(int), typeof(int), typeof(int[]), typeof(byte).MakeByRefType(), typeof(byte).MakeByRefType() });
            }

            private static bool Prefix(PlanetFactory __instance, int entityId, int filter, int[] needs,
                ref byte stack, ref byte inc, ref int __result)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null)
                    {
                        return true;
                    }
                    if (!MaterialReformerLogic.IsReformerEntity(__instance, entityId))
                    {
                        return true;
                    }
                    FactorySystem fs = __instance.factorySystem;
                    if (fs == null || fs.assemblerPool == null)
                    {
                        return true;
                    }
                    int assemblerId = __instance.entityPool[entityId].assemblerId;
                    int picked = MaterialReformerLogic.TryPick(__instance, assemblerId, filter, needs);
                    stack = 1;
                    inc = 0;
                    __result = picked;
                    return false;
                }
                catch (Exception e)
                {
                    Warn("PickFrom(entityId)", e);
                    return true;
                }
            }
        }

        /// <summary>注入器走的取货重载。</summary>
        [HarmonyPatch]
        internal static class PatchPickFromByTypedId
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(PlanetFactory), "PickFrom",
                    new Type[] { typeof(uint), typeof(int), typeof(int), typeof(int[]), typeof(byte).MakeByRefType(), typeof(byte).MakeByRefType() });
            }

            private static bool Prefix(PlanetFactory __instance, uint ioTargetTypedId, int filter, int[] needs,
                ref byte stack, ref byte inc, ref int __result)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null)
                    {
                        return true;
                    }
                    if ((EFactoryIOTargetType)(ioTargetTypedId & 0xFF000000u) != EFactoryIOTargetType.Assembler)
                    {
                        return true;
                    }
                    int assemblerId = (int)(ioTargetTypedId & 0xFFFFFF);
                    FactorySystem fs = __instance.factorySystem;
                    if (fs == null || fs.assemblerPool == null || assemblerId <= 0 || assemblerId >= fs.assemblerCursor)
                    {
                        return true;
                    }
                    int entityId = fs.assemblerPool[assemblerId].entityId;
                    if (!MaterialReformerLogic.IsReformerEntity(__instance, entityId))
                    {
                        return true;
                    }
                    int picked = MaterialReformerLogic.TryPick(__instance, assemblerId, filter, needs);
                    stack = 1;
                    inc = 0;
                    __result = picked;
                    return false;
                }
                catch (Exception e)
                {
                    Warn("PickFrom(typedId)", e);
                    return true;
                }
            }
        }

        // ────────────────────────────── 注入器 needs 放行 ──────────────────────────────

        /// <summary>
        /// 原版注入器对装配器/研究站等目标会 careNeeds（needs 为空就拒绝投料），
        /// 而 2705 没有配方 ⇒ entityNeeds 为空 ⇒ 传送带永远投不进去。
        /// 这里在"设置注入器投料目标"时把 careNeeds 关掉（只对 2705 生效）。
        /// 注意不能靠伪造 entityNeeds：那会连带影响传送带取货时的物品过滤（会卡死皮带）。
        /// </summary>
        [HarmonyPatch(typeof(FactorySystem), "SetInserterInsertTarget",
            new Type[] { typeof(int), typeof(int), typeof(int) })]
        internal static class PatchSetInserterInsertTarget
        {
            private static void Postfix(FactorySystem __instance, int inserterId, int insertTarget)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null || insertTarget <= 0)
                    {
                        return;
                    }
                    if (!MaterialReformerLogic.IsReformerEntity(__instance.factory, insertTarget))
                    {
                        return;
                    }
                    if (__instance.inserterPool == null || inserterId <= 0 || inserterId >= __instance.inserterPool.Length)
                    {
                        return;
                    }
                    if (__instance.inserterPool[inserterId].id != inserterId)
                    {
                        return;
                    }
                    if (__instance.inserterPool[inserterId].careNeeds)
                    {
                        __instance.inserterPool[inserterId].careNeeds = false;
                        if (MaterialReformerConfig.VerboseLog)
                        {
                            Plugin.Log.LogInfo(MaterialReformerConsts.LogTag +
                                " 注入器 " + inserterId + " → 2705（实体 " + insertTarget + "）：已放行 needs 过滤（careNeeds=false）。");
                        }
                    }
                }
                catch (Exception e)
                {
                    Warn("SetInserterInsertTarget", e);
                }
            }
        }

        // ────────────────────────────── 生产循环 ──────────────────────────────

        /// <summary>
        /// 逻辑帧后缀：接管 2705 的生产循环（原版因 recipeId == 0 完全跳过它）。
        /// 挂点说明（与 MassDriver 同因）：`FactorySystem.GameTick(long,bool)` 只在单线程工厂逻辑下被调用，
        /// 游戏默认多线程走 `FactorySystemFacilityGameTick_Parallel`，那个重载不会被调用（GameFull.cs:255707/255710/255714）。
        /// 因此改挂 `GameLogic.LogicFrame()`（GameFull.cs:255538，无参、每逻辑帧、主线程、两种线程模式都覆盖）。
        /// </summary>
        [HarmonyPatch(typeof(GameLogic), "LogicFrame", new Type[0])]
        internal static class PatchLogicFrame
        {
            private static void Postfix()
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled)
                    {
                        return;
                    }
                    GameData data = GameMain.data;
                    if (data == null || data.factories == null)
                    {
                        return;
                    }
                    long time = GameMain.gameTick;
                    int count = Math.Min(data.factoryCount, data.factories.Length);
                    for (int i = 0; i < count; i++)
                    {
                        PlanetFactory factory = data.factories[i];
                        if (factory == null || factory.factorySystem == null)
                        {
                            continue;
                        }
                        MaterialReformerLogic.Tick(factory.factorySystem, time);
                    }
                    if (MaterialReformerConfig.SelfHeal && (time & 0x3F) == 0)
                    {
                        MaterialReformerFeature.SelfHealPrefab();
                    }
                }
                catch (Exception e)
                {
                    Warn("LogicFrame", e);
                }
            }
        }

        // ────────────────────────────── 存档侧表 ──────────────────────────────

        /// <summary>
        /// 在 FactorySystem 存档段末尾追加本特性的私有段。
        /// 对称点：FactorySystem.Export 与 FactorySystem.Import 在大段数据流的同一层，
        /// 写多少读多少，跟在后面的 enemySystem 等段不会受影响（见 NOTES.md 取证）。
        /// </summary>
        [HarmonyPatch(typeof(FactorySystem), "Export", new Type[] { typeof(BinaryWriter) })]
        internal static class PatchFactorySystemExport
        {
            private static void Postfix(FactorySystem __instance, BinaryWriter w)
            {
                try
                {
                    if (!MaterialReformerConfig.Enabled || __instance == null || w == null)
                    {
                        return;
                    }
                    MaterialReformerSave.Write(w, __instance);
                }
                catch (Exception e)
                {
                    Warn("FactorySystem.Export", e);
                }
            }
        }

        /// <summary>
        /// 对称读取私有段；magic 不匹配时回退读取位置（旧档/保存时关闭过特性）。
        /// 注意：这里的读取**不能**受 Config.Enabled 控制 —— 写段是受开关控制的，
        /// 若存档时开关为 true 而读档时开关为 false，不把这段字节读走会让后续 enemySystem 等段整体错位，
        /// 直接损坏存档。所以无论开关如何都要尝试读（读到就丢弃状态即可），TryRead 内部有 magic + 回滚兜底。
        /// </summary>
        [HarmonyPatch(typeof(FactorySystem), "Import", new Type[] { typeof(BinaryReader) })]
        internal static class PatchFactorySystemImport
        {
            private static void Postfix(FactorySystem __instance, BinaryReader r)
            {
                try
                {
                    if (__instance == null || r == null)
                    {
                        return;
                    }
                    string reason;
                    bool ok = MaterialReformerSave.TryRead(r, __instance, out reason);
                    if (ok)
                    {
                        if (MaterialReformerConfig.VerboseLog)
                        {
                            Plugin.Log.LogInfo(MaterialReformerConsts.LogTag + " 存档私有段已恢复：" + reason);
                        }
                        FixupInserterCareNeeds(__instance);
                    }
                    else if (MaterialReformerConfig.VerboseLog)
                    {
                        Plugin.Log.LogInfo(MaterialReformerConsts.LogTag + " 存档私有段未读取（" + reason + "），按空状态启动。");
                    }
                }
                catch (Exception e)
                {
                    Warn("FactorySystem.Import", e);
                }
            }

            /// <summary>
            /// 老存档里 careNeeds 是按原版规则存下来的（目标 2705 时可能为 true），
            /// 读档后不会重新调 SetInserterInsertTarget，所以这里扫一遍注入器自己修。
            /// </summary>
            private static void FixupInserterCareNeeds(FactorySystem fs)
            {
                try
                {
                    InserterComponent[] pool = fs.inserterPool;
                    if (pool == null)
                    {
                        return;
                    }
                    int fixedCount = 0;
                    for (int i = 1; i < pool.Length; i++)
                    {
                        if (pool[i].id != i)
                        {
                            continue;
                        }
                        int target = pool[i].insertTarget;
                        if (target <= 0 || !MaterialReformerLogic.IsReformerEntity(fs.factory, target))
                        {
                            continue;
                        }
                        if (pool[i].careNeeds)
                        {
                            pool[i].careNeeds = false;
                            fixedCount++;
                        }
                    }
                    if (fixedCount > 0)
                    {
                        Plugin.Log.LogInfo(MaterialReformerConsts.LogTag +
                            " 读档后修正 " + fixedCount + " 个注入器的 careNeeds（目标为 2705）。");
                    }
                }
                catch (Exception e)
                {
                    Warn("FixupInserterCareNeeds", e);
                }
            }
        }
    }
}
