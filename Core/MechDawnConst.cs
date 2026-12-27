using System;

namespace DSPMechDawn
{
    internal static class MechDawnConst
    {
        internal const string Guid = "org.xcm.dsp.mechdawn";
        internal const string Name = "Mechanical Dawn";
        internal const string Version = "0.15.0";

        /// <summary>元素熔炉专属配方运行期类型（0.3.0 起用独立旧式槽 26；数据表的 20 只是语义标记）。</summary>
        internal const int ElementFurnaceRecipeType = 26;

        internal const string LocalizationPrefix = "MechDawn_";

        // ==================================================================
        // ID 约定（0.8.1）：数据/文档/日志全部直接使用运行期 ID
        // ==================================================================
        //   物品：6100–6197（材料）、2701–2715（建筑；2701–2704 仅旧档兼容壳；2715 共享原版模型 72）
        //   配方：8001–8216（NewRecipes）+ 原版编辑 1/2/3/4/17/34/57/59/63/65/150/151
        //   科技：1905–1983
        // <12000 满足 IconSet 数组上限、<32767 满足存档/蓝图 short。
    }
}
