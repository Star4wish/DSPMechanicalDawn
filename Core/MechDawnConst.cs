using System;

namespace DSPMechDawn
{
    internal static class MechDawnConst
    {
        internal const string Guid = "org.xcm.dsp.mechdawn";
        internal const string Name = "Mechanical Dawn";
        internal const string Version = "0.4.1";

        /// <summary>元素熔炉专属配方类型（文档 Type=20；引擎 ERecipeType 无此值，按自定义值使用）。</summary>
        internal const int ElementFurnaceRecipeType = 20;

        internal const string LocalizationPrefix = "MechDawn_";

        // ==================================================================
        // 运行期 ID：数据文件里直接写引擎可用的号段，不再做运行期映射
        // ==================================================================
        //
        // 历史：设计文档早期用 45xxx/46xxx 编号，运行期再映射成 6100+/8001+。
        // 〔0.4.1〕按用户要求去掉这层映射（副作用是 LDBTool.CustomID.cfg 会把 ID 钉回 46xxx，
        // 必须额外补丁纠正，日志噪音与排查成本都高）。现在：
        //   - 物品：`Data/GeneratedItems.cs` 直接写 6100–6197 / 2701–2713；
        //   - 配方：`Data/GeneratedRecipes.cs` 直接写 8001–8213，科技解锁清单同步为 8xxx；
        //     <12000 满足 IconSet 数组上限、<32767 满足存档/蓝图的 short。
        // 兼容性：0.2.1 以来运行期一直是 8xxx，**已发布存档不受影响**；
        //        旧版 LDBTool 配置里的 46xxx 残留由 `LDBToolIdCompat.PurgeStaleRecipeConfig()` 启动时清理。
        internal const int RuntimeRecipeIdBase = 8000;

        /// <summary>〔0.4.1〕配方 ID 已直接使用 8xxx，恒等映射（保留方法名供既有调用点复用）。</summary>
        internal static int MapRecipeId(int recipeId)
        {
            return recipeId;
        }

        /// <summary>〔0.4.1〕恒等映射（同上，保留给日志/调试调用点）。</summary>
        internal static int UnmapRecipeId(int recipeId)
        {
            return recipeId;
        }

        /// <summary>〔0.4.1〕物品 ID 同样已是运行期号段，恒等映射（保留给诊断调用点）。</summary>
        internal static int MapItemId(int itemId)
        {
            return itemId;
        }
    }
}
