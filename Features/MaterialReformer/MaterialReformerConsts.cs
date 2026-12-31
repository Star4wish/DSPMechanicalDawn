using System.Globalization;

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

        /// <summary>无限科技「物质重组速度」的科技 ID（升级页 3993 旁，ID ≥ 2000 时 page=1）。</summary>
        internal const int SpeedTechId = 3994;

        /// <summary>旧版速度科技 ID：存档迁移用（导入时迁到 3994 并删除旧键）。</summary>
        internal const int LegacySpeedTechId = 1982;

        /// <summary>每级转化速度加成（加算）：+10% / 级。</summary>
        internal const double SpeedPerTechLevel = 0.10;

        /// <summary>最高等级（与原版无限科技一致 10000 级）。</summary>
        internal const int SpeedMaxLevel = 10000;

        /// <summary>
        /// 速度科技的基准等级：科技数据 `Level=1`、`HashNeeded=0`，首级需要 14.4M 哈希，
        /// 之后每级 +14.4M。`curLevel=1` 表示已完成 0 级速度加成（1.00×），
        /// `curLevel=2` 表示已完成 1 级（1.10×），依此类推。加成按已完成等级加算。
        /// </summary>
        internal const int SpeedTechBaseLevel = 1;

        /// <summary>增产剂等级上限（`Cargo.accTableMilli` 长度 11，索引 0–10）。</summary>
        internal const int ProliferatorMaxLevel = 10;

        /// <summary>
        /// 基础运行功率 20 MW（prefab 初始值）；引擎按 tick 计能量：20 000 000 / 60 = 333333。
        /// 方案 v3.0 §2.6：运行功耗随有效速度倍率**线性**缩放，运行时每实体的
        /// `PowerConsumerComponent.workEnergyPerTick` 由 AlignPowerConsumer 写成
        /// `ScaleWorkEnergyPerTick(有效倍率)`；prefabDesc 仍保持本基础值。
        /// </summary>
        internal const long WorkEnergyPerTick = 333333L;

        /// <summary>
        /// 停机（待机）功率按 1/10 计，约 2 MW。方案 v3.0 只要求运行功耗随速度缩放，
        /// 待机不缩放（保持 33333/tick = 1,999,980 W ≈ 2 MW；注意 240 kW 是 2713 的待机值，不适用于 2705）。
        /// </summary>
        internal const long IdleEnergyPerTick = 33333L;

        /// <summary>缩放上限保护：SetRequiredEnergy 内会做 work*permillage/1000，避免极端倍率溢出 long。</summary>
        internal const long MaxWorkEnergyPerTick = long.MaxValue / 1000L;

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

        // ────────────────────────────〔v3.0 §2.6〕运行功耗线性缩放 ────────────────────────────

        /// <summary>
        /// 有效速度倍率 → 每 tick 运行耗能（J/tick）。**决策：线性**，即
        /// `work = round(baseWork × speedMultiplier)`（四舍五入到整数、下限 baseWork）。
        /// 有效倍率来源见 MaterialReformerLogic.GetEffectiveSpeedMultiplier：
        /// `（1 + 0.10 × 3994 科技等级） × （1 + Cargo.accTableMilli[当前原料的平均增产剂等级]）`。
        /// 待机功耗 IdleEnergyPerTick 不参与缩放。
        /// </summary>
        internal static long ScaleWorkEnergyPerTick(double speedMultiplier)
        {
            if (double.IsNaN(speedMultiplier) || speedMultiplier < 1.0)
            {
                speedMultiplier = 1.0; // 下限：不低于基础 20 MW
            }
            double scaled = WorkEnergyPerTick * speedMultiplier;
            if (double.IsInfinity(scaled) || scaled > MaxWorkEnergyPerTick)
            {
                scaled = MaxWorkEnergyPerTick;
            }
            long value = (long)(scaled + 0.5);
            return value < WorkEnergyPerTick ? WorkEnergyPerTick : value;
        }

        /// <summary>有效速度倍率对应的运行功率（MW）= 缩放后的每 tick 能量 × 60 / 1e6。</summary>
        internal static double WorkPowerMw(double speedMultiplier)
        {
            return ScaleWorkEnergyPerTick(speedMultiplier) * 60.0 / 1000000.0;
        }

        /// <summary>
        /// 有效速度倍率对应的运行功率数字文本（不含单位，例："20" / "26.2"）。
        /// 供 MaterialReformerUI 现有写法 `powerMW + " MW"` 直接替换静态表达式；本文件不改 UI。
        /// </summary>
        internal static string FormatPowerMWNumber(double speedMultiplier)
        {
            return WorkPowerMw(speedMultiplier).ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 有效速度倍率对应的运行功率文本（含单位，例："20 MW" / "26.2 MW"），供日志/文案显示。
        /// </summary>
        internal static string FormatPowerMW(double speedMultiplier)
        {
            return FormatPowerMWNumber(speedMultiplier) + " MW";
        }
    }
}
