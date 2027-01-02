using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DSPMechDawn.Features.DoubleOutput
{
    /// <summary>
    /// 产出翻倍特性：2317 化工厂 Mk.II / 2319 熔炉 Mk.III 的每个产能周期额外推进一份进度，
    /// 等效「产出翻倍」。实现为 Transpiler，在 `AssemblerComponent.InternalUpdate` 之前注入
    /// `ApplyDoubleOutput(factory, ref component, power)`。
    ///
    /// IL 取证（0.10.35.29151，已用 ilspycmd -il 逐处核实）：
    /// - `FactorySystem.GameTick(long time, bool isActive)`（实例方法）：2 处调用点，调用前四连推栈
    ///   `[ldloc.s 37(this, byref), ldloc.s 40(power), ldloc.1(productRegister), ldloc.2(consumeRegister)]`
    ///   与 `[ldloc.s 42(this), ldloc.s 44(power), ldloc.1, ldloc.2]`。factory 走 `ldarg.0 + ldfld FactorySystem::factory`。
    /// - `GameLogic._assembler_parallel(int32,int32,int32,int32)`：2 处调用点，
    ///   `[ldloc.s 23(this, byref), ldloc.s 26/27(power), ldloc.s 15(productRegister), ldloc.s 16(consumeRegister)]`。
    ///   factory 是 local 6（class PlanetFactory），通过 `ldloc.s 6 + ldfld PlanetFactory::entityAnimPool` 唯一识别。
    /// - local 37/42/23 都是 `AssemblerComponent&`（byref local），`ldloc.s` 推的是托管指针，
    ///   恰好作为 `ref AssemblerComponent` 实参克隆复用。
    ///
    /// 线程安全：ApplyDoubleOutput 运行在 `_assembler_parallel` 的并行 worker 里，只读
    /// `factory.entityPool[component.entityId].protoId` 与 `component.recipeExecuteData`，
    /// 只写自己持有的 `ref component`（并行各 worker 各占不同数组元素），无共享写入。
    /// </summary>
    internal static class DoubleOutputFeature
    {
        private const string Tag = "[DoubleOutput]";

        internal const int QuantumChemicalPlantItemId = 2317;
        internal const int NegentropySmelterItemId = 2319;

        public static void ApplyDoubleOutput(PlanetFactory factory, ref AssemblerComponent component, float power)
        {
            if (factory == null || factory.entityPool == null || !component.replicating) return;
            if (component.entityId <= 0 || component.entityId >= factory.entityPool.Length) return;
            int protoId = factory.entityPool[component.entityId].protoId;
            if (protoId != QuantumChemicalPlantItemId && protoId != NegentropySmelterItemId) return;
            RecipeExecuteData data = component.recipeExecuteData;
            if (data == null || !data.productive || data.timeSpend <= 0) return;
            component.extraTime += (int)(power * (float)component.extraSpeed)
                + (int)(power * (float)component.speedOverride * (float)data.extraTimeSpend / (float)data.timeSpend);
        }

        internal static void Install(Harmony harmony)
        {
            // [HarmonyPatch] Transpiler 类由 Plugin.cs 的 harmony.PatchAll 自动挂载，这里只记初始化。
            Plugin.Log.LogInfo(Tag + " 已初始化：2317 化工厂 Mk.II / 2319 熔炉 Mk.III 产出翻倍（Transpiler 自动挂载）。");
        }

        [HarmonyPatch(typeof(FactorySystem), "GameTick", new Type[] { typeof(long), typeof(bool) })]
        internal static class GameTickPatch
        {
            [HarmonyTranspiler]
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                CodeInstruction[] factoryLoad = new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(FactorySystem), "factory"))
                };
                return PatchInternalUpdateCalls(instructions, "FactorySystem.GameTick", factoryLoad);
            }
        }

        [HarmonyPatch(typeof(GameLogic), "_assembler_parallel", new Type[] { typeof(int), typeof(int), typeof(int), typeof(int) })]
        internal static class AssemblerParallelPatch
        {
            [HarmonyTranspiler]
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
                CodeInstruction factoryLoadInstr = FindFactoryLoad(codes);
                if (factoryLoadInstr == null)
                {
                    Plugin.Log.LogError(Tag + " GameLogic._assembler_parallel 未找到 factory 局部变量（entityAnimPool 的 ldloc 前驱），产出翻倍未注入！");
                    return codes;
                }
                CodeInstruction[] factoryLoad = new CodeInstruction[]
                {
                    new CodeInstruction(factoryLoadInstr.opcode, factoryLoadInstr.operand)
                };
                return PatchInternalUpdateCalls(codes, "GameLogic._assembler_parallel", factoryLoad);
            }
        }

        /// <summary>
        /// 在每处 `AssemblerComponent.InternalUpdate` 调用之前注入
        /// `[factoryLoad..., ldloc.s(this), ldloc.s(power), call ApplyDoubleOutput]`。
        /// 采用「先收集调用点、再从后往前插入」避免索引漂移；命中 0 处则 LogError（绝不静默）。
        /// </summary>
        private static IEnumerable<CodeInstruction> PatchInternalUpdateCalls(
            IEnumerable<CodeInstruction> instructions, string methodName, CodeInstruction[] factoryLoad)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            MethodInfo internalUpdate = AccessTools.Method(typeof(AssemblerComponent), "InternalUpdate");
            MethodInfo apply = AccessTools.Method(typeof(DoubleOutputFeature), nameof(ApplyDoubleOutput));

            List<int> callIndices = new List<int>();
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].opcode == OpCodes.Call && ReferenceEquals(codes[i].operand, internalUpdate))
                {
                    callIndices.Add(i);
                }
            }

            for (int c = callIndices.Count - 1; c >= 0; c--)
            {
                int idx = callIndices[c];
                if (idx < 4)
                {
                    Plugin.Log.LogError(Tag + " " + methodName + " 调用点 " + idx + " 之前不足 4 条指令，跳过该处。");
                    continue;
                }
                CodeInstruction thisInstr = codes[idx - 4];
                CodeInstruction powerInstr = codes[idx - 3];

                List<CodeInstruction> block = new List<CodeInstruction>(factoryLoad.Length + 3);
                for (int k = 0; k < factoryLoad.Length; k++)
                {
                    block.Add(new CodeInstruction(factoryLoad[k].opcode, factoryLoad[k].operand));
                }
                block.Add(new CodeInstruction(thisInstr.opcode, thisInstr.operand));
                block.Add(new CodeInstruction(powerInstr.opcode, powerInstr.operand));
                block.Add(new CodeInstruction(OpCodes.Call, apply));
                block[0].MoveLabelsFrom(thisInstr);
                block[0].MoveBlocksFrom(thisInstr);
                codes.InsertRange(idx - 4, block);
            }

            if (callIndices.Count == 0)
            {
                Plugin.Log.LogError(Tag + " " + methodName + " 未找到 AssemblerComponent.InternalUpdate 调用点（0 处），产出翻倍未注入！");
            }
            else
            {
                Plugin.Log.LogInfo(Tag + " " + methodName + " 产出翻倍已注入：" + callIndices.Count + " 处调用点。");
            }
            return codes;
        }

        /// <summary>在 _assembler_parallel 中定位 factory 局部变量：`ldloc* + ldfld PlanetFactory::entityAnimPool` 的唯一前驱。</summary>
        private static CodeInstruction FindFactoryLoad(List<CodeInstruction> codes)
        {
            FieldInfo entityAnimPool = AccessTools.Field(typeof(PlanetFactory), "entityAnimPool");
            for (int i = 0; i < codes.Count - 1; i++)
            {
                if (codes[i + 1].opcode == OpCodes.Ldfld && ReferenceEquals(codes[i + 1].operand, entityAnimPool))
                {
                    CodeInstruction instr = codes[i];
                    if (instr.opcode == OpCodes.Ldloc_S || instr.opcode == OpCodes.Ldloc
                        || instr.opcode == OpCodes.Ldloc_0 || instr.opcode == OpCodes.Ldloc_1
                        || instr.opcode == OpCodes.Ldloc_2 || instr.opcode == OpCodes.Ldloc_3)
                    {
                        return instr;
                    }
                }
            }
            return null;
        }
    }
}
