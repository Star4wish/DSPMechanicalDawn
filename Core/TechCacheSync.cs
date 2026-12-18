using System;
using System.Collections.Generic;

namespace DSPMechDawn
{
    /// <summary>
    /// 科技运行期缓存与最终字段的一致性维护。
    ///
    /// TechProto 的 unlockRecipeArray / postTechArray 都是 [NonSerialized] 运行期缓存，
    /// 由 CommonAPI 在 onLoadingFinished 之前预建。MOD 之后直接改 UnlockRecipes 不会自动
    /// 刷新解锁配方图标缓存；自定义科技还会因 CommonAPI 的 Preload2 扫描与 techUpdateList
    /// 二次合并而出现重复的后继项；修改 PreTechs 时旧父科技的后继缓存也不会自动清理。
    ///
    /// 这里统一从最终字段重建：
    ///   · unlockRecipeArray := UnlockRecipes（经 LDB.recipes.Select 解析）
    ///   · postTechArray     := 全部科技 PreTechs 的反向索引（同一父→子只保留一次，顺序稳定）
    /// </summary>
    internal static class TechCacheSync
    {
        private const string Tag = "[科技缓存]";

        /// <summary>
        /// 写入 UnlockRecipes 并立即同步解锁配方缓存，避免字段与 UI 读取的数组脱节。
        /// </summary>
        internal static void SetUnlockRecipes(TechProto tech, int[] unlockRecipes)
        {
            if (tech == null)
            {
                return;
            }
            tech.UnlockRecipes = unlockRecipes ?? new int[0];
            RefreshUnlockRecipeArray(tech);
        }

        internal static void RefreshUnlockRecipeArray(TechProto tech)
        {
            if (tech == null)
            {
                return;
            }
            List<RecipeProto> resolved = ResolveRecipes(tech.UnlockRecipes);
            tech.unlockRecipeArray = resolved.ToArray();
        }

        private static List<RecipeProto> ResolveRecipes(int[] ids)
        {
            List<RecipeProto> list = new List<RecipeProto>();
            if (ids == null || ids.Length == 0 || LDB.recipes == null)
            {
                return list;
            }
            for (int i = 0; i < ids.Length; i++)
            {
                RecipeProto recipe = LDB.recipes.Select(ids[i]);
                if (recipe != null)
                {
                    list.Add(recipe);
                }
            }
            return list;
        }

        private static bool SameRecipes(RecipeProto[] current, List<RecipeProto> expected)
        {
            if (current == null || current.Length != expected.Count)
            {
                return false;
            }
            for (int i = 0; i < expected.Count; i++)
            {
                if (!ReferenceEquals(current[i], expected[i]))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 所有科技字段的最终修改完成之后调用（含 Injector 的原版解锁改造与各特性的科技补丁）。
        /// 只重建由上述字段派生的缓存，不改动任何权威字段、存档或其它 MOD 的自定义缓存。
        /// </summary>
        internal static void NormalizeAfterLoad()
        {
            if (LDB.techs == null || LDB.techs.dataArray == null)
            {
                return;
            }
            TechProto[] all = LDB.techs.dataArray;

            // 1) 解锁配方缓存：始终与最终 UnlockRecipes 一致。
            int unlockRepaired = 0;
            for (int i = 0; i < all.Length; i++)
            {
                TechProto tech = all[i];
                if (tech == null)
                {
                    continue;
                }
                List<RecipeProto> expected = ResolveRecipes(tech.UnlockRecipes);
                if (!SameRecipes(tech.unlockRecipeArray, expected))
                {
                    tech.unlockRecipeArray = expected.ToArray();
                    unlockRepaired++;
                }
            }

            // 2) 后继科技缓存：从全部科技的最终 PreTechs 反向重建。
            //    外层按 dataArray 顺序遍历子科技，保持与原版 Preload2 相同的稳定顺序。
            Dictionary<int, List<TechProto>> children = new Dictionary<int, List<TechProto>>();
            for (int i = 0; i < all.Length; i++)
            {
                TechProto child = all[i];
                if (child == null || child.PreTechs == null || child.PreTechs.Length == 0)
                {
                    continue;
                }
                HashSet<int> seenParents = new HashSet<int>();
                for (int k = 0; k < child.PreTechs.Length; k++)
                {
                    int parentId = child.PreTechs[k];
                    if (!seenParents.Add(parentId))
                    {
                        continue;
                    }
                    TechProto parent = LDB.techs.Select(parentId);
                    if (parent == null)
                    {
                        continue;
                    }
                    List<TechProto> list;
                    if (!children.TryGetValue(parentId, out list))
                    {
                        list = new List<TechProto>();
                        children[parentId] = list;
                    }
                    list.Add(child);
                }
            }

            int rebuiltParents = 0;
            int netRemoved = 0;
            for (int i = 0; i < all.Length; i++)
            {
                TechProto parent = all[i];
                if (parent == null)
                {
                    continue;
                }
                List<TechProto> expected;
                if (!children.TryGetValue(parent.ID, out expected))
                {
                    expected = new List<TechProto>();
                }
                TechProto[] current = parent.postTechArray;
                bool same = current != null && current.Length == expected.Count;
                if (same)
                {
                    for (int k = 0; k < expected.Count; k++)
                    {
                        if (!ReferenceEquals(current[k], expected[k]))
                        {
                            same = false;
                            break;
                        }
                    }
                }
                if (!same)
                {
                    int before = current == null ? 0 : current.Length;
                    parent.postTechArray = expected.ToArray();
                    rebuiltParents++;
                    netRemoved += before - expected.Count;
                }
            }

            Plugin.Log.LogInfo(string.Format(
                "{0} 已按最终字段核对：解锁配方缓存校正 {1} 个科技；后继关系重建 {2} 个科技（净移除重复/陈旧项 {3} 条）。",
                Tag, unlockRepaired, rebuiltParents, netRemoved));
        }
    }
}
