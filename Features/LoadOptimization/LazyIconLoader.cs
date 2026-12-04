using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.LoadOptimization
{
    /// <summary>
    /// 图标懒加载（0.5.0 #1）。
    ///
    /// 旧行为：`Plugin.OnLoadingFinished → CustomIcons.ApplyAll()` 把本 MOD 全部 PNG
    /// （82 物品 + 41 科技 + 142 配方 + 1 原版复用 + 1 矿脉）一次性 `Texture2D.LoadImage + Sprite.Create`
    /// 后反射写 `_iconSprite`。
    ///
    /// 新行为（本文件）：
    ///   1. Prefix 掉 `CustomIcons.ApplyAll`（不执行批量解码），只做**文件存在性探针**：
    ///      按旧口径把 `CustomIcons.AppliedItems/Techs/Recipes/MissingFiles` 等计数填回去，
    ///      使 `DevConsole` 的 `icons` 输出保持不变（缺图仍为 0）。
    ///   2. Harmony 后置 `ItemProto/TechProto/RecipeProto.get_iconSprite`：
    ///      `__result == null && 属于本 MOD` 时按需读 PNG → 缓存写回 `_iconSprite`。
    ///      配方图标跟随产物（与旧 `ApplyRecipeIcons` 同口径）。
    ///   3. 原版复用物品（1011 陨铁）与矿脉（1011）只有 2 张、且矿脉字段独立，仍保留启动时立即写，
    ///      避免矿脉图集/UI 路径差异（成本可忽略）。
    ///   4. `IconSet.Create` 期间抑制懒加载：旧版在本 MOD 图标写入前就已建完图集（我们的图标为 null），
    ///      抑制可保持图集内容与旧版一致，避免图集格子被懒加载意外占满。
    ///
    /// 失败降级：任一补丁安装失败 → `Enabled=false` → 不拦 `ApplyAll`，退回旧的批量加载。
    /// </summary>
    internal static class LazyIconLoader
    {
        private const string ResourceDir = "Resources/icons";
        private const int IconSize = 80;

        internal static bool Enabled;
        internal static bool PatchesInstalled;
        internal static string InstallError;

        internal static long FileProbeMs;
        internal static long LazyDecodeCount;
        internal static long LazyDecodeMs;
        internal static long IconSetCreateCount;
        internal static long StartupSkipCount;

        private static FieldInfo _itemIconField;
        private static FieldInfo _techIconField;
        private static FieldInfo _recipeIconField;
        private static FieldInfo _veinIconField;
        private static FieldInfo _veinIcon80Field;

        private static string _iconDir;
        private static readonly HashSet<int> OurItemIds = new HashSet<int>();
        private static readonly HashSet<int> OurTechIds = new HashSet<int>();
        private static readonly HashSet<int> OurRecipeIds = new HashSet<int>();
        private static readonly Dictionary<int, Sprite> ItemCache = new Dictionary<int, Sprite>();
        private static readonly Dictionary<int, Sprite> TechCache = new Dictionary<int, Sprite>();
        private static readonly Dictionary<int, Sprite> RecipeCache = new Dictionary<int, Sprite>();
        private static readonly object Sync = new object();

        /// <summary>IconSet.Create 期间为 true：物品/配方懒加载直接返回 null（与旧版建图集时一致）。</summary>
        internal static volatile bool SuppressLazyLoad;

        /// <summary>
        /// 〔0.6.0 #7〕IconSet.Create 期间科技图标的独立开关：
        /// 科技树用 `Image.sprite = techProto.iconSprite` + 图集材质渲染，若建图集时科技 sprite 为 null，
        /// 图集索引=0，科技节点会显示成第一个入集的物品图标（用户反馈「退回了物品图标」）。
        /// 因此建图集时**只放行 TechProto**（42 张，量小），物品/配方仍抑制。
        /// </summary>
        internal static volatile bool SuppressTechLazyLoad = true;

        internal static long TechIconsLoadedDuringCreate;

        /// <summary>〔0.6.0 #4/#7〕IconSet.Create 期间配方图标的独立开关（同科技：配方图标也要进图集，否则配方选择器取到索引 0）。</summary>
        internal static volatile bool SuppressRecipeLazyLoad = true;

        internal static long RecipeIconsLoadedDuringCreate;

        /// <summary>原版复用物品（1011 可燃冰→陨铁）与矿脉（1011）——保留启动时立即写。</summary>
        private static readonly int[] VanillaIconItems = new int[] { 1011 };
        private static readonly int[] VeinIconItems = new int[] { 1011 };

        // ------------------------------------------------------------------ setup
        internal static void CollectOwnedIds()
        {
            try
            {
                foreach (Data.ItemDef def in Data.GeneratedItems.Materials)
                {
                    if (def.Id > 0) { OurItemIds.Add(def.Id); }
                }
                foreach (Data.ItemDef def in Data.GeneratedItems.Buildings)
                {
                    if (def.Id > 0) { OurItemIds.Add(def.Id); }
                }
                foreach (Data.TechDef def in Data.GeneratedTechs.All)
                {
                    if (def.Id > 0) { OurTechIds.Add(def.Id); }
                }
                foreach (Data.RecipeDef def in Data.GeneratedRecipes.NewRecipes)
                {
                    int id = def.Id;
                    if (id > 0) { OurRecipeIds.Add(id); }
                }
            }
            catch (Exception ex)
            {
                InstallError = "CollectOwnedIds: " + ex.Message;
            }
        }

        private static void ResolveFields()
        {
            _iconDir = Path.Combine(Plugin.ResourcesRoot, ResourceDir);
            _itemIconField = typeof(ItemProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _techIconField = typeof(TechProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _recipeIconField = typeof(RecipeProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _veinIconField = typeof(VeinProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _veinIcon80Field = typeof(VeinProto).GetField("_iconSprite80px", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        internal static bool InstallPatches(Harmony harmony)
        {
            CollectOwnedIds();
            ResolveFields();
            if (_itemIconField == null || _techIconField == null || _recipeIconField == null)
            {
                InstallError = "反射拿不到 ItemProto/TechProto/RecipeProto._iconSprite";
                return false;
            }
            if (!Directory.Exists(_iconDir))
            {
                InstallError = "图标目录不存在：" + _iconDir;
                return false;
            }
            try
            {
                bool ok = true;
                ok &= PatchGetter(harmony, typeof(ItemProto), "ItemIconPostfix");
                ok &= PatchGetter(harmony, typeof(TechProto), "TechIconPostfix");
                ok &= PatchGetter(harmony, typeof(RecipeProto), "RecipeIconPostfix");
                ok &= PatchIconSetCreate(harmony);
                ok &= PatchApplyAll(harmony);
                PatchesInstalled = ok;
                Enabled = ok;
                if (!ok)
                {
                    InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + "部分补丁安装失败";
                }
                return ok;
            }
            catch (Exception ex)
            {
                InstallError = "Install: " + ex;
                Enabled = false;
                return false;
            }
        }

        private static bool PatchGetter(Harmony harmony, Type protoType, string postfixName)
        {
            try
            {
                MethodInfo getter = AccessTools.PropertyGetter(protoType, "iconSprite");
                MethodInfo postfix = typeof(LazyIconLoader).GetMethod(postfixName, BindingFlags.Static | BindingFlags.NonPublic);
                if (getter == null || postfix == null)
                {
                    InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + "缺 getter/postfix: " + protoType.Name;
                    return false;
                }
                harmony.Patch(getter, postfix: new HarmonyMethod(postfix));
                return true;
            }
            catch (Exception ex)
            {
                InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + protoType.Name + ": " + ex.Message;
                return false;
            }
        }

        private static bool PatchIconSetCreate(Harmony harmony)
        {
            try
            {
                Type iconSet = AccessTools.TypeByName("IconSet");
                if (iconSet == null)
                {
                    InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + "找不到 IconSet";
                    return false;
                }
                MethodInfo create = AccessTools.Method(iconSet, "Create", Type.EmptyTypes);
                if (create == null)
                {
                    InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + "找不到 IconSet.Create()";
                    return false;
                }
                harmony.Patch(
                    create,
                    prefix: new HarmonyMethod(typeof(LazyIconLoader).GetMethod("IconSetCreatePrefix", BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(LazyIconLoader).GetMethod("IconSetCreatePostfix", BindingFlags.Static | BindingFlags.NonPublic)));
                return true;
            }
            catch (Exception ex)
            {
                InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + "IconSet.Create: " + ex.Message;
                return false;
            }
        }

        private static bool PatchApplyAll(Harmony harmony)
        {
            try
            {
                MethodInfo applyAll = AccessTools.Method(typeof(CustomIcons), "ApplyAll", Type.EmptyTypes);
                if (applyAll == null)
                {
                    InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + "找不到 CustomIcons.ApplyAll";
                    return false;
                }
                harmony.Patch(
                    applyAll,
                    prefix: new HarmonyMethod(typeof(LazyIconLoader).GetMethod("ApplyAllPrefix", BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(LazyIconLoader).GetMethod("ApplyAllPostfix", BindingFlags.Static | BindingFlags.NonPublic)));
                return true;
            }
            catch (Exception ex)
            {
                InstallError = (InstallError == null ? string.Empty : InstallError + " | ") + "CustomIcons.ApplyAll: " + ex.Message;
                return false;
            }
        }

        // ------------------------------------------------------------------ CustomIcons.ApplyAll 拦截
        private static long _applyAllStartMs;

        private static bool ApplyAllPrefix()
        {
            if (!Enabled)
            {
                _applyAllStartMs = ModuleInitHook.SinceProcessStartMs();
                return true;
            }
            // 懒加载模式：不做批量解码，只把旧的统计口径按文件存在性算回去（供 `icons` 命令保持输出一致）
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                FillCountersByFileProbe();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[LoadOpt][图标] 计数探针失败（icons 统计可能偏小）：" + ex.Message);
            }
            FileProbeMs = (long)((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
            ApplySpecialIcons();
            Plugin.Log.LogInfo(string.Format(
                "[LoadOpt][图标] 懒加载已启用：跳过启动时批量解码 {0} 张 PNG（探针 {1}ms，缺图 {2}）；首次访问 iconSprite 时按需加载",
                StartupSkipCount, FileProbeMs, CustomIcons.MissingFiles));
            return false;
        }

        private static void ApplyAllPostfix()
        {
            if (!Enabled)
            {
                Plugin.Log.LogInfo(string.Format(
                    "[Perf] 图标：启动时批量加载耗时 {0}ms（配置 EnableLazyIcons=false，走旧路径）",
                    ModuleInitHook.SinceProcessStartMs() - _applyAllStartMs));
            }
        }

        /// <summary>按旧口径算统计：物品/科技按 PNG 是否存在计数，配方按「产物有图标」计数。</summary>
        private static void FillCountersByFileProbe()
        {
            int items = 0, missing = 0;
            foreach (int id in OurItemIds)
            {
                // 与旧 ApplyAll 口径一致：原型不存在（LDB.items.Select==null）时直接跳过、不计缺图。
                if (LDB.items.Select(id) == null) { continue; }
                if (File.Exists(Path.Combine(_iconDir, "item_" + id + ".png"))) { items++; }
                else { missing++; }
            }
            int techs = 0;
            foreach (int id in OurTechIds)
            {
                if (LDB.techs.Select(id) == null) { continue; }
                if (File.Exists(Path.Combine(_iconDir, "tech_" + id + ".png"))) { techs++; }
                else { missing++; }
            }
            int recipes = 0;
            foreach (Data.RecipeDef def in Data.GeneratedRecipes.NewRecipes)
            {
                try
                {
                    int rid = def.Id;
                    RecipeProto recipe = LDB.recipes.Select(rid);
                    if (recipe == null || recipe.Results == null || recipe.Results.Length == 0)
                    {
                        continue;
                    }
                    int productId = recipe.Results[0];
                    ItemProto product = LDB.items.Select(productId);
                    if (product == null)
                    {
                        continue;
                    }
                    if (OurItemIds.Contains(productId))
                    {
                        if (File.Exists(Path.Combine(_iconDir, "item_" + productId + ".png")))
                        {
                            recipes++;
                        }
                    }
                    else if (product.iconSprite != null && !ContainsSafe(productId))
                    {
                        // 原版/其它 MOD 产物：图标已由引擎加载，旧逻辑会把它当作配方图标
                        recipes++;
                    }
                }
                catch
                {
                }
            }
            int vanilla = 0;
            foreach (int id in VanillaIconItems)
            {
                if (File.Exists(Path.Combine(_iconDir, "item_" + id + ".png"))) { vanilla++; }
            }
            int veins = 0;
            foreach (int id in VeinIconItems)
            {
                if (File.Exists(Path.Combine(_iconDir, "vein_" + id + ".png"))) { veins++; }
            }
            CustomIcons.AppliedItems = items;
            CustomIcons.AppliedTechs = techs;
            CustomIcons.AppliedRecipes = recipes;
            CustomIcons.AppliedVanillaItems = 0; // ApplySpecialIcons 里会 +1
            CustomIcons.AppliedVeins = 0;
            CustomIcons.MissingFiles = missing;
            StartupSkipCount = items + techs + recipes + vanilla + veins;
        }

        private static bool ContainsSafe(int id)
        {
            return OurItemIds.Contains(id);
        }

        /// <summary>原版复用物品与矿脉：只有 2 张，保持启动时立即写（矿脉字段独立，避免图集/UI路径差异）。</summary>
        private static void ApplySpecialIcons()
        {
            foreach (int id in VanillaIconItems)
            {
                ItemProto item = LDB.items.Select(id);
                if (item == null) { continue; }
                Sprite sprite = TryLoad("item_" + id, false);
                if (sprite == null) { continue; }
                try
                {
                    if (_itemIconField != null) { _itemIconField.SetValue(item, sprite); }
                    ItemCache[id] = sprite;
                    CustomIcons.AppliedVanillaItems++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[LoadOpt][图标] 写原版物品 " + id + " 图标失败：" + ex.Message);
                }
            }
            foreach (int id in VeinIconItems)
            {
                if (LDB.veins == null || LDB.veins.dataArray == null) { break; }
                Sprite sprite = TryLoad("vein_" + id, false);
                if (sprite == null) { continue; }
                for (int i = 0; i < LDB.veins.dataArray.Length; i++)
                {
                    VeinProto vein = LDB.veins.dataArray[i];
                    if (vein == null || vein.MiningItem != id) { continue; }
                    try
                    {
                        if (_veinIconField != null) { _veinIconField.SetValue(vein, sprite); }
                        if (_veinIcon80Field != null) { _veinIcon80Field.SetValue(vein, sprite); }
                        CustomIcons.AppliedVeins++;
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning("[LoadOpt][图标] 写矿脉 " + vein.ID + " 图标失败：" + ex.Message);
                    }
                }
            }
        }

        // ------------------------------------------------------------------ IconSet.Create 抑制
        private static long _iconSetCreateStartMs;

        private static void IconSetCreatePrefix()
        {
            IconSetCreateCount++;
            SuppressLazyLoad = true;
            SuppressTechLazyLoad = false;   // 0.6.0 #7：建图集时放行科技图标，保证白色剪影入图集
            SuppressRecipeLazyLoad = false; // 0.6.0 #4：建图集时放行配方图标（产物图标），否则配方选择器索引=0
            TechIconsLoadedDuringCreate = 0;
            RecipeIconsLoadedDuringCreate = 0;
            _iconSetCreateStartMs = Stopwatch.GetTimestamp();
        }

        private static void IconSetCreatePostfix()
        {
            SuppressLazyLoad = false;
            SuppressTechLazyLoad = true;
            SuppressRecipeLazyLoad = true;
            long ms = (long)((Stopwatch.GetTimestamp() - _iconSetCreateStartMs) * 1000.0 / Stopwatch.Frequency);
            Plugin.Log.LogInfo(string.Format(
                "[Perf] 图标：IconSet.Create 耗时 {0}ms（物品抑制、科技放行 {1} 张 / 配方放行 {2} 张以进入图集；已跑 {3} 次）",
                ms, TechIconsLoadedDuringCreate, RecipeIconsLoadedDuringCreate, IconSetCreateCount));
        }

        // ------------------------------------------------------------------ 懒加载 getter
        private static void ItemIconPostfix(ItemProto __instance, ref Sprite __result)
        {
            if (!Enabled || SuppressLazyLoad || __instance == null) { return; }
            int id = __instance.ID;
            if (!OurItemIds.Contains(id)) { return; }
            // 注意：本 MOD 物品带原版兜底 IconPath，引擎预加载过 iconSprite（非 null）。
            // 这里必须「本 MOD 图在先」覆盖掉兜底图，不能只在 __result==null 时才加载。
            Sprite cached;
            if (ItemCache.TryGetValue(id, out cached) && cached != null) { __result = cached; return; }
            Sprite sprite = LoadAndCache("item_" + id, ItemCache, id);
            if (sprite != null)
            {
                try { _itemIconField.SetValue(__instance, sprite); } catch { }
                __result = sprite;
            }
        }

        private static void TechIconPostfix(TechProto __instance, ref Sprite __result)
        {
            if (!Enabled || SuppressTechLazyLoad || __instance == null) { return; }
            int id = __instance.ID;
            if (!OurTechIds.Contains(id)) { return; }
            Sprite cached;
            if (TechCache.TryGetValue(id, out cached) && cached != null) { __result = cached; return; }
            Sprite sprite = LoadAndCache("tech_" + id, TechCache, id);
            if (sprite != null)
            {
                try { _techIconField.SetValue(__instance, sprite); } catch { }
                __result = sprite;
                if (SuppressLazyLoad) { TechIconsLoadedDuringCreate++; }
                if (id == 1905 && SuppressLazyLoad)
                {
                    Plugin.Log.LogInfo("[LoadOpt][图标][验收] 科技 1905 图标=" + sprite.name + "（期望 tech_1905 白色剪影，已入图集）");
                }
            }
        }

        private static void RecipeIconPostfix(RecipeProto __instance, ref Sprite __result)
        {
            if (!Enabled || SuppressRecipeLazyLoad || __instance == null) { return; }
            int id = __instance.ID;
            if (!OurRecipeIds.Contains(id)) { return; }
            Sprite sprite;
            lock (Sync)
            {
                if (RecipeCache.TryGetValue(id, out sprite) && sprite != null)
                {
                    __result = sprite;
                    return;
                }
            }
            try
            {
                // 与旧 ApplyRecipeIcons 同口径：配方图标跟随产物物品的当前图标。
                if (__instance.Results == null || __instance.Results.Length == 0) { return; }
                ItemProto product = LDB.items.Select(__instance.Results[0]);
                if (product == null) { return; }
                if (_recipeIconField == null) { return; }
                // 建图集期间物品图标被抑制，这里临时放行：配方图标依赖「产物物品的当前图标」，
                // 必须让产物 sprite 能加载，配方图集索引才会指向产物图标而不是 0。
                bool prevItemSuppress = SuppressLazyLoad;
                Sprite productSprite;
                try
                {
                    if (SuppressLazyLoad) { SuppressLazyLoad = false; }
                    productSprite = product.iconSprite;
                }
                finally
                {
                    SuppressLazyLoad = prevItemSuppress;
                }
                if (productSprite == null) { return; }
                _recipeIconField.SetValue(__instance, productSprite);
                lock (Sync) { RecipeCache[id] = productSprite; }
                __result = productSprite;
                if (SuppressLazyLoad) { RecipeIconsLoadedDuringCreate++; }
                if (id == 8210 || id == 8029 || id == 8001)
                {
                    Plugin.Log.LogInfo(string.Format(
                        "[LoadOpt][图标][验收] 配方 {0} 图标=产物 {1} sprite={2}（期望=产物物品图标）",
                        id, instance_ProductId(__instance), productSprite == null ? "null" : productSprite.name));
                }
            }
            catch (Exception ex)
            {
                LogOnce("[LoadOpt][图标] 懒加载配方 " + id + " 失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ 文件/解码
        private static int instance_ProductId(RecipeProto recipe)
        {
            try { return recipe != null && recipe.Results != null && recipe.Results.Length > 0 ? recipe.Results[0] : -1; } catch { return -1; }
        }

        private static Sprite LoadAndCache(string key, Dictionary<int, Sprite> cache, int id)
        {
            Sprite sprite = TryLoad(key, true);
            if (sprite == null)
            {
                return null;
            }
            lock (Sync) { cache[id] = sprite; }
            return sprite;
        }

        private static Sprite TryLoad(string key, bool countAsLazy)
        {
            string path = Path.Combine(_iconDir, key + ".png");
            if (!File.Exists(path))
            {
                return null;
            }
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                Sprite sprite;
                lock (Sync)
                {
                    sprite = CreateSprite(path, key);
                }
                if (sprite != null && countAsLazy)
                {
                    long ms = (long)((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
                    LazyDecodeCount++;
                    LazyDecodeMs += ms;
                    if (LazyDecodeCount % 40 == 0)
                    {
                        Plugin.Log.LogInfo(string.Format(
                            "[Perf] 图标懒加载：已按需解码 {0} 张（累计 {1}ms）", LazyDecodeCount, LazyDecodeMs));
                    }
                }
                return sprite;
            }
            catch (Exception ex)
            {
                LogOnce("[LoadOpt][图标] 读取 " + key + ".png 失败：" + ex.Message);
                return null;
            }
        }

        private static Sprite CreateSprite(string path, string key)
        {
            byte[] data = File.ReadAllBytes(path);
            Texture2D tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            if (!tex.LoadImage(data))
            {
                return null;
            }
            tex.Apply(false, false);
            tex.name = key;
            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = key;
            return sprite;
        }

        private static void LogOnce(string message)
        {
            if (System.Threading.Interlocked.CompareExchange(ref _errorLogged, 1, 0) == 0)
            {
                Plugin.Log.LogWarning(message);
            }
        }

        private static int _errorLogged;

        internal static void LogStartupSummary(BepInEx.Logging.ManualLogSource log)
        {
            if (log == null)
            {
                return;
            }
            if (!Enabled)
            {
                log.LogWarning("[LoadOpt][图标] 懒加载未启用（错误：" + (InstallError == null ? "(无)" : InstallError) + "）；沿用启动时批量加载");
                return;
            }
            log.LogInfo(string.Format(
                "[LoadOpt][图标] 懒加载补丁已安装：ItemProto/TechProto/RecipeProto.iconSprite + IconSet.Create 抑制；" +
                "已监控 items={0} techs={1} recipes={2}", OurItemIds.Count, OurTechIds.Count, OurRecipeIds.Count));
        }
    }
}
