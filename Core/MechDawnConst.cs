using System;

namespace DSPMechDawn
{
    internal static class MechDawnConst
    {
        internal const string Guid = "org.xcm.dsp.mechdawn";
        internal const string Name = "Mechanical Dawn";
        internal const string Version = "0.3.4";

        /// <summary>元素熔炉专属配方类型（文档 Type=20；引擎 ERecipeType 无此值，按自定义值使用）。</summary>
        internal const int ElementFurnaceRecipeType = 20;

        internal const string LocalizationPrefix = "MechDawn_";

        // ==================================================================
        // 运行期 ID 映射：设计文档里的 45xxx/46xxx 不能直接当引擎数组下标用
        // ==================================================================
        //
        // 物品：引擎 `ItemProto.InitItemIndices()` 用 new int[12000] 按物品 ID 直接索引，
        //       所以 45001–45098 在运行期映射为 6100 + (文档ID − 45001)（见 Injector.RegisterItems）。
        //
        // 配方：引擎 `IconSet.Create()` 里
        //         recipeIconIndex = new uint[12000];
        //         recipeIconIndex[recipe.ID] = ...;        // ← 46xxx 直接越界 → IndexOutOfRangeException
        //       且 `signalIconIndex[recipe.ID + 20000]` 只有 60000 长度；
        //       另外 `AssemblerComponent` / `BlueprintBuilding` 用 short 存 recipeId（必须 < 32767）。
        //       因此 46000–46999 在运行期映射为 8000 + (文档ID − 46000) = 8001–8999
        //       （当前实际用到 46213 → 8213；<12000 满足 IconSet，<32767 满足存档/蓝图，+20000 仍 <60000）。
        //       映射编译期固定、存档安全；文档/总表仍按 46xxx 描述，UI/日志里看到的是运行期 ID。
        internal const int DocItemIdMin = 45001;
        internal const int DocItemIdMax = 45098;
        internal const int RuntimeItemIdBase = 6100;

        internal const int DocRecipeIdMin = 46000;
        internal const int DocRecipeIdMax = 46999;
        internal const int RuntimeRecipeIdBase = 8000;

        /// <summary>文档配方 ID（46xxx）→ 运行期配方 ID（8001–8999；当前使用到 8213）。非 46xxx 原样返回。</summary>
        internal static int MapRecipeId(int docRecipeId)
        {
            if (docRecipeId >= DocRecipeIdMin && docRecipeId <= DocRecipeIdMax)
            {
                return RuntimeRecipeIdBase + (docRecipeId - DocRecipeIdMin);
            }
            return docRecipeId;
        }

        /// <summary>运行期配方 ID → 文档配方 ID（仅用于日志/调试显示，非 46xxx 原样返回）。</summary>
        internal static int UnmapRecipeId(int runtimeRecipeId)
        {
            if (runtimeRecipeId > RuntimeRecipeIdBase
                && runtimeRecipeId <= RuntimeRecipeIdBase + (DocRecipeIdMax - DocRecipeIdMin))
            {
                return DocRecipeIdMin + (runtimeRecipeId - RuntimeRecipeIdBase);
            }
            return runtimeRecipeId;
        }

        /// <summary>文档物品 ID（45xxx）→ 运行期物品 ID（6100–6197）。非 45xxx 原样返回。</summary>
        internal static int MapItemId(int docItemId)
        {
            if (docItemId >= DocItemIdMin && docItemId <= DocItemIdMax)
            {
                return RuntimeItemIdBase + (docItemId - DocItemIdMin);
            }
            return docItemId;
        }
    }
}
