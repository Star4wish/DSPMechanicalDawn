using System;
using System.Collections.Generic;
using System.Text;

namespace DSPMechDawn.Features.MaterialReformer
{
    /// <summary>
    /// 物品后继映射表：把全部已注册物品（含流体/气体，仅排除 1099 沙土与 StackSize<=0 的虚拟占位项）按 ItemProto.ID 升序排成一条链，
    /// 第 i 个 → 第 i+1 个，最后一个没有后继。
    ///
    /// 设计依据：spec-machines.md §5.2 / §7.15.2（"物品按 ID 升序，第 i 个 → 第 i+1 个已注册物品；
    /// 跨类跳变全部保留；本 MOD 物品也在表内"）。
    ///
    /// 生成时机：所有 ItemProto 加载完之后（CommonAPI onLoadingFinished 之后）惰性生成；
    /// 因为 LDBTool 的 MOD 物品是在 onLoadingFinished 之后 PostAdd 注入的，所以这里用
    /// "LDB.items.dataArray.Length 变化就重建" 的惰性策略，保证映射总是覆盖最终物品表，
    /// 且同一次游戏会话内一旦稳定就不再变化（不读存档、不持久化）。
    /// </summary>
    internal static class MaterialReformerMapping
    {
        private static readonly Dictionary<int, int> NextByItem = new Dictionary<int, int>();
        private static readonly List<int> OrderedItems = new List<int>();
        private static int _builtForLength = -1;
        private static int _generation;
        private static string _tableCache;
        private static int _tableCacheGeneration = -1;
        private static int _tableCacheCount = -1;
        private static int _tableCacheChinese = -1;

        /// <summary>当前映射的代次（每次重建 +1，仅用于日志/诊断）。</summary>
        internal static int Generation => _generation;

        /// <summary>映射对数量（= 有序物品数 - 1，最后一个物品无后继）。</summary>
        internal static int PairCount => NextByItem.Count;

        /// <summary>有序物品数量。</summary>
        internal static int ItemCount => OrderedItems.Count;

        /// <summary>
        /// 惰性确保映射已按当前物品表生成。每 tick 调用都安全（只在物品表长度变化时重建）。
        /// 返回是否在本调用里发生了重建。
        /// </summary>
        internal static bool EnsureBuilt()
        {
            try
            {
                if (LDB.items == null || LDB.items.dataArray == null)
                {
                    return false;
                }
                int length = LDB.items.dataArray.Length;
                if (length <= 0 || length == _builtForLength)
                {
                    return false;
                }
                if (Build(length))
                {
                    return true;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(MaterialReformerConsts.LogTag + " 生成映射表失败（已隔离，本 tick 跳过）：" + e);
            }
            return false;
        }

        /// <summary>强制重建（诊断/测试用）。</summary>
        internal static void Rebuild()
        {
            _builtForLength = -1;
            EnsureBuilt();
        }

        private static bool Build(int expectedLength)
        {
            ItemProto[] array = LDB.items.dataArray;
            List<int> ids = new List<int>(array.Length);
            for (int i = 0; i < array.Length; i++)
            {
                ItemProto proto = array[i];
                if (proto == null || proto.ID <= 0)
                {
                    continue;
                }
                // 排除无法作为实物流通货物的虚拟项（1099 沙土 / 堆叠上限<=0），其余全部物品（含流体/气体）纳入转化链。
                if (proto.ID == 1099 || proto.StackSize <= 0)
                {
                    continue;
                }
                ids.Add(proto.ID);
            }
            if (ids.Count < 2)
            {
                // 物品表还没加载全（主菜单/半初始化阶段），下一帧再来。
                return false;
            }
            ids.Sort();

            NextByItem.Clear();
            OrderedItems.Clear();
            OrderedItems.AddRange(ids);
            for (int i = 0; i < ids.Count - 1; i++)
            {
                NextByItem[ids[i]] = ids[i + 1];
            }
            _builtForLength = expectedLength;
            _generation++;

            Plugin.Log.LogInfo(string.Format(
                "{0} 后继映射表已生成（第 {1} 代）：全部物品 {2} 个，映射 {3} 对（物品 ID 升序逐个后继）。",
                MaterialReformerConsts.LogTag, _generation, ids.Count, NextByItem.Count));
            if (MaterialReformerConfig.VerboseLog)
            {
                LogSample();
            }
            return true;
        }

        /// <summary>查一个物品的后继；没有后继（表尾/不在表内）返回 false。</summary>
        internal static bool TryGetNext(int itemId, out int next)
        {
            if (NextByItem.Count == 0)
            {
                EnsureBuilt();
            }
            return NextByItem.TryGetValue(itemId, out next) && next > 0;
        }

        /// <summary>
        /// 该物品能否作为重组炉输入：
        /// 全部可流通物品（含流体/气体）、有后继（表尾不消耗）、且不是黎明核心（核心走核心缓冲，不进输入缓冲）。
        /// </summary>
        internal static bool CanConvert(int itemId, out int next)
        {
            next = 0;
            if (itemId <= 0 || itemId == MaterialReformerConsts.CoreItemId)
            {
                return false;
            }
            if (!TryGetNext(itemId, out next))
            {
                return false;
            }
            ItemProto proto = LDB.items.Select(itemId);
            if (proto == null || proto.ID == 1099 || proto.StackSize <= 0)
            {
                return false;
            }
            return true;
        }

        /// <summary>按 "物品 ID 升序" 输出前 n 对映射，便于日志确认链形是否正确。</summary>
        internal static void LogSample(int count = 24)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                int shown = 0;
                for (int i = 0; i < OrderedItems.Count - 1 && shown < count; i++)
                {
                    int from = OrderedItems[i];
                    int to = OrderedItems[i + 1];
                    if (shown > 0)
                    {
                        sb.Append(" | ");
                    }
                    sb.Append(from).Append("->").Append(to);
                    shown++;
                }
                Plugin.Log.LogInfo(string.Format(
                    "{0} 映射表抽样（共 {1} 对，按 ID 升序前 {2} 对）：{3}", MaterialReformerConsts.LogTag,
                    PairCount, shown, sb.ToString()));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(MaterialReformerConsts.LogTag + " 映射表抽样日志失败（不影响功能）：" + e.Message);
            }
        }

        /// <summary>
        /// 物品的本地化显示名（`ItemProto.name` 已按当前语言翻译）；空/未找到时退化为 `#id`。
        /// </summary>
        internal static string DisplayName(int itemId)
        {
            try
            {
                ItemProto proto = LDB.items != null ? LDB.items.Select(itemId) : null;
                if (proto != null && !string.IsNullOrEmpty(proto.name))
                {
                    return proto.name;
                }
            }
            catch
            {
            }
            return "#" + itemId;
        }

        /// <summary>只读映射表文本（UI 用）：前 count 对 + 总对数（设计 §8.4「只读映射表」）。</summary>
        internal static string DescribeTable(int count = 8)
        {
            if (OrderedItems.Count < 2)
            {
                return UiText.T("映射表未就绪（等待物品表加载）", "Mapping table not ready (waiting for item table)");
            }
            // 窗口每帧刷新都会取这张表：按「映射代次 + 条数 + 语言」缓存，避免每帧重建字符串与重复查物品名。
            int chinese = UiText.IsChinese() ? 1 : 0;
            if (_tableCache != null && _tableCacheGeneration == _generation
                && _tableCacheCount == count && _tableCacheChinese == chinese)
            {
                return _tableCache;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append(UiText.T("只读映射表（物品 ID 升序，共 ", "Read-only mapping table (item ID ascending, "));
            sb.Append(NextByItem.Count);
            sb.Append(UiText.T(" 对）：", " pairs):"));
            int shown = 0;
            for (int i = 0; i < OrderedItems.Count - 1 && shown < count; i++)
            {
                if (shown > 0)
                {
                    sb.Append("  ");
                }
                sb.Append(DisplayName(OrderedItems[i])).Append("→").Append(DisplayName(OrderedItems[i + 1]));
                shown++;
            }
            if (NextByItem.Count > shown)
            {
                sb.Append(" …");
            }
            _tableCache = sb.ToString();
            _tableCacheGeneration = _generation;
            _tableCacheCount = count;
            _tableCacheChinese = chinese;
            return _tableCache;
        }

        /// <summary>把某个物品在链上的位置描述成 "{from} -> {to}" / "表尾"，用于 UI 与日志（显示物品本地化名）。</summary>
        internal static string Describe(int itemId)
        {
            if (itemId <= 0)
            {
                return UiText.T("（无）", "(none)");
            }
            if (TryGetNext(itemId, out int next))
            {
                return DisplayName(itemId) + " -> " + DisplayName(next);
            }
            return DisplayName(itemId) + UiText.T("（表尾，无可转化目标）", " (end of table, no conversion target)");
        }
    }
}
