using System;

namespace DSPMechDawn.Data
{
    internal struct ItemDef
    {
        public int DocId;
        public int Id;
        public string NameKey;
        public string DescKey;
        public int Stack;
        public bool Fluid;
        public string Icon;
        public int GridIndex;
        public bool IsEntity;
        public int ModelId;
        public int BuildIndex;
        public int SrcModelId;
        public int SrcItemId;
        public int PreTech;

        /// <summary>
        /// 〔引力弹弓〕共享原版模型：&gt;0 时 Injector **不注册新模型**，
        /// 直接把既有模型（如 2311 电磁轨道弹射器的模型 72）挂到本物品上（item.ModelIndex = ReuseModelId）。
        /// 好处：不消耗模型 ID、外观/炮口/动画与源建筑完全一致；
        /// 代价：prefabDesc 是同一个对象实例，**不能**改能耗/血量/放置规则/尺寸（会同时改掉源建筑）。
        /// 依据：原版 2206/2207 蓄电器共用 ModelIndex=46 的先例；ItemProto.Preload 只读取模型引用。
        /// </summary>
        public int ReuseModelId;

        /// <summary>
        /// 〔0.4.0〕旧档兼容壳：建筑物品/模型仍然注册（旧存档实体池里有 protoId，读档不能查不到），
        /// 但建造配方已删除、BuildIndex 置 0（引擎建造菜单 StaticLoad 只收 BuildIndex&gt;0），
        /// 玩家无法再新建；旧档已建实体由 Features/LegacyCleanup 在工厂加载后删除（不返还）。
        /// </summary>
        public bool LegacyShell;
    }

    internal static class GeneratedItems
    {
        internal static readonly ItemDef[] Materials = new ItemDef[]
        {
            new ItemDef { DocId = 45001, Id = 6100, NameKey = "MechDawn_Item_45001_Name", DescKey = "MechDawn_Item_45001_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-ore", GridIndex = 9101, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45002, Id = 6101, NameKey = "MechDawn_Item_45002_Name", DescKey = "MechDawn_Item_45002_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-ore", GridIndex = 9102, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45004, Id = 6103, NameKey = "MechDawn_Item_45004_Name", DescKey = "MechDawn_Item_45004_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-plate", GridIndex = 9103, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45005, Id = 6104, NameKey = "MechDawn_Item_45005_Name", DescKey = "MechDawn_Item_45005_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9104, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45006, Id = 6105, NameKey = "MechDawn_Item_45006_Name", DescKey = "MechDawn_Item_45006_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-ore", GridIndex = 9105, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45007, Id = 6106, NameKey = "MechDawn_Item_45007_Name", DescKey = "MechDawn_Item_45007_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-ore", GridIndex = 9106, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45008, Id = 6107, NameKey = "MechDawn_Item_45008_Name", DescKey = "MechDawn_Item_45008_Desc", Stack = 100, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9107, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45009, Id = 6108, NameKey = "MechDawn_Item_45009_Name", DescKey = "MechDawn_Item_45009_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9108, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45010, Id = 6109, NameKey = "MechDawn_Item_45010_Name", DescKey = "MechDawn_Item_45010_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9109, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45011, Id = 6110, NameKey = "MechDawn_Item_45011_Name", DescKey = "MechDawn_Item_45011_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/copper-ore", GridIndex = 9110, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45012, Id = 6111, NameKey = "MechDawn_Item_45012_Name", DescKey = "MechDawn_Item_45012_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/copper-ore", GridIndex = 9111, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45013, Id = 6112, NameKey = "MechDawn_Item_45013_Name", DescKey = "MechDawn_Item_45013_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/copper-ore", GridIndex = 9112, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45014, Id = 6113, NameKey = "MechDawn_Item_45014_Name", DescKey = "MechDawn_Item_45014_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/copper-ore", GridIndex = 9113, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45016, Id = 6115, NameKey = "MechDawn_Item_45016_Name", DescKey = "MechDawn_Item_45016_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9114, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45017, Id = 6116, NameKey = "MechDawn_Item_45017_Name", DescKey = "MechDawn_Item_45017_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-brick", GridIndex = 9201, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45018, Id = 6117, NameKey = "MechDawn_Item_45018_Name", DescKey = "MechDawn_Item_45018_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9202, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45019, Id = 6118, NameKey = "MechDawn_Item_45019_Name", DescKey = "MechDawn_Item_45019_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9203, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45020, Id = 6119, NameKey = "MechDawn_Item_45020_Name", DescKey = "MechDawn_Item_45020_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9204, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45021, Id = 6120, NameKey = "MechDawn_Item_45021_Name", DescKey = "MechDawn_Item_45021_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/silicium-ore", GridIndex = 9205, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45022, Id = 6121, NameKey = "MechDawn_Item_45022_Name", DescKey = "MechDawn_Item_45022_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/silicium-ore", GridIndex = 9206, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45023, Id = 6122, NameKey = "MechDawn_Item_45023_Name", DescKey = "MechDawn_Item_45023_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/silicium-single-crystal", GridIndex = 9207, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45024, Id = 6123, NameKey = "MechDawn_Item_45024_Name", DescKey = "MechDawn_Item_45024_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/silicium-single-crystal", GridIndex = 9208, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45025, Id = 6124, NameKey = "MechDawn_Item_45025_Name", DescKey = "MechDawn_Item_45025_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/silicium-ore", GridIndex = 9209, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45031, Id = 6130, NameKey = "MechDawn_Item_45031_Name", DescKey = "MechDawn_Item_45031_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9210, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45032, Id = 6131, NameKey = "MechDawn_Item_45032_Name", DescKey = "MechDawn_Item_45032_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-brick", GridIndex = 9211, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45033, Id = 6132, NameKey = "MechDawn_Item_45033_Name", DescKey = "MechDawn_Item_45033_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-brick", GridIndex = 9212, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45034, Id = 6133, NameKey = "MechDawn_Item_45034_Name", DescKey = "MechDawn_Item_45034_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9213, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45035, Id = 6134, NameKey = "MechDawn_Item_45035_Name", DescKey = "MechDawn_Item_45035_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9214, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45041, Id = 6140, NameKey = "MechDawn_Item_45041_Name", DescKey = "MechDawn_Item_45041_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/graphite", GridIndex = 9301, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45042, Id = 6141, NameKey = "MechDawn_Item_45042_Name", DescKey = "MechDawn_Item_45042_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/graphite", GridIndex = 9302, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45043, Id = 6142, NameKey = "MechDawn_Item_45043_Name", DescKey = "MechDawn_Item_45043_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9303, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45044, Id = 6143, NameKey = "MechDawn_Item_45044_Name", DescKey = "MechDawn_Item_45044_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9304, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45046, Id = 6145, NameKey = "MechDawn_Item_45046_Name", DescKey = "MechDawn_Item_45046_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9305, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45051, Id = 6150, NameKey = "MechDawn_Item_45051_Name", DescKey = "MechDawn_Item_45051_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/titanium-ore", GridIndex = 9306, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45052, Id = 6151, NameKey = "MechDawn_Item_45052_Name", DescKey = "MechDawn_Item_45052_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/titanium-ore", GridIndex = 9307, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45053, Id = 6152, NameKey = "MechDawn_Item_45053_Name", DescKey = "MechDawn_Item_45053_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/titanium-ore", GridIndex = 9308, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45054, Id = 6153, NameKey = "MechDawn_Item_45054_Name", DescKey = "MechDawn_Item_45054_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9309, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45055, Id = 6154, NameKey = "MechDawn_Item_45055_Name", DescKey = "MechDawn_Item_45055_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/titanium-plate", GridIndex = 9310, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45061, Id = 6160, NameKey = "MechDawn_Item_45061_Name", DescKey = "MechDawn_Item_45061_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9311, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45062, Id = 6161, NameKey = "MechDawn_Item_45062_Name", DescKey = "MechDawn_Item_45062_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/copper-plate", GridIndex = 9312, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45063, Id = 6162, NameKey = "MechDawn_Item_45063_Name", DescKey = "MechDawn_Item_45063_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9313, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45064, Id = 6163, NameKey = "MechDawn_Item_45064_Name", DescKey = "MechDawn_Item_45064_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9314, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45065, Id = 6164, NameKey = "MechDawn_Item_45065_Name", DescKey = "MechDawn_Item_45065_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-plate", GridIndex = 9401, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45066, Id = 6165, NameKey = "MechDawn_Item_45066_Name", DescKey = "MechDawn_Item_45066_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/copper-plate", GridIndex = 9402, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45067, Id = 6166, NameKey = "MechDawn_Item_45067_Name", DescKey = "MechDawn_Item_45067_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/silicium-single-crystal", GridIndex = 9403, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45068, Id = 6167, NameKey = "MechDawn_Item_45068_Name", DescKey = "MechDawn_Item_45068_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/glass", GridIndex = 9404, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45069, Id = 6168, NameKey = "MechDawn_Item_45069_Name", DescKey = "MechDawn_Item_45069_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/titanium-alloy", GridIndex = 9405, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45070, Id = 6169, NameKey = "MechDawn_Item_45070_Name", DescKey = "MechDawn_Item_45070_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/frame-material", GridIndex = 9406, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45071, Id = 6170, NameKey = "MechDawn_Item_45071_Name", DescKey = "MechDawn_Item_45071_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/frame-material", GridIndex = 9407, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45072, Id = 6171, NameKey = "MechDawn_Item_45072_Name", DescKey = "MechDawn_Item_45072_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/hyper-magnetism-ring", GridIndex = 9408, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45081, Id = 6180, NameKey = "MechDawn_Item_45081_Name", DescKey = "MechDawn_Item_45081_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/copper-ore", GridIndex = 9409, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45084, Id = 6183, NameKey = "MechDawn_Item_45084_Name", DescKey = "MechDawn_Item_45084_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9410, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45085, Id = 6184, NameKey = "MechDawn_Item_45085_Name", DescKey = "MechDawn_Item_45085_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9411, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45086, Id = 6185, NameKey = "MechDawn_Item_45086_Name", DescKey = "MechDawn_Item_45086_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9412, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45087, Id = 6186, NameKey = "MechDawn_Item_45087_Name", DescKey = "MechDawn_Item_45087_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9413, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45088, Id = 6187, NameKey = "MechDawn_Item_45088_Name", DescKey = "MechDawn_Item_45088_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9414, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45089, Id = 6188, NameKey = "MechDawn_Item_45089_Name", DescKey = "MechDawn_Item_45089_Desc", Stack = 200, Fluid = false, Icon = "Icons/ItemRecipe/partical-capacitor", GridIndex = 9501, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45090, Id = 6189, NameKey = "MechDawn_Item_45090_Name", DescKey = "MechDawn_Item_45090_Desc", Stack = 10, Fluid = false, Icon = "Icons/ItemRecipe/photo-shifter", GridIndex = 9502, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45095, Id = 6194, NameKey = "MechDawn_Item_45095_Name", DescKey = "MechDawn_Item_45095_Desc", Stack = 200, Fluid = false, Icon = "Icons/ItemRecipe/steel-plate", GridIndex = 9503, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45096, Id = 6195, NameKey = "MechDawn_Item_45096_Name", DescKey = "MechDawn_Item_45096_Desc", Stack = 200, Fluid = false, Icon = "Icons/ItemRecipe/steel-plate", GridIndex = 9504, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45097, Id = 6196, NameKey = "MechDawn_Item_45097_Name", DescKey = "MechDawn_Item_45097_Desc", Stack = 200, Fluid = false, Icon = "Icons/ItemRecipe/steel-plate", GridIndex = 9505, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45098, Id = 6197, NameKey = "MechDawn_Item_45098_Name", DescKey = "MechDawn_Item_45098_Desc", Stack = 200, Fluid = false, Icon = "Icons/ItemRecipe/stone-brick", GridIndex = 9506, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45073, Id = 6172, NameKey = "MechDawn_Item_45073_Name", DescKey = "MechDawn_Item_45073_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/stone-ore", GridIndex = 9602, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45074, Id = 6173, NameKey = "MechDawn_Item_45074_Name", DescKey = "MechDawn_Item_45074_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9603, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45075, Id = 6174, NameKey = "MechDawn_Item_45075_Name", DescKey = "MechDawn_Item_45075_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9604, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45076, Id = 6175, NameKey = "MechDawn_Item_45076_Name", DescKey = "MechDawn_Item_45076_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-ore", GridIndex = 9605, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45077, Id = 6176, NameKey = "MechDawn_Item_45077_Name", DescKey = "MechDawn_Item_45077_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-ore", GridIndex = 9606, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45078, Id = 6177, NameKey = "MechDawn_Item_45078_Name", DescKey = "MechDawn_Item_45078_Desc", Stack = 100, Fluid = false, Icon = "Icons/ItemRecipe/iron-ore", GridIndex = 9607, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45079, Id = 6178, NameKey = "MechDawn_Item_45079_Name", DescKey = "MechDawn_Item_45079_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9608, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
            new ItemDef { DocId = 45080, Id = 6179, NameKey = "MechDawn_Item_45080_Name", DescKey = "MechDawn_Item_45080_Desc", Stack = 20, Fluid = true, Icon = "Icons/ItemRecipe/sulphuric-acid", GridIndex = 9609, IsEntity = false, ModelId = 0, BuildIndex = 0, SrcModelId = 0, SrcItemId = 0, PreTech = 0 },
        };
        internal static readonly ItemDef[] Buildings = new ItemDef[]
        {
            // 〔0.4.0〕2701–2704 已删除（玩家可见内容）：建造配方删除、BuildIndex=0、旧档实体由 LegacyCleanup 删除。
            // 这里保留 ItemProto/模型注册仅作**旧档兼容壳**（读档时 protoId 必须能查到），玩家无法再新建。
            new ItemDef { DocId = 2701, Id = 2701, NameKey = "MechDawn_Item_2701_Name", DescKey = "MechDawn_Item_2701_Desc", Stack = 50, Fluid = false, Icon = "Icons/ItemRecipe/smelter-2", GridIndex = 9507, IsEntity = true, ModelId = 700, BuildIndex = 0, SrcModelId = 194, SrcItemId = 2315, PreTech = 1905, LegacyShell = true },
            new ItemDef { DocId = 2702, Id = 2702, NameKey = "MechDawn_Item_2702_Name", DescKey = "MechDawn_Item_2702_Desc", Stack = 50, Fluid = false, Icon = "Icons/ItemRecipe/smelter-2", GridIndex = 9508, IsEntity = true, ModelId = 701, BuildIndex = 0, SrcModelId = 194, SrcItemId = 2315, PreTech = 1911, LegacyShell = true },
            new ItemDef { DocId = 2703, Id = 2703, NameKey = "MechDawn_Item_2703_Name", DescKey = "MechDawn_Item_2703_Desc", Stack = 30, Fluid = false, Icon = "Icons/ItemRecipe/chemical-plant", GridIndex = 9509, IsEntity = true, ModelId = 702, BuildIndex = 0, SrcModelId = 64, SrcItemId = 2309, PreTech = 1921, LegacyShell = true },
            new ItemDef { DocId = 2704, Id = 2704, NameKey = "MechDawn_Item_2704_Name", DescKey = "MechDawn_Item_2704_Desc", Stack = 30, Fluid = false, Icon = "Icons/ItemRecipe/smelter-2", GridIndex = 9510, IsEntity = true, ModelId = 703, BuildIndex = 0, SrcModelId = 194, SrcItemId = 2315, PreTech = 1930, LegacyShell = true },
            new ItemDef { DocId = 2705, Id = 2705, NameKey = "MechDawn_Item_2705_Name", DescKey = "MechDawn_Item_2705_Desc", Stack = 20, Fluid = false, Icon = "Icons/ItemRecipe/assembler-1", GridIndex = 9511, IsEntity = true, ModelId = 704, BuildIndex = 0, SrcModelId = 65, SrcItemId = 2303, PreTech = 1963 },
            new ItemDef { DocId = 2706, Id = 2706, NameKey = "MechDawn_Item_2706_Name", DescKey = "MechDawn_Item_2706_Desc", Stack = 30, Fluid = false, Icon = "Icons/ItemRecipe/em-rail-ejector", GridIndex = 9512, IsEntity = true, ModelId = 705, BuildIndex = 0, SrcModelId = 72, SrcItemId = 2311, PreTech = 1979 },
            new ItemDef { DocId = 2710, Id = 2710, NameKey = "MechDawn_Item_2710_Name", DescKey = "MechDawn_Item_2710_Desc", Stack = 1, Fluid = false, Icon = "Icons/ItemRecipe/fusion-reactor", GridIndex = 9513, IsEntity = true, ModelId = 706, BuildIndex = 0, SrcModelId = 56, SrcItemId = 2211, PreTech = 1965 },
            new ItemDef { DocId = 2711, Id = 2711, NameKey = "MechDawn_Item_2711_Name", DescKey = "MechDawn_Item_2711_Desc", Stack = 1, Fluid = false, Icon = "Icons/ItemRecipe/fusion-power-station", GridIndex = 9514, IsEntity = true, ModelId = 707, BuildIndex = 0, SrcModelId = 118, SrcItemId = 2210, PreTech = 1966 },
            new ItemDef { DocId = 2713, Id = 2713, NameKey = "MechDawn_Item_2713_Name", DescKey = "MechDawn_Item_2713_Desc", Stack = 10, Fluid = false, Icon = "Icons/ItemRecipe/smelter-2", GridIndex = 9601, IsEntity = true, ModelId = 708, BuildIndex = 0, SrcModelId = 194, SrcItemId = 2315, PreTech = 1976 },
            new ItemDef { DocId = 2714, Id = 2714, NameKey = "MechDawn_Item_2714_Name", DescKey = "MechDawn_Item_2714_Desc", Stack = 20, Fluid = false, Icon = "Icons/ItemRecipe/fusion-reactor", GridIndex = 4110, IsEntity = true, ModelId = 709, BuildIndex = 0, SrcModelId = 0, SrcItemId = 3009, PreTech = 1983 },
            // 〔引力弹弓〕2715：共享原版电磁轨道弹射器 2311 的模型 72（ReuseModelId=72，不注册新模型、不消耗模型 ID）。
            // 外观/炮口/充能动画与 2311 逐像素一致；prefabDesc 同实例，因此功率/血量/放置规则继承 2311（1.8MW / 60kW）。
            // 弹射行为（选中目标星系 → 2 m 内点「弹射」→ 伊卡洛斯跨星系航行）由 Features/Slingshot 接管。
            new ItemDef { DocId = 2715, Id = 2715, NameKey = "MechDawn_Item_2715_Name", DescKey = "MechDawn_Item_2715_Desc", Stack = 10, Fluid = false, Icon = "Icons/ItemRecipe/em-rail-ejector", GridIndex = 9515, IsEntity = true, ModelId = 0, BuildIndex = 0, SrcModelId = 72, SrcItemId = 2311, PreTech = 1984, ReuseModelId = 72 },
        };
    }
}
