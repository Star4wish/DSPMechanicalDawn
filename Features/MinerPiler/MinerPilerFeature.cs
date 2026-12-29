using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DSPMechDawn.Features.MinerPiler
{
    /// <summary>
    /// 〔#7〕堆叠科技（GameHistoryData.stationPilerLevel，1..4）同步赋予
    /// 采矿机（2301）、抽水机（2306）与原油萃取站（2307）自动堆叠输出能力。
    ///
    /// 原版大型采矿机（2316）走 StationComponent.UpdateOutputSlots，已按 stationPilerLevel 输出；
    /// 其余三类均走 MinerComponent.InternalUpdate，末尾仅在单机速率超过 1800/min 倍数时提高堆叠数。
    /// 本补丁只替换该唯一一处 PlanetFactory.InsertInto 调用为 InsertIntoStacked：
    ///   - 目标堆叠数 = max(原版欲输出数量, clamp(stationPilerLevel, 1, 4))；
    ///   - 缓存不足目标堆叠数时暂存等待攒满（矿脉枯竭的尾料立即吐出，避免卡死）；
    ///   - 兼容单线程与多线程工厂逻辑（仅读取 int 字段 stationPilerLevel）。
    /// </summary>
    internal static class MinerPilerFeature
    {
        private const string Tag = "[MinerPiler]";

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            try
            {
                MethodInfo target = AccessTools.Method(typeof(MinerComponent), "InternalUpdate", new Type[]
                {
                    typeof(PlanetFactory),
                    typeof(VeinData[]),
                    typeof(float),
                    typeof(float),
                    typeof(float),
                    typeof(int[])
                });
                if (target == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到 MinerComponent.InternalUpdate，跳过堆叠输出补丁。");
                    return;
                }
                MethodInfo transpiler = AccessTools.Method(typeof(MinerPilerFeature), nameof(Transpiler));
                harmony.Patch(target, transpiler: new HarmonyMethod(transpiler));
                Plugin.Log.LogInfo(Tag + " 已挂载 MinerComponent.InternalUpdate 堆叠输出 Transpiler（跟随 stationPilerLevel 1..4）。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 安装失败（已隔离）：" + ex);
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo origInsertInto = AccessTools.Method(typeof(PlanetFactory), "InsertInto", new Type[]
            {
                typeof(int),
                typeof(int),
                typeof(int),
                typeof(byte),
                typeof(byte),
                typeof(byte).MakeByRefType()
            });
            MethodInfo replacement = AccessTools.Method(typeof(MinerPilerFeature), nameof(InsertIntoStacked));

            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            int patched = 0;
            if (origInsertInto != null && replacement != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if ((ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Call)
                        && origInsertInto.Equals(ci.operand))
                    {
                        list[i] = new CodeInstruction(OpCodes.Call, replacement);
                        list.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
                        patched++;
                        i++;
                    }
                }
            }
            if (patched != 1)
            {
                Plugin.Log.LogError(Tag + " MinerComponent.InternalUpdate 中 InsertInto 匹配次数异常：" + patched + "（预期 1）。");
            }
            return list;
        }

        internal static int InsertIntoStacked(
            PlanetFactory factory,
            int insertTarget,
            int offset,
            int itemId,
            byte vanillaCount,
            byte inc,
            out byte remainInc,
            ref MinerComponent miner)
        {
            remainInc = inc;
            if (factory == null || insertTarget <= 0 || itemId <= 0 || miner.productCount <= 0)
            {
                return 0;
            }
            int techStack = 1;
            GameHistoryData history = GameMain.history;
            if (history != null)
            {
                techStack = history.stationPilerLevel;
            }
            if (techStack < 1) techStack = 1;
            else if (techStack > 4) techStack = 4;

            int targetStack = vanillaCount > techStack ? vanillaCount : techStack;
            if (targetStack > 4) targetStack = 4;

            // 仅在攒满 targetStack 时一次性输出（矿脉已空时吐出尾料，防止最后 1–3 个卡在缓存里）。
            int sendCount;
            if (miner.productCount >= targetStack)
            {
                sendCount = targetStack;
            }
            else if (miner.type == EMinerType.Vein && miner.veinCount <= 0)
            {
                sendCount = miner.productCount < 4 ? miner.productCount : 4;
            }
            else
            {
                return 0;
            }

            return factory.InsertInto(insertTarget, offset, itemId, (byte)sendCount, inc, out remainInc);
        }
    }
}
