using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DSPMechDawn.Features.LabAltRecipes
{
    /// <summary>
    /// 矩阵研究站备选科研配方按钮（如 8191：单极磁石 + 光栅石 → 电磁矩阵 6001）。
    /// 原版 UILabWindow 与 DSPCore.UILabWindowMatrixPatches 只按 ItemProto.maincraft
    /// 为每个矩阵槽位生成一个制造按钮，无法选择同一矩阵的第二条 ERecipeType.Research 配方。
    /// 本特性在研究站处于待机模式时，于原矩阵网格后追加独立克隆按钮，不修改 UILabWindow.itemButtons 数组。
    /// </summary>
    internal static class LabAltRecipesFeature
    {
        private const string LogTag = "[LabAltRecipes]";
        private const string DspCoreHarmonyId = "org.dspmodding.dspcore";

        private sealed class AltSlot
        {
            internal RecipeProto Recipe;
            internal UIButton Button;
            internal Image Icon;
            internal Image Percent;
            internal Image Lock;
            internal Text CountText;
            internal Image[] Incs;
        }

        private sealed class WindowState
        {
            internal readonly List<AltSlot> Slots = new List<AltSlot>();
            internal int BuiltRecipeCount = -1;
            internal int BuiltMatrixCount = -1;
        }

        private static readonly ConditionalWeakTable<UILabWindow, WindowState> Windows =
            new ConditionalWeakTable<UILabWindow, WindowState>();

        private static readonly AccessTools.FieldRef<UILabWindow, PlanetFactory> RefFactory =
            AccessTools.FieldRefAccess<UILabWindow, PlanetFactory>("factory");

        private static readonly AccessTools.FieldRef<UILabWindow, FactorySystem> RefFactorySystem =
            AccessTools.FieldRefAccess<UILabWindow, FactorySystem>("factorySystem");

        private static readonly AccessTools.FieldRef<UILabWindow, Player> RefPlayer =
            AccessTools.FieldRefAccess<UILabWindow, Player>("player");

        private static readonly AccessTools.FieldRef<UILabWindow, GameHistoryData> RefHistory =
            AccessTools.FieldRefAccess<UILabWindow, GameHistoryData>("history");

        private static List<RecipeProto> _cachedAltRecipes = new List<RecipeProto>();
        private static int _cachedRecipeArrayLen = -1;
        private static int _cachedMatrixIdsLen = -1;
        private static long _lastWarnTicks;

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            try
            {
                MethodInfo onUpdate = AccessTools.Method(typeof(UILabWindow), "_OnUpdate", Type.EmptyTypes);
                MethodInfo onDestroy = AccessTools.Method(typeof(UILabWindow), "_OnDestroy", Type.EmptyTypes);
                MethodInfo onFree = AccessTools.Method(typeof(UILabWindow), "_OnFree", Type.EmptyTypes);

                if (onUpdate != null)
                {
                    HarmonyMethod post = new HarmonyMethod(typeof(LabAltRecipesFeature), nameof(OnUpdatePostfix))
                    {
                        after = new string[] { DspCoreHarmonyId }
                    };
                    harmony.Patch(onUpdate, postfix: post);
                }
                else
                {
                    Plugin.Log.LogWarning(LogTag + " 未找到 UILabWindow._OnUpdate，备选科研配方按钮未安装。");
                }

                if (onDestroy != null)
                {
                    harmony.Patch(onDestroy, postfix: new HarmonyMethod(typeof(LabAltRecipesFeature), nameof(OnCleanupPostfix)));
                }
                if (onFree != null)
                {
                    harmony.Patch(onFree, postfix: new HarmonyMethod(typeof(LabAltRecipesFeature), nameof(OnCleanupPostfix)));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(LogTag + " 安装补丁失败（已隔离）：" + ex);
            }
        }

        private static List<RecipeProto> CollectAltResearchRecipes()
        {
            RecipeProto[] recipes = LDB.recipes != null ? LDB.recipes.dataArray : null;
            int[] matrixIds = LabComponent.matrixIds;
            int rLen = recipes != null ? recipes.Length : 0;
            int mLen = matrixIds != null ? matrixIds.Length : 0;

            if (rLen == _cachedRecipeArrayLen && mLen == _cachedMatrixIdsLen)
            {
                return _cachedAltRecipes;
            }

            List<RecipeProto> list = new List<RecipeProto>();
            if (recipes != null && matrixIds != null && LDB.items != null)
            {
                Dictionary<int, int> matrixOrder = new Dictionary<int, int>(matrixIds.Length);
                for (int i = 0; i < matrixIds.Length; i++)
                {
                    if (matrixIds[i] > 0 && !matrixOrder.ContainsKey(matrixIds[i]))
                    {
                        matrixOrder[matrixIds[i]] = i;
                    }
                }

                for (int i = 0; i < recipes.Length; i++)
                {
                    RecipeProto r = recipes[i];
                    if (r == null || r.Type != ERecipeType.Research || Injector.IsDisabledRecipe(r.ID))
                    {
                        continue;
                    }
                    if (r.Results == null || r.Results.Length == 0)
                    {
                        continue;
                    }
                    int prodId = r.Results[0];
                    if (!matrixOrder.ContainsKey(prodId))
                    {
                        continue;
                    }
                    ItemProto prod = LDB.items.Select(prodId);
                    if (prod != null && prod.maincraft != null && prod.maincraft.ID == r.ID)
                    {
                        continue;
                    }
                    list.Add(r);
                }

                list.Sort(delegate (RecipeProto a, RecipeProto b)
                {
                    int oa = matrixOrder[a.Results[0]];
                    int ob = matrixOrder[b.Results[0]];
                    int cmp = oa.CompareTo(ob);
                    return cmp != 0 ? cmp : a.ID.CompareTo(b.ID);
                });
            }

            _cachedAltRecipes = list;
            _cachedRecipeArrayLen = rLen;
            _cachedMatrixIdsLen = mLen;
            return _cachedAltRecipes;
        }

        private static void OnCleanupPostfix(UILabWindow __instance)
        {
            try
            {
                if (__instance == null)
                {
                    return;
                }
                WindowState state;
                if (!Windows.TryGetValue(__instance, out state))
                {
                    return;
                }
                for (int i = 0; i < state.Slots.Count; i++)
                {
                    AltSlot slot = state.Slots[i];
                    if (slot != null && slot.Button != null && slot.Button.gameObject != null)
                    {
                        slot.Button.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(slot.Button.gameObject);
                    }
                }
                state.Slots.Clear();
                state.BuiltRecipeCount = -1;
                state.BuiltMatrixCount = -1;
                Windows.Remove(__instance);
            }
            catch (Exception ex)
            {
                LogWarnThrottled("清理备选按钮异常：" + ex.Message);
            }
        }

        private static void OnUpdatePostfix(UILabWindow __instance)
        {
            try
            {
                if (__instance == null)
                {
                    return;
                }

                WindowState state;
                Windows.TryGetValue(__instance, out state);

                PlanetFactory factory = RefFactory(__instance);
                FactorySystem factorySystem = RefFactorySystem(__instance);
                int labId = __instance.labId;

                if (labId <= 0 || factory == null || factorySystem == null || factorySystem.labPool == null || labId >= factorySystem.labPool.Length)
                {
                    HideAll(state);
                    return;
                }

                LabComponent lab = factorySystem.labPool[labId];
                if (lab.id != labId || lab.researchMode || lab.matrixMode)
                {
                    HideAll(state);
                    return;
                }

                List<RecipeProto> altRecipes = CollectAltResearchRecipes();
                if (altRecipes.Count == 0)
                {
                    HideAll(state);
                    return;
                }

                if (state == null)
                {
                    state = new WindowState();
                    Windows.Add(__instance, state);
                }

                int baseCount = LabComponent.matrixIds != null ? LabComponent.matrixIds.Length : 6;
                if (state.BuiltRecipeCount != altRecipes.Count || state.BuiltMatrixCount != baseCount)
                {
                    RebuildSlots(__instance, state, altRecipes, baseCount);
                }

                if (state.Slots.Count == 0)
                {
                    return;
                }

                int totalCount = Math.Max(baseCount + state.Slots.Count, 7);
                int rows = Math.Max(3, (totalCount - 1) / 3 + 1);
                float stepY = Math.Min(105f, 344f / rows);
                float scale = Math.Min(0.95f, stepY / 105f);

                GameHistoryData history = RefHistory(__instance);

                for (int i = 0; i < state.Slots.Count; i++)
                {
                    AltSlot slot = state.Slots[i];
                    if (slot == null || slot.Button == null || slot.Recipe == null)
                    {
                        continue;
                    }

                    RectTransform rt = slot.Button.gameObject.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        int slotIdx = baseCount + i;
                        float x = (slotIdx % 3 - 1) * 96f - 18f;
                        float y = ((rows - 1) * 0.5f - (slotIdx / 3)) * stepY;
                        rt.anchoredPosition = new Vector2(x, y);
                        rt.localScale = new Vector3(scale, scale, 1f);
                    }

                    RecipeProto recipe = slot.Recipe;
                    bool unlocked = history != null && history.RecipeUnlocked(recipe.ID);

                    if (!slot.Button.gameObject.activeSelf)
                    {
                        slot.Button.gameObject.SetActive(true);
                    }
                    slot.Button.tips.itemId = -recipe.ID;
                    slot.Button.tips.itemInc = 0;
                    slot.Button.tips.itemCount = 0;
                    slot.Button.tips.type = UIButton.ItemTipType.Item;
                    slot.Button.button.interactable = unlocked;

                    ItemProto prod = LDB.items != null && recipe.Results != null && recipe.Results.Length > 0
                        ? LDB.items.Select(recipe.Results[0])
                        : null;
                    Sprite sprite = recipe.iconSprite != null ? recipe.iconSprite : (prod != null ? prod.iconSprite : null);
                    if (slot.Icon != null)
                    {
                        slot.Icon.sprite = sprite;
                        slot.Icon.enabled = unlocked;
                        slot.Icon.rectTransform.sizeDelta = new Vector2(80f, 80f);
                    }
                    if (slot.Percent != null)
                    {
                        slot.Percent.fillAmount = 0f;
                    }
                    if (slot.CountText != null)
                    {
                        slot.CountText.text = unlocked ? UiText.T("珍奇制造", "Rare") : "";
                    }
                    if (slot.Lock != null)
                    {
                        slot.Lock.enabled = !unlocked;
                    }
                    if (slot.Incs != null)
                    {
                        for (int k = 0; k < slot.Incs.Length; k++)
                        {
                            if (slot.Incs[k] != null)
                            {
                                slot.Incs[k].enabled = false;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogWarnThrottled("更新备选按钮异常：" + ex.Message);
            }
        }

        private static void HideAll(WindowState state)
        {
            if (state == null)
            {
                return;
            }
            for (int i = 0; i < state.Slots.Count; i++)
            {
                AltSlot slot = state.Slots[i];
                if (slot != null && slot.Button != null && slot.Button.gameObject != null && slot.Button.gameObject.activeSelf)
                {
                    slot.Button.gameObject.SetActive(false);
                }
            }
        }

        private static void RebuildSlots(UILabWindow window, WindowState state, List<RecipeProto> altRecipes, int baseCount)
        {
            for (int i = 0; i < state.Slots.Count; i++)
            {
                AltSlot old = state.Slots[i];
                if (old != null && old.Button != null && old.Button.gameObject != null)
                {
                    UnityEngine.Object.Destroy(old.Button.gameObject);
                }
            }
            state.Slots.Clear();

            if (window.itemButtons == null || window.itemButtons.Length == 0 || window.itemButtons[0] == null)
            {
                return;
            }

            GameObject template = window.itemButtons[0].gameObject;
            Transform parent = template.transform.parent;
            if (parent == null)
            {
                return;
            }

            for (int i = 0; i < altRecipes.Count; i++)
            {
                RecipeProto recipe = altRecipes[i];
                int recipeId = recipe.ID;
                GameObject go = UnityEngine.Object.Instantiate(template, parent);
                go.name = "mechdawn-lab-alt-recipe-" + recipeId;
                go.SetActive(false);

                UIButton btn = go.GetComponent<UIButton>();
                if (btn == null)
                {
                    UnityEngine.Object.Destroy(go);
                    continue;
                }

                btn.data = recipeId;
                if (btn.button != null)
                {
                    btn.button.onClick.RemoveAllListeners();
                }
                btn.onClick += delegate (int _)
                {
                    OnAltRecipeClick(window, recipeId);
                };

                Transform iconTrans = go.transform.Find("icon");
                Transform fgTrans = go.transform.Find("fg");
                Transform lockTrans = go.transform.Find("locked");
                Transform cntTrans = go.transform.Find("cnt-text");

                Image[] incs = new Image[3];
                if (iconTrans != null)
                {
                    for (int k = 0; k < 3 && k < iconTrans.childCount; k++)
                    {
                        incs[k] = iconTrans.GetChild(k).GetComponent<Image>();
                    }
                }

                state.Slots.Add(new AltSlot
                {
                    Recipe = recipe,
                    Button = btn,
                    Icon = iconTrans != null ? iconTrans.GetComponent<Image>() : null,
                    Percent = fgTrans != null ? fgTrans.GetComponent<Image>() : null,
                    Lock = lockTrans != null ? lockTrans.GetComponent<Image>() : null,
                    CountText = cntTrans != null ? cntTrans.GetComponent<Text>() : null,
                    Incs = incs
                });
            }

            state.BuiltRecipeCount = altRecipes.Count;
            state.BuiltMatrixCount = baseCount;
        }

        private static void OnAltRecipeClick(UILabWindow window, int recipeId)
        {
            try
            {
                if (window == null)
                {
                    return;
                }
                int labId = window.labId;
                PlanetFactory factory = RefFactory(window);
                FactorySystem factorySystem = RefFactorySystem(window);
                Player player = RefPlayer(window);
                GameHistoryData history = RefHistory(window);

                if (labId <= 0 || factory == null || factorySystem == null || player == null || history == null)
                {
                    return;
                }
                if (factorySystem.labPool == null || labId >= factorySystem.labPool.Length)
                {
                    return;
                }
                LabComponent lab = factorySystem.labPool[labId];
                if (lab.id != labId || lab.researchMode || lab.matrixMode)
                {
                    return;
                }
                if (player.inhandItemId > 0)
                {
                    UIRealtimeTip.Popup("不能手动放入物品".Translate());
                    return;
                }
                if (!history.RecipeUnlocked(recipeId))
                {
                    return;
                }

                factorySystem.labPool[labId].SetFunction(false, recipeId, 0, factory.entitySignPool);
                factorySystem.SyncLabFunctions(player, labId);
                factorySystem.SyncLabForceAccMode(player, labId);
            }
            catch (Exception ex)
            {
                LogWarnThrottled("点击备选配方异常：" + ex.Message);
            }
        }

        private static void LogWarnThrottled(string msg)
        {
            long now = DateTime.UtcNow.Ticks;
            if (now - _lastWarnTicks < TimeSpan.TicksPerSecond * 10)
            {
                return;
            }
            _lastWarnTicks = now;
            Plugin.Log.LogWarning(LogTag + " " + msg);
        }
    }
}
