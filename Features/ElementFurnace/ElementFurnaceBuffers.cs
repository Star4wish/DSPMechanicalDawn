using System;

namespace DSPMechDawn.Features.ElementFurnace
{
    /// <summary>
    /// 2713 的内部缓冲放大（设计 §10.5：输入每类 100 / 输出 200）。
    ///
    /// 为什么原版不够（反编译事实，GameFull.cs L25528-25544 / L25546-25692）：
    /// - 输入深度：`AssemblerComponent.UpdateNeeds` 里 `num2 = speedOverride*180/timeSpend + 1`（最小 2），
    ///   `needs[i] = served[i] < requireCounts[i]*num2 ? requires[i] : 0`
    ///   ⇒ 4× + 2.0s 配方时 num2 = 7，每类只囤 7 个生产周期（2× 原料 = 14 件），远低于设计的 100。
    /// - 输出上限：`InternalUpdate` 按 `recipeType` 分支；Type=20 落 `default` 分支
    ///   `produced[i] > productCounts[i]*19` ⇒ 双产物配方合计上限只有 19×2×2 ≈ 76（单产物 38）。
    ///
    /// 本类的做法（都是「只在 2713 上生效」的小侵入补丁，其它机器完全不受影响）：
    /// 1. **输入 100**：`UpdateNeeds` 后置补丁把 `needs[i]` 重新算成 `served[i] < 100 ? requires[i] : 0`。
    ///    `needs[]` 是数组引用，FactorySystem.GameTick 在 UpdateNeeds 之后才执行
    ///    `entityNeeds[entityId] = reference.needs`（GameFull.cs L990），所以分拣器读到的就是放大后的需求。
    /// 2. **输出 ≈200**：`SetRecipe` 后置补丁把 Type=20 专属配方的 `recipeType` 改写成原版 `Smelt`，
    ///    于是走原版 `produced[i] + productCounts[i] > 100` 分支 ⇒ 单产物上限 ≈100，
    ///    双产物（本 MOD 的多产出配方都是 2 产物）每个 ≈100、合计 ≈200（设计要的「所有产物总量 200」）。
    ///    `recipeType` 在引擎里只有 6 处消费者（反编译核对过）：化学动画分支、建造设置复制、
    ///    手动投料格数（Smelt 走 50×原料数，恰好也贴近设计的手动投料 100）、装配窗投料框容量（同上）。
    ///    没有一处校验「配方类型是否等于机器类型」，所以改写是安全的（详见 IMPLEMENTATION-20261110.md D 项）。
    ///
    /// 2713 的识别：AssemblerComponent 上没有 protoId，这里用 `speed == 10000 × 配置倍率`（默认 40000）判定，
    /// 兜底再认 `recipeType == 20`。原版没有 4× 的装配器（制造台 Mk.I/II/III = 7500/10000/15000、
    /// 重组式制造台 20000），所以 40000 在本 MOD 环境下唯一；若配置改了倍率，旧机台会被安全跳过（不放大，但也不出错）。
    /// </summary>
    internal static class ElementFurnaceBuffers
    {
        private static bool _loggedInput;
        private static bool _loggedOutput;
        private static bool _warnedException;

        /// <summary>2713 的 assemblerSpeed（10000 × 配置倍率；默认 4× = 40000）。</summary>
        internal static int FurnaceSpeed
        {
            get { return ElementFurnaceConsts.SpeedUnit * ElementFurnaceConfig.SpeedMultiplier; }
        }

        /// <summary>这台装配器是不是 2713（用 speed 判定；兜底认 recipeType==20）。</summary>
        internal static bool IsFurnaceAssembler(AssemblerComponent assembler)
        {
            if (assembler.recipeId <= 0 || assembler.recipeExecuteData == null)
            {
                return false;
            }
            if (assembler.speed == FurnaceSpeed || assembler.speedOverride == FurnaceSpeed)
            {
                return true;
            }
            return (byte)assembler.recipeType == ElementFurnaceConsts.CustomRecipeType;
        }

        /// <summary>
        /// `AssemblerComponent.UpdateNeeds` 后置：把输入需求改成「每类未满 <see cref="ElementFurnaceConfig.InputBufferPerType"/>
        /// 就一直要料」。只动 needs[]（数组引用，写回必然生效），不动 served/requireCounts。
        /// </summary>
        internal static void ApplyInputBuffer(ref AssemblerComponent assembler)
        {
            try
            {
                if (!ElementFurnaceConfig.Enabled || !ElementFurnaceConfig.LargeInputBuffer)
                {
                    return;
                }
                AssemblerComponent a = assembler;
                if (!IsFurnaceAssembler(a))
                {
                    return;
                }
                RecipeExecuteData data = a.recipeExecuteData;
                int[] requires = data.requires;
                int[] requireCounts = data.requireCounts;
                int[] served = a.served;
                int[] needs = a.needs;
                if (requires == null || requireCounts == null || served == null || needs == null)
                {
                    return;
                }

                int cap = ElementFurnaceConfig.InputBufferPerType;
                int count = requires.Length;
                if (count > served.Length)
                {
                    count = served.Length;
                }
                if (count > needs.Length)
                {
                    count = needs.Length;
                }
                if (count <= 0)
                {
                    return;
                }

                int wanted = 0;
                for (int i = 0; i < count; i++)
                {
                    bool want = served[i] < cap;
                    needs[i] = want ? requires[i] : 0;
                    if (want)
                    {
                        wanted++;
                    }
                }
                // needs[] 的其余槽位（> requires.Length）由原版已经写成 0，不必再动。

                if (!_loggedInput && wanted > 0 && ElementFurnaceConfig.VerboseLog)
                {
                    _loggedInput = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[元素熔炉] 输入缓冲放大生效：entity={0} speed={1}（= {2}×）每类上限 {3} 件（设计 §10.5 的 100）；" +
                        "实现 = UpdateNeeds 后置改写 needs[]（只影响 2713）。",
                        a.entityId, a.speed, a.speed / ElementFurnaceConsts.SpeedUnit, cap));
                }
            }
            catch (Exception e)
            {
                if (!_warnedException)
                {
                    _warnedException = true;
                    Plugin.Log.LogError("[元素熔炉] 输入缓冲放大异常（已隔离，后续同类不刷屏）：" + e);
                }
            }
        }

        /// <summary>
        /// `AssemblerComponent.SetRecipe` 后置：把 2713 的 Type=20 专属配方改写成原版 `Smelt` 类型，
        /// 从而走 `produced + productCounts > 100` 的产物上限分支（≈设计 §10.5 的输出 200）。
        /// 只改写 recipeType（组件里的运行期类型），不动 RecipeProto.Type，也不影响配方白名单/选择器。
        /// </summary>
        internal static void ApplyOutputBuffer(ref AssemblerComponent assembler)
        {
            try
            {
                if (!ElementFurnaceConfig.Enabled || !ElementFurnaceConfig.LargeOutputBuffer)
                {
                    return;
                }
                AssemblerComponent a = assembler;
                if (a.recipeId <= 0 || a.recipeExecuteData == null)
                {
                    return;
                }
                if ((byte)a.recipeType != ElementFurnaceConsts.CustomRecipeType)
                {
                    // 只有 Type=20 专属配方需要改写；Smelt 层配方本来就是 Smelt 分支。
                    return;
                }
                if (a.speed != FurnaceSpeed && a.speedOverride != FurnaceSpeed)
                {
                    // 不是 2713（防止别的机器误装 Type=20 配方时被改写）。
                    return;
                }
                assembler.recipeType = (ERecipeType)ElementFurnaceConsts.SmeltRecipeType;

                if (!_loggedOutput && ElementFurnaceConfig.VerboseLog)
                {
                    _loggedOutput = true;
                    int products = a.recipeExecuteData.productCounts == null ? 0 : a.recipeExecuteData.productCounts.Length;
                    Plugin.Log.LogInfo(string.Format(
                        "[元素熔炉] 输出缓冲放大生效：entity={0} 配方 {1} 的 recipeType " + ElementFurnaceConsts.CustomRecipeType + "→Smelt（走原版上限分支）。" +
                        "产物种类={2} ⇒ {3}（设计 §10.5 输出缓冲 200）。",
                        a.entityId, a.recipeId, products,
                        products <= 1 ? "单产物 ≈100 件" : "每产物 ≈100 件、合计 ≈" + (products * 100) + " 件"));
                }
            }
            catch (Exception e)
            {
                if (!_warnedException)
                {
                    _warnedException = true;
                    Plugin.Log.LogError("[元素熔炉] 输出缓冲放大异常（已隔离，后续同类不刷屏）：" + e);
                }
            }
        }
    }
}
