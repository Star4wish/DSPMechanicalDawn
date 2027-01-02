using System;
using System.Collections.Generic;
using DSPCore;

namespace DSPMechDawn
{
    /// <summary>
    /// 把本 MOD 新增的建筑放进建造快捷栏（DSPCore 0.3.0 原生多排建造栏）。
    ///
    /// 规则：
    ///   1. 第一排（row = 1）只在目标格确实空着时才用。占用以 LDB 里全部物品的 BuildIndex 实测为准
    ///      （原版建筑，以及其它 MOD 直接写 BuildIndex 的建筑都算占用），绝不顶掉已有建筑。
    ///   2. 第一排放不下（目标格被占、绑定被其它作者声明占用）时，落到 DSPCore 扩展行（第二排，row = 2），
    ///      从第 1 格起找第一个能写入的位置；不塞进第一排 11/12 这种没有 F1–F10 热键的格子。
    ///   3. 一律用作者默认绑定 + KeepExisting：别的 MOD 已声明的槽位主动让出。
    ///      玩家自己在建造栏上的重绑/清空走 DSPCore 玩家覆盖层，本 MOD 不再直接改写 UIBuildMenu.protos。
    ///
    /// 调用时机：DataFinalFixes（各 MOD 的 Data 注册已完成、物品 ID 已定，且仍处于加载期内）。
    /// </summary>
    internal static class BuildBarPlacement
    {
        private const string Tag = "[DSPCore/建造栏]";

        /// <summary>第一排按 F1–F10 十格计；11/12 虽有槽位但没有热键，不占用。</summary>
        private const int MaxRow1Index = 10;

        /// <summary>DSPCore 扩展行支持 1–12。</summary>
        private const int MaxIndex = 12;

        internal struct Entry
        {
            public int ItemId;
            public int Category;
            /// <summary>首选的第一排格位；0 表示该建筑直接进第二排。</summary>
            public int PreferredRow1Index;

            public Entry(int itemId, int category, int preferredRow1Index)
            {
                ItemId = itemId;
                Category = category;
                PreferredRow1Index = preferredRow1Index;
            }
        }

        /// <summary>
        /// 建筑 → 建造栏分类（1 电力 / 2 采集 / 5 生产 / 8 戴森球）。
        /// 第一排放不下的（电力、生产已满；戴森球第 10 格是分子装配枢纽）一律进第二排。
        /// </summary>
        internal static readonly Entry[] Entries = new Entry[]
        {
            new Entry(2710, 1, 10), // 黎明引擎 → 电力，第一排第 10 格
            new Entry(2711, 1, 0),  // 黎明之光 → 电力，第二排
            new Entry(2714, 2, 5),  // 无人机采矿基站 → 采集，第一排第 5 格
            new Entry(2716, 2, 6),  // 流体采集站 → 采集，第一排第 6 格
            new Entry(2705, 5, 0),  // 物质重组炉 → 生产，第二排
            new Entry(2713, 5, 0),  // 元素熔炉 → 生产，第二排
            new Entry(2706, 8, 9),  // 质量驱动器 → 戴森球，第一排第 9 格
            new Entry(2715, 8, 0),  // 引力弹弓 → 戴森球，第二排
            new Entry(2717, 5, 0), // 超导粒子对撞机 Mk.II → 生产，第二排
        };

        internal static void Apply()
        {
            ModContext mod = Plugin.Mod;
            if (mod == null)
            {
                Plugin.Log.LogWarning(Tag + " ModContext 不可用，跳过建造栏绑定。");
                return;
            }

            HashSet<int> row1Occupied = CollectRow1Occupancy();
            HashSet<int> assigned = new HashSet<int>();
            int onRow1 = 0;
            int onRow2 = 0;
            int failed = 0;

            for (int i = 0; i < Entries.Length; i++)
            {
                Entry e = Entries[i];
                ItemProto item = LDB.items != null ? LDB.items.Select(e.ItemId) : null;
                if (item == null)
                {
                    failed++;
                    Plugin.Log.LogError(string.Format("{0} 建筑 {1} 不在物品库中，跳过建造栏绑定。", Tag, e.ItemId));
                    continue;
                }

                bool bound = false;
                int row = 1;
                int index = e.PreferredRow1Index;

                if (index >= 1 && index <= MaxRow1Index &&
                    !row1Occupied.Contains(Key(e.Category, 1, index)) &&
                    !assigned.Contains(Key(e.Category, 1, index)))
                {
                    bound = mod.BindBuildBar(new BuildBarSlot(e.Category, 1, index), e.ItemId, BuildBarConflictPolicy.KeepExisting);
                    if (bound)
                    {
                        assigned.Add(Key(e.Category, 1, index));
                    }
                }

                if (!bound)
                {
                    row = 2;
                    for (int idx = 1; idx <= MaxIndex; idx++)
                    {
                        if (assigned.Contains(Key(e.Category, 2, idx)))
                        {
                            continue;
                        }
                        if (mod.BindBuildBar(new BuildBarSlot(e.Category, 2, idx), e.ItemId, BuildBarConflictPolicy.KeepExisting))
                        {
                            assigned.Add(Key(e.Category, 2, idx));
                            index = idx;
                            bound = true;
                            break;
                        }
                    }
                }

                if (!bound)
                {
                    failed++;
                    Plugin.Log.LogError(string.Format("{0} 建筑 {1}（分类 {2}）第一排与第二排均无可用槽位，未进建造栏。", Tag, e.ItemId, e.Category));
                    continue;
                }

                if (row == 1)
                {
                    onRow1++;
                }
                else
                {
                    onRow2++;
                }
                Plugin.Log.LogInfo(string.Format("{0} {1}（{2}）→ 分类 {3} 第 {4} 排第 {5} 格", Tag, item.name, e.ItemId, e.Category, row, index));
            }

            Plugin.Log.LogInfo(string.Format("{0} 绑定完成：第一排 {1} 座，第二排 {2} 座，失败 {3} 座。", Tag, onRow1, onRow2, failed));
        }

        /// <summary>按 LDB 里全部物品的 BuildIndex 采集第一排已被占用的槽位。</summary>
        private static HashSet<int> CollectRow1Occupancy()
        {
            HashSet<int> occupied = new HashSet<int>();
            ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
            if (all == null)
            {
                return occupied;
            }
            for (int i = 0; i < all.Length; i++)
            {
                ItemProto it = all[i];
                if (it == null || it.BuildIndex <= 0)
                {
                    continue;
                }
                int category = it.BuildIndex / 100;
                int index = it.BuildIndex % 100;
                if (category >= 1 && category <= 15 && index >= 1 && index <= MaxIndex)
                {
                    occupied.Add(Key(category, 1, index));
                }
            }
            return occupied;
        }

        private static int Key(int category, int row, int index)
        {
            return category * 10000 + row * 100 + index;
        }
    }
}
