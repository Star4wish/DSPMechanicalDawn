using System;
using HarmonyLib;

namespace DSPMechDawn.Features.SuperCollider
{
    /// <summary>
    /// 超导粒子对撞机 Mk.II（2717）补丁层。
    ///
    /// 注意：这些补丁类由 Plugin.cs 的 `harmony.PatchAll(typeof(Plugin).Assembly)` 统一挂载，
    /// 不在这里重复 PatchAll。补丁体用 try/catch 包住，运行时异常只记日志、绝不影响主循环。
    ///
    /// `AssemblerComponent.SetRecipe` 签名（已用 ilspycmd 核实）= `void SetRecipe(int recpId, SignData[] signPool)`，
    /// 且 AssemblerComponent 只有这一个 SetRecipe 重载，故按方法名绑定无歧义。
    /// SetRecipe 会把 `recipeType = recipeProto.Type`；2717 的专属配方 Type=27，故本后置把 27 改写成
    /// Particle(5)，使 InternalUpdate 命中原版对撞机输出上限分支（productCounts * 19）。
    /// </summary>
    internal static class SuperColliderPatches
    {
        [HarmonyPatch(typeof(AssemblerComponent), "SetRecipe")]
        internal static class AssemblerSetRecipePatch
        {
            [HarmonyPostfix]
            private static void Postfix(ref AssemblerComponent __instance)
            {
                try
                {
                    if ((byte)__instance.recipeType == SuperColliderConsts.CustomRecipeType)
                    {
                        __instance.recipeType = ERecipeType.Particle;
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError("[SuperCollider] AssemblerComponent.SetRecipe 后置失败（已隔离）：" + e);
                }
            }
        }
    }
}
