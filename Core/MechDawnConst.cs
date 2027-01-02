using System;

namespace DSPMechDawn
{
    internal static class MechDawnConst
    {
        internal const string Guid = "org.xcm.dsp.mechdawn";
        internal const string Name = "Mechanical Dawn";
        internal const string Version = "0.19.0";

        /// <summary>元素熔炉专属配方运行期类型（0.3.0 起用独立旧式槽 26；数据表的 20 只是语义标记）。</summary>
        internal const int ElementFurnaceRecipeType = 26;

        /// <summary>超导粒子对撞机 Mk.II 专属配方运行期类型（数据表 Type=27；暂存阶段映射为 ERecipeType.Particle=5）。</summary>
        internal const int SuperColliderRecipeType = 27;

        internal const string LocalizationPrefix = "MechDawn_";

        // ==================================================================
        // ID 约定（0.8.1）：数据/文档/日志全部直接使用运行期 ID
        // ==================================================================
        //   物品：6011（化工矩阵，EItemType.Matrix）、6100–6212（材料，其中 6201–6210 为化工材料、
        //         6211 增产剂 Mk.IV、6212 岩浆）、2705–2717（建筑；2715 共享原版模型 72，2716 克隆 2105 模型 710，
        //         2717 克隆 2310 模型 711）
        //   配方：8001–8283（NewRecipes）+ 原版编辑 40 条（1/2/3/4/14/15/17/22/25/27/34/49/55/56/57/59/63/64/65/72/73/75/77/81/83/86/91/93/102/109/110/113/114/116/118/119/120/124/150/151）
        //   科技：1905–2002（1993 为可选联动 DSP-MolecularHub）
        // <12000 满足 IconSet 数组上限、<32767 满足存档/蓝图 short。
    }
}
