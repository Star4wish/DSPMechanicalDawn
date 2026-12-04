using System;

namespace DSPMechDawn.Data
{
    internal struct RecipeDef
    {
        public int Id;
        public int Type;
        public bool CustomType;
        public int Time;
        public int[] In;
        public int[] InCount;
        public int[] Out;
        public int[] OutCount;
        public int Tech;
        public int GridIndex;
        public bool Handcraft;
        public string NameKey;
    }

    internal struct RecipeEditDef
    {
        public int Id;
        public int Type;
        public int Time;
        public int[] In;
        public int[] InCount;
        public int[] Out;
        public int[] OutCount;
        public bool Handcraft;
        public int GridIndex;
        public string OrigName;
    }

    internal static class GeneratedRecipes
    {
        /// <summary>
        /// 〔0.4.0〕配方类型合并：原 4 座自建建筑（2701 破碎机 / 2702 焦炉 / 2703 电解槽 / 2704 单晶炉）已删除，
        /// 其专属类型 22/23/24/25 全部并入原版类型 —— 22→4 制造台、23→1 电弧熔炉、24→2 化工厂、25→1 电弧熔炉。
        /// 对应建筑建造配方 8180–8183 已删除；旧档已建实体由 Features/LegacyCleanup 在工厂加载后删除。
        /// 〔0.4.0 P0〕原版 1099「沙土」是引擎特例（kSoilPileId=1099，TryAddItemToPackage 直接转 sandCount、永不进背包），
        /// 任何把它当输入的配方都无法执行：8071 城市矿山 沙土×10 → 尾矿×10（6117 / doc 45018）；
        /// 8100 混凝土 沙土×2 → 石英砂×2（6120 / doc 45021）。
        /// </summary>
        internal static readonly RecipeDef[] NewRecipes = new RecipeDef[]
        {
            new RecipeDef { Id = 8001, Type = 4, CustomType = false, Time = 60, In = new int[1] {1001}, InCount = new int[1] {2}, Out = new int[1] {6100}, OutCount = new int[1] {2}, Tech = 1905, GridIndex = 4101, Handcraft = false, NameKey = "MechDawn_Recipe_46001_Name" },
            new RecipeDef { Id = 8002, Type = 4, CustomType = false, Time = 60, In = new int[1] {6100}, InCount = new int[1] {2}, Out = new int[1] {6101}, OutCount = new int[1] {1}, Tech = 1905, GridIndex = 4102, Handcraft = false, NameKey = "MechDawn_Recipe_46002_Name" },
            new RecipeDef { Id = 8004, Type = 1, CustomType = false, Time = 120, In = new int[2] {6178, 6141}, InCount = new int[2] {4, 1}, Out = new int[2] {6103, 6104}, OutCount = new int[2] {2, 1}, Tech = 1910, GridIndex = 3102, Handcraft = false, NameKey = "MechDawn_Recipe_46004_Name" },
            new RecipeDef { Id = 8005, Type = 1, CustomType = false, Time = 60, In = new int[1] {6103}, InCount = new int[1] {2}, Out = new int[1] {1101}, OutCount = new int[1] {2}, Tech = 1910, GridIndex = 3103, Handcraft = false, NameKey = "MechDawn_Recipe_46005_Name" },
            new RecipeDef { Id = 8006, Type = 1, CustomType = false, Time = 180, In = new int[2] {6103, 6145}, InCount = new int[2] {2, 1}, Out = new int[2] {1103, 6104}, OutCount = new int[2] {2, 1}, Tech = 1912, GridIndex = 3104, Handcraft = false, NameKey = "MechDawn_Recipe_46006_Name" },
            new RecipeDef { Id = 8007, Type = 1, CustomType = false, Time = 120, In = new int[2] {6101, 6141}, InCount = new int[2] {2, 1}, Out = new int[1] {6106}, OutCount = new int[1] {2}, Tech = 1905, GridIndex = 3105, Handcraft = false, NameKey = "MechDawn_Recipe_46007_Name" },
            new RecipeDef { Id = 8008, Type = 1, CustomType = false, Time = 180, In = new int[2] {6101, 6143}, InCount = new int[2] {2, 2}, Out = new int[1] {6105}, OutCount = new int[1] {2}, Tech = 1924, GridIndex = 3106, Handcraft = false, NameKey = "MechDawn_Recipe_46008_Name" },
            new RecipeDef { Id = 8009, Type = 1, CustomType = false, Time = 120, In = new int[1] {6105}, InCount = new int[1] {2}, Out = new int[1] {1101}, OutCount = new int[1] {2}, Tech = 1924, GridIndex = 3107, Handcraft = false, NameKey = "MechDawn_Recipe_46009_Name" },
            new RecipeDef { Id = 8010, Type = 1, CustomType = false, Time = 120, In = new int[2] {6101, 6141}, InCount = new int[2] {1, 1}, Out = new int[2] {1101, 6104}, OutCount = new int[2] {1, 1}, Tech = 1905, GridIndex = 3108, Handcraft = false, NameKey = "MechDawn_Recipe_46010_Name" },
            new RecipeDef { Id = 8011, Type = 4, CustomType = false, Time = 60, In = new int[1] {6180}, InCount = new int[1] {2}, Out = new int[1] {6110}, OutCount = new int[1] {2}, Tech = 1905, GridIndex = 4103, Handcraft = false, NameKey = "MechDawn_Recipe_46011_Name" },
            new RecipeDef { Id = 8012, Type = 4, CustomType = false, Time = 120, In = new int[1] {6110}, InCount = new int[1] {3}, Out = new int[1] {6111}, OutCount = new int[1] {1}, Tech = 1908, GridIndex = 4104, Handcraft = false, NameKey = "MechDawn_Recipe_46012_Name" },
            new RecipeDef { Id = 8013, Type = 1, CustomType = false, Time = 120, In = new int[1] {6111}, InCount = new int[1] {2}, Out = new int[2] {6116, 6115}, OutCount = new int[2] {2, 1}, Tech = 1908, GridIndex = 3109, Handcraft = false, NameKey = "MechDawn_Recipe_46013_Name" },
            new RecipeDef { Id = 8014, Type = 1, CustomType = false, Time = 180, In = new int[2] {6116, 6141}, InCount = new int[2] {2, 1}, Out = new int[2] {6112, 6104}, OutCount = new int[2] {2, 1}, Tech = 1908, GridIndex = 3110, Handcraft = false, NameKey = "MechDawn_Recipe_46014_Name" },
            new RecipeDef { Id = 8015, Type = 1, CustomType = false, Time = 180, In = new int[2] {6112, 6145}, InCount = new int[2] {2, 1}, Out = new int[2] {6113, 6115}, OutCount = new int[2] {2, 1}, Tech = 1912, GridIndex = 3111, Handcraft = false, NameKey = "MechDawn_Recipe_46015_Name" },
            new RecipeDef { Id = 8016, Type = 2, CustomType = false, Time = 240, In = new int[3] {6113, 1116, 1000}, InCount = new int[3] {2, 1, 2}, Out = new int[1] {6107}, OutCount = new int[1] {3}, Tech = 1921, GridIndex = 4105, Handcraft = false, NameKey = "MechDawn_Recipe_46016_Name" },
            new RecipeDef { Id = 8017, Type = 1, CustomType = false, Time = 180, In = new int[2] {6113, 6141}, InCount = new int[2] {2, 1}, Out = new int[1] {1104}, OutCount = new int[1] {1}, Tech = 1912, GridIndex = 3112, Handcraft = false, NameKey = "MechDawn_Recipe_46017_Name" },
            new RecipeDef { Id = 8018, Type = 2, CustomType = false, Time = 240, In = new int[2] {6110, 1116}, InCount = new int[2] {4, 1}, Out = new int[2] {1104, 6117}, OutCount = new int[2] {1, 1}, Tech = 1920, GridIndex = 4106, Handcraft = false, NameKey = "MechDawn_Recipe_46018_Name" },
            new RecipeDef { Id = 8019, Type = 4, CustomType = false, Time = 60, In = new int[1] {6106}, InCount = new int[1] {2}, Out = new int[1] {1102}, OutCount = new int[1] {1}, Tech = 1905, GridIndex = 4107, Handcraft = false, NameKey = "MechDawn_Recipe_46019_Name" },
            new RecipeDef { Id = 8020, Type = 2, CustomType = false, Time = 240, In = new int[1] {6107}, InCount = new int[1] {3}, Out = new int[1] {1104}, OutCount = new int[1] {2}, Tech = 1921, GridIndex = 4108, Handcraft = false, NameKey = "MechDawn_Recipe_46020_Name" },
            new RecipeDef { Id = 8021, Type = 4, CustomType = false, Time = 60, In = new int[1] {1003}, InCount = new int[1] {2}, Out = new int[1] {6120}, OutCount = new int[1] {2}, Tech = 1905, GridIndex = 4109, Handcraft = false, NameKey = "MechDawn_Recipe_46021_Name" },
            new RecipeDef { Id = 8022, Type = 2, CustomType = false, Time = 120, In = new int[2] {6120, 1116}, InCount = new int[2] {2, 1}, Out = new int[1] {6121}, OutCount = new int[1] {2}, Tech = 1913, GridIndex = 4110, Handcraft = false, NameKey = "MechDawn_Recipe_46022_Name" },
            new RecipeDef { Id = 8023, Type = 1, CustomType = false, Time = 240, In = new int[2] {6121, 6141}, InCount = new int[2] {2, 1}, Out = new int[2] {6122, 6124}, OutCount = new int[2] {1, 1}, Tech = 1913, GridIndex = 3113, Handcraft = false, NameKey = "MechDawn_Recipe_46023_Name" },
            new RecipeDef { Id = 8024, Type = 2, CustomType = false, Time = 360, In = new int[2] {6122, 1120}, InCount = new int[2] {2, 3}, Out = new int[1] {6123}, OutCount = new int[1] {1}, Tech = 1923, GridIndex = 4111, Handcraft = false, NameKey = "MechDawn_Recipe_46024_Name" },
            new RecipeDef { Id = 8025, Type = 1, CustomType = false, Time = 240, In = new int[1] {1105}, InCount = new int[1] {2}, Out = new int[1] {6166}, OutCount = new int[1] {1}, Tech = 1930, GridIndex = 3114, Handcraft = false, NameKey = "MechDawn_Recipe_46025_Name" },
            new RecipeDef { Id = 8026, Type = 1, CustomType = false, Time = 360, In = new int[2] {1003, 6141}, InCount = new int[2] {4, 2}, Out = new int[2] {6122, 6124}, OutCount = new int[2] {1, 1}, Tech = 1913, GridIndex = 3201, Handcraft = false, NameKey = "MechDawn_Recipe_46026_Name" },
            new RecipeDef { Id = 8027, Type = 1, CustomType = false, Time = 180, In = new int[2] {6123, 1120}, InCount = new int[2] {1, 1}, Out = new int[1] {1105}, OutCount = new int[1] {1}, Tech = 1923, GridIndex = 3202, Handcraft = false, NameKey = "MechDawn_Recipe_46027_Name" },
            new RecipeDef { Id = 8028, Type = 4, CustomType = false, Time = 90, In = new int[1] {1005}, InCount = new int[1] {3}, Out = new int[1] {1003}, OutCount = new int[1] {2}, Tech = 1905, GridIndex = 4112, Handcraft = false, NameKey = "MechDawn_Recipe_46028_Name" },
            new RecipeDef { Id = 8029, Type = 2, CustomType = false, Time = 120, In = new int[2] {6134, 6132}, InCount = new int[2] {2, 1}, Out = new int[1] {6130}, OutCount = new int[1] {2}, Tech = 1907, GridIndex = 4113, Handcraft = false, NameKey = "MechDawn_Recipe_46029_Name" },
            new RecipeDef { Id = 8030, Type = 2, CustomType = false, Time = 180, In = new int[2] {6134, 1120}, InCount = new int[2] {2, 3}, Out = new int[1] {6108}, OutCount = new int[1] {2}, Tech = 1921, GridIndex = 4114, Handcraft = false, NameKey = "MechDawn_Recipe_46030_Name" },
            new RecipeDef { Id = 8031, Type = 4, CustomType = false, Time = 60, In = new int[1] {1005}, InCount = new int[1] {2}, Out = new int[1] {6130}, OutCount = new int[1] {2}, Tech = 1907, GridIndex = 4201, Handcraft = false, NameKey = "MechDawn_Recipe_46031_Name" },
            new RecipeDef { Id = 8032, Type = 1, CustomType = false, Time = 120, In = new int[1] {6130}, InCount = new int[1] {2}, Out = new int[2] {6131, 6134}, OutCount = new int[2] {2, 1}, Tech = 1907, GridIndex = 3203, Handcraft = false, NameKey = "MechDawn_Recipe_46032_Name" },
            new RecipeDef { Id = 8033, Type = 2, CustomType = false, Time = 120, In = new int[2] {6131, 1000}, InCount = new int[2] {1, 1}, Out = new int[1] {6132}, OutCount = new int[1] {2}, Tech = 1912, GridIndex = 4202, Handcraft = false, NameKey = "MechDawn_Recipe_46033_Name" },
            new RecipeDef { Id = 8034, Type = 1, CustomType = false, Time = 180, In = new int[2] {6130, 6104}, InCount = new int[2] {2, 1}, Out = new int[1] {6133}, OutCount = new int[1] {2}, Tech = 1912, GridIndex = 3204, Handcraft = false, NameKey = "MechDawn_Recipe_46034_Name" },
            new RecipeDef { Id = 8035, Type = 1, CustomType = false, Time = 120, In = new int[2] {6120, 6130}, InCount = new int[2] {2, 1}, Out = new int[1] {1110}, OutCount = new int[1] {2}, Tech = 1907, GridIndex = 3205, Handcraft = false, NameKey = "MechDawn_Recipe_46035_Name" },
            new RecipeDef { Id = 8036, Type = 4, CustomType = false, Time = 60, In = new int[1] {1005}, InCount = new int[1] {2}, Out = new int[1] {1108}, OutCount = new int[1] {2}, Tech = 0, GridIndex = 4203, Handcraft = false, NameKey = "MechDawn_Recipe_46036_Name" },
            new RecipeDef { Id = 8037, Type = 2, CustomType = false, Time = 120, In = new int[1] {6143}, InCount = new int[1] {2}, Out = new int[2] {1120, 6134}, OutCount = new int[2] {1, 1}, Tech = 1911, GridIndex = 4204, Handcraft = false, NameKey = "MechDawn_Recipe_46037_Name" },
            new RecipeDef { Id = 8038, Type = 1, CustomType = false, Time = 180, In = new int[1] {6142}, InCount = new int[1] {2}, Out = new int[2] {6109, 6118}, OutCount = new int[2] {1, 1}, Tech = 1911, GridIndex = 3206, Handcraft = false, NameKey = "MechDawn_Recipe_46038_Name" },
            new RecipeDef { Id = 8039, Type = 1, CustomType = false, Time = 180, In = new int[1] {6118}, InCount = new int[1] {2}, Out = new int[1] {6119}, OutCount = new int[1] {1}, Tech = 1911, GridIndex = 3207, Handcraft = false, NameKey = "MechDawn_Recipe_46039_Name" },
            new RecipeDef { Id = 8040, Type = 1, CustomType = false, Time = 180, In = new int[1] {6119}, InCount = new int[1] {2}, Out = new int[1] {1109}, OutCount = new int[1] {2}, Tech = 1911, GridIndex = 3208, Handcraft = false, NameKey = "MechDawn_Recipe_46040_Name" },
            new RecipeDef { Id = 8041, Type = 1, CustomType = false, Time = 120, In = new int[2] {1006, 1000}, InCount = new int[2] {2, 1}, Out = new int[2] {6140, 6117}, OutCount = new int[2] {2, 1}, Tech = 1906, GridIndex = 3209, Handcraft = false, NameKey = "MechDawn_Recipe_46041_Name" },
            new RecipeDef { Id = 8042, Type = 1, CustomType = false, Time = 360, In = new int[1] {6140}, InCount = new int[1] {3}, Out = new int[3] {6141, 6142, 6143}, OutCount = new int[3] {2, 1, 1}, Tech = 1911, GridIndex = 3210, Handcraft = false, NameKey = "MechDawn_Recipe_46042_Name" },
            new RecipeDef { Id = 8043, Type = 1, CustomType = false, Time = 240, In = new int[1] {6141}, InCount = new int[1] {2}, Out = new int[1] {1109}, OutCount = new int[1] {1}, Tech = 1911, GridIndex = 3211, Handcraft = false, NameKey = "MechDawn_Recipe_46043_Name" },
            new RecipeDef { Id = 8044, Type = 1, CustomType = false, Time = 240, In = new int[1] {1006}, InCount = new int[1] {2}, Out = new int[2] {6141, 6142}, OutCount = new int[2] {1, 1}, Tech = 1906, GridIndex = 3212, Handcraft = false, NameKey = "MechDawn_Recipe_46044_Name" },
            new RecipeDef { Id = 8045, Type = 2, CustomType = false, Time = 150, In = new int[3] {6108, 6109, 6132}, InCount = new int[3] {2, 1, 2}, Out = new int[1] {1115}, OutCount = new int[1] {3}, Tech = 1921, GridIndex = 4205, Handcraft = false, NameKey = "MechDawn_Recipe_46045_Name" },
            new RecipeDef { Id = 8051, Type = 4, CustomType = false, Time = 60, In = new int[1] {1004}, InCount = new int[1] {2}, Out = new int[1] {6150}, OutCount = new int[1] {2}, Tech = 1914, GridIndex = 4206, Handcraft = false, NameKey = "MechDawn_Recipe_46051_Name" },
            new RecipeDef { Id = 8052, Type = 4, CustomType = false, Time = 120, In = new int[1] {6150}, InCount = new int[1] {3}, Out = new int[1] {6151}, OutCount = new int[1] {1}, Tech = 1914, GridIndex = 4207, Handcraft = false, NameKey = "MechDawn_Recipe_46052_Name" },
            new RecipeDef { Id = 8053, Type = 1, CustomType = false, Time = 240, In = new int[2] {6151, 6141}, InCount = new int[2] {2, 1}, Out = new int[2] {6152, 6103}, OutCount = new int[2] {1, 1}, Tech = 1914, GridIndex = 3213, Handcraft = false, NameKey = "MechDawn_Recipe_46053_Name" },
            new RecipeDef { Id = 8054, Type = 2, CustomType = false, Time = 240, In = new int[3] {6152, 6141, 1116}, InCount = new int[3] {1, 1, 1}, Out = new int[2] {6153, 6104}, OutCount = new int[2] {1, 1}, Tech = 1922, GridIndex = 4208, Handcraft = false, NameKey = "MechDawn_Recipe_46054_Name" },
            new RecipeDef { Id = 8055, Type = 2, CustomType = false, Time = 300, In = new int[2] {6153, 1120}, InCount = new int[2] {1, 2}, Out = new int[1] {6154}, OutCount = new int[1] {1}, Tech = 1922, GridIndex = 4209, Handcraft = false, NameKey = "MechDawn_Recipe_46055_Name" },
            new RecipeDef { Id = 8056, Type = 1, CustomType = false, Time = 180, In = new int[1] {6154}, InCount = new int[1] {2}, Out = new int[1] {1106}, OutCount = new int[1] {1}, Tech = 1922, GridIndex = 3214, Handcraft = false, NameKey = "MechDawn_Recipe_46056_Name" },
            new RecipeDef { Id = 8057, Type = 1, CustomType = false, Time = 180, In = new int[2] {6152, 6141}, InCount = new int[2] {2, 1}, Out = new int[1] {1106}, OutCount = new int[1] {1}, Tech = 1914, GridIndex = 3301, Handcraft = false, NameKey = "MechDawn_Recipe_46057_Name" },
            new RecipeDef { Id = 8061, Type = 1, CustomType = false, Time = 240, In = new int[3] {6111, 6101, 6141}, InCount = new int[3] {1, 1, 1}, Out = new int[3] {6113, 6103, 6104}, OutCount = new int[3] {1, 1, 1}, Tech = 1940, GridIndex = 3302, Handcraft = false, NameKey = "MechDawn_Recipe_46061_Name" },
            new RecipeDef { Id = 8062, Type = 1, CustomType = false, Time = 180, In = new int[2] {6117, 6130}, InCount = new int[2] {2, 1}, Out = new int[1] {6133}, OutCount = new int[1] {2}, Tech = 1941, GridIndex = 3303, Handcraft = false, NameKey = "MechDawn_Recipe_46062_Name" },
            new RecipeDef { Id = 8063, Type = 2, CustomType = false, Time = 180, In = new int[2] {6115, 1000}, InCount = new int[2] {2, 1}, Out = new int[1] {1116}, OutCount = new int[1] {1}, Tech = 1941, GridIndex = 4210, Handcraft = false, NameKey = "MechDawn_Recipe_46063_Name" },
            new RecipeDef { Id = 8064, Type = 2, CustomType = false, Time = 300, In = new int[2] {6152, 1116}, InCount = new int[2] {2, 2}, Out = new int[2] {6162, 6117}, OutCount = new int[2] {1, 1}, Tech = 1941, GridIndex = 4211, Handcraft = false, NameKey = "MechDawn_Recipe_46064_Name" },
            new RecipeDef { Id = 8065, Type = 1, CustomType = false, Time = 240, In = new int[2] {6162, 6145}, InCount = new int[2] {2, 1}, Out = new int[1] {6163}, OutCount = new int[1] {1}, Tech = 1941, GridIndex = 3304, Handcraft = false, NameKey = "MechDawn_Recipe_46065_Name" },
            new RecipeDef { Id = 8071, Type = 2, CustomType = false, Time = 360, In = new int[2] {6117, 1000}, InCount = new int[2] {10, 5}, Out = new int[1] {6160}, OutCount = new int[1] {2}, Tech = 1950, GridIndex = 4212, Handcraft = false, NameKey = "MechDawn_Recipe_46071_Name" },
            new RecipeDef { Id = 8072, Type = 2, CustomType = false, Time = 240, In = new int[2] {6160, 1116}, InCount = new int[2] {2, 1}, Out = new int[1] {6161}, OutCount = new int[1] {1}, Tech = 1950, GridIndex = 4213, Handcraft = false, NameKey = "MechDawn_Recipe_46072_Name" },
            new RecipeDef { Id = 8073, Type = 1, CustomType = false, Time = 240, In = new int[2] {1101, 1120}, InCount = new int[2] {2, 2}, Out = new int[1] {6164}, OutCount = new int[1] {1}, Tech = 1931, GridIndex = 3305, Handcraft = false, NameKey = "MechDawn_Recipe_46073_Name" },
            new RecipeDef { Id = 8074, Type = 1, CustomType = false, Time = 240, In = new int[2] {1104, 1120}, InCount = new int[2] {2, 2}, Out = new int[1] {6165}, OutCount = new int[1] {1}, Tech = 1931, GridIndex = 3306, Handcraft = false, NameKey = "MechDawn_Recipe_46074_Name" },
            new RecipeDef { Id = 8075, Type = 1, CustomType = false, Time = 300, In = new int[2] {1105, 1120}, InCount = new int[2] {3, 1}, Out = new int[1] {6166}, OutCount = new int[1] {2}, Tech = 1930, GridIndex = 3307, Handcraft = false, NameKey = "MechDawn_Recipe_46075_Name" },
            new RecipeDef { Id = 8076, Type = 1, CustomType = false, Time = 240, In = new int[2] {6120, 6141}, InCount = new int[2] {2, 1}, Out = new int[1] {6169}, OutCount = new int[1] {1}, Tech = 1913, GridIndex = 3308, Handcraft = false, NameKey = "MechDawn_Recipe_46076_Name" },
            new RecipeDef { Id = 8077, Type = 1, CustomType = false, Time = 240, In = new int[3] {6103, 6120, 6141}, InCount = new int[3] {1, 1, 1}, Out = new int[1] {6167}, OutCount = new int[1] {1}, Tech = 1932, GridIndex = 3309, Handcraft = false, NameKey = "MechDawn_Recipe_46077_Name" },
            new RecipeDef { Id = 8078, Type = 1, CustomType = false, Time = 360, In = new int[4] {6164, 6165, 1106, 6169}, InCount = new int[4] {1, 1, 1, 1}, Out = new int[1] {6168}, OutCount = new int[1] {1}, Tech = 1942, GridIndex = 3310, Handcraft = false, NameKey = "MechDawn_Recipe_46078_Name" },
            new RecipeDef { Id = 8079, Type = 4, CustomType = false, Time = 360, In = new int[2] {1123, 1104}, InCount = new int[2] {2, 2}, Out = new int[1] {6170}, OutCount = new int[1] {1}, Tech = 1951, GridIndex = 4214, Handcraft = false, NameKey = "MechDawn_Recipe_46079_Name" },
            new RecipeDef { Id = 8080, Type = 4, CustomType = false, Time = 480, In = new int[2] {6165, 6163}, InCount = new int[2] {2, 1}, Out = new int[1] {6171}, OutCount = new int[1] {1}, Tech = 1952, GridIndex = 4301, Handcraft = false, NameKey = "MechDawn_Recipe_46080_Name" },
            new RecipeDef { Id = 8091, Type = 2, CustomType = false, Time = 180, In = new int[1] {1000}, InCount = new int[1] {2}, Out = new int[2] {1120, 6145}, OutCount = new int[2] {1, 1}, Tech = 1912, GridIndex = 4302, Handcraft = false, NameKey = "MechDawn_Recipe_46091_Name" },
            new RecipeDef { Id = 8096, Type = 1, CustomType = false, Time = 120, In = new int[1] {1011}, InCount = new int[1] {2}, Out = new int[1] {1101}, OutCount = new int[1] {1}, Tech = 0, GridIndex = 3311, Handcraft = true, NameKey = "MechDawn_Recipe_46096_Name" },
            new RecipeDef { Id = 8097, Type = 1, CustomType = false, Time = 120, In = new int[1] {1002}, InCount = new int[1] {2}, Out = new int[1] {1104}, OutCount = new int[1] {1}, Tech = 0, GridIndex = 3312, Handcraft = true, NameKey = "MechDawn_Recipe_46097_Name" },
            new RecipeDef { Id = 8098, Type = 4, CustomType = false, Time = 60, In = new int[1] {1016}, InCount = new int[1] {1}, Out = new int[1] {1102}, OutCount = new int[1] {2}, Tech = 0, GridIndex = 4303, Handcraft = true, NameKey = "MechDawn_Recipe_46098_Name" },
            new RecipeDef { Id = 8099, Type = 4, CustomType = false, Time = 120, In = new int[1] {6104}, InCount = new int[1] {3}, Out = new int[1] {6183}, OutCount = new int[1] {2}, Tech = 1960, GridIndex = 4304, Handcraft = false, NameKey = "MechDawn_Recipe_46099_Name" },
            new RecipeDef { Id = 8100, Type = 4, CustomType = false, Time = 180, In = new int[3] {6133, 6183, 6120}, InCount = new int[3] {1, 2, 2}, Out = new int[1] {6184}, OutCount = new int[1] {4}, Tech = 1960, GridIndex = 4305, Handcraft = false, NameKey = "MechDawn_Recipe_46100_Name" },
            new RecipeDef { Id = 8101, Type = 4, CustomType = false, Time = 240, In = new int[2] {6184, 1103}, InCount = new int[2] {2, 1}, Out = new int[1] {1131}, OutCount = new int[1] {4}, Tech = 1960, GridIndex = 4306, Handcraft = false, NameKey = "MechDawn_Recipe_46101_Name" },
            new RecipeDef { Id = 8102, Type = 1, CustomType = false, Time = 240, In = new int[1] {6104}, InCount = new int[1] {4}, Out = new int[1] {6185}, OutCount = new int[1] {3}, Tech = 1961, GridIndex = 3313, Handcraft = false, NameKey = "MechDawn_Recipe_46102_Name" },
            new RecipeDef { Id = 8103, Type = 1, CustomType = false, Time = 180, In = new int[2] {6104, 6120}, InCount = new int[2] {3, 1}, Out = new int[1] {6186}, OutCount = new int[1] {2}, Tech = 1961, GridIndex = 3314, Handcraft = false, NameKey = "MechDawn_Recipe_46103_Name" },
            new RecipeDef { Id = 8104, Type = 1, CustomType = false, Time = 240, In = new int[2] {6104, 1110}, InCount = new int[2] {2, 2}, Out = new int[1] {6187}, OutCount = new int[1] {1}, Tech = 1961, GridIndex = 3401, Handcraft = false, NameKey = "MechDawn_Recipe_46104_Name" },
            new RecipeDef { Id = 8110, Type = 1, CustomType = false, Time = 120, In = new int[2] {6101, 1120}, InCount = new int[2] {1, 1}, Out = new int[1] {1101}, OutCount = new int[1] {3}, Tech = 1962, GridIndex = 3402, Handcraft = false, NameKey = "MechDawn_Recipe_46110_Name" },
            new RecipeDef { Id = 8111, Type = 1, CustomType = false, Time = 120, In = new int[2] {6111, 1120}, InCount = new int[2] {1, 1}, Out = new int[1] {1104}, OutCount = new int[1] {3}, Tech = 1962, GridIndex = 3403, Handcraft = false, NameKey = "MechDawn_Recipe_46111_Name" },
            new RecipeDef { Id = 8112, Type = 2, CustomType = false, Time = 180, In = new int[2] {6122, 1120}, InCount = new int[2] {1, 3}, Out = new int[1] {1105}, OutCount = new int[1] {3}, Tech = 1970, GridIndex = 4307, Handcraft = false, NameKey = "MechDawn_Recipe_46112_Name" },
            new RecipeDef { Id = 8113, Type = 4, CustomType = false, Time = 180, In = new int[2] {6168, 6170}, InCount = new int[2] {1, 1}, Out = new int[1] {1125}, OutCount = new int[1] {4}, Tech = 1963, GridIndex = 4308, Handcraft = false, NameKey = "MechDawn_Recipe_46113_Name" },
            new RecipeDef { Id = 8114, Type = 4, CustomType = false, Time = 240, In = new int[3] {6166, 6171, 1303}, InCount = new int[3] {1, 1, 2}, Out = new int[1] {1305}, OutCount = new int[1] {2}, Tech = 1970, GridIndex = 4309, Handcraft = false, NameKey = "MechDawn_Recipe_46114_Name" },
            new RecipeDef { Id = 8116, Type = 1, CustomType = false, Time = 180, In = new int[2] {1101, 1120}, InCount = new int[2] {4, 1}, Out = new int[1] {6164}, OutCount = new int[1] {2}, Tech = 1962, GridIndex = 3404, Handcraft = false, NameKey = "MechDawn_Recipe_46116_Name" },
            new RecipeDef { Id = 8117, Type = 1, CustomType = false, Time = 180, In = new int[2] {1104, 1120}, InCount = new int[2] {4, 1}, Out = new int[1] {6165}, OutCount = new int[1] {2}, Tech = 1962, GridIndex = 3405, Handcraft = false, NameKey = "MechDawn_Recipe_46117_Name" },
            new RecipeDef { Id = 8118, Type = 4, CustomType = false, Time = 240, In = new int[2] {1123, 6165}, InCount = new int[2] {4, 2}, Out = new int[1] {6170}, OutCount = new int[1] {3}, Tech = 1970, GridIndex = 4601, Handcraft = false, NameKey = "MechDawn_Recipe_46118_Name" },
            new RecipeDef { Id = 8119, Type = 4, CustomType = false, Time = 300, In = new int[2] {6165, 6163}, InCount = new int[2] {4, 2}, Out = new int[1] {6171}, OutCount = new int[1] {3}, Tech = 1970, GridIndex = 4311, Handcraft = false, NameKey = "MechDawn_Recipe_46119_Name" },
            new RecipeDef { Id = 8120, Type = 1, CustomType = false, Time = 120, In = new int[2] {1109, 1120}, InCount = new int[2] {2, 1}, Out = new int[1] {1112}, OutCount = new int[1] {3}, Tech = 1905, GridIndex = 3406, Handcraft = false, NameKey = "MechDawn_Recipe_46120_Name" },
            new RecipeDef { Id = 8121, Type = 2, CustomType = false, Time = 240, In = new int[3] {1123, 1106, 1120}, InCount = new int[3] {2, 1, 1}, Out = new int[1] {1124}, OutCount = new int[1] {3}, Tech = 1967, GridIndex = 4312, Handcraft = false, NameKey = "MechDawn_Recipe_46121_Name" },
            new RecipeDef { Id = 8122, Type = 1, CustomType = false, Time = 120, In = new int[2] {1105, 1120}, InCount = new int[2] {1, 1}, Out = new int[1] {1113}, OutCount = new int[1] {4}, Tech = 1967, GridIndex = 3407, Handcraft = false, NameKey = "MechDawn_Recipe_46122_Name" },
            new RecipeDef { Id = 8123, Type = 1, CustomType = false, Time = 240, In = new int[3] {1123, 1118, 1120}, InCount = new int[3] {2, 1, 4}, Out = new int[1] {1126}, OutCount = new int[1] {2}, Tech = 1967, GridIndex = 3408, Handcraft = false, NameKey = "MechDawn_Recipe_46123_Name" },
            new RecipeDef { Id = 8124, Type = 4, CustomType = false, Time = 240, In = new int[3] {6165, 1102, 1123}, InCount = new int[3] {2, 4, 2}, Out = new int[1] {1206}, OutCount = new int[1] {2}, Tech = 1967, GridIndex = 4313, Handcraft = false, NameKey = "MechDawn_Recipe_46124_Name" },
            new RecipeDef { Id = 8125, Type = 4, CustomType = false, Time = 180, In = new int[3] {1111, 1301, 1123}, InCount = new int[3] {2, 1, 1}, Out = new int[1] {1404}, OutCount = new int[1] {2}, Tech = 1967, GridIndex = 4314, Handcraft = false, NameKey = "MechDawn_Recipe_46125_Name" },
            new RecipeDef { Id = 8129, Type = 4, CustomType = false, Time = 1800, In = new int[4] {6164, 6165, 6168, 1305}, InCount = new int[4] {10, 10, 10, 10}, Out = new int[1] {6189}, OutCount = new int[1] {1}, Tech = 1971, GridIndex = 4401, Handcraft = false, NameKey = "MechDawn_Recipe_46129_Name" },
            new RecipeDef { Id = 8130, Type = 4, CustomType = false, Time = 3600, In = new int[7] {6189, 1122, 6006, 6184, 6168, 6171, 6197}, InCount = new int[7] {1, 10, 10, 100, 100, 100, 50}, Out = new int[1] {2711}, OutCount = new int[1] {1}, Tech = 1966, GridIndex = 4402, Handcraft = false, NameKey = "MechDawn_Recipe_46130_Name" },
            new RecipeDef { Id = 8140, Type = 1, CustomType = false, Time = 120, In = new int[1] {1012}, InCount = new int[1] {1}, Out = new int[1] {1109}, OutCount = new int[1] {2}, Tech = 0, GridIndex = 3409, Handcraft = false, NameKey = "MechDawn_Recipe_46140_Name" },
            new RecipeDef { Id = 8141, Type = 1, CustomType = false, Time = 120, In = new int[1] {1013}, InCount = new int[1] {1}, Out = new int[1] {1105}, OutCount = new int[1] {1}, Tech = 0, GridIndex = 3410, Handcraft = false, NameKey = "MechDawn_Recipe_46141_Name" },
            new RecipeDef { Id = 8150, Type = 1, CustomType = false, Time = 180, In = new int[2] {6101, 1120}, InCount = new int[2] {2, 3}, Out = new int[1] {1101}, OutCount = new int[1] {2}, Tech = 1972, GridIndex = 3411, Handcraft = false, NameKey = "MechDawn_Recipe_46150_Name" },
            new RecipeDef { Id = 8151, Type = 1, CustomType = false, Time = 360, In = new int[2] {6111, 1120}, InCount = new int[2] {2, 3}, Out = new int[1] {1104}, OutCount = new int[1] {2}, Tech = 1972, GridIndex = 3412, Handcraft = false, NameKey = "MechDawn_Recipe_46151_Name" },
            new RecipeDef { Id = 8152, Type = 1, CustomType = false, Time = 270, In = new int[2] {6153, 1120}, InCount = new int[2] {1, 4}, Out = new int[1] {1106}, OutCount = new int[1] {1}, Tech = 1973, GridIndex = 3413, Handcraft = false, NameKey = "MechDawn_Recipe_46152_Name" },
            new RecipeDef { Id = 8153, Type = 1, CustomType = false, Time = 360, In = new int[2] {6121, 1120}, InCount = new int[2] {2, 4}, Out = new int[1] {6122}, OutCount = new int[1] {1}, Tech = 1973, GridIndex = 3414, Handcraft = false, NameKey = "MechDawn_Recipe_46153_Name" },
            new RecipeDef { Id = 8154, Type = 1, CustomType = false, Time = 270, In = new int[3] {6103, 1120, 6131}, InCount = new int[3] {2, 2, 2}, Out = new int[1] {1103}, OutCount = new int[1] {2}, Tech = 1975, GridIndex = 3501, Handcraft = false, NameKey = "MechDawn_Recipe_46154_Name" },
            new RecipeDef { Id = 8155, Type = 1, CustomType = false, Time = 180, In = new int[1] {6130}, InCount = new int[1] {2}, Out = new int[1] {6131}, OutCount = new int[1] {2}, Tech = 1973, GridIndex = 3502, Handcraft = false, NameKey = "MechDawn_Recipe_46155_Name" },
            new RecipeDef { Id = 8156, Type = 2, CustomType = false, Time = 600, In = new int[3] {6110, 1116, 1000}, InCount = new int[3] {6, 1, 3}, Out = new int[1] {1104}, OutCount = new int[1] {1}, Tech = 1974, GridIndex = 4403, Handcraft = false, NameKey = "MechDawn_Recipe_46156_Name" },
            new RecipeDef { Id = 8163, Type = 20, CustomType = true, Time = 120, In = new int[1] {1005}, InCount = new int[1] {2}, Out = new int[1] {6122}, OutCount = new int[1] {1}, Tech = 1976, GridIndex = 3503, Handcraft = false, NameKey = "MechDawn_Recipe_46163_Name" },
            new RecipeDef { Id = 8164, Type = 20, CustomType = true, Time = 120, In = new int[1] {1005}, InCount = new int[1] {2}, Out = new int[1] {6131}, OutCount = new int[1] {2}, Tech = 1976, GridIndex = 3504, Handcraft = false, NameKey = "MechDawn_Recipe_46164_Name" },
            new RecipeDef { Id = 8170, Type = 1, CustomType = false, Time = 240, In = new int[2] {1101, 1104}, InCount = new int[2] {2, 1}, Out = new int[1] {6194}, OutCount = new int[1] {2}, Tech = 1977, GridIndex = 3505, Handcraft = false, NameKey = "MechDawn_Recipe_46170_Name" },
            new RecipeDef { Id = 8171, Type = 1, CustomType = false, Time = 240, In = new int[2] {1101, 1106}, InCount = new int[2] {2, 1}, Out = new int[1] {6195}, OutCount = new int[1] {2}, Tech = 1977, GridIndex = 3506, Handcraft = false, NameKey = "MechDawn_Recipe_46171_Name" },
            new RecipeDef { Id = 8172, Type = 1, CustomType = false, Time = 240, In = new int[2] {1104, 1106}, InCount = new int[2] {1, 1}, Out = new int[1] {6196}, OutCount = new int[1] {2}, Tech = 1977, GridIndex = 3507, Handcraft = false, NameKey = "MechDawn_Recipe_46172_Name" },
            new RecipeDef { Id = 8173, Type = 4, CustomType = false, Time = 360, In = new int[3] {6194, 6195, 6196}, InCount = new int[3] {1, 1, 1}, Out = new int[1] {6197}, OutCount = new int[1] {2}, Tech = 1978, GridIndex = 4404, Handcraft = false, NameKey = "MechDawn_Recipe_46173_Name" },
            new RecipeDef { Id = 8174, Type = 20, CustomType = true, Time = 240, In = new int[2] {1001, 6180}, InCount = new int[2] {2, 1}, Out = new int[1] {6194}, OutCount = new int[1] {2}, Tech = 1976, GridIndex = 3508, Handcraft = false, NameKey = "MechDawn_Recipe_46174_Name" },
            new RecipeDef { Id = 8175, Type = 20, CustomType = true, Time = 240, In = new int[2] {1001, 1004}, InCount = new int[2] {2, 2}, Out = new int[1] {6195}, OutCount = new int[1] {2}, Tech = 1976, GridIndex = 3509, Handcraft = false, NameKey = "MechDawn_Recipe_46175_Name" },
            new RecipeDef { Id = 8176, Type = 20, CustomType = true, Time = 240, In = new int[2] {6180, 1004}, InCount = new int[2] {1, 2}, Out = new int[1] {6196}, OutCount = new int[1] {2}, Tech = 1976, GridIndex = 3510, Handcraft = false, NameKey = "MechDawn_Recipe_46176_Name" },
            new RecipeDef { Id = 8177, Type = 20, CustomType = true, Time = 360, In = new int[3] {1001, 6180, 1004}, InCount = new int[3] {2, 1, 2}, Out = new int[1] {6197}, OutCount = new int[1] {2}, Tech = 1976, GridIndex = 3511, Handcraft = false, NameKey = "MechDawn_Recipe_46177_Name" },
            new RecipeDef { Id = 8184, Type = 4, CustomType = false, Time = 480, In = new int[5] {6161, 6167, 1303, 1305, 1124}, InCount = new int[5] {100, 40, 20, 2, 4}, Out = new int[1] {2705}, OutCount = new int[1] {1}, Tech = 1963, GridIndex = 4405, Handcraft = true, NameKey = "MechDawn_Recipe_46184_Name" },
            new RecipeDef { Id = 8185, Type = 4, CustomType = false, Time = 1200, In = new int[6] {1103, 1106, 1303, 1305, 6197, 6168}, InCount = new int[6] {400, 200, 50, 10, 500, 50}, Out = new int[1] {2713}, OutCount = new int[1] {1}, Tech = 1976, GridIndex = 4406, Handcraft = false, NameKey = "MechDawn_Recipe_46185_Name" },
            new RecipeDef { Id = 8186, Type = 4, CustomType = false, Time = 3600, In = new int[8] {6184, 6185, 6186, 6187, 6168, 1305, 6194, 6195}, InCount = new int[8] {20000, 5000, 3000, 2000, 200, 50, 2000, 2000}, Out = new int[1] {2710}, OutCount = new int[1] {1}, Tech = 1965, GridIndex = 4407, Handcraft = false, NameKey = "MechDawn_Recipe_46186_Name" },
            new RecipeDef { Id = 8187, Type = 4, CustomType = false, Time = 1200, In = new int[8] {1103, 1107, 1303, 1205, 1305, 1125, 6195, 6196}, InCount = new int[8] {100, 40, 40, 40, 10, 20, 40, 20}, Out = new int[1] {2706}, OutCount = new int[1] {1}, Tech = 1979, GridIndex = 4408, Handcraft = false, NameKey = "MechDawn_Recipe_46187_Name" },
            new RecipeDef { Id = 8188, Type = 4, CustomType = false, Time = 240, In = new int[3] {6194, 1123, 1124}, InCount = new int[3] {2, 4, 1}, Out = new int[1] {6188}, OutCount = new int[1] {2}, Tech = 1979, GridIndex = 4409, Handcraft = false, NameKey = "MechDawn_Recipe_46188_Name" },
            new RecipeDef { Id = 8189, Type = 4, CustomType = false, Time = 240, In = new int[3] {1101, 1201, 1016}, InCount = new int[3] {6, 1, 3}, Out = new int[1] {2203}, OutCount = new int[1] {1}, Tech = 1001, GridIndex = 4410, Handcraft = true, NameKey = "MechDawn_Recipe_46189_Name" },
            new RecipeDef { Id = 8190, Type = 4, CustomType = false, Time = 60, In = new int[2] {1101, 1016}, InCount = new int[2] {2, 1}, Out = new int[1] {2201}, OutCount = new int[1] {1}, Tech = 1001, GridIndex = 4411, Handcraft = true, NameKey = "MechDawn_Recipe_46190_Name" },
            new RecipeDef { Id = 8191, Type = 15, CustomType = false, Time = 180, In = new int[2] {1016, 1014}, InCount = new int[2] {1, 1}, Out = new int[1] {6001}, OutCount = new int[1] {1}, Tech = 1002, GridIndex = 4412, Handcraft = true, NameKey = "MechDawn_Recipe_46191_Name" },
            new RecipeDef { Id = 8192, Type = 4, CustomType = false, Time = 180, In = new int[4] {1101, 1110, 1301, 1016}, InCount = new int[4] {8, 4, 4, 4}, Out = new int[1] {2901}, OutCount = new int[1] {1}, Tech = 1002, GridIndex = 4413, Handcraft = true, NameKey = "MechDawn_Recipe_46192_Name" },
            new RecipeDef { Id = 8193, Type = 4, CustomType = false, Time = 120, In = new int[2] {1016, 1111}, InCount = new int[2] {4, 2}, Out = new int[1] {1401}, OutCount = new int[1] {1}, Tech = 1101, GridIndex = 4414, Handcraft = true, NameKey = "MechDawn_Recipe_46193_Name" },
            new RecipeDef { Id = 8194, Type = 4, CustomType = false, Time = 180, In = new int[4] {1101, 1301, 1016, 1201}, InCount = new int[4] {4, 2, 2, 2}, Out = new int[1] {2301}, OutCount = new int[1] {1}, Tech = 1001, GridIndex = 4501, Handcraft = true, NameKey = "MechDawn_Recipe_46194_Name" },
            new RecipeDef { Id = 8195, Type = 4, CustomType = false, Time = 180, In = new int[4] {1101, 1108, 1301, 1016}, InCount = new int[4] {4, 2, 4, 2}, Out = new int[1] {2302}, OutCount = new int[1] {1}, Tech = 1401, GridIndex = 4502, Handcraft = true, NameKey = "MechDawn_Recipe_46195_Name" },
            new RecipeDef { Id = 8196, Type = 4, CustomType = false, Time = 300, In = new int[4] {1101, 1108, 1201, 1016}, InCount = new int[4] {10, 4, 4, 4}, Out = new int[1] {2204}, OutCount = new int[1] {1}, Tech = 1412, GridIndex = 4503, Handcraft = true, NameKey = "MechDawn_Recipe_46196_Name" },
            new RecipeDef { Id = 8197, Type = 4, CustomType = false, Time = 180, In = new int[2] {1016, 1104}, InCount = new int[2] {1, 2}, Out = new int[1] {1407}, OutCount = new int[1] {1}, Tech = 1805, GridIndex = 4504, Handcraft = true, NameKey = "MechDawn_Recipe_46197_Name" },
            new RecipeDef { Id = 8198, Type = 4, CustomType = false, Time = 240, In = new int[4] {1101, 1201, 1301, 1016}, InCount = new int[4] {8, 8, 2, 4}, Out = new int[1] {3001}, OutCount = new int[1] {1}, Tech = 1801, GridIndex = 4505, Handcraft = true, NameKey = "MechDawn_Recipe_46198_Name" },
            new RecipeDef { Id = 8200, Type = 1, CustomType = false, Time = 60, In = new int[1] {1013}, InCount = new int[1] {1}, Out = new int[1] {1110}, OutCount = new int[1] {2}, Tech = 0, GridIndex = 3512, Handcraft = false, NameKey = "MechDawn_Recipe_46200_Name" },
            new RecipeDef { Id = 8201, Type = 1, CustomType = false, Time = 120, In = new int[1] {1112}, InCount = new int[1] {1}, Out = new int[1] {1108}, OutCount = new int[1] {2}, Tech = 1905, GridIndex = 3513, Handcraft = false, NameKey = "MechDawn_Recipe_46201_Name" },
            new RecipeDef { Id = 8202, Type = 1, CustomType = false, Time = 180, In = new int[1] {1016}, InCount = new int[1] {1}, Out = new int[1] {1106}, OutCount = new int[1] {1}, Tech = 1914, GridIndex = 3514, Handcraft = false, NameKey = "MechDawn_Recipe_46202_Name" },
            new RecipeDef { Id = 8203, Type = 4, CustomType = false, Time = 60, In = new int[1] {6120}, InCount = new int[1] {3}, Out = new int[2] {6172, 1108}, OutCount = new int[2] {3, 1}, Tech = 1907, GridIndex = 4506, Handcraft = false, NameKey = "MechDawn_Recipe_46203_Name" },
            new RecipeDef { Id = 8204, Type = 1, CustomType = false, Time = 240, In = new int[1] {6172}, InCount = new int[1] {2}, Out = new int[1] {6173}, OutCount = new int[1] {4}, Tech = 1907, GridIndex = 3601, Handcraft = false, NameKey = "MechDawn_Recipe_46204_Name" },
            new RecipeDef { Id = 8205, Type = 1, CustomType = false, Time = 180, In = new int[2] {6173, 6130}, InCount = new int[2] {4, 1}, Out = new int[1] {1110}, OutCount = new int[1] {4}, Tech = 1907, GridIndex = 3602, Handcraft = false, NameKey = "MechDawn_Recipe_46205_Name" },
            new RecipeDef { Id = 8206, Type = 1, CustomType = false, Time = 120, In = new int[1] {6140}, InCount = new int[1] {10}, Out = new int[2] {6141, 6143}, OutCount = new int[2] {4, 8}, Tech = 1911, GridIndex = 3603, Handcraft = false, NameKey = "MechDawn_Recipe_46206_Name" },
            new RecipeDef { Id = 8207, Type = 2, CustomType = false, Time = 240, In = new int[2] {6143, 1000}, InCount = new int[2] {10, 2}, Out = new int[1] {6174}, OutCount = new int[1] {10}, Tech = 1911, GridIndex = 4507, Handcraft = false, NameKey = "MechDawn_Recipe_46207_Name" },
            new RecipeDef { Id = 8208, Type = 2, CustomType = false, Time = 90, In = new int[1] {6174}, InCount = new int[1] {10}, Out = new int[2] {1120, 6134}, OutCount = new int[2] {6, 4}, Tech = 1912, GridIndex = 4508, Handcraft = false, NameKey = "MechDawn_Recipe_46208_Name" },
            new RecipeDef { Id = 8209, Type = 4, CustomType = false, Time = 180, In = new int[1] {6100}, InCount = new int[1] {3}, Out = new int[3] {6101, 6175, 6176}, OutCount = new int[3] {1, 1, 1}, Tech = 1905, GridIndex = 4509, Handcraft = false, NameKey = "MechDawn_Recipe_46209_Name" },
            new RecipeDef { Id = 8210, Type = 4, CustomType = false, Time = 180, In = new int[1] {6176}, InCount = new int[1] {2}, Out = new int[1] {6175}, OutCount = new int[1] {2}, Tech = 1905, GridIndex = 4510, Handcraft = false, NameKey = "MechDawn_Recipe_46210_Name" },
            new RecipeDef { Id = 8211, Type = 4, CustomType = false, Time = 60, In = new int[1] {6175}, InCount = new int[1] {1}, Out = new int[2] {6101, 1108}, OutCount = new int[2] {1, 1}, Tech = 1905, GridIndex = 4511, Handcraft = false, NameKey = "MechDawn_Recipe_46211_Name" },
            new RecipeDef { Id = 8212, Type = 4, CustomType = false, Time = 120, In = new int[1] {6101}, InCount = new int[1] {2}, Out = new int[1] {6177}, OutCount = new int[1] {2}, Tech = 1910, GridIndex = 4512, Handcraft = false, NameKey = "MechDawn_Recipe_46212_Name" },
            new RecipeDef { Id = 8213, Type = 2, CustomType = false, Time = 150, In = new int[2] {6177, 1000}, InCount = new int[2] {3, 6}, Out = new int[2] {6178, 6179}, OutCount = new int[2] {4, 2}, Tech = 1910, GridIndex = 4513, Handcraft = false, NameKey = "MechDawn_Recipe_46213_Name" },
            new RecipeDef { Id = 8214, Type = 1, CustomType = false, Time = 60, In = new int[1] {1011}, InCount = new int[1] {1}, Out = new int[1] {1101}, OutCount = new int[1] {1}, Tech = 1976, GridIndex = 3704, Handcraft = true, NameKey = "MechDawn_Recipe_46214_Name" },
            new RecipeDef { Id = 8215, Type = 1, CustomType = false, Time = 60, In = new int[1] {1002}, InCount = new int[1] {1}, Out = new int[1] {1104}, OutCount = new int[1] {1}, Tech = 1976, GridIndex = 3705, Handcraft = true, NameKey = "MechDawn_Recipe_46215_Name" },
            new RecipeDef { Id = 8216, Type = 4, CustomType = false, Time = 36000, In = new int[6] {1103, 1301, 1302, 1407, 6194, 6168}, InCount = new int[6] {40, 60, 20, 30, 50, 20}, Out = new int[1] {2714}, OutCount = new int[1] {1}, Tech = 1983, GridIndex = 4514, Handcraft = false, NameKey = "MechDawn_Recipe_46216_Name" },
            new RecipeDef { Id = 8217, Type = 4, CustomType = false, Time = 120, In = new int[1] {6124}, InCount = new int[1] {10}, Out = new int[1] {6122}, OutCount = new int[1] {2}, Tech = 1913, GridIndex = 4115, Handcraft = false, NameKey = "MechDawn_Recipe_46217_Name" },
            new RecipeDef { Id = 8218, Type = 3, CustomType = false, Time = 180, In = new int[1] {6179}, InCount = new int[1] {10}, Out = new int[1] {6101}, OutCount = new int[1] {2}, Tech = 1910, GridIndex = 4116, Handcraft = false, NameKey = "MechDawn_Recipe_46218_Name" },
        };

        internal static readonly RecipeEditDef[] Edits = new RecipeEditDef[]
        {
            new RecipeEditDef { Id = 1, Type = 20, Time = 120, In = new int[1] {1001}, InCount = new int[1] {2}, Out = new int[1] {1101}, OutCount = new int[1] {2}, Handcraft = false, GridIndex = 3604, OrigName = "元素熔炉·铁块" },
            new RecipeEditDef { Id = 2, Type = 20, Time = 120, In = new int[1] {1001}, InCount = new int[1] {2}, Out = new int[1] {1102}, OutCount = new int[1] {2}, Handcraft = false, GridIndex = 3605, OrigName = "元素熔炉·磁铁" },
            new RecipeEditDef { Id = 3, Type = 20, Time = 120, In = new int[1] {6180}, InCount = new int[1] {2}, Out = new int[1] {1104}, OutCount = new int[1] {2}, Handcraft = false, GridIndex = 3606, OrigName = "元素熔炉·铜块" },
            new RecipeEditDef { Id = 4, Type = 20, Time = 120, In = new int[1] {1005}, InCount = new int[1] {2}, Out = new int[1] {1108}, OutCount = new int[1] {2}, Handcraft = false, GridIndex = 3607, OrigName = "元素熔炉·石材" },
            new RecipeEditDef { Id = 17, Type = 20, Time = 120, In = new int[1] {1006}, InCount = new int[1] {2}, Out = new int[1] {1109}, OutCount = new int[1] {1}, Handcraft = false, GridIndex = 3608, OrigName = "元素熔炉·高能石墨" },
            new RecipeEditDef { Id = 34, Type = 20, Time = 120, In = new int[1] {1005}, InCount = new int[1] {1}, Out = new int[1] {6120}, OutCount = new int[1] {2}, Handcraft = false, GridIndex = 3609, OrigName = "元素熔炉·石英砂" },
            new RecipeEditDef { Id = 57, Type = 1, Time = 240, In = new int[2] {1005, 1003}, InCount = new int[2] {2, 1}, Out = new int[1] {1110}, OutCount = new int[1] {1}, Handcraft = true, OrigName = "土法玻璃" },
            new RecipeEditDef { Id = 59, Type = 20, Time = 120, In = new int[1] {1005}, InCount = new int[1] {2}, Out = new int[1] {1105}, OutCount = new int[1] {2}, Handcraft = false, GridIndex = 3610, OrigName = "元素熔炉·高纯硅块" },
            new RecipeEditDef { Id = 63, Type = 1, Time = 180, In = new int[1] {1101}, InCount = new int[1] {3}, Out = new int[1] {1103}, OutCount = new int[1] {1}, Handcraft = false, OrigName = "土法炼钢" },
            new RecipeEditDef { Id = 65, Type = 20, Time = 120, In = new int[1] {1004}, InCount = new int[1] {2}, Out = new int[1] {1106}, OutCount = new int[1] {2}, Handcraft = false, GridIndex = 3611, OrigName = "元素熔炉·钛块" },
            new RecipeEditDef { Id = 150, Type = 4, Time = 300, In = new int[4] {6197, 1406, 1303, 1206}, InCount = new int[4] {5, 1, 2, 3}, Out = new int[1] {5111}, OutCount = new int[1] {1}, Handcraft = true, OrigName = "太空战斗机-A型" },
            new RecipeEditDef { Id = 151, Type = 4, Time = 480, In = new int[5] {1125, 1406, 1303, 1127, 6197}, InCount = new int[5] {20, 4, 4, 1, 5}, Out = new int[1] {5112}, OutCount = new int[1] {1}, Handcraft = true, OrigName = "太空战斗机-F型" },
        };

        /// <summary>
        /// 〔0.4.0〕原版 6 条 `Type=1 冶炼` 配方：**只移动 GridIndex**（内容 / 类型 / 解锁 / 手搓都不动）。
        /// 目的：熔炼页包含全部冶炼配方且不与原版 1/2 页重复（用户 issue 2/5）。
        /// 实现走 `Injector.ApplyVanillaGridMoves()` 在收尾阶段直接写 `RecipeProto.GridIndex`，
        /// **不新增 RecipeEditDef**——`ProtoRegistry.EditRecipe` 会用传入的 In/Out/Time 覆盖原版内容，
        /// 而这里必须保证配方内容一字不动。
        /// 映射：37 晶格硅 / 57 玻璃 / 60 金刚石 → 3612–3614；61 金刚石（高效）/ 63 钢材 / 66 钛合金 → 3701–3703（列号只能 01–14，原 3615–3617 越界）
        /// （3xxx 段接在 MOD 冶炼配方 3101–3611 之后，唯一、row/col 合法）。
        /// </summary>
        internal static readonly int[] VanillaGridMoveIds = new int[] { 37, 57, 60, 61, 63, 66 };

        internal static readonly int[] VanillaGridMoveGrids = new int[] { 3612, 3613, 3614, 3701, 3702, 3703 };

        /// <summary>
        /// 〔0.4.1〕原版编辑配方 150 太空战斗机-A型 / 151 太空战斗机-F型 的**指定槽位**：
        /// 1704 / 1705 = 合成器第 1 页（物品）第 VII 行第 4、5 列 —— 该两格在原版布局里本来就是空的
        /// （实测同行第 1–3 列是 147/148/149，第 12–13 列是 159/112），用户要求放回这里。
        ///
        /// 历史：0.4.0 为了避开与 41 氘核燃料棒 / 44 反物质燃料棒（同为 Assemble，原版 1610/1611 撞格）
        /// 改成「自动找同类型空槽」，结果落到 1101/1102（第 I 行第 1、2 列），把原版首行挤乱。
        /// 现在写死为上面两格；若被其它配方占用则回退到自动找位并打告警。
        /// </summary>
        internal static readonly int[] VanillaGridFixIds = new int[] { 150, 151 };

        /// <summary>与 <see cref="VanillaGridFixIds"/> 一一对应的目标 GridIndex（1704 = VII 行第 4 列）。</summary>
        internal static readonly int[] VanillaGridFixSlots = new int[] { 1704, 1705 };
    }
}
