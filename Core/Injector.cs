using System;
using System.Collections.Generic;
using System.Reflection;
using CommonAPI.Systems;
using CommonAPI.Systems.ModLocalization;
using DSPMechDawn.Data;
using UnityEngine;

namespace DSPMechDawn
{
    /// <summary>
    /// 全量 Proto 注入：材料 → 建筑（模型+物品）→ 配方（新增+原版编辑）→ 科技 → 本地化。
    /// 顺序有讲究：RegisterRecipe 在 name/icon 为空时会读 output[0] 的物品，所以方法必须先注册完物品。
    /// </summary>
    internal static class Injector
    {
        private static readonly List<RecipeDef> newRecipeList = new List<RecipeDef>();
        private static readonly List<RecipeEditDef> editRecipeList = new List<RecipeEditDef>();
        private static readonly List<TechDef> techList = new List<TechDef>();
        private static readonly List<ItemProto> buildingItems = new List<ItemProto>();
        private static readonly List<int> registeredItemIds = new List<int>();

        internal static void RegisterAll()
        {
            RegisterMaterials();
            RegisterBuildings();
            RegisterRecipes();
            RegisterTechs();
            RegisterLocalization();
            RenameVanillaItems();
            ClearIconDescs();
        }

        /// <summary>
        /// CommonAPI 会给每个注册物品塞一条 IconDesc，而它的 IconSetPatch 会按图标索引写 itemDescArr（长度 25000）。
        /// 原版高编号图标（索引 ≥625）会越界抛 IndexOutOfRange，导致 IconSet.Create 中断、物品图标描述全丢。
        /// 这里把我们注册的物品从 itemIconDescs 里摘掉：只影响皮带图标配色，不影响物品本身。
        /// </summary>
        private static void ClearIconDescs()
        {
            try
            {
                FieldInfo field = typeof(ProtoRegistry).GetField(
                    "itemIconDescs", BindingFlags.NonPublic | BindingFlags.Static);
                if (field == null)
                {
                    Plugin.Log.LogWarning("找不到 ProtoRegistry.itemIconDescs，跳过图标描述清理。");
                    return;
                }
                object dict = field.GetValue(null);
                MethodInfo remove = dict.GetType().GetMethod("Remove", new Type[] { typeof(int) });
                if (remove == null)
                {
                    Plugin.Log.LogWarning("itemIconDescs 没有 Remove(int)，跳过清理。");
                    return;
                }
                int removed = 0;
                foreach (int id in registeredItemIds)
                {
                    if ((bool)remove.Invoke(dict, new object[] { id }))
                    {
                        removed++;
                    }
                }
                Plugin.Log.LogInfo(string.Format("图标描述清理：移除 {0}/{1} 条（避免 IconSet 越界）。", removed, registeredItemIds.Count));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("图标描述清理失败（不影响注入）：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------ items
        private static void RegisterMaterials()
        {
            int ok = 0;
            foreach (ItemDef def in GeneratedItems.Materials)
            {
                try
                {
                    ItemProto proto = ProtoRegistry.RegisterItem(
                        def.Id, def.NameKey, def.DescKey, def.Icon, def.GridIndex, def.Stack, EItemType.Material);
                    if (proto != null && def.Fluid)
                    {
                        proto.IsFluid = true;
                    }
                    registeredItemIds.Add(def.Id);
                    ok++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("注册材料 {0} 失败：{1}", def.Id, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("材料注册完成：{0}/{1}", ok, GeneratedItems.Materials.Length));
        }

        private static void RegisterBuildings()
        {
            int ok = 0;
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                try
                {
                    ItemProto srcItem = LDB.items.Select(def.SrcItemId);
                    if (srcItem == null)
                    {
                        Plugin.Log.LogError(string.Format("建筑 {0} 的克隆源物品 {1} 不存在，跳过。", def.Id, def.SrcItemId));
                        continue;
                    }
                    ModelProto srcModel = LDB.models.Select(srcItem.ModelIndex);
                    if (srcModel == null)
                    {
                        Plugin.Log.LogError(string.Format("建筑 {0} 的克隆源模型 {1} 不存在，跳过。", def.Id, srcItem.ModelIndex));
                        continue;
                    }

                    ModelProto model = ProtoRegistry.RegisterModel(def.ModelId, srcModel.PrefabPath);
                    if (model != null)
                    {
                        model.HpMax = srcModel.HpMax;
                        model.HpUpgrade = srcModel.HpUpgrade;
                        model.HpRecover = srcModel.HpRecover;
                        model.ObjectType = srcModel.ObjectType;
                        model.RendererType = srcModel.RendererType;
                        model.RotSymmetry = srcModel.RotSymmetry;
                        model.Order = srcModel.Order;
                    }

                    ItemProto item = ProtoRegistry.RegisterItem(
                        def.Id, def.NameKey, def.DescKey, def.Icon, def.GridIndex, def.Stack, EItemType.Production);
                    if (model != null && item != null)
                    {
                        ProtoRegistry.AddModelToItemProto(model, item, new int[1] { 1 }, def.BuildIndex);
                        item.PreTechOverride = def.PreTech;
                        buildingItems.Add(item);
                        registeredItemIds.Add(item.ID);
                        ok++;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("注册建筑 {0} 失败：{1}", def.Id, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("建筑注册完成：{0}/{1}（模型 700–709；其中 {2} 个为〔0.4.0〕旧档兼容壳 BuildIndex=0；2714 无人机采矿基站已注册）", ok, GeneratedItems.Buildings.Length, ShellCount()));
        }

        // ------------------------------------------------------------------ recipes
        private static void RegisterRecipes()
        {
            int okNew = 0;
            int mappedCount = 0;
            Plugin.Log.LogInfo("配方 ID：数据文件直接使用 8001–8213（<12000 满足 IconSet，<32767 满足存档/蓝图 short；0.4.1 起取消运行期映射）");
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                try
                {
                    ERecipeType type = (ERecipeType)(byte)def.Type;
                    int runtimeId = def.Id;
                    if (runtimeId != def.Id)
                    {
                        mappedCount++;
                        // 只在注册前做一次冲突检查：目标 ID 已被原版/其它 MOD 占用时必须醒目标记（理论不会命中）。
                        if (LDB.recipes.Select(runtimeId) != null)
                        {
                            Plugin.Log.LogError(string.Format(
                                "[配方ID映射] 运行期 ID {0}（文档 {1}）已被占用，将覆盖注册；请检查其它 MOD 的配方号段。",
                                runtimeId, def.Id));
                        }
                    }
                    RecipeProto proto = ProtoRegistry.RegisterRecipe(
                        runtimeId, type, def.Time, def.In, def.InCount, def.Out, def.OutCount,
                        string.Empty, def.Tech, def.GridIndex, def.NameKey, string.Empty);
                    if (proto != null)
                    {
                        proto.Handcraft = def.Handcraft;
                        proto.Explicit = false;
                        okNew++;
                    }
                    newRecipeList.Add(def);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("注册配方 {0} 失败：{1}", def.Id, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("[配方ID映射] 已映射 {0} 条配方（文档 ID → 运行期 ID）", mappedCount));

            int okEdit = 0;
            foreach (RecipeEditDef def in GeneratedRecipes.Edits)
            {
                try
                {
                    ERecipeType type = (ERecipeType)(byte)def.Type;
                    ProtoRegistry.EditRecipe(
                        def.Id, type, def.Time, def.In, def.InCount, def.Out, def.OutCount, string.Empty);
                    editRecipeList.Add(def);
                    okEdit++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("编辑原版配方 {0} 失败：{1}", def.Id, ex));
                }
            }

            Plugin.Log.LogInfo(string.Format("配方注册完成：新增 {0}/{1}，原版编辑 {2}/{3}",
                okNew, GeneratedRecipes.NewRecipes.Length, okEdit, GeneratedRecipes.Edits.Length));
        }


        // ------------------------------------------------------------------ techs
        private static void RegisterTechs()
        {
            int ok = 0;
            foreach (TechDef def in GeneratedTechs.All)
            {
                try
                {
                    TechProto proto = ProtoRegistry.RegisterTech(
                        def.Id, def.NameKey, def.DescKey, def.ConclusionKey, def.Icon,
                        def.Pre, def.Items, def.ItemPoints, def.HashNeeded, def.Unlock,
                        new Vector2(def.X, def.Y));
                    if (proto != null)
                    {
                        proto.IsHiddenTech = def.Hidden;
                        proto.IsLabTech = def.LabTech;
                        if (def.Pre != null)
                        {
                            proto.PreTechs = def.Pre;
                            proto.PreTechsImplicit = new int[0];
                        }
                        ok++;
                    }
                    techList.Add(def);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("注册科技 {0} 失败：{1}", def.Id, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("科技注册完成：{0}/{1}", ok, GeneratedTechs.All.Length));
        }

        // ------------------------------------------------------------------ localization
        private static void RegisterLocalization()
        {
            int ok = 0;
            foreach (TextDef def in GeneratedText.All)
            {
                try
                {
                    LocalizationModule.RegisterTranslation(def.Key, def.En, def.Cn, string.Empty);
                    ok++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("注册文案 {0} 失败：{1}", def.Key, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("文案注册完成：{0}/{1}", ok, GeneratedText.All.Length));
        }

        private static void RenameVanillaItems()
        {
            int ok = 0;
            foreach (RenameDef def in GeneratedVanilla.Renames)
            {
                if (def.Cn == def.OldKey)
                {
                    continue;
                }
                try
                {
                    LocalizationModule.EditTranslation(def.OldKey, def.En, def.Cn, string.Empty);
                    ok++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("改名 {0}→{1} 失败：{2}", def.OldKey, def.Cn, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("原版物品改名完成：{0}/{2}（{1}）", ok, RenameSummary(), GeneratedVanilla.Renames.Length));
        }

        private static string RenameSummary()
        {
            string s = string.Empty;
            foreach (RenameDef def in GeneratedVanilla.Renames)
            {
                if (def.Cn != def.OldKey)
                {
                    s += (s.Length == 0 ? string.Empty : "，") + def.OldKey + "→" + def.Cn;
                }
            }
            return s;
        }

        // ------------------------------------------------------------------ post-load fixes
        private static bool postEditsApplied;
        private static bool postLoadReached;

        /// <summary>LDB 是否已完成「EditProto 之后」的收尾（此时前置 MOD 的 proto 也才真正可用）。</summary>
        internal static bool PostEditsApplied
        {
            get { return postEditsApplied; }
        }

        /// <summary>§9.1 停用的原版配方 ID（可燃冰→石墨烯；〔0.6.0〕#14 追加 4 条稀有矿高效配方 29/35/69/100）。</summary>
        private static readonly int[] DisabledVanillaRecipes = new int[] { 32, 29, 35, 69, 100 };

        /// <summary>
        /// v1.12 P1/P2 被新链取代、需要停用的本 MOD 配方（GridIndex=0 + Handcraft=false，原型保留以兼容旧档）。
        /// 〔0.5.1〕8003（烧结矿）连同物品 45003/6102 已彻底删除，故从清单移除。
        /// </summary>
        private static readonly int[] RetiredModRecipes = new int[] { 8002, 8035, 8037, 8042 };

        /// <summary>§16.1/§17.1：改由 1981 磁线圈工业解锁的 9 条原版配方（7/8/10/12/48/56/64/105/125；9 仍在蓝糖）。</summary>
        private static readonly int[] CoilIndustryRecipes = new int[] { 7, 8, 10, 12, 48, 56, 64, 105, 125 };

        /// <summary>
        /// LDBTool 的 VFPreloadPostPatch 顺序是：PostAddDataAction（我们在这里收到 onLoadingFinished）
        /// → AddProtos(PostToAdd) → EditDataAction（CommonAPI 的 EditProto 用 CopyPropsTo 覆盖原版配方）。
        /// 所以 onLoadingFinished 里写原版配方的标志会被 EditProto 覆盖回去，必须在 EditProto 之后再写一次。
        /// Plugin.Update 每帧调用本方法，直到成功为止（此时 prefabDesc 也已就绪）。
        /// </summary>
        internal static void TryApplyPostEdits()
        {
            if (postEditsApplied)
            {
                return;
            }
            if (LDB.recipes == null || LDB.recipes.dataArray.Length == 0 || LDB.items == null || LDB.items.dataArray.Length == 0)
            {
                return;
            }

            // 主菜单阶段 LDB 可能只是半初始化的空壳（Select 返回 null 且大量刷警告），
            // 只有 onLoadingFinished（LDBTool Post Loading 时）之后才是真正可用的数据。
            // 用"能否查到自己的第一条配方"作为就绪探针，不满足就静默等待下一帧。
            if (!postLoadReached || newRecipeList.Count == 0 || LDB.recipes.Select(newRecipeList[0].Id) == null)
            {
                return;
            }

            try
            {
                ApplyRecipeFlags(false);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("EditProto 之后回填配方标志失败：" + ex);
                return;
            }

            int buildingApplied = 0;
            try
            {
                buildingApplied = ApplyBuildingRecipeTypes(false);
            }
            catch (Exception ex3)
            {
                Plugin.Log.LogError("EditProto 之后回填建筑配方类型失败：" + ex3);
            }

            try
            {
                DisableVanillaRecipes(false);
            }
            catch (Exception ex4)
            {
                Plugin.Log.LogError("停用原版配方失败：" + ex4);
            }

            try
            {
                RewireCoilIndustryRecipes(false);
            }
            catch (Exception ex5)
            {
                Plugin.Log.LogError("磁线圈工业改到 1981 失败：" + ex5);
            }

            // 〔0.4.0〕EditProto 之后必须再写一次：57/63 在本 MOD 的 Edits 里，
            // CommonAPI 的 EditRecipe 可能把它们的 GridIndex 覆盖回去。
            try
            {
                ApplyVanillaGridMoves(false);
            }
            catch (Exception ex7)
            {
                Plugin.Log.LogError("[0.4.0] EditProto 之后原版冶炼配方移页失败：" + ex7);
            }

            try
            {
                ApplyVanillaGridFixups(false);
            }
            catch (Exception ex8)
            {
                Plugin.Log.LogError("[0.4.0] EditProto 之后原版配方撞格修复失败：" + ex8);
            }

            // 〔0.4.1〕“制造页”撤销：MOD 非冶炼配方填回物品/建筑页空格（必须在 150/151 落位之后）。
            try
            {
                ApplyCraftRecipeRelocation(false);
            }
            catch (Exception ex11)
            {
                Plugin.Log.LogError("[0.4.1] 制造页配方迁回失败：" + ex11);
            }

            // v1.12：1011 改名陨铁后，燃料/矿簇/图标等原版语义必须一起改造（EditProto 之后才稳定）。
            try
            {
                VanillaItemCompat.Apply();
            }
            catch (Exception ex6)
            {
                Plugin.Log.LogError("原版物品语义补全（陨铁改造）失败：" + ex6);
            }

            // 〔0.4.1〕文案落地：CommonAPI/LDBTool 注入的 proto 不会走引擎的 Preload，
            // 因此 `name/desc` 一直停在本地化键上（0.4.0 实机：物品/科技名全是 MechDawn_*_Name，矿名停在原版）。
            // 必须在 VanillaItemCompat 之后（它先把新译文写进当前语言串表）。
            try
            {
                ProtoLocalization.Apply();
            }
            catch (Exception ex9)
            {
                Plugin.Log.LogError("文案落地失败：" + ex9);
            }

            // 〔0.5.1〕幽灵物品：maincraft 重指到有效配方（幂等；只处理本 MOD 材料）。
            try
            {
                RepairModItemMaincraft(false);
            }
            catch (Exception ex13)
            {
                Plugin.Log.LogError("[0.5.1] maincraft 重指失败：" + ex13);
            }

            // prefabDesc 还没加载出来时留到下一帧再试（正常在 PostAdd 内就已加载）。
            // 〔0.4.0〕4 座建筑删除后只剩 2705 一处会写类型（applied 由 &gt;=5 改为 &gt;=1），
            // 否则收尾阶段永远不会置 postEditsApplied，前置检查与 DevAutoLoad 都会卡住。
            if (buildingApplied < 1)
            {
                return;
            }
            postEditsApplied = true;
        }

        internal static void OnLoadingFinished()
        {
            postLoadReached = true;
            try
            {
                ApplyRecipeFlags();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("收尾阶段修正配方标志失败：" + ex);
            }

            try
            {
                ApplyBuildingRecipeTypes();
            }
            catch (Exception ex3)
            {
                Plugin.Log.LogError("收尾阶段修正建筑配方类型失败：" + ex3);
            }

            try
            {
                DisableVanillaRecipes();
            }
            catch (Exception ex4)
            {
                Plugin.Log.LogError("收尾阶段停用原版配方失败：" + ex4);
            }

            // v1.12：被新链取代的 4 条本 MOD 配方（8002/8035/8037/8042）同样要在收尾阶段停用。
            try
            {
                DisableRetiredModRecipes();
            }
            catch (Exception ex5)
            {
                Plugin.Log.LogError("收尾阶段停用被取代的本 MOD 配方失败：" + ex5);
            }

            try
            {
                RewireCoilIndustryRecipes();
            }
            catch (Exception ex6)
            {
                Plugin.Log.LogError("收尾阶段磁线圈工业改到 1981 失败：" + ex6);
            }

            // 〔0.4.0〕原版 6 条 Type=1 冶炼配方只移 GridIndex（能进熔炼页、又不与原版 1/2 页重复）。
            try
            {
                ApplyVanillaGridMoves();
            }
            catch (Exception ex8)
            {
                Plugin.Log.LogError("[0.4.0] 原版冶炼配方移页失败：" + ex8);
            }

            // 〔0.4.0〕原版编辑配方 150/151 与 41/44 同类型撞格修复（只改 GridIndex）。
            try
            {
                ApplyVanillaGridFixups();
            }
            catch (Exception ex9)
            {
                Plugin.Log.LogError("[0.4.0] 原版配方撞格修复失败：" + ex9);
            }

            // 〔0.4.1〕制造页配方迁回物品/建筑页空格。
            try
            {
                ApplyCraftRecipeRelocation();
            }
            catch (Exception ex12)
            {
                Plugin.Log.LogError("[0.4.1] 制造页配方迁回失败：" + ex12);
            }

            // M1/M2/M3：配方行写了 Tech，但科技行的 UnlockRecipes 必须同步收进该配方，
            // 否则新档研发完科技后配方仍锁定（运行期只认 TechProto.UnlockRecipes）。
            try
            {
                AppendRecipeUnlocksToTechs();
            }
            catch (Exception ex7)
            {
                Plugin.Log.LogError("收尾阶段补全科技解锁清单失败：" + ex7);
            }

            // 〔0.5.1〕幽灵物品清理：停用配方会留下来 maincraft，导致 UI「该版本尚未加入」。
            // 必须在 AppendRecipeUnlocksToTechs 之后（FindPreTech 依赖科技 UnlockRecipes 已收尾）。
            try
            {
                RepairModItemMaincraft();
            }
            catch (Exception ex13)
            {
                Plugin.Log.LogError("[0.5.1] 收尾阶段 maincraft 重指失败：" + ex13);
            }

            // 〔0.4.1〕收尾阶段再兜底一次文案落地：此时 EditProto / 格位还原都已定型，
            // 名字键一定能翻出当前语言文本（`.Applied` 幂等，重复调用无成本）。
            try
            {
                ProtoLocalization.Apply();
            }
            catch (Exception ex10)
            {
                Plugin.Log.LogError("收尾阶段文案落地失败：" + ex10);
            }

            try
            {
                ReportCounts();
            }
            catch (Exception ex2)
            {
                Plugin.Log.LogWarning("统计输出失败（不影响功能）：" + ex2.Message);
            }

            DevAutoLoad.Arm();
        }

        /// <summary>
        /// 建筑克隆的是原版同尺寸机器，克隆源只决定外观/接口/耗电基准，
        /// 具体"能装哪类配方"由 prefabDesc.assemblerRecipeType 决定。
        /// 〔0.4.0〕2701–2704 已删除（仅保留旧档兼容壳，BuildIndex=0、不再返回类型），
        /// 原专属类型 22/23/24/25 一并撤销，配方改回原版类型（制造/冶炼/化工）；
        /// 2705 物质重组炉仍走 21；元素熔炉(2713) 的 20 只在装了 furnace 特性时才写，不在这里写。
        /// </summary>
        /// <summary>
        /// §9.1：1011 可燃冰改名为「陨铁」并作为新矿脉产物，原版「可燃冰→石墨烯」配方必须停用，
        /// 否则玩家会拿陨铁炼石墨烯。停用不断链：原版 31（高能石墨→石墨烯）保底。
        /// 做法：GridIndex 置 0（配方选择器跳过 GridIndex &lt; 1101 的配方）、Handcraft=false。
        /// </summary>
        private static void DisableVanillaRecipes(bool verbose = true)
        {
            foreach (int id in DisabledVanillaRecipes)
            {
                RecipeProto proto = LDB.recipes.Select(id);
                if (proto == null)
                {
                    if (verbose)
                    {
                        Plugin.Log.LogWarning("[原版改造] 找不到要停用的配方 " + id);
                    }
                    continue;
                }
                if (proto.GridIndex == 0 && !proto.Handcraft)
                {
                    continue;
                }
                proto.GridIndex = 0;
                proto.Handcraft = false;
                proto.Explicit = false;
                if (verbose)
                {
                    Plugin.Log.LogInfo("[原版改造] 停用配方 " + id + "（" + proto.Name + "）：GridIndex=0、Handcraft=false");
                }
            }
            if (verbose)
            {
                Plugin.Log.LogInfo("[原版改造] 停用原版配方完成：" + DisabledVanillaRecipes.Length + " 条");
            }
        }

        /// <summary>
        /// §16.1 / §17.1：9 条原版「磁线圈/电路板」系配方从原版科技搬到 1981 磁线圈工业。
        /// 原版科技（实测 1001/1002/1101/1401/1412/1801/1805）的 UnlockRecipes 里必须移除它们，
        /// 否则老科技仍会解锁 →「只在 1981」的验收不成立。
        /// （配方 9 电磁矩阵按 v1.11 总表备注仍由蓝糖解锁，不在本清单，见 DEVLOG 口径说明。）
        /// </summary>
        /// <summary>
        /// v1.12：被新链取代的 4 条本 MOD 配方（8002/8035/8037/8042）停用通道。
        /// 〔0.5.1〕8003 与物品 6102 已彻底删除，不再在本清单里。
        /// 与停用原版配方同口径：GridIndex=0 + Handcraft=false + Explicit=false，原型保留（旧档引用的配方 ID 不会炸）。
        /// </summary>
        private static void DisableRetiredModRecipes()
        {
            int retired = 0;
            foreach (int docId in RetiredModRecipes)
            {
                int runtimeId;
                try
                {
                    runtimeId = docId;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[v1.12] 停用配方 " + docId + " 映射失败：" + ex.Message);
                    continue;
                }
                RecipeProto proto = LDB.recipes.Select(runtimeId);
                if (proto == null)
                {
                    Plugin.Log.LogWarning("[v1.12] 找不到要停用的配方 " + docId + "（运行期 " + runtimeId + "）");
                    continue;
                }
                proto.GridIndex = 0;
                proto.Handcraft = false;
                proto.Explicit = false;
                retired++;
                Plugin.Log.LogInfo(string.Format("[v1.12] 停用配方 {0}（{1}，运行期 {2}）：被新链取代，GridIndex=0、Handcraft=false", docId, proto.Name, runtimeId));
            }
            Plugin.Log.LogInfo(string.Format("[v1.12] 停用被取代配方完成：{0}/{1}", retired, RetiredModRecipes.Length));
        }

        /// <summary>
        /// 〔0.5.1〕幽灵物品清理：把本 MOD 材料物品的 `maincraft` 从「停用 / 无有效格位」配方重指到有效配方。
        ///
        /// 根因：引擎 `ItemProto.FindRecipes()` 只按产出顺序挑 maincraft，配方被停用（GridIndex=0）后
        /// maincraft 仍指向旧配方；`FindPreTech()` 在科技 UnlockRecipes 里找不到它 ⇒ `missingTech=true`，
        /// UI 显示「制造于 冶炼设备 / 该版本尚未加入」。
        ///
        /// 规则（Lead 0.5.1 口径）：
        ///  - maincraft 属于 `RetiredModRecipes` 或 `GridIndex&lt;1101` → 从 `LDB.recipes.dataArray` 里找
        ///    **第一条有效**配方（非停用、GridIndex≥1101、Results 含该物品），设 maincraft/maincraftProductCount
        ///    后调用 public `FindPreTech()`；
        ///  - 找不到有效配方（如 1002 单质铜 / 6180 黄铜矿 = 矿脉来源）→ `maincraft=null; missingTech=false; preTech=null`
        ///    （避免拼出「该版本尚未加入」）；
        ///  - 幂等；只处理本 MOD 材料（`GeneratedItems.Materials`）。
        /// 注：`FindRecipes()` 缓存的 `item.recipes` 列表可能仍含停用配方，但物品详情/制造于用的是 maincraft，
        /// 本修复足够；若后续发现引擎别处用 recipes 列表展示，再单独立项。
        /// </summary>
        private static void RepairModItemMaincraft(bool verbose = true)
        {
            if (LDB.items == null || LDB.recipes == null || LDB.recipes.dataArray == null)
            {
                return;
            }
            int repaired = 0;
            int cleared = 0;
            List<string> details = verbose ? new List<string>() : null;
            foreach (ItemDef def in GeneratedItems.Materials)
            {
                ItemProto item = LDB.items.Select(def.Id);
                if (item == null)
                {
                    continue;
                }
                RecipeProto current = item.maincraft;
                bool needsRepair = current != null &&
                    (Array.IndexOf(RetiredModRecipes, current.ID) >= 0 || current.GridIndex < 1101);
                if (!needsRepair)
                {
                    continue;
                }
                RecipeProto alt = null;
                int altCount = 1;
                for (int i = 0; i < LDB.recipes.dataArray.Length; i++)
                {
                    RecipeProto r = LDB.recipes.dataArray[i];
                    if (r == null || r.Results == null
                        || Array.IndexOf(RetiredModRecipes, r.ID) >= 0
                        || r.GridIndex < 1101)
                    {
                        continue;
                    }
                    for (int k = 0; k < r.Results.Length; k++)
                    {
                        if (r.Results[k] == def.Id)
                        {
                            alt = r;
                            altCount = r.ResultCounts != null && k < r.ResultCounts.Length ? r.ResultCounts[k] : 1;
                            break;
                        }
                    }
                    if (alt != null)
                    {
                        break;
                    }
                }
                try
                {
                    if (alt != null)
                    {
                        item.maincraft = alt;
                        item.maincraftProductCount = altCount;
                        item.FindPreTech();
                        repaired++;
                        if (details != null)
                        {
                            details.Add(def.Id + "→" + alt.ID);
                        }
                    }
                    else
                    {
                        item.maincraft = null;
                        item.maincraftProductCount = 0;
                        item.missingTech = false;
                        item.preTech = null;
                        cleared++;
                        if (details != null)
                        {
                            details.Add(def.Id + "→(无有效配方，置空)");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[幽灵清理] 物品 " + def.Id + " maincraft 重指失败：" + ex.Message);
                }
            }
            if (verbose)
            {
                Plugin.Log.LogInfo(string.Format("[幽灵清理] maincraft 重指 {0} 条、置空 {1} 条{2}",
                    repaired, cleared,
                    details != null && details.Count > 0 ? "：" + string.Join("，", details.ToArray()) : string.Empty));
            }
        }

        private static void RewireCoilIndustryRecipes(bool verbose = true)
        {
            int removed = 0;
            for (int i = 0; i < LDB.techs.dataArray.Length; i++)
            {
                TechProto tech = LDB.techs.dataArray[i];
                if (tech == null || tech.UnlockRecipes == null || tech.UnlockRecipes.Length == 0 || tech.ID == 1981)
                {
                    continue;
                }
                List<int> kept = new List<int>(tech.UnlockRecipes.Length);
                bool changed = false;
                for (int j = 0; j < tech.UnlockRecipes.Length; j++)
                {
                    int rid = tech.UnlockRecipes[j];
                    if (Array.IndexOf(CoilIndustryRecipes, rid) >= 0)
                    {
                        changed = true;
                        removed++;
                    }
                    else
                    {
                        kept.Add(rid);
                    }
                }
                if (changed)
                {
                    tech.UnlockRecipes = kept.ToArray();
                    if (verbose)
                    {
                        Plugin.Log.LogInfo("[原版改造] 科技 " + tech.ID + "（" + tech.Name + "）移除磁线圈系配方解锁");
                    }
                }
            }

            TechProto home = LDB.techs.Select(1981);
            int added = 0;
            if (home != null)
            {
                List<int> merged = new List<int>(home.UnlockRecipes ?? new int[0]);
                for (int i = 0; i < CoilIndustryRecipes.Length; i++)
                {
                    if (!merged.Contains(CoilIndustryRecipes[i]))
                    {
                        merged.Add(CoilIndustryRecipes[i]);
                        added++;
                    }
                }
                if (added > 0)
                {
                    home.UnlockRecipes = merged.ToArray();
                }
                for (int i = 0; i < CoilIndustryRecipes.Length; i++)
                {
                    RecipeProto rp = LDB.recipes.Select(CoilIndustryRecipes[i]);
                    if (rp != null)
                    {
                        rp.preTech = home;
                    }
                }
            }
            if (verbose)
            {
                Plugin.Log.LogInfo(string.Format("[原版改造] 磁线圈工业改到 1981 完成：从原版科技移除 {0} 条、向 1981 补 {1} 条", removed, added));
            }
        }

        /// <summary>
        /// M1/M2/M3（数据审计 2026-11-10）：把「配方行写的解锁科技」同步进科技对象的 UnlockRecipes。
        /// 运行期解锁只走 TechProto.UnlockRecipes（RecipeProto.preTech 只被 LDBTool 的读档补丁使用），
        /// 所以单极替代配方 8189–8198 若不显式追加进原版科技，新档永远拿不到；
        /// 8122–8124（科技 1967）、8030（1921）、8057（1914）同理由此闭环。
        /// 已有的跳过，不制造重复项；Tech=0 的开局配方不处理（初始即解锁）。
        /// </summary>
        /// <summary>
        /// 〔0.4.0〕原版 6 条 `Type=1 冶炼` 配方只移动 GridIndex（内容 / 类型 / 解锁 / 手搓不动）：
        /// 37 晶格硅 / 57 玻璃 / 60 金刚石 / 61 金刚石（高效）/ 63 钢材 / 66 钛合金 → 3612–3617。
        /// 这样「熔炼页 = 全部冶炼配方」，原版物品页/建筑页不再重复出现这些配方（用户 issue 2/5）。
        /// 为什么不用 `RecipeEditDef`：`ProtoRegistry.EditRecipe` 会用传入的 In/Out/Time 覆盖原版内容，
        /// 而这里要求配方内容一字不动，所以只在收尾阶段直接写 `RecipeProto.GridIndex`。
        /// 幂等；两处调用（onLoadingFinished + EditProto 之后）保证 57/63 被 EditRecipe 覆盖后也能回填。
        /// </summary>
        private static void ApplyVanillaGridMoves(bool verbose = true)
        {
            int applied = 0;
            int missing = 0;
            int[] ids = GeneratedRecipes.VanillaGridMoveIds;
            int[] grids = GeneratedRecipes.VanillaGridMoveGrids;
            if (ids == null || grids == null || ids.Length != grids.Length)
            {
                Plugin.Log.LogError("[0.4.0] VanillaGridMoves 表长度不一致，跳过原版冶炼配方移页。");
                return;
            }
            for (int i = 0; i < ids.Length; i++)
            {
                RecipeProto proto = LDB.recipes.Select(ids[i]);
                if (proto == null)
                {
                    missing++;
                    if (verbose)
                    {
                        Plugin.Log.LogWarning("[0.4.0] 找不到原版冶炼配方 " + ids[i] + "，无法移页。");
                    }
                    continue;
                }
                if (proto.GridIndex != grids[i])
                {
                    proto.GridIndex = grids[i];
                    applied++;
                }
            }
            if (verbose)
            {
                Plugin.Log.LogInfo(string.Format(
                    "[0.4.0] 原版冶炼配方移页：{0}/{1} 条写入 3xxx（37 晶格硅→{2} / 57 玻璃→{3} / 60 金刚石→{4} / 61 金刚石(高效)→{5} / 63 钢材→{6} / 66 钛合金→{7}；缺失 {8}）",
                    applied, ids.Length, grids[0], grids[1], grids[2], grids[3], grids[4], grids[5], missing));
            }
        }

        /// <summary>
        /// 〔0.4.0〕原版编辑配方 150/151（护卫舰/驱逐舰）的 GridIndex 撞格修复：
        /// 原版 150/151 与 41（氘核燃料棒）/44（反物质燃料棒）**同为 `ERecipeType.Assemble`**、GridIndex 也相同
        /// （实测 150=1610/41=1610、151=1611/44=1611），配方选择器里 150/151 会覆盖 41/44（issue：auditrecipes 撞格）。
        /// 处理：只在**同类型**里找未占用的 `1xxx` 槽位（GridIndex≥1101、row<8、col<14），按 id 升序逐条分配，
        /// 幂等；不动配方内容/类型/解锁。写入点与 VanillaGridMoves 同一时机（收尾 + EditProto 之后）。
        /// </summary>
        private static void ApplyVanillaGridFixups(bool verbose = true)
        {
            int[] fixIds = GeneratedRecipes.VanillaGridFixIds;
            int[] fixSlots = GeneratedRecipes.VanillaGridFixSlots;
            int assigned = 0;
            for (int i = 0; i < fixIds.Length; i++)
            {
                RecipeProto proto = LDB.recipes.Select(fixIds[i]);
                if (proto == null)
                {
                    if (verbose)
                    {
                        Plugin.Log.LogWarning("[0.4.1] 找不到原版配方 " + fixIds[i] + "，跳过格位还原。");
                    }
                    continue;
                }
                // 目标槽位：写死（1704/1705 = 第 VII 行第 4、5 列的空格）。
                int want = (fixSlots != null && i < fixSlots.Length) ? fixSlots[i] : 0;
                if (want > 0 && !IsSlotTakenByOther(want, proto, fixIds))
                {
                    if (proto.GridIndex != want)
                    {
                        int old2 = proto.GridIndex;
                        proto.GridIndex = want;
                        assigned++;
                        if (verbose)
                        {
                            Plugin.Log.LogInfo(string.Format(
                                "[0.4.1] 格位还原：原版配方 {0}（{1}）GridIndex {2} → {3}（第 VII 行第 {4} 列空格）",
                                proto.ID, proto.name, old2, want, want % 100));
                        }
                    }
                    continue;
                }

                // 目标被占：回退到「同类型未占用的 1xxx 空槽」，仍然保持幂等。
                HashSet<int> occupied = new HashSet<int>();
                for (int k = 0; k < LDB.recipes.dataArray.Length; k++)
                {
                    RecipeProto other = LDB.recipes.dataArray[k];
                    if (other == null || other.ID == proto.ID || other.Type != proto.Type)
                    {
                        continue;
                    }
                    if (other.GridIndex >= 1101)
                    {
                        occupied.Add(other.GridIndex);
                    }
                }
                int chosen = 0;
                for (int row = 1; row <= 7 && chosen == 0; row++)
                {
                    for (int col = 0; col < 14; col++)
                    {
                        int candidate = 1000 + row * 100 + col + 1;
                        if (!occupied.Contains(candidate))
                        {
                            chosen = candidate;
                            break;
                        }
                    }
                }
                if (chosen == 0)
                {
                    Plugin.Log.LogWarning("[0.4.1] 配方 " + proto.ID + " 的目标槽位被占且找不到空位，保持 GridIndex=" + proto.GridIndex);
                    continue;
                }
                if (proto.GridIndex != chosen)
                {
                    int old = proto.GridIndex;
                    proto.GridIndex = chosen;
                    assigned++;
                    if (verbose)
                    {
                        Plugin.Log.LogWarning(string.Format(
                            "[0.4.1] 目标槽位 {0} 已被占用，配方 {1}（{2}）回退到 {3}（原 {4}）",
                            want, proto.ID, proto.name, chosen, old));
                    }
                }
            }
            if (verbose)
            {
                Plugin.Log.LogInfo(string.Format("[0.4.1] 原版格位还原完成：{0}/{1} 条（150→1704 / 151→1705）", assigned, fixIds.Length));
            }
        }

        /// <summary>目标槽位是否已被「别的配方」占用（另一条同样要落位的配方不算冲突）。</summary>
        private static bool IsSlotTakenByOther(int gridIndex, RecipeProto self, int[] fixIds)        {
            for (int k = 0; k < LDB.recipes.dataArray.Length; k++)
            {
                RecipeProto other = LDB.recipes.dataArray[k];
                if (other == null || other.ID == self.ID)
                {
                    continue;
                }
                if (other.GridIndex != gridIndex)
                {
                    continue;
                }
                bool bothFixups = false;
                for (int j = 0; j < fixIds.Length; j++)
                {
                    if (other.ID == fixIds[j])
                    {
                        bothFixups = true;
                        break;
                    }
                }
                if (!bothFixups)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 〔0.4.1〕把「制造页(4xxx)」的 MOD 配方迁回**物品/建筑页的空格**（用户第 2 项：
        /// 删掉多余分页、配方回到原来的地方、同一个配方不允许同时出现在两页）。
        ///
        /// 规则（确定性，幂等）：
        ///   1. 先把非 MOD 配方占用的 1/2 页格位全部记为「已用」（150/151 的 1704/1705 已在 fixups 里占好）；
        ///   2. 空位按 页1→页2、行1..8、列1..14 的顺序排队；
        ///   3. MOD 非冶炼配方（运行期 ID 8001–8999 且 Type∉{1,20}）按 ID 升序依次落位；
        ///   4. 空位不够时，多出来的仍留在 4xxx（不隐藏配方），并告警。
        /// 冶炼配方（Type∈{1,20}）不动，继续留在熔炼页(3xxx)。
        /// </summary>
        private static void ApplyCraftRecipeRelocation(bool verbose = true)
        {
            if (LDB.recipes == null || LDB.recipes.dataArray == null)
            {
                return;
            }
            HashSet<int> used = new HashSet<int>();
            List<RecipeProto> mods = new List<RecipeProto>();
            RecipeProto[] all = LDB.recipes.dataArray;
            for (int i = 0; i < all.Length; i++)
            {
                RecipeProto recipe = all[i];
                if (recipe == null)
                {
                    continue;
                }
                if (IsModCraftRecipe(recipe))
                {
                    mods.Add(recipe);
                    continue;
                }
                int g = recipe.GridIndex;
                if (g >= 1101 && g <= 2899)
                {
                    used.Add(g);
                }
            }
            if (mods.Count == 0)
            {
                return;
            }
            List<int> free = new List<int>(128);
            for (int page = 1; page <= 2; page++)
            {
                for (int row = 1; row <= 8; row++)
                {
                    for (int col = 1; col <= 14; col++)
                    {
                        int gi = page * 1000 + row * 100 + col;
                        if (!used.Contains(gi))
                        {
                            free.Add(gi);
                        }
                    }
                }
            }
            mods.Sort(delegate (RecipeProto a, RecipeProto b) { return a.ID.CompareTo(b.ID); });
            int moved = 0;
            int overflow = 0;
            for (int i = 0; i < mods.Count; i++)
            {
                if (i >= free.Count)
                {
                    overflow++;
                    continue;
                }
                int want = free[i];
                if (mods[i].GridIndex != want)
                {
                    mods[i].GridIndex = want;
                    moved++;
                }
            }
            if (verbose)
            {
                Plugin.Log.LogInfo(string.Format(
                    "[0.4.1] 制造页配方迁回物品/建筑页：{0}/{1} 条落位（空位 {2} 个），超出 {3} 条仍留 4xxx",
                    moved, mods.Count, free.Count, overflow));
                if (overflow > 0)
                {
                    Plugin.Log.LogWarning("[0.4.1] 物品/建筑页空位不足，有 " + overflow + " 条 MOD 配方未迁回（仍在制造页）。");
                }
            }
        }

        /// <summary>MOD 非冶炼配方（运行期 ID 8001–8999 且 Type∉{1,20}）。</summary>
        private static bool IsModCraftRecipe(RecipeProto recipe)
        {
            if (recipe == null)
            {
                return false;
            }
            int id = recipe.ID;
            if (id < 8001 || id > 8999)
            {
                return false;
            }
            byte type = (byte)recipe.Type;
            return type != 1 && type != 20;
        }

        private static void AppendRecipeUnlocksToTechs(bool verbose = true)
        {
            // v1.12：被新链取代的 5 条配方虽然原型保留（旧档兼容），但不能再出现在科技解锁列表里，
            // 否则玩家研发科技后会看到「已停用配方」。先做一次清理，再做正常追加。
            int stripped = 0;
            List<int> retiredRuntime = new List<int>(RetiredModRecipes.Length);
            foreach (int docId in RetiredModRecipes)
            {
                retiredRuntime.Add(docId);
            }
            if (LDB.techs != null && LDB.techs.dataArray != null)
            {
                foreach (TechProto tech in LDB.techs.dataArray)
                {
                    if (tech == null || tech.UnlockRecipes == null || tech.UnlockRecipes.Length == 0)
                    {
                        continue;
                    }
                    List<int> kept = new List<int>(tech.UnlockRecipes.Length);
                    foreach (int rid in tech.UnlockRecipes)
                    {
                        if (retiredRuntime.Contains(rid) || System.Array.IndexOf(DisabledVanillaRecipes, rid) >= 0)
                        {
                            stripped++;
                            continue;
                        }
                        kept.Add(rid);
                    }
                    if (kept.Count != tech.UnlockRecipes.Length)
                    {
                        tech.UnlockRecipes = kept.ToArray();
                    }
                }
            }
            if (verbose && stripped > 0)
            {
                Plugin.Log.LogInfo(string.Format("[解锁闭环] 从科技解锁列表移除已停用配方 {0} 处", stripped));
            }

            int added = 0;
            int touchedTechs = 0;
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                if (def.Tech <= 0 || RetiredModRecipes != null && System.Array.IndexOf(RetiredModRecipes, def.Id) >= 0)
                {
                    continue;
                }
                TechProto tech = LDB.techs.Select(def.Tech);
                if (tech == null)
                {
                    continue;
                }
                List<int> merged = new List<int>(tech.UnlockRecipes ?? new int[0]);
                if (merged.Contains(def.Id))
                {
                    continue;
                }
                merged.Add(def.Id);
                tech.UnlockRecipes = merged.ToArray();
                added++;
                touchedTechs++;
            }
            if (verbose)
            {
                Plugin.Log.LogInfo(string.Format("[解锁闭环] 配方→科技 UnlockRecipes 补入 {0} 条（涉及 {1} 个科技）", added, touchedTechs));
            }
        }

        private static int ApplyBuildingRecipeTypes(bool verbose = true)
        {
            int applied = 0;
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                int recipeType = RecipeTypeForBuilding(def.DocId);
                if (recipeType <= 0)
                {
                    continue;
                }
                ERecipeType type = (ERecipeType)(byte)recipeType;
                ItemProto itemProto = LDB.items.Select(def.Id);
                if (itemProto != null && itemProto.prefabDesc != null)
                {
                    itemProto.prefabDesc.assemblerRecipeType = type;
                    applied++;
                }
                ModelProto modelProto = LDB.models.Select(def.ModelId);
                if (modelProto != null && modelProto.prefabDesc != null)
                {
                    modelProto.prefabDesc.assemblerRecipeType = type;
                }
            }
            if (verbose || applied >= 1)
            {
                Plugin.Log.LogInfo(string.Format(
                    "建筑配方类型已写入 {0} 处（2705→21 物质重组炉；2701–2704 旧档兼容壳不再分配类型；2713 由 ElementFurnace 特性写 20），旧档兼容壳 {1} 个（BuildIndex=0，不进建造菜单）",
                    applied, ShellCount()));
            }
            return applied;
        }

        private static int RecipeTypeForBuilding(int docId)
        {
            // 〔0.4.0〕4 座自建建筑（2701–2704）已删除，专属类型 22/23/24/25 撤销；
            // 它们的 ItemProto 仅作旧档兼容壳保留，不再分配 assemblerRecipeType（返回 0 即跳过）。
            // 2705 物质重组炉仍走 21；2713 由 ElementFurnace 特性负责。
            if (docId == 2705)
            {
                return 21;
            }
            return 0;
        }

        /// <summary>〔0.4.0〕旧档兼容壳（ItemProto 保留但已不可建造）数量，只用于日志/自检。</summary>
        private static int ShellCount()
        {
            int n = 0;
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                if (def.LegacyShell)
                {
                    n++;
                }
            }
            return n;
        }

        private static void ApplyRecipeFlags(bool verbose = true)
        {
            foreach (RecipeDef def in newRecipeList)
            {
                RecipeProto proto = LDB.recipes.Select(def.Id);
                if (proto == null)
                {
                    Plugin.Log.LogWarning(string.Format("收尾时找不到新配方 {0}", def.Id));
                    continue;
                }
                proto.Handcraft = def.Handcraft;
                proto.Type = (ERecipeType)(byte)def.Type;
            }

            foreach (RecipeEditDef def in editRecipeList)
            {
                RecipeProto proto = LDB.recipes.Select(def.Id);
                if (proto == null)
                {
                    Plugin.Log.LogWarning(string.Format("收尾时找不到原版配方 {0}", def.Id));
                    continue;
                }
                proto.Handcraft = def.Handcraft;
                proto.Type = (ERecipeType)(byte)def.Type;
                // §10.6 两页 UI：页号 = GridIndex/1000。专属配方统一放第 2 页（21xx），
                // 第 1 页留给「全部 Smelt 配方」，由 ElementFurnacePickerLayer 补位。
                if (def.GridIndex > 0)
                {
                    proto.GridIndex = def.GridIndex;
                }
                if (!string.IsNullOrEmpty(def.OrigName))
                {
                    proto.Name = def.OrigName;
                }
            }
            if (verbose)
            {
                Plugin.Log.LogInfo(string.Format("配方标志已回填：新增 {0} 条 / 原版 {1} 条", newRecipeList.Count, editRecipeList.Count));
            }
        }

        private static void ReportCounts()
        {
            Plugin.Log.LogInfo(string.Format(
                "加载完成自检：物品 dataArray={0} / 配方 dataArray={1} / 科技 dataArray={2} / 模型 dataArray={3}",
                LDB.items.dataArray.Length, LDB.recipes.dataArray.Length, LDB.techs.dataArray.Length, LDB.models.dataArray.Length));

            int missingItems = 0;
            foreach (ItemDef def in GeneratedItems.Materials)
            {
                if (LDB.items.Select(def.Id) == null)
                {
                    missingItems++;
                }
            }
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                if (LDB.items.Select(def.Id) == null)
                {
                    missingItems++;
                }
            }

            int missingRecipes = 0;
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                if (LDB.recipes.Select(def.Id) == null)
                {
                    missingRecipes++;
                }
            }

            int missingTechs = 0;
            foreach (TechDef def in GeneratedTechs.All)
            {
                if (LDB.techs.Select(def.Id) == null)
                {
                    missingTechs++;
                }
            }

            // 〔0.4.0〕旧档兼容壳自检：ItemProto 必须还在（旧档 protoId 能查到）、BuildIndex 必须为 0（不进建造菜单）、
            // 且不应再有 22–25 型配方残留（4 座建筑的专属类型已撤销）。
            int shells = 0;
            int shellBuildable = 0;
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                if (!def.LegacyShell)
                {
                    continue;
                }
                shells++;
                ItemProto shellProto = LDB.items.Select(def.Id);
                if (shellProto != null && shellProto.BuildIndex > 0)
                {
                    shellBuildable++;
                }
            }
            int legacyTypes = 0;
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                if (def.Type >= 22 && def.Type <= 25)
                {
                    legacyTypes++;
                }
            }

            Plugin.Log.LogInfo(string.Format(
                "机械黎明自检结果：缺失物品 {0} / 缺失配方 {1} / 缺失科技 {2}（建筑注册 {3}：可建造 {4} + 旧档兼容壳 {5}；兼容壳 BuildIndex>0 的 {6} 个；配方类型 22–25 残留 {7} 条）",
                missingItems, missingRecipes, missingTechs, buildingItems.Count,
                buildingItems.Count - shells, shells, shellBuildable, legacyTypes));
            if (shellBuildable > 0)
            {
                Plugin.Log.LogWarning(string.Format("[0.4.0] {0} 个旧档兼容壳的 BuildIndex 不是 0，仍会出现在建造菜单！", shellBuildable));
            }
            if (legacyTypes > 0)
            {
                Plugin.Log.LogWarning(string.Format("[0.4.0] 仍有 {0} 条 Type=22–25 配方，类型合并未完成！", legacyTypes));
            }
        }
    }
}
