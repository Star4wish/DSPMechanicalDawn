using System;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// Harmony 补丁点（全部手工 Patch，类上不能带 [HarmonyPatch]，否则 Plugin 的 PatchAll 会重复挂载）。
    /// 只影响 protoId == 2706 的实体；原版 2311 弹射器路径完全走原逻辑。
    ///
    /// v0.5 新增（设计 §12.8.1 / §12.10.4 / E.1 P0-2）：
    ///   · 工厂私有段：**不再自己挂 FactorySystem.Export/Import**，改由 `Core/FactorySaveSection`
    ///     统一容器按固定顺序写、按 magic 分派读（本类只负责 `RegisterFactorySaveSection` 注册 MDRV 段）；
    ///   · PlanetFactory.PickFrom ×2：玩家/分拣器从 2706 取回未发射的帆与货物（原版要求 bulletCount>5 才给帆，
    ///     我们只喂 1 张，所以必须自己接管）；
    ///   · PlanetFactory.TakeBackItemsInEntity / RemoveEntityWithComponents：拆除/销毁时返还缓冲；
    ///     （原版 RemoveEntityWithComponents 只处理实体自带存储，自定义缓冲必须自己处理）。
    /// 每个新补丁都是「方法找不到 → warning + 跳过」的 fail-soft，不会让整个插件加载失败。
    /// </summary>
    internal static class MassDriverPatches
    {
        /// <summary>
        /// 挂载行为补丁。**方法名不能叫 Install**：FeatureRegistry 会扫描所有 DSPMechDawn.Features.* 静态类的
        /// `Install(Harmony)` 并自动调用，若这里也叫 Install 会被调用两次 → 补丁重复挂载。
        /// 存档段补丁不在本类挂载（见 `RegisterFactorySaveSection`，由 Plugin.Awake 统一接入容器）。
        /// </summary>
        internal static void AttachPatches(Harmony harmony)
        {
            if (harmony == null)
            {
                Plugin.Log.LogError("[MassDriver] Harmony 实例为空，特性未安装");
                return;
            }
            TryPatchInsertIntoEntity(harmony);
            TryPatchInsertIntoTyped(harmony);
            TryPatchSetInserterInsertTarget(harmony);
            TryPatchTickDrivers(harmony);
            TryPatchPickFrom(harmony);
            TryPatchDismantle(harmony);
        }

        private static MethodInfo Find(string where, Type type, string name, params Type[] args)
        {
            if (type == null)
            {
                Plugin.Log.LogError("[MassDriver] 找不到类型: " + where);
                return null;
            }
            MethodInfo method = AccessTools.Method(type, name, args);
            if (method == null)
            {
                Plugin.Log.LogError("[MassDriver] 找不到补丁目标: " + where);
            }
            return method;
        }

        /// <summary>可选补丁用：找不到目标只 warning（游戏版本改签名时安全降级，不让插件加载失败）。</summary>
        private static MethodInfo FindOptional(string where, Type type, string name, params Type[] args)
        {
            if (type == null)
            {
                Plugin.Log.LogWarning("[MassDriver] 找不到类型，跳过可选补丁: " + where);
                return null;
            }
            MethodInfo method = AccessTools.Method(type, name, args);
            if (method == null)
            {
                Plugin.Log.LogWarning("[MassDriver] 找不到补丁目标，跳过（功能降级，不影响加载）: " + where);
            }
            return method;
        }

        private static HarmonyMethod Postfix(string name)
        {
            MethodInfo method = typeof(MassDriverPatches).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            return method == null ? null : new HarmonyMethod(method);
        }

        private static HarmonyMethod Prefix(string name)
        {
            MethodInfo method = typeof(MassDriverPatches).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            return method == null ? null : new HarmonyMethod(method);
        }

        // ------------------------------------------------------------------
        // A. PlanetFactory.InsertInto(int entityId, ...)：实体 ID 重载（保险；分拣器走 typed 重载）
        // ------------------------------------------------------------------
        private static void TryPatchInsertIntoEntity(Harmony harmony)
        {
            try
            {
                MethodInfo target = Find(
                    "PlanetFactory.InsertInto(int entityId,...)",
                    typeof(PlanetFactory),
                    "InsertInto",
                    typeof(int), typeof(int), typeof(int), typeof(byte), typeof(byte), typeof(byte).MakeByRefType());
                if (target == null)
                {
                    return;
                }
                HarmonyMethod prefix = Prefix(nameof(InsertIntoEntityPrefix));
                if (prefix == null)
                {
                    return;
                }
                harmony.Patch(target, prefix: prefix);
                Plugin.Log.LogInfo("[MassDriver] 已挂载 PlanetFactory.InsertInto(int) 前缀");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MassDriver] 挂载 InsertInto(int) 失败: " + ex);
            }
        }

        // ------------------------------------------------------------------
        // B. PlanetFactory.InsertInto(uint ioTargetTypedId, ...)：分拣器实际调用的重载
        // ------------------------------------------------------------------
        private static void TryPatchInsertIntoTyped(Harmony harmony)
        {
            try
            {
                MethodInfo target = Find(
                    "PlanetFactory.InsertInto(uint ioTargetTypedId,...)",
                    typeof(PlanetFactory),
                    "InsertInto",
                    typeof(uint), typeof(int), typeof(int), typeof(byte), typeof(byte), typeof(byte).MakeByRefType());
                if (target == null)
                {
                    return;
                }
                HarmonyMethod prefix = Prefix(nameof(InsertIntoTypedPrefix));
                if (prefix == null)
                {
                    return;
                }
                harmony.Patch(target, prefix: prefix);
                Plugin.Log.LogInfo("[MassDriver] 已挂载 PlanetFactory.InsertInto(uint) 前缀");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MassDriver] 挂载 InsertInto(uint) 失败: " + ex);
            }
        }

        // ------------------------------------------------------------------
        // C. FactorySystem.SetInserterInsertTarget：放开"目标 2706 的分拣器"的 careNeeds 过滤
        // ------------------------------------------------------------------
        private static void TryPatchSetInserterInsertTarget(Harmony harmony)
        {
            try
            {
                MethodInfo target = Find(
                    "FactorySystem.SetInserterInsertTarget",
                    typeof(FactorySystem),
                    "SetInserterInsertTarget",
                    typeof(int), typeof(int), typeof(int));
                if (target == null)
                {
                    return;
                }
                HarmonyMethod postfix = Postfix(nameof(SetInserterInsertTargetPostfix));
                if (postfix == null)
                {
                    return;
                }
                harmony.Patch(target, postfix: postfix);
                Plugin.Log.LogInfo("[MassDriver] 已挂载 FactorySystem.SetInserterInsertTarget 后缀");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MassDriver] 挂载 SetInserterInsertTarget 失败: " + ex);
            }
        }

        // ------------------------------------------------------------------
        // D. 每帧驱动：GameLogic.LogicFrame（主）+ GameMain.FixedUpdate（兜底）
        //
        // 为什么不再挂 FactorySystem.GameTick(long,bool)（v0.3 修正）：
        //   开启多线程工厂逻辑时（游戏默认），GameLogic.OnGameLogicFrame 的
        //   `case 1601` 只走 `FactorySystemFacilityGameTick_Parallel` →
        //   `_ejector_parallel`（直接调 EjectorComponent.InternalUpdate），
        //   单线程用的 `FactorySystem.GameTick(long,bool)` **根本不会被调用**，
        //   挂在上面的后缀永远不触发（实机已复现：注册/入库有日志、状态机零日志）。
        //   证据（GameFull.cs 行号）：
        //     • 255538  GameLogic.LogicFrame()               —— 每次逻辑帧一次（主线程）
        //     • 255555  threadController.LogicFrame()
        //     • 255707  case 1601:                           —— 工厂子系统的分派
        //     • 255710  FactorySystemFacilityGameTick();     —— 仅 threadCount<=1 时走
        //     • 259872  FactorySystemFacilityGameTick_Parallel(...)
        //     • 259634  reference2.InternalUpdate(power, timei, swarm, ...)  ← 多线程弹射器实际驱动处
        //     • 350202  GameMain.FixedUpdate() → 350224 logic.LogicFrame()
        // ------------------------------------------------------------------
        private static void TryPatchTickDrivers(Harmony harmony)
        {
            try
            {
                MethodInfo logicFrame = Find("GameLogic.LogicFrame", typeof(GameLogic), "LogicFrame");
                HarmonyMethod logicPostfix = Postfix(nameof(LogicFramePostfix));
                if (logicFrame != null && logicPostfix != null)
                {
                    harmony.Patch(logicFrame, postfix: logicPostfix);
                    Plugin.Log.LogInfo("[MassDriver] 已挂载 GameLogic.LogicFrame 后缀（每逻辑帧驱动，主线程）");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MassDriver] 挂载 GameLogic.LogicFrame 失败: " + ex);
            }
            try
            {
                MethodInfo fixedUpdate = Find("GameMain.FixedUpdate", typeof(GameMain), "FixedUpdate");
                HarmonyMethod fixedPostfix = Postfix(nameof(FixedUpdatePostfix));
                if (fixedUpdate != null && fixedPostfix != null)
                {
                    harmony.Patch(fixedUpdate, postfix: fixedPostfix);
                    Plugin.Log.LogInfo("[MassDriver] 已挂载 GameMain.FixedUpdate 后缀（兜底：LogicFrame 未生效时每帧补一次）");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[MassDriver] 挂载 GameMain.FixedUpdate 失败: " + ex);
            }
        }

        // ------------------------------------------------------------------
        // E. 取回接口：PlanetFactory.PickFrom（两个重载）
        //    原版弹射器分支要求 bulletCount > 5 才给帆；2706 恒为 0/1，玩家投错料时无法取回。
        //    这里对 2706 接管 PickFrom，从自定义缓冲取 1 件（帆或货物）。
        // ------------------------------------------------------------------
        private static void TryPatchPickFrom(Harmony harmony)
        {
            try
            {
                MethodInfo target = FindOptional(
                    "PlanetFactory.PickFrom(int entityId,...)",
                    typeof(PlanetFactory),
                    "PickFrom",
                    typeof(int), typeof(int), typeof(int), typeof(int[]), typeof(byte).MakeByRefType(), typeof(byte).MakeByRefType());
                HarmonyMethod prefix = Prefix(nameof(PickFromEntityPrefix));
                if (target != null && prefix != null)
                {
                    harmony.Patch(target, prefix: prefix);
                    Plugin.Log.LogInfo("[MassDriver] 已挂载 PlanetFactory.PickFrom(int) 前缀（从 2706 取回帆/货）");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 挂载 PickFrom(int) 失败（取回接口降级，不影响加载）: " + ex);
            }
            try
            {
                MethodInfo target = FindOptional(
                    "PlanetFactory.PickFrom(uint ioTargetTypedId,...)",
                    typeof(PlanetFactory),
                    "PickFrom",
                    typeof(uint), typeof(int), typeof(int), typeof(int[]), typeof(byte).MakeByRefType(), typeof(byte).MakeByRefType());
                HarmonyMethod prefix = Prefix(nameof(PickFromTypedPrefix));
                if (target != null && prefix != null)
                {
                    harmony.Patch(target, prefix: prefix);
                    Plugin.Log.LogInfo("[MassDriver] 已挂载 PlanetFactory.PickFrom(uint) 前缀（分拣器从 2706 取回帆/货）");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 挂载 PickFrom(uint) 失败（取回接口降级，不影响加载）: " + ex);
            }
        }

        // ------------------------------------------------------------------
        // B. 拆建筑返还缓冲：正常拆除走 TakeBackItemsInEntity（原版会把 ejector 里的 1 张帆退回），
        //    瞬间拆除/被敌人摧毁走 RemoveEntityWithComponents（原版不会退 ejector 子弹）→ 两条都要接。
        // ------------------------------------------------------------------
        private static void TryPatchDismantle(Harmony harmony)
        {
            try
            {
                MethodInfo target = FindOptional(
                    "PlanetFactory.TakeBackItemsInEntity",
                    typeof(PlanetFactory),
                    "TakeBackItemsInEntity",
                    typeof(Player), typeof(int));
                HarmonyMethod postfix = Postfix(nameof(TakeBackItemsInEntityPostfix));
                if (target != null && postfix != null)
                {
                    harmony.Patch(target, postfix: postfix);
                    Plugin.Log.LogInfo("[MassDriver] 已挂载 PlanetFactory.TakeBackItemsInEntity 后缀（正常拆除返还 2706 缓冲）");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 挂载 TakeBackItemsInEntity 失败（拆除返还降级，不影响加载）: " + ex);
            }
            try
            {
                MethodInfo target = FindOptional(
                    "PlanetFactory.RemoveEntityWithComponents",
                    typeof(PlanetFactory),
                    "RemoveEntityWithComponents",
                    typeof(int), typeof(bool));
                HarmonyMethod prefix = Prefix(nameof(RemoveEntityWithComponentsPrefix));
                if (target != null && prefix != null)
                {
                    harmony.Patch(target, prefix: prefix);
                    Plugin.Log.LogInfo("[MassDriver] 已挂载 PlanetFactory.RemoveEntityWithComponents 前缀（瞬间拆除/摧毁返还 2706 缓冲）");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 挂载 RemoveEntityWithComponents 失败（拆除返还降级，不影响加载）: " + ex);
            }
        }

        // ------------------------------------------------------------------
        // A. 工厂私有段（magic `MDRV`）：交给 Core/FactorySaveSection 统一容器
        //    容器是**唯一**挂 FactorySystem.Export/Import 的地方；本类只注册「怎么写 / 怎么读」。
        //    这样 2705/2706 两段的写出顺序固定、读侧按 magic 分派，与补丁注册时机无关
        //    （0.2.0 的顺序错位坏档根因见 Core/FactorySaveSection.cs 注释）。
        // ------------------------------------------------------------------
        internal static void RegisterFactorySaveSection()
        {
            try
            {
                FactorySaveSection.Register(
                    MassDriverSaveConsts.SaveMagic,
                    "MassDriver(2706)",
                    delegate(BinaryWriter w, FactorySystem fs)
                    {
                        if (!MassDriverConfig.Enabled)
                        {
                            return;
                        }
                        MassDriverSave.Write(w, fs);
                    },
                    delegate(BinaryReader r, FactorySystem fs)
                    {
                        string reason;
                        bool ok = MassDriverSave.TryRead(r, fs, out reason);
                        if (ok)
                        {
                            Plugin.Log.LogInfo("[MassDriver] 存档私有段：" + reason);
                        }
                        else
                        {
                            Plugin.Log.LogInfo("[MassDriver] 存档私有段未读取（" + reason + "），按空状态启动");
                        }
                    });
                // 同一进程内重新读档时，2706 的全局 DriverState 字典要先清掉本星球的残留；
                // 容器在解析任何特性段之前、且无论本档有没有 MDRV 段都会回调 → 也能覆盖「本档没存 2706 段」的情况。
                FactorySaveSection.RegisterImportBegin(delegate(FactorySystem fs)
                {
                    if (fs != null && fs.planet != null)
                    {
                        MassDriverCore.ClearPlanet(fs.planet.id);
                    }
                });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 注册工厂私有段失败（存档降级，不影响加载）: " + ex);
            }
        }

        // ------------------------------------------------------------------
        // 补丁方法（参数按名字与目标签名绑定）
        // ------------------------------------------------------------------

        private static bool InsertIntoEntityPrefix(
            PlanetFactory __instance,
            int entityId,
            int itemId,
            byte itemCount,
            byte itemInc,
            ref byte remainInc,
            bool __runOriginal,
            ref int __result)
        {
            if (!__runOriginal)
            {
                return true;
            }
            try
            {
                int accepted;
                byte localRemain;
                if (!MassDriverCore.TryInsert(__instance, entityId, itemId, itemCount, itemInc, out localRemain, out accepted))
                {
                    return true;
                }
                remainInc = localRemain;
                __result = accepted;
                return false;
            }
            catch (Exception ex)
            {
                MassDriverCore.LogErrorThrottled(0, "InsertIntoEntityPrefix", ex);
                return true;
            }
        }

        private static bool InsertIntoTypedPrefix(
            PlanetFactory __instance,
            uint ioTargetTypedId,
            int itemId,
            byte itemCount,
            byte itemInc,
            ref byte remainInc,
            bool __runOriginal,
            ref int __result)
        {
            if (!__runOriginal)
            {
                return true;
            }
            try
            {
                uint targetType = ioTargetTypedId & (uint)EFactoryIOTargetType.TypeMask;
                if (targetType != (uint)EFactoryIOTargetType.Ejector)
                {
                    return true;
                }
                int ejectorId = (int)(ioTargetTypedId & (uint)EFactoryIOTargetType.IdMask);
                if (ejectorId <= 0 || __instance == null || __instance.factorySystem == null || __instance.factorySystem.ejectorPool == null)
                {
                    return true;
                }
                FactorySystem fs = __instance.factorySystem;
                if (ejectorId >= fs.ejectorCursor || fs.ejectorPool[ejectorId].id != ejectorId)
                {
                    return true;
                }
                int entityId = fs.ejectorPool[ejectorId].entityId;
                int accepted;
                byte localRemain;
                if (!MassDriverCore.TryInsert(__instance, entityId, itemId, itemCount, itemInc, out localRemain, out accepted))
                {
                    return true;
                }
                remainInc = localRemain;
                __result = accepted;
                return false;
            }
            catch (Exception ex)
            {
                MassDriverCore.LogErrorThrottled(0, "InsertIntoTypedPrefix", ex);
                return true;
            }
        }

        private static void SetInserterInsertTargetPostfix(FactorySystem __instance, int inserterId, int insertTarget)
        {
            try
            {
                if (__instance == null || insertTarget <= 0 || inserterId <= 0)
                {
                    return;
                }
                PlanetFactory factory = __instance.factory;
                if (factory == null || factory.entityPool == null || insertTarget >= factory.entityCursor)
                {
                    return;
                }
                if (factory.entityPool[insertTarget].protoId != (short)MassDriverConsts.DriverItemId)
                {
                    return;
                }
                if (__instance.inserterPool == null || inserterId >= __instance.inserterCursor)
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
                    Plugin.Log.LogInfo(
                        "[MassDriver] 分拣器 " + inserterId + " 目标改为 2706：关闭 needs 过滤（允许输入帆与任意货物，具体收什么由质量驱动器决定）");
                }
            }
            catch (Exception ex)
            {
                MassDriverCore.LogErrorThrottled(0, "SetInserterInsertTargetPostfix", ex);
            }
        }

        private static void LogicFramePostfix()
        {
            MassDriverCore.OnLogicFrame();
        }

        private static void FixedUpdatePostfix()
        {
            MassDriverCore.OnFixedUpdate();
        }

        // ------------------------------------------------------------------
        // E. 取回接口（PickFrom）
        // ------------------------------------------------------------------

        private static bool PickFromEntityPrefix(
            PlanetFactory __instance,
            int entityId,
            int filter,
            int[] needs,
            ref byte stack,
            ref byte inc,
            bool __runOriginal,
            ref int __result)
        {
            if (!__runOriginal)
            {
                return true;
            }
            try
            {
                int itemId;
                byte localStack;
                byte localInc;
                if (!MassDriverCore.TryPickFrom(__instance, entityId, filter, needs, out itemId, out localStack, out localInc))
                {
                    return true;
                }
                stack = localStack;
                inc = localInc;
                __result = itemId;
                return false;
            }
            catch (Exception ex)
            {
                MassDriverCore.LogErrorThrottled(0, "PickFromEntityPrefix", ex);
                return true;
            }
        }

        private static bool PickFromTypedPrefix(
            PlanetFactory __instance,
            uint ioTargetTypedId,
            int filter,
            int[] needs,
            ref byte stack,
            ref byte inc,
            bool __runOriginal,
            ref int __result)
        {
            if (!__runOriginal)
            {
                return true;
            }
            try
            {
                uint targetType = ioTargetTypedId & (uint)EFactoryIOTargetType.TypeMask;
                if (targetType != (uint)EFactoryIOTargetType.Ejector)
                {
                    return true;
                }
                int ejectorId = (int)(ioTargetTypedId & (uint)EFactoryIOTargetType.IdMask);
                if (ejectorId <= 0 || __instance == null || __instance.factorySystem == null || __instance.factorySystem.ejectorPool == null)
                {
                    return true;
                }
                FactorySystem fs = __instance.factorySystem;
                if (ejectorId >= fs.ejectorCursor || fs.ejectorPool[ejectorId].id != ejectorId)
                {
                    return true;
                }
                int entityId = fs.ejectorPool[ejectorId].entityId;
                int itemId;
                byte localStack;
                byte localInc;
                if (!MassDriverCore.TryPickFrom(__instance, entityId, filter, needs, out itemId, out localStack, out localInc))
                {
                    return true;
                }
                stack = localStack;
                inc = localInc;
                __result = itemId;
                return false;
            }
            catch (Exception ex)
            {
                MassDriverCore.LogErrorThrottled(0, "PickFromTypedPrefix", ex);
                return true;
            }
        }

        // ------------------------------------------------------------------
        // B. 拆建筑 / 被摧毁时返还缓冲
        // ------------------------------------------------------------------

        private static void TakeBackItemsInEntityPostfix(PlanetFactory __instance, Player player, int entityId)
        {
            try
            {
                if (__instance == null || __instance.entityPool == null)
                {
                    return;
                }
                if (entityId <= 0 || entityId >= __instance.entityCursor || __instance.entityPool[entityId].id != entityId)
                {
                    return;
                }
                if (__instance.entityPool[entityId].protoId != (short)MassDriverConsts.DriverItemId)
                {
                    return;
                }
                // 原版 TakeBackItemsInEntity 里已经调过 TakeBackItems_Ejector，把 ejector.bulletCount=1 的
                // 那 1 张真帆退回玩家了 → 这里只退「缓冲帆 + 本次装填帆 - 那 1 张」
                MassDriverCore.RefundOnRemove(__instance, entityId, true);
            }
            catch (Exception ex)
            {
                MassDriverCore.LogErrorThrottled(0, "TakeBackItemsInEntityPostfix", ex);
            }
        }

        private static void RemoveEntityWithComponentsPrefix(PlanetFactory __instance, int id, bool returnItems)
        {
            try
            {
                if (__instance == null || __instance.entityPool == null)
                {
                    return;
                }
                if (id <= 0 || id >= __instance.entityCursor || __instance.entityPool[id].id != id)
                {
                    return;
                }
                if (__instance.entityPool[id].protoId != (short)MassDriverConsts.DriverItemId)
                {
                    return;
                }
                // 正常拆除路径：状态已在 TakeBackItemsInEntity 后缀里退还并注销 → 这里是 no-op。
                // 瞬间拆除 / 被敌人摧毁路径：ThrowItemsInEntity 不含 ejector 子弹，必须由我们整组退还。
                MassDriverCore.RefundOnRemove(__instance, id, returnItems);
            }
            catch (Exception ex)
            {
                MassDriverCore.LogErrorThrottled(0, "RemoveEntityWithComponentsPrefix", ex);
            }
        }

        // ------------------------------------------------------------------
        // A. 存档私有段 → 见本文件上方的 RegisterFactorySaveSection（由 Core/FactorySaveSection 容器统一读写）
        // ------------------------------------------------------------------
    }
}
