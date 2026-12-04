namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 2705 物质重组炉的全部常量（数值依据见 NOTES.md「文档依据」一节）。
    /// 注意：设计文档/规格里写的 45090 等是 DocId，游戏运行时 ItemProto.ID 是另一套号段，
    /// 本文件一律用运行时 ID（由 Data/GeneratedItems.cs 的 ItemDef 决定）。
    /// </summary>
    internal static class MaterialReformerConsts
    {
        internal const string LogTag = "[MaterialReformer]";

        /// <summary>物质重组炉的建筑物品 ID（运行时）。</summary>
        internal const int BuildingId = 2705;

        /// <summary>物质重组炉的模型 ID（用于同步 LDB.models 的 PrefabDesc）。</summary>
        internal const int BuildingModelId = 704;

        /// <summary>黎明核心的运行时物品 ID（ItemDef.DocId = 45090）。</summary>
        internal const int CoreItemId = 6189;

        /// <summary>
        /// 自定义装配器配方类型：只用来把建筑变成「装配器」拿组件/缓冲/UI，不注册任何该类型配方。
        /// 选 21 是为了和 2713 元素熔炉的 20 错开，且都落在 ERecipeType 枚举之外（default 分支）。
        /// </summary>
        internal const ERecipeType CustomRecipeType = (ERecipeType)21;

        /// <summary>输入缓冲容量（件，混装）。</summary>
        internal const int InputCapacity = 100;

        /// <summary>输出缓冲容量（件，混装）。</summary>
        internal const int OutputCapacity = 100;

        /// <summary>黎明核心缓冲容量（件）。</summary>
        internal const int CoreCapacity = 10;

        /// <summary>每转化多少件消耗 1 个黎明核心。</summary>
        internal const int CorePerBatch = 8;

        /// <summary>单件转化耗时（tick）。60 tick = 1.0s，即 60 件/分。</summary>
        internal const int TicksPerItem = 60;

        // ────────────────────────────〔0.5.0 #12〕无限科技 + 增产剂提速 ────────────────────────────

        /// <summary>无限科技「物质重组速度」的科技 ID（文档/运行期同号；1905–1993 内未被占用）。</summary>
        internal const int SpeedTechId = 1982;

        /// <summary>每级转化速度加成（加算）：+10% / 级。</summary>
        internal const double SpeedPerTechLevel = 0.10;

        /// <summary>最高等级（与原版无限科技一致 10000 级）。</summary>
        internal const int SpeedMaxLevel = 10000;

        /// <summary>
        /// 速度加成的基准等级：本科技从 **0 级**开始（初始倍率 1.00×），加成 = curLevel × 10%（加算）。
        /// 成本曲线用 `HashNeeded=14400000 + LevelCoef1=14400000` 复刻原版 3904 的首级 14.4M、每级 +14.4M。
        /// </summary>
        internal const int SpeedTechBaseLevel = 0;

        /// <summary>增产剂等级上限（`Cargo.accTableMilli` 长度 11，索引 0–10）。</summary>
        internal const int ProliferatorMaxLevel = 10;

        /// <summary>设计功率 20 MW；引擎按 tick 计能量：20 000 000 / 60 = 333333。</summary>
        internal const long WorkEnergyPerTick = 333333L;

        /// <summary>停机（待机）功率按 1/10 计，约 2 MW。</summary>
        internal const long IdleEnergyPerTick = 33333L;

        /// <summary>
        /// 工厂私有段的 featureMagic（"MRFN"）：由 `Core/FactorySaveSection` 容器在 `MDSE` 段内识别本特性
        /// （容器按 magic 分派读写，见 Core/IMPLEMENTATION-工厂存档容器.md）。
        /// </summary>
        internal const uint SaveMagic = 0x4D52464E;

        /// <summary>存档私有段版本号（v2 = 增加增产剂追踪字段）。</summary>
        internal const byte SaveVersion = 2;

        /// <summary>可读取的最低存档段版本（v1 旧档仍可读，增产剂追踪为空）。</summary>
        internal const byte SaveVersionMin = 1;

        /// <summary>单次逻辑推进最多处理的转化件数，防止极端 dt（读档/长时间卡顿）爆循环。</summary>
        internal const int MaxConversionsPerTick = 200;
    }
}
