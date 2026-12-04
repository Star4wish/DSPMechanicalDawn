using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 〔0.5.0 · #14〕建造快捷栏（BuildIndex）运行期分配器。
    ///
    /// 引擎事实（`_ref/UIBuildMenu.cs.txt` / GameFull.cs:384211）：
    ///   `UIBuildMenu.StaticLoad()`：`buildIndex = cat*100 + idx`，**只有 `cat &lt;= 15 &amp;&amp; idx &lt;= 12` 才收**，
    ///   其余静默丢弃。我们 5 座 MOD 建筑原来的 `BuildIndex = 811..819`（cat8 idx11..19）里只有
    ///   811/812 能进栏，813..819 全部被丢掉 —— 这就是「建筑不在建造栏/放到空按钮位」的根因。
    ///
    /// 本类做两件事：
    ///   1) `Apply()`：扫描**全部 ItemProto.BuildIndex** 的占用（含 BuildBarTool 第二行伪位
    ///      `cat*100+idx+20`），把 5 座建筑分配到目标分类的空槽；目标槽被占就回退到**同分类第一个空槽**，
    ///      结果写日志。数据层（`Data/GeneratedItems.cs`）由 data-engineer 改成同一套初始值，这里兜底纠正。
    ///   2) 在 `UIBuildMenu.StaticLoad` 前挂钩（prefix）：保证原版建栏读取时看到的是分配后的值；
    ///      并在初始化完成后清空 `protos` 缓存重跑一次，让 UI 立刻刷新。
    ///
    /// 只写 `ItemProto.BuildIndex`（公有字段）与 `UIBuildMenu` 的静态缓存，不碰任何其它 MOD 的文件。
    /// </summary>
    internal static class BuildBarSlots
    {
        /// <summary>一条分配意图：物品 ID、首选 BuildIndex、用途说明。</summary>
        private struct Want
        {
            internal int ItemId;
            internal int Preferred;
            internal string Reason;
        }

        /// <summary>
        /// 5 座 MOD 建筑的目标槽位（Lead 2026-11-29 口径）：
        ///   2706 质量驱动器 → 304（cat3「运输」idx4）
        ///   2713 元素熔炉   → 805（cat8「COSMO」idx5；6007 分子装配枢纽占 810）
        ///   2705 物质重组炉 → 509（cat5）
        ///   2710 黎明引擎   → 110（cat1）
        ///   2711 黎明之光   → 111（cat1）
        /// </summary>
        private static readonly Want[] Wants = new Want[]
        {
            new Want { ItemId = 2706, Preferred = 304, Reason = "质量驱动器 → 运输类" },
            new Want { ItemId = 2713, Preferred = 805, Reason = "元素熔炉 → COSMO 类" },
            new Want { ItemId = 2705, Preferred = 509, Reason = "物质重组炉" },
            new Want { ItemId = 2710, Preferred = 110, Reason = "黎明引擎" },
            new Want { ItemId = 2711, Preferred = 111, Reason = "黎明之光" },
        };

        private const int MaxCategory = 15;
        private const int MaxFirstRowIndex = 12;
        /// <summary>BuildBarTool 等 MOD 用 `cat*100+idx+20` 表示「第二行」的伪位。</summary>
        private const int SecondRowBase = 20;
        private const int SecondRowMax = 32;

        private static bool _applied;
        private static string _summary = "(未分配)";

        /// <summary>上一次分配的摘要（供 devcmd/日志查看）。</summary>
        internal static string Summary
        {
            get { return _summary; }
        }

        [HarmonyPatch(typeof(UIBuildMenu), "StaticLoad")]
        internal static class StaticLoadPrefix
        {
            [HarmonyPrefix]
            private static void Prefix()
            {
                try
                {
                    Apply();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[BuildBar] StaticLoad 前缀分配失败（已隔离，用数据层原值）：" + ex.Message);
                }
            }
        }

        /// <summary>
        /// 执行分配（幂等）。返回值 = 本次是否有改动。
        /// </summary>
        internal static bool Apply(bool force = false)
        {
            if (_applied && !force)
            {
                return false;
            }
            try
            {
                ItemProto[] all = LDB.items != null ? LDB.items.dataArray : null;
                if (all == null || all.Length == 0)
                {
                    Plugin.Log.LogWarning("[BuildBar] LDB.items 还没准备好，跳过分配（等待 StaticLoad 再次调用）");
                    return false;
                }
                HashSet<int> own = OwnBuildingIds();
                // 1) 收集占用：key = cat*100+idx。第二行伪位单独登记（不与第一行冲突，但要能报告）。
                HashSet<int> occupied = new HashSet<int>();
                HashSet<int> occupiedRow2 = new HashSet<int>();
                for (int i = 0; i < all.Length; i++)
                {
                    ItemProto proto = all[i];
                    if (proto == null || proto.BuildIndex <= 0)
                    {
                        continue;
                    }
                    if (own.Contains(proto.ID))
                    {
                        continue; // 我们自己的建筑不算占用（会被重新分配）
                    }
                    int cat = proto.BuildIndex / 100;
                    int idx = proto.BuildIndex % 100;
                    if (idx >= SecondRowBase && idx <= SecondRowMax)
                    {
                        occupiedRow2.Add(cat * 100 + (idx - SecondRowBase));
                        continue;
                    }
                    if (idx <= MaxFirstRowIndex && cat <= MaxCategory)
                    {
                        occupied.Add(cat * 100 + idx);
                    }
                }

                // 2) 按顺序分配
                int changed = 0;
                int conflicts = 0;
                int found = 0;
                StringBuilder log = new StringBuilder(512);
                log.Append("[BuildBar] #14 建造快捷栏分配（buildIndex = cat*100+idx，原版只收 idx<=12）：");
                for (int k = 0; k < Wants.Length; k++)
                {
                    Want w = Wants[k];
                    ItemProto proto = FindProto(all, w.ItemId);
                    if (proto == null)
                    {
                        log.Append("\n  - ").Append(w.Reason).Append("：物品 ").Append(w.ItemId).Append(" 不存在，跳过");
                        continue;
                    }
                    found++;
                    int cat = w.Preferred / 100;
                    int idx = w.Preferred % 100;
                    int chosen = -1;
                    bool chosenRow2 = false;
                    string how = string.Empty;
                    // ① 首选槽（原版第一行 idx 0..12）
                    if (idx <= MaxFirstRowIndex && !occupied.Contains(cat * 100 + idx))
                    {
                        chosen = w.Preferred;
                        how = "首选";
                    }
                    else if (idx >= SecondRowBase && idx <= SecondRowMax
                             && !occupiedRow2.Contains(cat * 100 + (idx - SecondRowBase)))
                    {
                        chosen = w.Preferred;
                        chosenRow2 = true;
                        how = "首选（BuildBarTool 扩展行）";
                    }
                    else
                    {
                        conflicts++;
                        // ② 同分类第一行空槽
                        for (int j = 0; j <= MaxFirstRowIndex; j++)
                        {
                            if (!occupied.Contains(cat * 100 + j))
                            {
                                chosen = cat * 100 + j;
                                how = "首选 " + w.Preferred + " 冲突 → 同分类第一行空槽";
                                break;
                            }
                        }
                        // ③ 第一行已满 → BuildBarTool 扩展行：buildIndex = cat*100 + idx + 20
                        if (chosen <= 0)
                        {
                            for (int j = 0; j <= MaxFirstRowIndex; j++)
                            {
                                if (!occupiedRow2.Contains(cat * 100 + j)
                                    && !occupied.Contains(cat * 100 + j))
                                {
                                    chosen = cat * 100 + SecondRowBase + j;
                                    chosenRow2 = true;
                                    how = "第一行已满 → BuildBarTool 扩展行（buildIndex=" + chosen + "，即 cat" + cat + " 第二行 idx" + j + "）";
                                    break;
                                }
                            }
                        }
                        if (chosen <= 0)
                        {
                            how = "首选 " + w.Preferred + " 冲突且同分类第一行/扩展行都满 → 保持数据层原值 " + proto.BuildIndex;
                        }
                    }
                    if (chosen > 0)
                    {
                        if (chosenRow2)
                        {
                            occupiedRow2.Add(cat * 100 + (chosen % 100 - SecondRowBase));
                        }
                        else
                        {
                            occupied.Add(chosen);
                        }
                        if (proto.BuildIndex != chosen)
                        {
                            changed++;
                            log.Append("\n  - ").Append(w.Reason).Append("：").Append(proto.ID).Append(' ')
                               .Append(proto.name).Append("  ").Append(proto.BuildIndex).Append(" → ").Append(chosen)
                               .Append("（cat").Append(chosen / 100).Append(" idx").Append(chosen % 100).Append("，").Append(how).Append("）");
                        }
                        else
                        {
                            log.Append("\n  - ").Append(w.Reason).Append("：").Append(proto.ID).Append(' ')
                               .Append(proto.name).Append("  已是 ").Append(chosen)
                               .Append("（cat").Append(chosen / 100).Append(" idx").Append(chosen % 100).Append("，已正确）");
                        }
                        proto.BuildIndex = chosen;
                        // 数据层的 ItemDef.BuildIndex 也同步（CustomIcons/其它逻辑读它时保持一致）
                        SyncDataDef(w.ItemId, chosen);
                    }
                    else
                    {
                        log.Append("\n  - ").Append(w.Reason).Append("：").Append(proto.ID).Append(' ')
                           .Append(proto.name).Append("  **未能分配**（").Append(how).Append("）");
                    }
                }
                if (occupiedRow2.Count > 0)
                {
                    log.Append("\n  · 检测到 BuildBarTool 等第二行伪位 ").Append(occupiedRow2.Count).Append(" 个（cat*100+idx+20，不占第一行槽位）");
                }
                log.Append("\n  汇总：改动 ").Append(changed).Append(" 项，冲突回退 ").Append(conflicts).Append(" 项。");
                _summary = log.ToString();
                Plugin.Log.LogInfo(_summary);
                // 只有真的找到我们的建筑才算「已分配」：若这次 LDB 里还没有我们的 proto
                // （StaticLoad 早于 MOD 注册的极端情况），保持未分配，等下次调用再试。
                _applied = found > 0;
                return changed > 0 || conflicts > 0;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[BuildBar] 分配异常（已隔离，保留数据层原值）：" + ex);
                return false;
            }
        }

        /// <summary>
        /// 清空原版建栏缓存并重跑 StaticLoad，让改动立刻反映到建造菜单（菜单每帧读静态 protos 数组）。
        /// </summary>
        internal static void RefreshVanillaMenu()
        {
            try
            {
                Type t = typeof(UIBuildMenu);
                FieldInfo loadedField = t.GetField("staticLoaded", BindingFlags.Static | BindingFlags.NonPublic);
                FieldInfo protosField = t.GetField("protos", BindingFlags.Static | BindingFlags.NonPublic);
                if (loadedField == null || protosField == null)
                {
                    Plugin.Log.LogWarning("[BuildBar] 反射拿不到 UIBuildMenu.staticLoaded/protos，跳过菜单刷新（重启后生效）");
                    return;
                }
                if (protosField.GetValue(null) is ItemProto[,] protos)
                {
                    int n0 = protos.GetLength(0);
                    int n1 = protos.GetLength(1);
                    for (int i = 0; i < n0; i++)
                    {
                        for (int j = 0; j < n1; j++)
                        {
                            protos[i, j] = null;
                        }
                    }
                }
                loadedField.SetValue(null, false);
                UIBuildMenu.StaticLoad();
                Plugin.Log.LogInfo("[BuildBar] 已清空并重跑 UIBuildMenu.StaticLoad，建造菜单将立刻使用新分配");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[BuildBar] 刷新原版建栏缓存失败（已隔离，重进游戏后生效）：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 辅助

        private static ItemProto FindProto(ItemProto[] all, int itemId)
        {
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].ID == itemId)
                {
                    return all[i];
                }
            }
            return null;
        }

        /// <summary>我们自己的建筑 ID 集合（来自 Data/GeneratedItems.Buildings，不硬编码）。</summary>
        private static HashSet<int> OwnBuildingIds()
        {
            HashSet<int> set = new HashSet<int>();
            try
            {
                DSPMechDawn.Data.ItemDef[] buildings = DSPMechDawn.Data.GeneratedItems.Buildings;
                if (buildings != null)
                {
                    for (int i = 0; i < buildings.Length; i++)
                    {
                        if (buildings[i].Id > 0)
                        {
                            set.Add(buildings[i].Id);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[BuildBar] 读取 GeneratedItems.Buildings 失败：" + ex.Message);
            }
            return set;
        }

        /// <summary>把分配结果同步回 Data.GeneratedItems 的 ItemDef.BuildIndex（保持数据/运行期一致）。</summary>
        private static void SyncDataDef(int itemId, int buildIndex)
        {
            try
            {
                DSPMechDawn.Data.ItemDef[] buildings = DSPMechDawn.Data.GeneratedItems.Buildings;
                if (buildings == null)
                {
                    return;
                }
                for (int i = 0; i < buildings.Length; i++)
                {
                    if (buildings[i].Id == itemId)
                    {
                        buildings[i].BuildIndex = buildIndex;
                        return;
                    }
                }
            }
            catch
            {
            }
        }
    }
}
