using System;

namespace DSPMechDawn
{
    /// <summary>
    /// v2.1：4 座自建建筑的「专用配方类型」。
    ///
    /// 背景（user 2026-11-16 需求）：2701/2702/2703/2704 原来直接复用原版
    /// <c>assemblerRecipeType</c>（Assemble/Smelt/Chemical），配方选择器里会出现
    /// 一大堆与机器定位无关的配方。这里按 ProjectOrbitalRing（POR）的做法，
    /// 给每台机器一个独立的自定义 <see cref="ERecipeType"/> 值，并把 MOD 侧
    /// 对应配方的 <c>RecipeProto.Type</c> 改成同一个值 —— UIRecipePicker 的原生
    /// 过滤条件是 <c>recipe.Type == prefabDesc.assemblerRecipeType</c>，因此每台
    /// 机器天然只看得到自己的配方，不需要额外 Harmony 补丁。
    ///
    /// 值分配（原版枚举只到 8，9–19 被 POR 占用，20 = 2713 元素熔炉，
    /// 21 = 2705 物质重组炉，本 MOD 从 22 起）：
    /// <list type="bullet">
    /// <item>22 = 2701 破碎机（破碎 / 球磨 / 筛分 / 选矿）</item>
    /// <item>23 = 2702 焦炉（洗选 / 焦化 / 干馏 / 石墨化）</item>
    /// <item>24 = 2703 电解槽（浸出 / 电解沉积 / 硫酸再生 / 萃取 / 生物浸出）</item>
    /// <item>25 = 2704 单晶炉（区熔 / 单晶）</item>
    /// </list>
    ///
    /// 注意：这里只改「建筑能吃什么类型」与「配方属于什么类型」，不注册
    /// <c>AssemblerRecipeSystem</c> 子模块（本 MOD 的 Plugin 没加载它）；
    /// LDBTool 的 <c>ProtoRegistry.RegisterRecipe(ERecipeType, ...)</c> 重载不会
    /// 校验类型是否已注册，自定义值直接透传给 <c>NewRecipeProto</c>。
    /// </summary>
    internal static class CustomRecipeTypes
    {
        /// <summary>2701 破碎机：破碎 / 球磨 / 筛分 / 选矿。</summary>
        internal const byte Crusher = 22;

        /// <summary>2702 焦炉：洗选 / 焦化 / 干馏 / 石墨化。</summary>
        internal const byte CokeOven = 23;

        /// <summary>2703 电解槽：浸出 / 电解沉积 / 硫酸再生 / 萃取 / 生物浸出。</summary>
        internal const byte Electrolyzer = 24;

        /// <summary>2704 单晶炉：区熔 / 单晶。</summary>
        internal const byte CrystalFurnace = 25;

        /// <summary>本 MOD 专用配方类型的取值范围（含端点）。</summary>
        internal const byte MinCustom = Crusher;
        internal const byte MaxCustom = CrystalFurnace;

        /// <summary>该类型值是否属于「4 座建筑专用类型」。</summary>
        internal static bool IsCustom(byte type)
        {
            return type >= MinCustom && type <= MaxCustom;
        }

        /// <summary>
        /// 建筑文档 ID → 专用配方类型。不是 4 座隔离建筑时返回 false
        /// （2705 的 21 与 2713 的 20 仍由各自特性维护，不在这里登记）。
        /// </summary>
        internal static bool TryGetRecipeType(int buildingDocId, out byte recipeType)
        {
            switch (buildingDocId)
            {
                case 2701: recipeType = Crusher; return true;
                case 2702: recipeType = CokeOven; return true;
                case 2703: recipeType = Electrolyzer; return true;
                case 2704: recipeType = CrystalFurnace; return true;
                default: recipeType = 0; return false;
            }
        }

        /// <summary>日志用中文名。</summary>
        internal static string Describe(byte type)
        {
            switch (type)
            {
                case Crusher: return "2701 破碎机";
                case CokeOven: return "2702 焦炉";
                case Electrolyzer: return "2703 电解槽";
                case CrystalFurnace: return "2704 单晶炉";
                default: return "未分配(" + type + ")";
            }
        }
    }
}
