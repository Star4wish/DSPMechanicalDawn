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
            Plugin.Log.LogInfo(string.Format("建筑注册完成：{0}/{1}（模型 700–708，建造索引 811–819）", ok, GeneratedItems.Buildings.Length));
        }

        // ------------------------------------------------------------------ recipes
        private static void RegisterRecipes()
        {
            int okNew = 0;
            int mappedCount = 0;
            Plugin.Log.LogInfo(string.Format(
                "配方运行期 ID 映射：文档 46000–46999 → 运行期 {0}+(ID−46000)（{1}–{2}），确保 <12000（IconSet 数组）且 <32767（存档/蓝图 short）",
                MechDawnConst.RuntimeRecipeIdBase,
                MechDawnConst.RuntimeRecipeIdBase + 1,
                MechDawnConst.RuntimeRecipeIdBase + (MechDawnConst.DocRecipeIdMax - MechDawnConst.DocRecipeIdMin)));
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes)
            {
                try
                {
                    ERecipeType type = (ERecipeType)(byte)def.Type;
                    int runtimeId = MechDawnConst.MapRecipeId(def.Id);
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

        /// <summary>把一组「文档配方 ID」映射为运行期配方 ID（科技 UnlockRecipes / 调试显示用）。</summary>
        private static int[] MapRecipeIds(int[] docIds)
        {
            if (docIds == null || docIds.Length == 0)
            {
                return docIds;
            }
            int[] mapped = new int[docIds.Length];
            for (int i = 0; i < docIds.Length; i++)
            {
                mapped[i] = MechDawnConst.MapRecipeId(docIds[i]);
            }
            return mapped;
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
                        def.Pre, def.Items, def.ItemPoints, def.HashNeeded, MapRecipeIds(def.Unlock),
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
            Plugin.Log.LogInfo(string.Format("原版物品改名完成：{0}/8（{1}）", ok, RenameSummary()));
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

        /// <summary>§9.1 停用的原版配方 ID（可燃冰→石墨烯，可燃冰已改名为陨铁）。</summary>
        private static readonly int[] DisabledVanillaRecipes = new int[] { 32 };

        /// <summary>v1.12 P1/P2 被新链取代、需要停用的本 MOD 配方（GridIndex=0 + Handcraft=false，原型保留以兼容旧档）。</summary>
        private static readonly int[] RetiredModRecipes = new int[] { 46002, 46003, 46035, 46037, 46042 };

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
            if (!postLoadReached || newRecipeList.Count == 0 || LDB.recipes.Select(MechDawnConst.MapRecipeId(newRecipeList[0].Id)) == null)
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

            // v1.12：1011 改名陨铁后，燃料/矿簇/图标等原版语义必须一起改造（EditProto 之后才稳定）。
            try
            {
                VanillaItemCompat.Apply();
            }
            catch (Exception ex6)
            {
                Plugin.Log.LogError("原版物品语义补全（陨铁改造）失败：" + ex6);
            }

            // prefabDesc 还没加载出来时留到下一帧再试（正常在 PostAdd 内就已加载）。
            if (buildingApplied < 5)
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

            // v1.12：被新链取代的 5 条本 MOD 配方（46002/46003/46035/46037/46042）同样要在收尾阶段停用。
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
        /// 具体"能装哪类配方"由 prefabDesc.assemblerRecipeType 决定，必须按设计文档逐个改写。
        /// 破碎机=Assemble(4)、焦炉=Smelt(1)、电解槽=Chemical(2)、单晶炉=Smelt(1)、物质重组炉=Assemble(4)。
        /// 元素熔炉(2713) 只在装了 furnace 特性时才改成自定义 20，不在这里写。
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
        /// v1.12：被新链取代的 5 条本 MOD 配方（46002/46003/46035/46037/46042）停用通道。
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
                    runtimeId = MechDawnConst.MapRecipeId(docId);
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
        /// 所以单极替代配方 46189–46198 若不显式追加进原版科技，新档永远拿不到；
        /// 46122–46124（科技 1967）、46030（1921）、46057（1914）同理由此闭环。
        /// 已有的跳过，不制造重复项；Tech=0 的开局配方不处理（初始即解锁）。
        /// </summary>
        private static void AppendRecipeUnlocksToTechs(bool verbose = true)
        {
            // v1.12：被新链取代的 5 条配方虽然原型保留（旧档兼容），但不能再出现在科技解锁列表里，
            // 否则玩家研发科技后会看到「已停用配方」。先做一次清理，再做正常追加。
            int stripped = 0;
            List<int> retiredRuntime = new List<int>(RetiredModRecipes.Length);
            foreach (int docId in RetiredModRecipes)
            {
                retiredRuntime.Add(MechDawnConst.MapRecipeId(docId));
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
                        if (retiredRuntime.Contains(rid))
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
                if (merged.Contains(MechDawnConst.MapRecipeId(def.Id)))
                {
                    continue;
                }
                merged.Add(MechDawnConst.MapRecipeId(def.Id));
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
            if (verbose || applied >= 5)
            {
                int type22 = 0;
                int type23 = 0;
                int type24 = 0;
                int type25 = 0;
                foreach (RecipeDef def in newRecipeList)
                {
                    switch (def.Type)
                    {
                        case 22: type22++; break;
                        case 23: type23++; break;
                        case 24: type24++; break;
                        case 25: type25++; break;
                    }
                }
                Plugin.Log.LogInfo(string.Format(
                    "建筑配方类型已写入 {0} 处（2701→22 破碎机 / 2702→23 焦炉 / 2703→24 电解槽 / 2704→25 单晶炉 / 2705→21 物质重组炉）；专用配方数 22={1}、23={2}、24={3}、25={4}",
                    applied, type22, type23, type24, type25));
            }
            return applied;
        }

        private static int RecipeTypeForBuilding(int docId)
        {
            // v1.12：4 座自建建筑改用独立自定义配方类型（22/23/24/25），由 CustomRecipeTypes 统一登记，
            // 避免与「熔炼/化工/制造」等原版类型共用而互相串配方；2705 仍走 21（物质重组炉）。
            byte recipeType;
            if (CustomRecipeTypes.TryGetRecipeType(docId, out recipeType))
            {
                return recipeType;
            }
            if (docId == 2705)
            {
                return 21;
            }
            return 0;
        }

        private static void ApplyRecipeFlags(bool verbose = true)
        {
            foreach (RecipeDef def in newRecipeList)
            {
                RecipeProto proto = LDB.recipes.Select(MechDawnConst.MapRecipeId(def.Id));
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
                RecipeProto proto = LDB.recipes.Select(MechDawnConst.MapRecipeId(def.Id));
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
                if (LDB.recipes.Select(MechDawnConst.MapRecipeId(def.Id)) == null)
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

            Plugin.Log.LogInfo(string.Format(
                "机械黎明自检结果：缺失物品 {0} / 缺失配方 {1} / 缺失科技 {2}（建筑 {3}）",
                missingItems, missingRecipes, missingTechs, buildingItems.Count));
        }
    }
}
