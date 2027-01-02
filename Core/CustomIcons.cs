using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace DSPMechDawn
{
    /// <summary>
    /// 自定义图标加载（v1.13）。
    ///
    /// 背景：原版图标来自 `IconPath` → `Resources.Load&lt;Sprite&gt;`，MOD 无法往游戏资源里加文件，
    /// 因此早期版本 74 个物品里有 61 个借用原版近似图标。
    ///
    /// 做法（与 DSP-MolecularHub 的 HubIcon 同一套已验证路径）：
    ///   1. 从插件目录 `Resources\icons\` 读 128×128 透明 PNG；
    ///   2. `Texture2D.LoadImage` → `Sprite.Create`；
    ///   3. 反射写 `ItemProto._iconSprite` / `TechProto._iconSprite`（两者的 `iconSprite` 是只读属性，
    ///      直接返回该私有字段，所以写入后 UI 立刻生效）；
    ///   4. 配方图标跟随产物：把本 MOD 配方的 `RecipeProto._iconSprite` 设为**产物物品的当前图标**，
    ///      保证配方选择器/图鉴与背包一致。
    ///
    /// 命名：物品 `item_{运行期ID}.png`、建筑 `item_{ID}.png`、科技 `tech_{ID}.png`。
    /// 缺文件时静默回退原版图标，只汇总一条日志。
    /// </summary>
    internal static class CustomIcons
    {
        private const string ResourceDir = "Resources/icons";
        private const int IconSize = 80;

        private static FieldInfo itemIconField;
        private static FieldInfo techIconField;
        private static FieldInfo recipeIconField;

        internal static int AppliedItems;
        internal static int AppliedTechs;
        internal static int AppliedRecipes;
        internal static int AppliedVanillaItems;
        internal static int AppliedVeins;
        internal static int MissingFiles;

        /// <summary>原版复用物品的图标（1011：可燃冰 → 陨铁；〔0.8.0〕1002：铜矿 → 单质铜）。</summary>
        private static readonly int[] VanillaIconItems = new int[] { 1011, 1002 };

        /// <summary>矿脉图标按「采矿产物 ID」匹配（1011 陨铁矿簇）。</summary>
        private static readonly int[] VeinIconItems = new int[] { 1011 };

        internal static void ApplyAll()
        {
            if (itemIconField == null)
            {
                itemIconField = typeof(ItemProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
            if (techIconField == null)
            {
                techIconField = typeof(TechProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
            if (recipeIconField == null)
            {
                recipeIconField = typeof(RecipeProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }

            string root = Plugin.ResourcesRoot;
            string dir = Path.Combine(root, ResourceDir);

            if (itemIconField == null || techIconField == null)
            {
                Plugin.Log.LogWarning("[图标] 反射拿不到 ItemProto/TechProto._iconSprite，保持原版图标。");
                return;
            }
            if (!Directory.Exists(dir))
            {
                Plugin.Log.LogWarning("[图标] 未找到图标目录：" + dir + "（保持原版图标）");
                return;
            }

            // ---- 物品 / 建筑 ----
            foreach (Data.ItemDef def in Data.GeneratedItems.Materials)
            {
                ApplyItemIcon(dir, def.Id);
            }
            foreach (Data.ItemDef def in Data.GeneratedItems.Buildings)
            {
                ApplyItemIcon(dir, def.Id);
            }

            // ---- 科技 ----
            foreach (Data.TechDef def in Data.GeneratedTechs.All)
            {
                // 跳过纯隐藏废弃兼容壳（如 1982），避免统计假缺图。
                if (def.Hidden && (def.Unlock == null || def.Unlock.Length == 0))
                {
                    continue;
                }
                TechProto tech = LDB.techs.Select(def.Id);
                if (tech == null)
                {
                    continue;
                }
                bool usesVanillaTechIcon = !string.IsNullOrEmpty(def.Icon)
                    && def.Icon.StartsWith("Icons/Tech/", StringComparison.Ordinal);
                Sprite sprite = usesVanillaTechIcon
                    ? LoadSpriteQuiet(dir, "tech_" + def.Id)
                    : LoadSprite(dir, "tech_" + def.Id);
                if (sprite == null)
                {
                    continue;
                }
                try
                {
                    techIconField.SetValue(tech, sprite);
                    AppliedTechs++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[图标] 写科技 " + def.Id + " 图标失败：" + ex.Message);
                }
            }

            // ---- 配方：跟随产物图标 ----
            if (recipeIconField != null)
            {
                ApplyRecipeIcons();
            }

            // ---- 原版复用物品（1011 陨铁）与矿脉（独立字段） ----
            ApplyVanillaItemIcons(dir);
            ApplyVeinIcons(dir);

            Plugin.Log.LogInfo(string.Format(
                "[图标] 自定义图标已应用：物品 {0} 个 / 科技 {1} 个 / 配方 {2} 个 / 原版复用物品 {3} 个 / 矿脉 {4} 条；缺图 {5} 个（缺图沿用原版）。",
                AppliedItems, AppliedTechs, AppliedRecipes, AppliedVanillaItems, AppliedVeins, MissingFiles));
        }

        /// <summary>给原版复用物品（1011 陨铁）写图标；文件不存在时静默，不计入缺图。</summary>
        private static void ApplyVanillaItemIcons(string dir)
        {
            if (itemIconField == null)
            {
                return;
            }
            foreach (int itemId in VanillaIconItems)
            {
                ItemProto item = LDB.items.Select(itemId);
                if (item == null)
                {
                    continue;
                }
                Sprite sprite = LoadSpriteQuiet(dir, "item_" + itemId);
                if (sprite == null)
                {
                    continue;
                }
                try
                {
                    itemIconField.SetValue(item, sprite);
                    AppliedVanillaItems++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[图标] 写原版物品 " + itemId + " 图标失败：" + ex.Message);
                }
            }
        }

        /// <summary>
        /// 矿脉图标走独立字段：`VeinProto._iconSprite` / `_iconSprite80px`（80px 变体供图集取用），
        /// 与物品图标无关，因此必须单独反射写入两个字段。
        /// </summary>
        private static void ApplyVeinIcons(string dir)
        {
            FieldInfo iconField = typeof(VeinProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo icon80Field = typeof(VeinProto).GetField("_iconSprite80px", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (iconField == null || LDB.veins == null || LDB.veins.dataArray == null)
            {
                if (iconField == null)
                {
                    Plugin.Log.LogWarning("[图标] 反射拿不到 VeinProto._iconSprite，矿脉图标保持原版。");
                }
                return;
            }
            foreach (VeinProto vein in LDB.veins.dataArray)
            {
                if (vein == null || Array.IndexOf(VeinIconItems, vein.MiningItem) < 0)
                {
                    continue;
                }
                Sprite sprite = LoadSpriteQuiet(dir, "vein_" + vein.MiningItem);
                if (sprite == null)
                {
                    continue;
                }
                try
                {
                    iconField.SetValue(vein, sprite);
                    if (icon80Field != null)
                    {
                        icon80Field.SetValue(vein, sprite);
                    }
                    AppliedVeins++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[图标] 写矿脉 " + vein.ID + " 图标失败：" + ex.Message);
                }
            }
        }

        private static void ApplyItemIcon(string dir, int itemId)
        {
            ItemProto item = LDB.items.Select(itemId);
            if (item == null)
            {
                return;
            }
            Sprite sprite = LoadSprite(dir, "item_" + itemId);
            if (sprite == null)
            {
                return;
            }
            try
            {
                itemIconField.SetValue(item, sprite);
                AppliedItems++;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[图标] 写物品 " + itemId + " 图标失败：" + ex.Message);
            }
        }

        /// <summary>把本 MOD 的配方图标设为其产物物品的当前图标（产物有自定义图标时才有意义）。</summary>
        private static void ApplyRecipeIcons()
        {
            foreach (Data.RecipeDef def in Data.GeneratedRecipes.NewRecipes)
            {
                int rid = Injector.ResolveRecipeId(def.Id);
                RecipeProto recipe = LDB.recipes.Select(rid);
                if (recipe == null || recipe.Results == null || recipe.Results.Length == 0)
                {
                    continue;
                }
                ItemProto product = LDB.items.Select(recipe.Results[0]);
                if (product == null)
                {
                    continue;
                }
                Sprite sprite = product.iconSprite;
                if (sprite == null)
                {
                    continue;
                }
                try
                {
                    recipeIconField.SetValue(recipe, sprite);
                    AppliedRecipes++;
                }
                catch
                {
                    // 配方图标只是观感，失败不打断
                }
            }
        }

        /// <summary>编辑器页签图标用：按 key 从 Resources/icons 读取（不存在返回 null，不计数）。</summary>
        internal static Sprite LoadCustomSprite(string key)
        {
            try
            {
                string dir = Path.Combine(Plugin.ResourcesRoot, ResourceDir);
                return LoadSpriteQuiet(dir, key);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>文件不存在时静默返回 null（不计入 MissingFiles，用于可选图标）。</summary>
        private static Sprite LoadSpriteQuiet(string dir, string key)
        {
            if (!File.Exists(Path.Combine(dir, key + ".png")))
            {
                return null;
            }
            return LoadSprite(dir, key);
        }

        private static Sprite LoadSprite(string dir, string key)
        {
            string path = Path.Combine(dir, key + ".png");
            if (!File.Exists(path))
            {
                MissingFiles++;
                return null;
            }
            try
            {
                byte[] data = File.ReadAllBytes(path);
                Texture2D tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(data))
                {
                    MissingFiles++;
                    return null;
                }
                tex.Apply(false, false);
                tex.name = key;
                Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                sprite.name = key;
                return sprite;
            }
            catch (Exception ex)
            {
                MissingFiles++;
                Plugin.Log.LogWarning("[图标] 读取 " + key + ".png 失败：" + ex.Message);
                return null;
            }
        }
    }
}
