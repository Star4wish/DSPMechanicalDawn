using System;
using System.Collections.Generic;
using System.IO;
using DSPCore;
using DSPMechDawn.Data;
using DSPMechDawn.Features.ElementFurnace;
using DSPMechDawn.Features.MaterialReformer;
using UnityEngine;

namespace DSPMechDawn
{
    /// <summary>
    /// DSPCore 0.3.0 原生内容注入层。
    ///
    /// 数据流：
    ///   Awake: DspCore.Bind(this) → 注册本地化/图标目录 → mod.RegisterMatrix(6011) → mod.Data(...) / mod.DataFinalFixes(...) / mod.DataPostLoad(...)
    ///   VFPreload Prefix: DSPCore 按阶段调用 Data → 构建器注册物品/建筑/配方/科技（使用 preferredId 保持玩法代码使用的运行期 ID）
    ///   VFPreload Postfix: DSPCore 执行 DataFinalFixes → 本类完成原版编辑、停用、解锁闭环与各特性收尾 → DSPCore 统一重建派生缓存
    ///   DataPostLoad: DSPCore 重建完成后应用自定义图标、修复 maincraft 并启用无人值守自动读档。
    ///
    /// 不再使用 CommonAPI / LDBTool / DSP-RecipeSlots；所有新原型均通过 DSPCore 的 ProtoPhaseContext 注册。
    /// </summary>
    internal static class Injector
    {
        private const string IconPrefix = "mechdawn/";
        private const string Tag = "[DSPCore/Injector]";
        /// <summary>〔v3.0〕6011 化工矩阵：必须在 Plugin.Awake 中调用 mod.RegisterMatrix 登记（见 Plugin.Awake）。</summary>
        internal const int ChemicalMatrixItemId = 6011;
        private const int ChemicalMatrixSourceItemId = 6003;
        /// <summary>〔0.19.0〕6211 增产剂 Mk.IV：克隆原版 1143（增产剂 Mk.III）保留 EItemType.Product / 喷涂机语义。</summary>
        internal const int SuperColliderProliferatorItemId = 6211;
        private const int SuperColliderProliferatorSourceItemId = 1143;
        // DSPCore 0.3.0 RecipeProtoBuilder.MaxTimeSpend（int.MaxValue / 100000）；CreateRecipe 的秒数参数超限会抛异常。
        private const int MaxRecipeTicks = 21474;

        private static readonly List<RecipeDef> newRecipeList = new List<RecipeDef>();
        private static readonly List<RecipeEditDef> editRecipeList = new List<RecipeEditDef>();
        private static readonly List<ItemDef> materialDefs = new List<ItemDef>();
        private static readonly List<ItemProto> buildingItems = new List<ItemProto>();
        private static readonly List<int> registeredItemIds = new List<int>();
        private static readonly Dictionary<int, int> recipeRuntimeIds = new Dictionary<int, int>();

        internal const int DisabledVanillaRecipeCount = 6;
        private static readonly int[] DisabledVanillaRecipes = new int[] { 32, 29, 35, 69, 100, 112 };
        private static readonly int[] StarterVanillaRecipes = new int[] { 63 };
        private static readonly int[] RetiredModRecipes = new int[] { 8002, 8035, 8037, 8042, 8214, 8215 };
        private static readonly int[] CoilIndustryRecipes = new int[] { 7, 8, 10, 12, 48, 56, 64, 105, 125 };
        /// <summary>
        /// 〔v3.0 防永动机铁律〕必须禁止增产额外产出的 10 条 MOD 配方；
        /// 由 ApplyRecipeFlags 写入原版 RecipeProto.NonProductive（Preload 据此把 productive 置 false）。
        /// </summary>
        private static readonly int[] NonProductiveRecipes = new int[]
        {
            8029, 8032, 8033, // 钙原子 1:1 循环
            8244, 8024,       // 硅氢氯化 ↔ 改良西门子法 6 HCl 闭环
            8234,             // 迪肯法 4 HCl + O2 → 2 Cl2 氯再生闭环
            8218, 8217,       // 铁泥浆 / 硅渣废料回收
            8226,             // SOEC 碳氧共电解防碳刷物
            8251,             // 再生金属分选回收
            8261, 8262,       // 离子注入 / 原油重组闭环（NonProductive）
            8270,             // 高能物质凝缩原油制氢闭环
            8272,             // 高能物质凝缩负熵重构闭环
            8282              // 负熵虚粒子重构闭环
        };

        private static bool finalFixesApplied;
        private static bool postLoadApplied;

        internal static bool PostEditsApplied { get { return postLoadApplied; } }

        private static string StableKey(string kind, int id)
        {
            return kind + "." + id;
        }

        /// <summary>把数据表中的逻辑配方 ID 解析为本次加载实际注册的运行期 ID（若被 StableProtoIds.tsv 重映射）。</summary>
        internal static int ResolveRecipeId(int logicalId)
        {
            int runtimeId;
            return recipeRuntimeIds.TryGetValue(logicalId, out runtimeId) ? runtimeId : logicalId;
        }

        /// <summary>DSPCore 0.3.0 的 CreateItem 要求 1–6 位 ASCII 字母/数字文本图标标签；生成只属于本 MOD 的稳定标签。</summary>
        private static string IconTagFor(int id)
        {
            return "md" + id;
        }

        private static string IconPath(string fileStem)
        {
            return IconPrefix + fileStem;
        }

        /// <summary>
        /// 数据表用 Type=20 表示「元素熔炉专属」；0.3.0 的 20 是自定义类型投影标记且未绑定的新配方会被发布检查拒绝，
        /// 所以新配方先以合法原生类型登记，DataFinalFixes 再落到运行时旧式槽 26。
        /// </summary>
        private static ERecipeType StagingRecipeType(int dataType)
        {
            if (dataType == ElementFurnaceConsts.DataMarkerRecipeType)
            {
                return (ERecipeType)ElementFurnaceConsts.SmeltRecipeType;
            }
            if (dataType == MechDawnConst.SuperColliderRecipeType)
            {
                return ERecipeType.Particle;
            }
            return (ERecipeType)(byte)dataType;
        }

        private static ERecipeType FinalRecipeType(int dataType)
        {
            if (dataType == ElementFurnaceConsts.DataMarkerRecipeType)
            {
                return (ERecipeType)ElementFurnaceConsts.CustomRecipeType;
            }
            if (dataType == MechDawnConst.SuperColliderRecipeType)
            {
                return (ERecipeType)MechDawnConst.SuperColliderRecipeType;
            }
            return (ERecipeType)(byte)dataType;
        }

        /// <summary>
        /// 0.3.0 的自定义类型缓存（RecipeTypeRuntime.Apply）在数据重建时按 prefabDesc 建机器类型表，
        /// 因此 2713/2705 的装配器类型要在 Data 阶段就预先写入，不能等 DataPostLoad 的特性收尾。
        /// </summary>
        private static void ConfigureEarlyAssemblerPrefab(ItemProtoBuilder builder, ItemDef def)
        {
            if (builder == null)
            {
                return;
            }
            if (def.Id == ElementFurnaceConsts.ItemId)
            {
                if (!ElementFurnaceConfig.Enabled)
                {
                    return;
                }
                builder.ConfigurePrefab(prefab =>
                {
                    prefab.assemblerRecipeType = (ERecipeType)ElementFurnaceConsts.CustomRecipeType;
                    prefab.isAssembler = true;
                });
            }
            else if (def.Id == 2705)
            {
                if (!MaterialReformerConfig.Enabled)
                {
                    return;
                }
                builder.ConfigurePrefab(prefab =>
                {
                    prefab.assemblerRecipeType = MaterialReformerConsts.CustomRecipeType;
                    prefab.isAssembler = true;
                });
            }
            else if (def.Id == 2717)
            {
                builder.ConfigurePrefab(prefab =>
                {
                    prefab.assemblerRecipeType = (ERecipeType)MechDawnConst.SuperColliderRecipeType;
                    prefab.isAssembler = true;
                });
            }
        }

        private static bool HasOwnIcon(string fileStem)
        {
            if (string.IsNullOrEmpty(Plugin.ResourcesRoot))
            {
                return false;
            }
            return File.Exists(Path.Combine(Plugin.ResourcesRoot, "Resources", "icons", fileStem + ".png"));
        }

        // ================================================================== Awake: 本地化
        internal static void RegisterLocalization(ModContext mod)
        {
            int ok = 0;
            foreach (TextDef def in GeneratedText.All)
            {
                try
                {
                    mod.Localization.SetText(def.Key, "zh-CN", def.Cn ?? string.Empty);
                    mod.Localization.SetText(def.Key, "en-US", def.En ?? string.Empty);
                    ok++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("{0} 注册文案 {1} 失败：{2}", Tag, def.Key, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} DSPCore 本地化注册完成：{1}/{2} 键（zh-CN / en-US；默认回退 zh-CN）", Tag, ok, GeneratedText.All.Length));

            int renamed = 0;
            foreach (RenameDef def in GeneratedVanilla.Renames)
            {
                if (def.Cn == def.OldKey)
                {
                    continue;
                }
                try
                {
                    mod.Localization.SetText(def.OldKey, "en-US", def.En);
                    mod.Localization.SetText(def.OldKey, "zh-CN", def.Cn);
                    renamed++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(string.Format("{0} 原版改名登记失败 {1}：{2}", Tag, def.OldKey, ex.Message));
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} 原版名词条已登记 DSPCore 本地化：{1} 条", Tag, renamed));
        }

        // ================================================================== Data: 新原型
        internal static void RegisterAll(ProtoPhaseContext ctx)
        {
            materialDefs.Clear();
            materialDefs.AddRange(GeneratedItems.Materials);
            registeredItemIds.Clear();
            recipeRuntimeIds.Clear();
            newRecipeList.Clear();
            newRecipeList.AddRange(GeneratedRecipes.NewRecipes);
            editRecipeList.Clear();
            editRecipeList.AddRange(GeneratedRecipes.Edits);
            buildingItems.Clear();

            RegisterMaterials(ctx);
            RegisterBuildings(ctx);
            RegisterRecipes(ctx);
            RegisterTechs(ctx);
        }

        private static void RegisterMaterials(ProtoPhaseContext ctx)
        {
            int ok = 0;
            int matrixItems = 0;
            foreach (ItemDef def in materialDefs)
            {
                try
                {
                    ItemProtoBuilder b;
                    if (def.Id == ChemicalMatrixItemId)
                    {
                        // 〔v3.0〕6011 化工矩阵：克隆原版 6003 结构矩阵，继承 EItemType.Matrix 与研究站/上传/消耗语义；
                        // 再覆写显示信息与格位，仍走 materialDefs / registeredItemIds 的统一落格、图标与计数路径。
                        if (!Matrices.TryGetIndex(def.Id, out _))
                        {
                            Plugin.Log.LogError(string.Format("{0} 物品 {1} 未在 Awake 阶段登记为研究矩阵（RegisterMatrix 缺失或失败），研究站将无法识别该矩阵。", Tag, def.Id));
                        }
                        b = ctx.CloneItem(
                                new ProtoStableId(StableKey("item", def.Id), def.Id),
                                ChemicalMatrixSourceItemId)
                            .Name(def.NameKey)
                            .Description(def.DescKey)
                            .StackSize(def.Stack)
                            .Type(EItemType.Matrix)
                            .IconTag(IconTagFor(def.Id));
                        b.Proto.IconPath = def.Icon ?? string.Empty;
                    }
                    else if (def.Id == SuperColliderProliferatorItemId)
                    {
                        // 〔0.19.0〕6211 增产剂 Mk.IV：克隆原版 1143 增产剂 Mk.III，保留 EItemType.Product 与喷涂机（spraycoater）语义；
                        // Ability/HpMax 在下方 Configure 中覆写，显示信息与格位仍走统一路径。
                        b = ctx.CloneItem(
                                new ProtoStableId(StableKey("item", def.Id), def.Id),
                                SuperColliderProliferatorSourceItemId)
                            .Name(def.NameKey)
                            .Description(def.DescKey)
                            .StackSize(def.Stack)
                            .IconTag(IconTagFor(def.Id));
                        b.Proto.IconPath = def.Icon ?? string.Empty;
                    }
                    else
                    {
                        b = ctx.CreateItem(
                                new ProtoStableId(StableKey("item", def.Id), def.Id),
                                EItemType.Material,
                                def.Stack,
                                def.Icon ?? string.Empty,
                                IconTagFor(def.Id),
                                0)
                            .Name(def.NameKey)
                            .Description(def.DescKey);
                    }
                    if (HasOwnIcon("item_" + def.Id))
                    {
                        b.Icon(IconPath("item_" + def.Id), def.Icon);
                    }
                    b.Configure(delegate(ItemProto p)
                    {
                        // 唯一最终落格由 GridLayoutAllocator 在 DataFinalFixes 用 ItemPickerTab TabSlot 写入。
                        p.GridIndex = 0;
                        if (def.Id == ChemicalMatrixItemId)
                        {
                            // CloneItem 会继承 6003 的 PreTechOverride：按本 MOD 数据清零，类型再次锁定为 Matrix。
                            p.PreTechOverride = def.PreTech;
                            p.Type = EItemType.Matrix;
                        }
                        if (def.Id == SuperColliderProliferatorItemId)
                        {
                            // 6211 增产剂 Mk.IV：CloneItem(1143) 已继承 Product 类型；这里覆写前置科技/喷涂能力/血量。
                            p.PreTechOverride = def.PreTech;
                            p.Ability = 7;
                            p.HpMax = 100;
                        }
                        if (def.Fluid)
                        {
                            p.IsFluid = true;
                        }
                    });
                    if (def.Id == ChemicalMatrixItemId)
                    {
                        if (b.Proto.Type != EItemType.Matrix)
                        {
                            throw new InvalidOperationException("chemical matrix item " + def.Id + " must use EItemType.Matrix, got " + b.Proto.Type);
                        }
                        matrixItems++;
                    }
                    if (b.Id != def.Id)
                    {
                        throw new InvalidOperationException("preferred item id " + def.Id + " unavailable, got " + b.Id);
                    }
                    registeredItemIds.Add(b.Id);
                    ok++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("{0} 注册材料 {1} 失败：{2}", Tag, def.Id, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} 材料注册完成：{1}/{2}（其中研究矩阵 {3} 个；6011=CloneItem(6003)/EItemType.Matrix）", Tag, ok, materialDefs.Count, matrixItems));
        }

        private static void RegisterBuildings(ProtoPhaseContext ctx)
        {
            int ok = 0;
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                try
                {
                    ItemProto srcItem = LDB.items.Select(def.SrcItemId);
                    if (srcItem == null)
                    {
                        Plugin.Log.LogError(string.Format("{0} 建筑 {1} 的克隆源物品 {2} 不存在，跳过。", Tag, def.Id, def.SrcItemId));
                        continue;
                    }
                    ItemProto item;
                    if (def.ReuseModelId > 0)
                    {
                        ModelProto shared = LDB.models.Select(def.ReuseModelId);
                        if (shared == null)
                        {
                            Plugin.Log.LogError(string.Format("{0} 建筑 {1} 要共享的模型 {2} 不存在，跳过。", Tag, def.Id, def.ReuseModelId));
                            continue;
                        }
                        // 共享原版模型的物品：克隆原版 ItemProto 的字段，但不 CloneModel，避免消耗/覆盖原版模型。
                        ItemProtoBuilder sb = ctx.CloneItem(
                                new ProtoStableId(StableKey("item", def.Id), def.Id),
                                def.SrcItemId)
                            .Name(def.NameKey)
                            .Description(def.DescKey)
                            .StackSize(def.Stack)
                            .Type(EItemType.Production)
                            .IconTag(IconTagFor(def.Id));
                        sb.Proto.IconPath = def.Icon ?? string.Empty;
                        if (HasOwnIcon("item_" + def.Id))
                        {
                            sb.Icon(IconPath("item_" + def.Id), def.Icon);
                        }
                        sb.Configure(delegate(ItemProto p)
                        {
                            p.ModelIndex = def.ReuseModelId;
                            p.ModelCount = srcItem.ModelCount;
                            p.HpMax = srcItem.HpMax;
                            p.BuildIndex = def.BuildIndex;
                            // CloneItem 可能带模板的 GridIndex：必须清空，不能复制模板格位；最终由 ItemPickerTab 生成。
                            p.GridIndex = 0;
                            p.PreTechOverride = def.PreTech;
                        });
                        ConfigureEarlyAssemblerPrefab(sb, def);
                        item = sb.Proto;
                        if (sb.Id != def.Id)
                        {
                            throw new InvalidOperationException("preferred item id " + def.Id + " unavailable, got " + sb.Id);
                        }
                        Plugin.Log.LogInfo(string.Format("{0} 建筑 {1} 共享原版模型 {2}（源物品 {3}；DSPCore CloneItem，无新模型 ID）", Tag, def.Id, def.ReuseModelId, def.SrcItemId));
                    }
                    else
                    {
                        ItemProtoBuilder bb = ctx.CloneBuilding(
                                new ProtoStableId(StableKey("building", def.Id), def.Id),
                                def.SrcItemId,
                                def.ModelId)
                            .Name(def.NameKey)
                            .Description(def.DescKey)
                            .StackSize(def.Stack)
                            .IconTag(IconTagFor(def.Id));
                        bb.Proto.IconPath = def.Icon ?? string.Empty;
                        if (HasOwnIcon("item_" + def.Id))
                        {
                            bb.Icon(IconPath("item_" + def.Id), def.Icon);
                        }
                        bb.Configure(delegate(ItemProto p)
                        {
                            p.BuildIndex = def.BuildIndex;
                            // CloneBuilding 继承的模板 GridIndex 一律丢弃；最终由 GridLayoutAllocator 用 TabSlot 生成。
                            p.GridIndex = 0;
                            p.PreTechOverride = def.PreTech;
                        });
                        ConfigureEarlyAssemblerPrefab(bb, def);
                        item = bb.Proto;
                        if (bb.Id != def.Id || item.ModelIndex != def.ModelId)
                        {
                            throw new InvalidOperationException("preferred building/model id unavailable: item=" + bb.Id + " model=" + item.ModelIndex + " expected " + def.Id + "/" + def.ModelId);
                        }
                    }
                    buildingItems.Add(item);
                    registeredItemIds.Add(item.ID);
                    ok++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("{0} 注册建筑 {1} 失败：{2}", Tag, def.Id, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} 建筑注册完成：{1}/{2}（DSPCore CloneBuilding 深克隆模型；2715 共享原版模型 72）", Tag, ok, GeneratedItems.Buildings.Length));
        }

        private static void RegisterRecipes(ProtoPhaseContext ctx)
        {
            int ok = 0;
            int remapped = 0;
            foreach (RecipeDef def in newRecipeList)
            {
                try
                {
                    ERecipeType type = StagingRecipeType(def.Type);
                    ItemAmount[] inputs = new ItemAmount[def.In.Length];
                    for (int i = 0; i < inputs.Length; i++)
                    {
                        inputs[i] = new ItemAmount(def.In[i], def.InCount[i]);
                    }
                    ItemAmount[] outputs = new ItemAmount[def.Out.Length];
                    for (int i = 0; i < outputs.Length; i++)
                    {
                        outputs[i] = new ItemAmount(def.Out[i], def.OutCount[i]);
                    }
                    RecipeProtoBuilder rb = DspCoreCompat.CreateRecipe(
                        ctx,
                        new ProtoStableId(StableKey("recipe", def.Id), def.Id),
                        type,
                        Math.Min(Math.Max(1, def.Time), MaxRecipeTicks) / 60.0,
                        inputs,
                        outputs);
                    RecipeProto p = rb.Proto;
                    recipeRuntimeIds[def.Id] = rb.Id;
                    if (rb.Id != def.Id)
                    {
                        remapped++;
                        Plugin.Log.LogWarning(string.Format(
                            "{0} 配方首选 ID {1} 被占用或由 StableProtoIds.tsv 重映射为运行期 ID {2}，已自动按运行期 ID 映射。",
                            Tag, def.Id, rb.Id));
                    }
                    p.Type = type;
                    p.TimeSpend = Math.Max(1, def.Time);
                    p.Items = (int[])def.In.Clone();
                    p.ItemCounts = (int[])def.InCount.Clone();
                    p.Results = (int[])def.Out.Clone();
                    p.ResultCounts = (int[])def.OutCount.Clone();
                    p.Handcraft = def.Handcraft;
                    p.Explicit = true;
                    p.Name = def.NameKey;
                    p.name = def.NameKey;
                    p.Description = "MechDawn_Recipe_" + def.Id + "_Desc";
                    // 不在此处写任何固定数字/继承格位；DataFinalFixes 的唯一分配点用目标 TabSlot 生成最终 GridIndex。
                    p.GridIndex = 0;
                    p.IconPath = string.Empty;
                    ok++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("{0} 注册配方 {1} 失败：{2}", Tag, def.Id, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} 配方注册完成：新增 {1}/{2}（运行期 ID 重映射 {3} 条；DSPCore 原生多产物/宽输入投影；本 MOD 不再依赖 DSP-RecipeSlots）", Tag, ok, newRecipeList.Count, remapped));
        }

        private static void RegisterTechs(ProtoPhaseContext ctx)
        {
            int ok = 0;
            foreach (TechDef def in GeneratedTechs.All)
            {
                try
                {
                    ItemAmount[] research = new ItemAmount[Math.Min(
                        def.Items != null ? def.Items.Length : 0,
                        def.ItemPoints != null ? def.ItemPoints.Length : 0)];
                    for (int i = 0; i < research.Length; i++)
                    {
                        research[i] = new ItemAmount(def.Items[i], def.ItemPoints[i]);
                    }
                    TechProtoBuilder tb = ctx.CreateTech(
                            new ProtoStableId(StableKey("tech", def.Id), def.Id),
                            ResearchCost.Hash(def.HashNeeded, research))
                        .Name(def.NameKey)
                        .Description(def.DescKey, def.ConclusionKey);
                    tb.Proto.IconPath = def.Icon ?? string.Empty;
                    if (HasOwnIcon("tech_" + def.Id))
                    {
                        tb.Icon(IconPath("tech_" + def.Id), def.Icon);
                    }
                    TechProto p = tb.Proto;
                    p.PreTechs = def.Pre != null ? (int[])def.Pre.Clone() : new int[0];
                    p.PreTechsImplicit = new int[0];
                    p.Items = def.Items != null ? (int[])def.Items.Clone() : new int[0];
                    p.ItemPoints = def.ItemPoints != null ? (int[])def.ItemPoints.Clone() : new int[0];
                    List<int> runtimeUnlock = new List<int>(def.Unlock != null ? def.Unlock.Length : 0);
                    HashSet<int> seenUnlock = new HashSet<int>();
                    if (def.Unlock != null)
                    {
                        for (int i = 0; i < def.Unlock.Length; i++)
                        {
                            int rid = ResolveRecipeId(def.Unlock[i]);
                            if (seenUnlock.Add(rid))
                            {
                                runtimeUnlock.Add(rid);
                            }
                        }
                    }
                    p.UnlockRecipes = runtimeUnlock.ToArray();
                    p.HashNeeded = def.HashNeeded;
                    p.Position = new Vector2(def.X, def.Y);
                    p.IsHiddenTech = def.Hidden;
                    p.IsLabTech = def.LabTech;
                    p.Published = true;
                    if (tb.Id != def.Id)
                    {
                        throw new InvalidOperationException("preferred tech id " + def.Id + " unavailable, got " + tb.Id);
                    }
                    ok++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError(string.Format("{0} 注册科技 {1} 失败：{2}", Tag, def.Id, ex));
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} 科技注册完成：{1}/{2}", Tag, ok, GeneratedTechs.All.Length));
        }

        // ================================================================== DataFinalFixes: 旧数据改造与收尾
        internal static void FinalizeData(ProtoPhaseContext ctx)
        {
            if (finalFixesApplied)
            {
                return;
            }
            // 所有 MOD 的 Data 注册此时已经完成：扫描实际 LDB 占用后，用已注册的 TabSlot 一次性生成最终布局。
            // 这是自定义物品/配方非零 GridIndex 的唯一最终写入点；其后只有明确的“停用=0”。
            try
            {
                GridLayoutAllocator.AssignFinalGridIndexes();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " DSPCore GridIndex 最终落格失败（已隔离，继续执行其余 DataFinalFixes）：" + ex);
            }
            try { BuildBarPlacement.Apply(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 建造栏绑定失败（已隔离，不影响其余内容）：" + ex); }
            try { ApplyRecipeEdits(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 原版配方编辑失败：" + ex); }
            try { ApplyRecipeFlags(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 回填配方标志失败：" + ex); }
            try { DisableVanillaRecipes(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 停用原版配方失败：" + ex); }
            try { DisableRetiredModRecipes(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 停用被取代的 MOD 配方失败：" + ex); }
            try { RewireCoilIndustryRecipes(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 磁线圈工业解锁迁移失败：" + ex); }
            try { AppendRecipeUnlocksToTechs(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 科技解锁清单闭环失败：" + ex); }
            try { AppendVanillaTechUnlocks(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 原版科技解锁闭环失败：" + ex); }
            try { ConfigureStarterVanillaRecipes(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 开局初始原版配方解绑失败：" + ex); }
            try { ConfigureLandingCapsuleDrops(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 开局飞行舱拆除物资配置失败：" + ex); }
            try { VanillaItemCompat.Apply(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 陨铁/原版物品语义补全失败：" + ex); }
            try { RepairModItemMaincraft(false); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " maincraft 重指失败：" + ex); }

            // 旧编辑器载体只保留数值/科技位置等字段；布局写入已被规范禁用，绝不再覆盖 TabSlot 派生的 GridIndex。
            try { ApplyEditorOverrides(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 应用 GeneratedEditorOverrides 失败：" + ex); }

            try { ReportCounts(); }
            catch (Exception ex) { Plugin.Log.LogWarning(Tag + " 统计输出失败：" + ex.Message); }

            // WP2：全部科技树位置与 *CHANGED* 字段在此最终落定；随后统一重建科技派生缓存。
            try { TechTreeRebalance.Apply(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 科技树配平失败：" + ex); }
            try { TechCacheSync.NormalizeAfterLoad(); }
            catch (Exception ex) { Plugin.Log.LogWarning(Tag + " DataFinalFixes 科技缓存重建失败：" + ex.Message); }

            finalFixesApplied = true;
            Plugin.Log.LogInfo(Tag + " DSPCore DataFinalFixes 完成；随后由 DSPCore 重建派生缓存，再进入 DataPostLoad 执行依赖 prefabDesc 的玩法收尾。");
        }

        /// <summary>DSPCore.DataPostLoad：缓存已重建完成，做图标/主配方落地并启动开发用自动读档。</summary>
        internal static void PostLoad(ProtoPhaseContext ctx)
        {
            if (postLoadApplied)
            {
                return;
            }
            // DSPCore 此时已重建派生缓存：ItemProto.prefabDesc / PrefabDescByModelIndex 均已就绪。
            // 各玩法的数据收尾（元素熔炉、物质重组炉、质量驱动器、无人机采矿基站、电力设施等）必须在此时执行。
            try { ApplyBuildingRecipeTypes(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 写入建筑配方类型失败：" + ex); }
            FeatureRegistry.OnLoadingFinished();
            // WP2：FeatureRegistry 内的 MassDriverTechPatch / 其它特性可能再次改写科技字段；
            // 这里再跑一次 TechTreeRebalance（含 CHANGED 项的 Preload2/RefreshTranslation）并重建派生缓存。
            try { TechTreeRebalance.Apply(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " 科技树配平二次确认失败：" + ex); }
            try { TechCacheSync.NormalizeAfterLoad(); }
            catch (Exception ex) { Plugin.Log.LogWarning(Tag + " PostLoad 科技缓存二次重建失败：" + ex.Message); }
            try { EnforceStarterVanillaRecipesPostLoad(); }
            catch (Exception ex) { Plugin.Log.LogWarning(Tag + " PostLoad 开局原版配方复核失败：" + ex.Message); }
            try { ConfigureLandingCapsuleDrops(); }
            catch (Exception ex) { Plugin.Log.LogWarning(Tag + " PostLoad 飞行舱拆除物资复核失败：" + ex.Message); }
            try
            {
                RepairModItemMaincraft(true);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " PostLoad maincraft 修正失败：" + ex.Message);
            }
            try
            {
                RebuildAllItemRecipeLinks(true);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " PostLoad 重建物品手搓/配方链接失败：" + ex.Message);
            }
            try
            {
                StripDisabledRecipesFromItems();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " PostLoad 清理物品停用配方列表失败：" + ex.Message);
            }
            try
            {
                // DSPCore 已处理挂载图标；此调用补齐原版复用项（1011 陨铁等）、矿脉及特殊图标并统一覆盖最终实例。
                CustomIcons.ApplyAll();
                VerifyCustomIconBindings();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " 自定义图标落地失败：" + ex);
            }
            // WP4：PostLoad 末尾复核最终落格；若被外部旧缓存（如 LDBTool.CustomGridIndex.cfg）改写，立即恢复并统计。
            try { GridLayoutAllocator.VerifyAndEnforceAfterLoad(); }
            catch (Exception ex) { Plugin.Log.LogError(Tag + " PostLoad GridIndex 缓存保护失败：" + ex); }
            postLoadApplied = true;
            Plugin.Log.LogInfo(Tag + " DSPCore DataPostLoad 完成：特性收尾、科技关系、图标与 maincraft 已全部落地。");
#if MECHDAWN_DEV
            try { DevAutoLoad.Arm(); }
            catch (Exception ex) { Plugin.Log.LogWarning(Tag + " DevAutoLoad.Arm 失败：" + ex.Message); }
#endif
        }

        /// <summary>
        /// DSPCore 虚拟图标挂载 + CustomIcons 最终落地的双重自检：逐项确认物品/科技实际 iconSprite 为自定义纹理。
        /// 无独立 PNG 的项（如共享模型的物品 2715）按设计沿用原版复用图标，不在此告警。
        /// </summary>
        private static void VerifyCustomIconBindings()
        {
            int checkedItems = 0;
            int checkedTechs = 0;
            int badItems = 0;
            int badTechs = 0;
            List<string> bad = new List<string>();
            foreach (ItemDef def in materialDefs)
            {
                if (!HasOwnIcon("item_" + def.Id)) continue;
                checkedItems++;
                ItemProto p = LDB.items != null ? LDB.items.Select(def.Id) : null;
                string expected = "item_" + def.Id;
                if (p == null || p.iconSprite == null || p.iconSprite.name != expected)
                {
                    badItems++;
                    if (bad.Count < 8) bad.Add(expected + "→" + (p == null || p.iconSprite == null ? "<null>" : p.iconSprite.name));
                }
            }
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                if (!HasOwnIcon("item_" + def.Id)) continue;
                checkedItems++;
                ItemProto p = LDB.items != null ? LDB.items.Select(def.Id) : null;
                string expected = "item_" + def.Id;
                if (p == null || p.iconSprite == null || p.iconSprite.name != expected)
                {
                    badItems++;
                    if (bad.Count < 8) bad.Add(expected + "→" + (p == null || p.iconSprite == null ? "<null>" : p.iconSprite.name));
                }
            }
            foreach (TechDef def in GeneratedTechs.All)
            {
                if (!HasOwnIcon("tech_" + def.Id)) continue;
                checkedTechs++;
                TechProto p = LDB.techs != null ? LDB.techs.Select(def.Id) : null;
                string expected = "tech_" + def.Id;
                if (p == null || p.iconSprite == null || p.iconSprite.name != expected)
                {
                    badTechs++;
                    if (bad.Count < 8) bad.Add(expected + "→" + (p == null || p.iconSprite == null ? "<null>" : p.iconSprite.name));
                }
            }
            if (badItems == 0 && badTechs == 0)
            {
                int ownItems = 0;
                int totalItems = LDB.items != null && LDB.items.dataArray != null ? LDB.items.dataArray.Length : 0;
                for (int i = 0; i < totalItems; i++)
                {
                    ItemProto p = LDB.items.dataArray[i];
                    if (p != null && p.iconSprite != null && p.iconSprite.name.StartsWith("item_", StringComparison.Ordinal)) ownItems++;
                }
                int ownTechs = 0;
                int totalTechs = LDB.techs != null && LDB.techs.dataArray != null ? LDB.techs.dataArray.Length : 0;
                for (int i = 0; i < totalTechs; i++)
                {
                    TechProto p = LDB.techs.dataArray[i];
                    if (p != null && p.iconSprite != null && p.iconSprite.name.StartsWith("tech_", StringComparison.Ordinal)) ownTechs++;
                }
                Plugin.Log.LogInfo(string.Format("{0} DSPCore 图标自检 PASS：物品 {1}/{1}、科技 {2}/{2} 均为独立自定义 PNG 精灵；LDB 最终精灵名 item_* 物品 {3} 个（含原版复用位）、tech_* 科技 {4} 个。",
                    Tag, checkedItems, checkedTechs, ownItems, ownTechs));
            }
            else
            {
                Plugin.Log.LogError(string.Format("{0} DSPCore 图标自检失败：物品异常 {1}/{2}，科技异常 {3}/{4}；样例={5}", Tag, badItems, checkedItems, badTechs, checkedTechs, string.Join(",", bad.ToArray())));
            }
        }

        private static void ApplyRecipeEdits()
        {
            int ok = 0;
            foreach (RecipeEditDef def in editRecipeList)
            {
                RecipeProto p = LDB.recipes != null ? LDB.recipes.Select(def.Id) : null;
                if (p == null)
                {
                    Plugin.Log.LogWarning(string.Format("{0} 找不到要编辑的原版配方 {1}", Tag, def.Id));
                    continue;
                }
                p.Items = (int[])def.In.Clone();
                p.ItemCounts = (int[])def.InCount.Clone();
                if (!def.KeepVanillaText)
                {
                    p.Type = FinalRecipeType(def.Type);
                    p.TimeSpend = Math.Max(1, def.Time);
                    p.Results = (int[])def.Out.Clone();
                    p.ResultCounts = (int[])def.OutCount.Clone();
                    p.Handcraft = def.Handcraft;
                    p.Explicit = true;
                    p.Name = "MechDawn_Recipe_Edit_" + def.Id + "_Name";
                    p.Description = "MechDawn_Recipe_Edit_" + def.Id + "_Desc";
                    // 旧 RecipeEditDef.GridIndex 字段及写入已删除；DSPCore 自定义页布局只能由 TabSlot 派生。
                    try { p.RefreshTranslation(); }
                    catch { }
                }
                ok++;
            }
            Plugin.Log.LogInfo(string.Format("{0} 原版配方编辑完成：{1}/{2}", Tag, ok, editRecipeList.Count));
        }

        private static void ApplyRecipeFlags()
        {
            int flagsApplied = 0;
            foreach (RecipeDef def in newRecipeList)
            {
                RecipeProto p = LDB.recipes != null ? LDB.recipes.Select(ResolveRecipeId(def.Id)) : null;
                if (p == null)
                {
                    Plugin.Log.LogWarning(string.Format("{0} 最终回填找不到新配方 {1}", Tag, def.Id));
                    continue;
                }
                p.Handcraft = def.Handcraft;
                p.Type = FinalRecipeType(def.Type);
                flagsApplied++;
            }

            // 防永动机：NonProductive=true 后原版 RecipeProto.Preload 把 productive 置 false，只允许增产剂加速、禁止额外产出。
            // 必须在 DataFinalFixes 写入：随后 DSPCore 重建派生缓存会重新调用 Preload。
            int found = 0;
            int marked = 0;
            int already = 0;
            foreach (int id in NonProductiveRecipes)
            {
                RecipeProto p = LDB.recipes != null ? LDB.recipes.Select(ResolveRecipeId(id)) : null;
                if (p == null)
                {
                    Plugin.Log.LogWarning(string.Format("{0} 防永动机标记找不到配方 {1}", Tag, id));
                    continue;
                }
                found++;
                if (p.NonProductive)
                {
                    already++;
                    continue;
                }
                p.NonProductive = true;
                marked++;
            }
            Plugin.Log.LogInfo(string.Format(
                "{0} 配方标志回填完成：新配方类型/手搓 {1}/{2}；防永动机 NonProductive=true 实际设置 {3} 条、原已为 true {4} 条、找到 {5}/{6} 条",
                Tag, flagsApplied, newRecipeList.Count, marked, already, found, NonProductiveRecipes.Length));
        }

        private static void ApplyBuildingRecipeTypes()
        {
            // 2705 物质重组炉为自定义类型 21；2713 元素熔炉由 ElementFurnace 特性写入 20。
            foreach (ItemDef def in GeneratedItems.Buildings)
            {
                int recipeType = def.DocId == 2705 ? 21 : 0;
                if (recipeType <= 0)
                {
                    continue;
                }
                ERecipeType type = (ERecipeType)(byte)recipeType;
                ItemProto item = LDB.items.Select(def.Id);
                if (item != null && item.prefabDesc != null)
                {
                    item.prefabDesc.assemblerRecipeType = type;
                }
                int modelId = def.ReuseModelId > 0 ? def.ReuseModelId : def.ModelId;
                ModelProto model = LDB.models.Select(modelId);
                if (model != null && model.prefabDesc != null)
                {
                    model.prefabDesc.assemblerRecipeType = type;
                }
            }
            ItemProto p2705 = LDB.items.Select(2705);
            Plugin.Log.LogInfo(string.Format("{0} 建筑配方类型（DSPCore 重建后）：2705={1}（2713 由元素熔炉特性接管）", Tag, p2705 != null && p2705.prefabDesc != null ? p2705.prefabDesc.assemblerRecipeType.ToString() : "missing"));
        }

        private static void DisableVanillaRecipes()
        {
            int n = 0;
            foreach (int id in DisabledVanillaRecipes)
            {
                RecipeProto proto = LDB.recipes != null ? LDB.recipes.Select(id) : null;
                if (proto == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到要停用的原版配方 " + id);
                    continue;
                }
                proto.GridIndex = 0;
                proto.Handcraft = false;
                proto.Explicit = false;
                proto.preTech = null;
                n++;
            }
            Plugin.Log.LogInfo(string.Format("{0} 原版高效配方停用完成：{1}/{2}", Tag, n, DisabledVanillaRecipes.Length));
        }

        private static void DisableRetiredModRecipes()
        {
            int n = 0;
            foreach (int id in RetiredModRecipes)
            {
                RecipeProto proto = LDB.recipes != null ? LDB.recipes.Select(ResolveRecipeId(id)) : null;
                if (proto == null)
                {
                    Plugin.Log.LogWarning(Tag + " 找不到要停用的 MOD 旧配方 " + id);
                    continue;
                }
                proto.GridIndex = 0;
                proto.Handcraft = false;
                proto.Explicit = false;
                proto.preTech = null;
                n++;
            }
            Plugin.Log.LogInfo(string.Format("{0} 被取代的 MOD 配方停用完成：{1}/{2}", Tag, n, RetiredModRecipes.Length));
        }

        private static void RewireCoilIndustryRecipes()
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
                foreach (int rid in tech.UnlockRecipes)
                {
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
                    TechCacheSync.SetUnlockRecipes(tech, kept.ToArray());
                }
            }
            int added = 0;
            TechProto home = LDB.techs.Select(1981);
            if (home != null)
            {
                List<int> merged = new List<int>(home.UnlockRecipes ?? new int[0]);
                foreach (int rid in CoilIndustryRecipes)
                {
                    if (!merged.Contains(rid))
                    {
                        merged.Add(rid);
                        added++;
                    }
                }
                if (added > 0)
                {
                    TechCacheSync.SetUnlockRecipes(home, merged.ToArray());
                }
                foreach (int rid in CoilIndustryRecipes)
                {
                    RecipeProto rp = LDB.recipes.Select(rid);
                    if (rp != null)
                    {
                        rp.preTech = home;
                    }
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} 磁线圈工业改到 1981 完成：从原版科技移除 {1} 条、向 1981 补 {2} 条", Tag, removed, added));
        }

        private static void AppendRecipeUnlocksToTechs()
        {
            HashSet<int> retiredRuntimeIds = new HashSet<int>();
            foreach (int id in RetiredModRecipes)
            {
                retiredRuntimeIds.Add(ResolveRecipeId(id));
            }
            int stripped = 0;
            foreach (TechProto tech in LDB.techs.dataArray)
            {
                if (tech == null || tech.UnlockRecipes == null || tech.UnlockRecipes.Length == 0)
                {
                    continue;
                }
                List<int> kept = new List<int>(tech.UnlockRecipes.Length);
                foreach (int rid in tech.UnlockRecipes)
                {
                    if (retiredRuntimeIds.Contains(rid) || Array.IndexOf(DisabledVanillaRecipes, rid) >= 0)
                    {
                        stripped++;
                        continue;
                    }
                    kept.Add(rid);
                }
                if (kept.Count != tech.UnlockRecipes.Length)
                {
                    TechCacheSync.SetUnlockRecipes(tech, kept.ToArray());
                }
            }
            if (stripped > 0)
            {
                Plugin.Log.LogInfo(string.Format("{0} [解锁闭环] 从科技解锁列表移除已停用配方 {1} 处", Tag, stripped));
            }

            int added = 0;
            foreach (RecipeDef def in newRecipeList)
            {
                int runtimeId = ResolveRecipeId(def.Id);
                if (def.Tech <= 0 || retiredRuntimeIds.Contains(runtimeId))
                {
                    continue;
                }
                TechProto tech = LDB.techs.Select(def.Tech);
                if (tech == null)
                {
                    continue;
                }
                List<int> merged = new List<int>(tech.UnlockRecipes ?? new int[0]);
                if (merged.Contains(runtimeId))
                {
                    continue;
                }
                merged.Add(runtimeId);
                TechCacheSync.SetUnlockRecipes(tech, merged.ToArray());
                added++;
            }
            Plugin.Log.LogInfo(string.Format("{0} [解锁闭环] 配方→科技 UnlockRecipes 补入 {1} 条", Tag, added));
        }

        /// <summary>
        /// 〔0.19.0〕把 4 条对撞机配方（8255/8256/8263/8264）幂等地挂到原版科技 1142 的 UnlockRecipes，
        /// 并回填 recipe.preTech（若为空）。TechCacheSync.NormalizeAfterLoad 会在 FinalizeData 末尾统一重建缓存。
        /// </summary>
        private static void AppendVanillaTechUnlocks()
        {
            const int VanillaTechId = 1142;
            int[] unlockRecipeIds = new int[] { 8255, 8256, 8263, 8264 };
            TechProto tech1142 = LDB.techs != null ? LDB.techs.Select(VanillaTechId) : null;
            if (tech1142 == null)
            {
                Plugin.Log.LogWarning(string.Format("{0} [原版科技解锁] 找不到原版科技 {1}，跳过 4 条对撞机配方解锁闭环。", Tag, VanillaTechId));
                return;
            }

            List<int> merged = new List<int>(tech1142.UnlockRecipes ?? new int[0]);
            int added = 0;
            for (int i = 0; i < unlockRecipeIds.Length; i++)
            {
                int runtimeId = ResolveRecipeId(unlockRecipeIds[i]);
                if (!merged.Contains(runtimeId))
                {
                    merged.Add(runtimeId);
                    added++;
                }
                RecipeProto recipe = LDB.recipes != null ? LDB.recipes.Select(runtimeId) : null;
                if (recipe != null && recipe.preTech == null)
                {
                    recipe.preTech = tech1142;
                }
            }
            if (added > 0)
            {
                TechCacheSync.SetUnlockRecipes(tech1142, merged.ToArray());
            }
            Plugin.Log.LogInfo(string.Format("{0} [原版科技解锁] 1142 补入 {1}/{2} 条对撞机配方，并回填 recipe.preTech。", Tag, added, unlockRecipeIds.Length));
        }

        private static void ConfigureStarterVanillaRecipes()
        {
            int stripped = 0;
            int updated = 0;
            for (int s = 0; s < StarterVanillaRecipes.Length; s++)
            {
                int rid = StarterVanillaRecipes[s];
                if (LDB.techs != null && LDB.techs.dataArray != null)
                {
                    for (int i = 0; i < LDB.techs.dataArray.Length; i++)
                    {
                        TechProto tech = LDB.techs.dataArray[i];
                        if (tech == null || tech.UnlockRecipes == null || tech.UnlockRecipes.Length == 0)
                        {
                            continue;
                        }
                        List<int> kept = new List<int>(tech.UnlockRecipes.Length);
                        bool removed = false;
                        for (int j = 0; j < tech.UnlockRecipes.Length; j++)
                        {
                            if (tech.UnlockRecipes[j] == rid)
                            {
                                removed = true;
                                stripped++;
                                continue;
                            }
                            kept.Add(tech.UnlockRecipes[j]);
                        }
                        if (removed)
                        {
                            TechCacheSync.SetUnlockRecipes(tech, kept.ToArray());
                        }
                    }
                }
                RecipeProto r = LDB.recipes != null ? LDB.recipes.Select(rid) : null;
                if (r != null)
                {
                    r.preTech = null;
                    r.Handcraft = true;
                    r.Explicit = true;
                    updated++;
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} 开局初始原版配方解绑科技完成：{1} 条（从科技移除 {2} 处）", Tag, updated, stripped));
        }

        private static void ConfigureLandingCapsuleDrops()
        {
            VegeProto capsule = LDB.veges != null ? LDB.veges.Select(VegeProto.kSpaceCapsuleId) : null;
            if (capsule == null)
            {
                Plugin.Log.LogWarning(Tag + " 找不到开局飞行舱 VegeProto(" + VegeProto.kSpaceCapsuleId + ")，跳过拆除物资修改。");
                return;
            }
            // 1 反物质燃料棒、600 传送带、200 分拣器、6 采矿机、6 熔炉、4 制造台、3 电力感应塔、10 风力涡轮机、1 太阳能板
            capsule.MiningItem   = new int[]   { 1803, 2001, 2011, 2301, 2302, 2303, 2201, 2203, 2205 };
            capsule.MiningCount  = new int[]   {    1,  600,  200,    6,    6,    4,    3,   10,    1 };
            capsule.MiningChance = new float[] {   1f,   1f,   1f,   1f,   1f,   1f,   1f,   1f,   1f };
            Plugin.Log.LogInfo(Tag + " 开局飞行舱(9999)拆除物资已配置：反物质燃料棒×1、传送带×600、分拣器×200、采矿机×6、电弧熔炉×6、制造台Mk.I×4、电力感应塔×3、风力涡轮机×10、太阳能板×1。");
        }

        private static void EnforceStarterVanillaRecipesPostLoad()
        {
            for (int s = 0; s < StarterVanillaRecipes.Length; s++)
            {
                RecipeProto r = LDB.recipes != null ? LDB.recipes.Select(StarterVanillaRecipes[s]) : null;
                if (r != null)
                {
                    r.preTech = null;
                    r.Handcraft = true;
                }
            }
            ItemProto steel = LDB.items != null ? LDB.items.Select(1103) : null;
            if (steel != null)
            {
                steel.FindPreTech();
            }
        }

        internal static bool IsDisabledRecipe(int recipeId)
        {
            if (recipeId <= 0)
            {
                return false;
            }
            if (Array.IndexOf(DisabledVanillaRecipes, recipeId) >= 0)
            {
                return true;
            }
            return IsRetiredModRecipeId(recipeId);
        }

        internal static void CollectDisabledRecipeIds(List<int> target)
        {
            if (target == null)
            {
                return;
            }
            for (int i = 0; i < DisabledVanillaRecipes.Length; i++)
            {
                int id = DisabledVanillaRecipes[i];
                if (id > 0 && !target.Contains(id))
                {
                    target.Add(id);
                }
            }
            for (int i = 0; i < RetiredModRecipes.Length; i++)
            {
                int id = ResolveRecipeId(RetiredModRecipes[i]);
                if (id > 0 && !target.Contains(id))
                {
                    target.Add(id);
                }
            }
        }

        internal static void CollectStarterRecipeIds(List<int> target)
        {
            if (target == null)
            {
                return;
            }
            for (int i = 0; i < StarterVanillaRecipes.Length; i++)
            {
                int rid = StarterVanillaRecipes[i];
                if (rid > 0 && !IsDisabledRecipe(rid) && !target.Contains(rid))
                {
                    target.Add(rid);
                }
            }
            for (int i = 0; i < GeneratedRecipes.NewRecipes.Length; i++)
            {
                RecipeDef def = GeneratedRecipes.NewRecipes[i];
                if (def.Retired || def.Placement == RecipePlacement.None || def.Tech > 0)
                {
                    continue;
                }
                int rid = ResolveRecipeId(def.Id);
                if (rid > 0 && !IsDisabledRecipe(rid) && !target.Contains(rid))
                {
                    target.Add(rid);
                }
            }
        }

        private static void StripDisabledRecipesFromItems()
        {
            if (LDB.items == null || LDB.items.dataArray == null)
            {
                return;
            }
            int stripped = 0;
            ItemProto[] items = LDB.items.dataArray;
            for (int i = 0; i < items.Length; i++)
            {
                ItemProto item = items[i];
                if (item == null || item.recipes == null || item.recipes.Count == 0)
                {
                    continue;
                }
                for (int j = item.recipes.Count - 1; j >= 0; j--)
                {
                    RecipeProto r = item.recipes[j];
                    if (r != null && IsDisabledRecipe(r.ID))
                    {
                        item.recipes.RemoveAt(j);
                        stripped++;
                    }
                }
            }
            if (stripped > 0)
            {
                Plugin.Log.LogInfo(string.Format("{0} 已从物品来源列表中移除停用配方 {1} 处", Tag, stripped));
            }
        }

        private static bool IsRetiredModRecipeId(int runtimeId)
        {
            for (int i = 0; i < RetiredModRecipes.Length; i++)
            {
                if (ResolveRecipeId(RetiredModRecipes[i]) == runtimeId)
                {
                    return true;
                }
            }
            return false;
        }

        private static void RepairModItemMaincraft(bool verbose)
        {
            if (LDB.items == null || LDB.recipes == null || LDB.recipes.dataArray == null)
            {
                return;
            }
            int repaired = 0;
            int cleared = 0;
            foreach (ItemDef def in materialDefs)
            {
                ItemProto item = LDB.items.Select(def.Id);
                if (item == null)
                {
                    continue;
                }
                RecipeProto current = item.maincraft;
                // 矩阵研究站（UILabWindow/LabComponent）只按 ItemProto.maincraft 选择 Type=15 的科研配方，
                // 不依赖菜谱页 GridIndex；8252 等 Research 配方不入页（GridIndex=0），
                // 不能因此被当成幽灵主配方清空，否则 6011 会在研究站变成不可生产。
                bool currentRetired = current != null && IsRetiredModRecipeId(current.ID);
                bool currentUsable = current != null &&
                    (current.GridIndex >= 1101 || current.Type == ERecipeType.Research);
                bool needsRepair = current != null && (currentRetired || !currentUsable);
                if (!needsRepair)
                {
                    continue;
                }
                RecipeProto alt = null;
                int altCount = 1;
                for (int i = 0; i < LDB.recipes.dataArray.Length; i++)
                {
                    RecipeProto r = LDB.recipes.dataArray[i];
                    if (r == null || r.Results == null || IsRetiredModRecipeId(r.ID))
                    {
                        continue;
                    }
                    if (r.GridIndex < 1101 && r.Type != ERecipeType.Research)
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
                    if (alt != null) break;
                }
                try
                {
                    if (alt != null)
                    {
                        item.maincraft = alt;
                        item.maincraftProductCount = altCount;
                        item.FindPreTech();
                        repaired++;
                    }
                    else
                    {
                        item.maincraft = null;
                        item.maincraftProductCount = 0;
                        item.missingTech = false;
                        item.preTech = null;
                        cleared++;
                    }
                }
                catch (Exception ex)
                {
                    if (verbose) Plugin.Log.LogWarning(Tag + " maincraft 重指失败 " + def.Id + "：" + ex.Message);
                }
            }
            if (verbose && (repaired > 0 || cleared > 0))
            {
                Plugin.Log.LogInfo(string.Format("{0} [幽灵清理] maincraft 重指 {1} 条、置空 {2} 条", Tag, repaired, cleared));
            }
        }

        /// <summary>
        /// 在 DataFinalFixes 编辑完原版配方并新增开局手搓配方后，重建全部物品的
        /// recipes / handcrafts / makes / isRaw / handcraft / handcraftProductCount。
        /// 避免原版物品（如 1101/1102/1104）的 handcraft 仍指向已改为 Type=20 且 Handcraft=false 的配方 1/2/3，
        /// 导致 MechaForge 无法递归手搓磁线圈/电路板等。
        /// 仅在 maincraft 已失效（停用或产物不再包含该物品）时才修复 maincraft，不覆盖有效的原版 maincraft。
        /// </summary>
        private static void RebuildAllItemRecipeLinks(bool verbose)
        {
            if (LDB.items == null || LDB.items.dataArray == null || LDB.recipes == null || LDB.recipes.dataArray == null)
            {
                return;
            }

            ItemProto[] items = LDB.items.dataArray;
            RecipeProto[] recipes = LDB.recipes.dataArray;

            Dictionary<int, int> oldHandcrafts = new Dictionary<int, int>(items.Length);
            Dictionary<int, int> bestHandcraftPriority = new Dictionary<int, int>(items.Length);
            // 编码优先级：(usable ? 0 : 1) * 10000 + resultIndex * 2 + (starter ? 0 : 1)，越小越优。
            // 严格顺序：1) usable 优先于 !usable；2) 更小产物槽位 j 优先；3) 同级时无科技前置优先；4) 完全相同时保留先遍历到的。
            Dictionary<int, HashSet<int>> recipeSeenForItem = new Dictionary<int, HashSet<int>>(items.Length);
            Dictionary<int, HashSet<int>> makesSeenForItem = new Dictionary<int, HashSet<int>>(items.Length);

            for (int i = 0; i < items.Length; i++)
            {
                ItemProto item = items[i];
                if (item == null)
                {
                    continue;
                }
                oldHandcrafts[item.ID] = item.handcraft != null ? item.handcraft.ID : 0;
                if (item.recipes == null) item.recipes = new List<RecipeProto>(4);
                else item.recipes.Clear();
                if (item.handcrafts == null) item.handcrafts = new List<RecipeProto>(4);
                else item.handcrafts.Clear();
                if (item.makes == null) item.makes = new List<RecipeProto>(4);
                else item.makes.Clear();
                item.isRaw = true;
                item.handcraft = null;
                item.handcraftProductCount = 0;
            }

            for (int i = 0; i < recipes.Length; i++)
            {
                RecipeProto r = recipes[i];
                if (r == null || IsDisabledRecipe(r.ID))
                {
                    continue;
                }

                bool usable = r.GridIndex >= 1101 || r.Type == ERecipeType.Research;
                bool starter = r.preTech == null;

                if (r.Results != null)
                {
                    for (int j = 0; j < r.Results.Length; j++)
                    {
                        int outId = r.Results[j];
                        ItemProto item = LDB.items.Select(outId);
                        if (item == null)
                        {
                            continue;
                        }

                        HashSet<int> seen;
                        if (!recipeSeenForItem.TryGetValue(outId, out seen))
                        {
                            seen = new HashSet<int>();
                            recipeSeenForItem[outId] = seen;
                        }
                        if (seen.Add(r.ID))
                        {
                            item.recipes.Add(r);
                        }

                        if (r.Handcraft)
                        {
                            if (!item.handcrafts.Contains(r))
                            {
                                item.handcrafts.Add(r);
                            }
                            item.isRaw = false;

                            int priority = (usable ? 0 : 10000) + j * 2 + (starter ? 0 : 1);
                            int prevPriority;
                            if (!bestHandcraftPriority.TryGetValue(outId, out prevPriority) || priority < prevPriority)
                            {
                                bestHandcraftPriority[outId] = priority;
                                item.handcraft = r;
                                item.handcraftProductCount = (r.ResultCounts != null && j < r.ResultCounts.Length) ? r.ResultCounts[j] : 1;
                            }
                        }
                    }
                }

                if (r.Items != null)
                {
                    for (int j = 0; j < r.Items.Length; j++)
                    {
                        int inId = r.Items[j];
                        ItemProto item = LDB.items.Select(inId);
                        if (item == null)
                        {
                            continue;
                        }
                        HashSet<int> seenMakes;
                        if (!makesSeenForItem.TryGetValue(inId, out seenMakes))
                        {
                            seenMakes = new HashSet<int>();
                            makesSeenForItem[inId] = seenMakes;
                        }
                        if (seenMakes.Add(r.ID))
                        {
                            item.makes.Add(r);
                        }
                    }
                }
            }

            int handcraftChanged = 0;
            int maincraftRepaired = 0;
            for (int i = 0; i < items.Length; i++)
            {
                ItemProto item = items[i];
                if (item == null)
                {
                    continue;
                }

                int oldHc;
                oldHandcrafts.TryGetValue(item.ID, out oldHc);
                int newHc = item.handcraft != null ? item.handcraft.ID : 0;
                if (oldHc != newHc)
                {
                    handcraftChanged++;
                }

                // 仅修复已失效的 maincraft（停用配方，或产物数组已不再包含该物品，如原版 1105 高纯硅块的配方 34 改为产出 6120）
                RecipeProto mc = item.maincraft;
                if (mc != null)
                {
                    bool broken = IsDisabledRecipe(mc.ID);
                    if (!broken)
                    {
                        bool containsSelf = false;
                        if (mc.Results != null)
                        {
                            for (int j = 0; j < mc.Results.Length; j++)
                            {
                                if (mc.Results[j] == item.ID)
                                {
                                    containsSelf = true;
                                    break;
                                }
                            }
                        }
                        broken = !containsSelf;
                    }

                    if (broken)
                    {
                        RecipeProto best = null;
                        int bestScore = int.MaxValue;
                        int bestCount = 0;
                        for (int k = 0; k < item.recipes.Count; k++)
                        {
                            RecipeProto cand = item.recipes[k];
                            if (cand == null || cand.Results == null)
                            {
                                continue;
                            }
                            bool candUsable = cand.GridIndex >= 1101 || cand.Type == ERecipeType.Research;
                            for (int j = 0; j < cand.Results.Length; j++)
                            {
                                if (cand.Results[j] == item.ID)
                                {
                                    int score = (candUsable ? 0 : 10000) + j;
                                    if (score < bestScore)
                                    {
                                        bestScore = score;
                                        best = cand;
                                        bestCount = (cand.ResultCounts != null && j < cand.ResultCounts.Length) ? cand.ResultCounts[j] : 1;
                                    }
                                    break;
                                }
                            }
                        }
                        item.maincraft = best;
                        item.maincraftProductCount = best != null ? bestCount : 0;
                        maincraftRepaired++;
                    }
                }
            }

            if (verbose)
            {
                Plugin.Log.LogInfo(string.Format(
                    "{0} [配方链接重建] handcraft 变更 {1} 项、失效 maincraft 修复 {2} 项 | 1101={3} 1102={4} 1104={5} 1103={6} 1110={7}",
                    Tag,
                    handcraftChanged,
                    maincraftRepaired,
                    FormatHandcraftId(1101),
                    FormatHandcraftId(1102),
                    FormatHandcraftId(1104),
                    FormatHandcraftId(1103),
                    FormatHandcraftId(1110)));
            }
        }

        private static int FormatHandcraftId(int itemId)
        {
            ItemProto item = LDB.items != null ? LDB.items.Select(itemId) : null;
            return item != null && item.handcraft != null ? item.handcraft.ID : 0;
        }

        // ================================================================== 旧编辑器载体：兼容读取（禁止写布局）
        private static void ApplyEditorOverrides()
        {
            DSPRecipeEditor.Data.GeneratedEditorOverrides.RecipeRow[] rows = DSPRecipeEditor.Data.GeneratedEditorOverrides.Recipes;
            int ok = 0;
            int skip = 0;
            if (rows != null)
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    DSPRecipeEditor.Data.GeneratedEditorOverrides.RecipeRow row = rows[i];
                    if (row == null || row.Id <= 0)
                    {
                        skip++;
                        continue;
                    }
                    try
                    {
                        RecipeProto recipe = LDB.recipes != null ? LDB.recipes.Select(row.Id) : null;
                        if (recipe == null)
                        {
                            skip++;
                            Plugin.Log.LogWarning(Tag + " [Editor] 配方 " + row.Id + " 不存在，跳过。");
                            continue;
                        }
                        if (row.TimeSpend > 0)
                        {
                            recipe.TimeSpend = Math.Max(1, Math.Min(36000, row.TimeSpend));
                        }
                        if (row.ItemCounts != null)
                        {
                            if (recipe.ItemCounts != null && recipe.ItemCounts.Length == row.ItemCounts.Length)
                            {
                                Array.Copy(row.ItemCounts, recipe.ItemCounts, row.ItemCounts.Length);
                            }
                            else
                            {
                                skip++;
                                Plugin.Log.LogWarning(Tag + " [Editor] 配方 " + row.Id + " 原料数量长度不符，跳过该字段。");
                            }
                        }
                        if (row.ResultCounts != null)
                        {
                            if (recipe.ResultCounts != null && recipe.ResultCounts.Length == row.ResultCounts.Length)
                            {
                                Array.Copy(row.ResultCounts, recipe.ResultCounts, row.ResultCounts.Length);
                            }
                            else
                            {
                                skip++;
                                Plugin.Log.LogWarning(Tag + " [Editor] 配方 " + row.Id + " 产物数量长度不符，跳过该字段。");
                            }
                        }
                        if (row.ApplyHandcraft == 1)
                        {
                            recipe.Handcraft = row.Handcraft != 0;
                        }
                        if (row.Enabled == 2)
                        {
                            // 旧配置中的 enabled=2 不再改写布局/停用状态；停用自有配方须走数据表注册语义。
                            Plugin.Log.LogWarning(Tag + " [Editor] 载体配方 " + row.Id + " enabled=2 已忽略：旧编辑器不再有权覆盖/停用 DSPCore 布局。");
                        }
                        ok++;
                    }
                    catch (Exception ex)
                    {
                        skip++;
                        Plugin.Log.LogWarning(Tag + " [Editor] 配方 " + row.Id + " 应用失败：" + ex.Message);
                    }
                }
            }
            Plugin.Log.LogInfo(string.Format("{0} [Editor/DSPCore] GeneratedEditorOverrides 应用：recipes={1} skip={2}（GeneratedAt={3}）",
                Tag, ok, skip, DSPRecipeEditor.Data.GeneratedEditorOverrides.GeneratedAt));

            DSPRecipeEditor.Data.GeneratedEditorOverrides.TechRow[] techs = DSPRecipeEditor.Data.GeneratedEditorOverrides.Techs;
            if (techs != null && techs.Length > 0)
            {
                foreach (var row in techs)
                {
                    TechProto tech = row != null && row.Id > 0 ? LDB.techs.Select(row.Id) : null;
                    if (tech != null) tech.Position = new Vector2(Mathf.Round(row.X), Mathf.Round(row.Y));
                }
            }
            int legacyItemRows = DSPRecipeEditor.Data.GeneratedEditorOverrides.Items != null ? DSPRecipeEditor.Data.GeneratedEditorOverrides.Items.Length : 0;
            if (legacyItemRows > 0)
            {
                // ItemRow.GridIndex 字段已从载体删除，消费端也不得回退到数字覆盖。
                Plugin.Log.LogWarning(Tag + " [Editor] 检测到 " + legacyItemRows + " 条旧物品行；布局字段已删除并忽略。");
            }
            DSPRecipeEditor.Data.GeneratedEditorOverrides.BuildBarRow[] barRows = DSPRecipeEditor.Data.GeneratedEditorOverrides.BuildBar;
            if (barRows != null && barRows.Length > 0)
            {
                Plugin.Log.LogWarning(Tag + " [Editor] 检测到 BuildBar 行；本迁移版本由 DSPCore BuildBar API/编辑器运行期覆盖层处理，载体 BuildBar 行数=" + barRows.Length);
            }
        }

        private static void ReportCounts()
        {
            int missingItems = 0;
            foreach (ItemDef def in GeneratedItems.Materials) if (LDB.items.Select(def.Id) == null) missingItems++;
            foreach (ItemDef def in GeneratedItems.Buildings) if (LDB.items.Select(def.Id) == null) missingItems++;
            int missingRecipes = 0;
            foreach (RecipeDef def in GeneratedRecipes.NewRecipes) if (LDB.recipes.Select(ResolveRecipeId(def.Id)) == null) missingRecipes++;
            int missingTechs = 0;
            foreach (TechDef def in GeneratedTechs.All) if (LDB.techs.Select(def.Id) == null) missingTechs++;
            Plugin.Log.LogInfo(string.Format(
                "{0} 加载完成自检：LDB items={1} recipes={2} techs={3} models={4}；缺失物品 {5} / 缺失配方 {6} / 缺失科技 {7}；建筑 {8}",
                Tag, LDB.items.dataArray.Length, LDB.recipes.dataArray.Length, LDB.techs.dataArray.Length, LDB.models.dataArray.Length,
                missingItems, missingRecipes, missingTechs, buildingItems.Count));
        }
    }

    /// <summary>
    /// 〔#15/#16〕彻底防止停用配方在旧存档读档后或运行期被重新解锁（不影响已有机器当前配方运行）。
    /// </summary>
    [HarmonyLib.HarmonyPatch]
    internal static class DisabledRecipeHistoryPatches
    {
        [HarmonyLib.HarmonyPatch(typeof(GameHistoryData), "Import")]
        [HarmonyLib.HarmonyPostfix]
        private static void AfterImport(GameHistoryData __instance)
        {
            try
            {
                if (__instance == null || __instance.recipeUnlocked == null)
                {
                    return;
                }
                List<int> disabled = new List<int>(16);
                Injector.CollectDisabledRecipeIds(disabled);
                int removed = 0;
                for (int i = 0; i < disabled.Count; i++)
                {
                    if (__instance.recipeUnlocked.Remove(disabled[i]))
                    {
                        removed++;
                    }
                }
                if (removed > 0)
                {
                    Plugin.Log.LogInfo("[DSPCore/Injector] 读档清理已停用配方解锁状态：" + removed + " 条");
                }
                if (__instance.techQueue != null && __instance.techQueueLength > 0)
                {
                    for (int i = __instance.techQueueLength - 1; i >= 0; i--)
                    {
                        if (__instance.techQueue[i] == 1415)
                        {
                            __instance.RemoveTechInQueue(i);
                            Plugin.Log.LogInfo("[DSPCore/Injector] 读档已从研究队列移除空壳科技 1415（移山填海工程）");
                        }
                    }
                }
                UnlockStarterRecipes(__instance, "读档");
                if (__instance.TechUnlocked(1002))
                {
                    int r8191 = Injector.ResolveRecipeId(8191);
                    if (r8191 > 0 && !Injector.IsDisabledRecipe(r8191) && __instance.recipeUnlocked.Add(r8191))
                    {
                        Plugin.Log.LogInfo("[DSPCore/Injector] 读档补解锁电磁矩阵珍奇配方：" + r8191 + "（科技 1002 已研究）");
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[DSPCore/Injector] 读档清理停用配方失败（已隔离）：" + ex.Message);
            }
        }

        private static void UnlockStarterRecipes(GameHistoryData history, string source)
        {
            if (history == null || history.recipeUnlocked == null)
            {
                return;
            }
            List<int> starters = new List<int>(16);
            Injector.CollectStarterRecipeIds(starters);
            int added = 0;
            for (int i = 0; i < starters.Count; i++)
            {
                if (history.recipeUnlocked.Add(starters[i]))
                {
                    added++;
                }
            }
            if (added > 0)
            {
                Plugin.Log.LogInfo("[DSPCore/Injector] " + source + " 解锁开局无科技配方：" + added + " 条");
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(GameHistoryData), "SetForNewGame")]
        [HarmonyLib.HarmonyPostfix]
        private static void AfterSetForNewGame(GameHistoryData __instance)
        {
            try
            {
                UnlockStarterRecipes(__instance, "开新档");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[DSPCore/Injector] 开新档解锁开局配方失败（已隔离）：" + ex.Message);
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(GameHistoryData), "UnlockRecipe")]
        [HarmonyLib.HarmonyPrefix]
        private static bool BeforeUnlockRecipe(int recipeId)
        {
            return !Injector.IsDisabledRecipe(recipeId);
        }
    }
}
