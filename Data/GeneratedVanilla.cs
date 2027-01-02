using System;

namespace DSPMechDawn.Data
{
    internal struct RenameDef
    {
        public int ItemId;

        public string OldKey;

        public string En;

        public string Cn;

        // ------------------------------------------------------------------
        // v3.0 新增：改名物品的「描述」覆盖（原版 Description 键，如 `I铁矿`）。
        // 由 `Core/VanillaItemCompat.ApplyDescriptions()` 写入 ItemProto.description，
        // 并通过 `DspCoreLocalization.Register(item.Description, En, Cn)` 持久化。
        // 未改名或无需覆盖描述的物品留空字符串即可。
        // ------------------------------------------------------------------

        /// <summary>描述英文文案（空 = 不覆盖该物品描述）。</summary>
        public string DescEn;

        /// <summary>描述中文文案（空 = 不覆盖该物品描述）。</summary>
        public string DescCn;

        // ------------------------------------------------------------------
        // v3.0 新增：物品「来源(MiningFrom)」覆盖（仅珍奇矿；方案 v3.0 §3.5）。
        // 由 `Core/VanillaItemCompat.ApplySourceOverrides()` 把 ItemProto.MiningFrom 换成
        // 专用本地化键 SourceKey（不改原版/矿脉共享键，避免影响 6180 黄铜矿或矿簇名），
        // 并用 DspCoreLocalization.Register 登记中英文、直写当前语言显示的 ItemProto.miningFrom。
        // 未填写 SourceCn/SourceEn 的条目跳过（1011 陨铁仍走 VeinNameCn/VeinNameEn 的原有逻辑）。
        // ------------------------------------------------------------------

        /// <summary>物品「来源」英文文案（空 = 不覆盖该物品来源）。</summary>
        public string SourceEn;

        /// <summary>物品「来源」中文文案（空 = 不覆盖该物品来源）。</summary>
        public string SourceCn;

        /// <summary>
        /// 物品「来源」使用的专用本地化键（如 `MechDawn_CopperVein_Rare`）。
        /// 留空时按 `MechDawn_Item_<物品ID>_MiningFrom` 自动生成；**绝不复用原 MiningFrom 键**，
        /// 因为原键可能是与矿簇/其它物品共用的键（如「铜矿脉」）。
        /// </summary>
        public string SourceKey;

        // ------------------------------------------------------------------
        // v1.13 新增（可燃冰 1011 → 陨铁 的完整改造；其它条目留默认值即可）
        // ------------------------------------------------------------------

        /// <summary>
        /// 矿簇名 / 物品「来源」文案用的中文名（如「陨铁矿」）。空 = 不处理矿簇与来源文案。
        /// 说明：矿簇名来自 `VeinProto.Name`（独立本地化键），物品「来源」来自 `ItemProto.MiningFrom`
        /// （也是独立键，值形如「可燃冰矿（珍奇）」），两者都不随物品名 `ItemProto.Name` 的改名而变。
        /// </summary>
        public string VeinNameCn;

        /// <summary>矿簇名 / 物品「来源」文案用的英文名（如「Meteoric Iron Vein」）。</summary>
        public string VeinNameEn;

        /// <summary>
        /// true = 按「矿石」惯例清掉燃料语义：`HeatValue/FuelType/ReactorInc` 归零 + `DescFields` 收敛为
        /// `{0,40}`（只留「来源 + 增产剂效果」，与 1001/1004/1012/1013/1014/1016 等原版矿石一致）。
        /// 只对「原版里是燃料、MOD 里要当矿石」的物品打开。
        /// </summary>
        public bool ClearFuel;
    }

    internal static class GeneratedVanilla
    {
        internal static readonly RenameDef[] Renames = new RenameDef[]
        {
            new RenameDef
            {
                ItemId = 1001,
                OldKey = "铁矿",
                En = "Magnetite",
                Cn = "磁铁矿",
                DescEn = "A strongly magnetic iron ore rich in magnetite, usually intergrown with abundant silicate gangue. It cannot be smelted directly in a standard furnace; crush and classify it first to produce iron ingots, magnets and steel.",
                DescCn = "富含四氧化三铁的强磁性铁矿石，常伴生大量硅酸盐脉石。无法直接投入常规熔炉成锭，需先经破碎与分级选矿提纯后方可冶炼铁块、磁铁及钢材。",
            },
            // 〔0.8.0〕原生铜铜矿身份对调：原版 1002 改为「单质铜 / Native Copper」，
            // 黄铜矿改用 MOD 物品 6180（见 GeneratedItems/GeneratedText 45081）。
            new RenameDef
            {
                ItemId = 1002,
                OldKey = "铜矿",
                En = "Native Copper",
                Cn = "单质铜",
                DescEn = "Rare mineral. High-purity native copper precipitated in specific reducing geological environments; it skips flotation and desulfurization and can be smelted straight into copper ingots.",
                DescCn = "稀有矿物。在特定地质还原环境下自然析出的高纯度天然金属铜，免去了繁复的浮选与脱硫工序，可直接熔铸为铜块。",
                SourceKey = "MechDawn_CopperVein_Rare",
                SourceCn = "单质铜脉（珍奇）",
                SourceEn = "Native Copper Vein (Rare)",
            },
            new RenameDef { ItemId = 1003, OldKey = "硅石", En = "Silica", Cn = "硅石" },
            new RenameDef
            {
                ItemId = 1004,
                OldKey = "钛石",
                En = "Ilmenite",
                Cn = "钛铁矿",
                DescEn = "A dense ore of intergrown iron and titanium oxides. Chemically stable, it must go through crushing and beneficiation, electric-furnace smelting into titanium slag, and chlorination-hydrogen reduction to yield high-strength titanium metal.",
                DescCn = "由铁与钛的氧化物共生构成的致密矿石。化学性质稳定，需依次经破碎选矿、电炉熔分钛渣及氯化—氢还原工艺，方可提炼出高强度金属钛。",
            },
            new RenameDef
            {
                ItemId = 1005,
                OldKey = "石矿",
                En = "Limestone",
                Cn = "石灰岩",
                DescEn = "A common sedimentary rock composed mainly of calcium carbonate with minor siliceous minerals. It can be cut into stone blocks, processed to extract silica, or crushed into limestone for building materials and chemical slag fluxing.",
                DescCn = "以碳酸钙为主要成分的常见沉积岩矿石，伴生少量硅质矿物。可切割加工为石材、分选提取硅石，或破碎为石灰石用于建材烧制与化工造渣。",
            },
            new RenameDef
            {
                ItemId = 1006,
                OldKey = "煤矿",
                En = "Bituminous Coal",
                Cn = "烟煤",
                DescEn = "A common fossil mineral with moderate volatile matter and fixed carbon. Besides direct use as a basic solid fuel, washing and high-temperature carbonization turn it into metallurgical coke, coal tar and coke oven gas—the feedstock of coal chemistry and pyrometallurgy.",
                DescCn = "挥发分与固定碳含量适中的常见化石矿物。除直接作为初级固体燃料外，经洗选与高温干馏后可转化为冶金焦炭、煤焦油及焦炉煤气，是煤化工与火法冶金的基础原料。",
            },
            new RenameDef
            {
                ItemId = 1011,
                OldKey = "可燃冰",
                En = "Meteoric Iron",
                Cn = "陨铁",
                DescEn = "Rare mineral. An iron-nickel meteorite left by an ancient impact; its metal grade is so high that it can be smelted directly into iron ingots without beneficiation.",
                DescCn = "稀有矿物。远古天体撞击行星地表后遗留的铁镍单质陨石，金属品位极高，无需选矿富集即可直接熔炼为铁块。",
                VeinNameCn = "陨铁矿",
                VeinNameEn = "Meteoric Iron Vein",
                ClearFuel = true,
            },
            new RenameDef { ItemId = 1016, OldKey = "单极磁石", En = "Unipolar Magnet", Cn = "单极磁石" },
            new RenameDef
            {
                ItemId = 2308,
                OldKey = "原油精炼厂",
                En = "Refinery",
                Cn = "精炼厂",
                DescEn = "A combined fluid-fractionation and solid-liquid separation facility. Besides catalytic cracking and refining of crude oil, it handles selective flocculation and settling of mineral slurries for industrial recovery.",
                DescCn = "综合流体分馏与固液分离设备。除对原油进行催化裂解与精炼外，还可用于矿浆的选择性絮凝沉降等工业回收工序。",
            },
            new RenameDef
            {
                ItemId = 2205,
                OldKey = "太阳能板",
                En = "Solar Panel",
                Cn = "太阳能板",
                DescEn = "A high-output photovoltaic array (36 MW) with an integrated long-range power grid node (295 m connection range, 12 m coverage radius).\n<color=#FD965EB8>Placement Restriction: Can only be built at the 4 evenly spaced equatorial anchor points (max 1 per anchor, 4 per planet).</color>",
                DescCn = "将恒星光能直接转化为电力的高功率光伏阵列（36 MW），内置远程电网连接节点（连接距离 295 m，覆盖半径 12 m）。\n<color=#FD965EB8>建造限制：只能建造在行星赤道的 4 个等分定点上，每个定点限建 1 座，单颗行星最多建造 4 座。</color>",
            },
            // 〔0.19.0〕对撞机/化工厂 Mk.II/熔炉 Mk.III 描述覆盖（Cn == OldKey → 不改名，仅 ApplyDescriptions 生效）。
            new RenameDef
            {
                ItemId = 2310,
                OldKey = "微型粒子对撞机",
                En = "Miniature Particle Collider",
                Cn = "微型粒子对撞机",
                DescEn = "A compact 36 MW particle collider for high-energy physical processing. Its small footprint hides ion implantation, synchrotron radiation and accelerator-driven transmutation of wastes, plus alternative collider branches for Casimir crystals, Proliferator Mk.IV and the first matrices.",
                DescCn = "用于高能物理加工的 36 MW 紧凑型粒子对撞机。小巧的占地之内，囊括离子注入、同步辐射与加速器驱动废物嬗变，以及卡西米尔晶体、增产剂 Mk.IV 与首批矩阵的替代对撞分支。",
            },
            new RenameDef
            {
                ItemId = 2317,
                OldKey = "化工厂 Mk.II",
                En = "Quantum Chemical Plant",
                Cn = "化工厂 Mk.II",
                DescEn = "A quantum-enhanced chemical plant that doubles the output of every productive recipe—an extra +100% product on top. The bonus is automatically disabled on non-productive closed-loop recipes so waste and energy loops stay balanced.",
                DescCn = "量子强化化工厂，使每一条可增产配方产出翻倍，额外 +100% 产物。该加成会在不可增产的闭环配方上自动禁用，使废料与能量循环保持平衡。",
            },
            new RenameDef
            {
                ItemId = 2319,
                OldKey = "熔炉 Mk.III",
                En = "Negentropy Smelter",
                Cn = "熔炉 Mk.III",
                DescEn = "A negentropy-driven smelter that doubles the output of every productive recipe—an extra +100% product on top. The bonus is automatically disabled on non-productive closed-loop recipes so waste and energy loops stay balanced.",
                DescCn = "负熵驱动熔炉，使每一条可增产配方产出翻倍，额外 +100% 产物。该加成会在不可增产的闭环配方上自动禁用，使废料与能量循环保持平衡。",
            },
        };

        /// <summary>按原版物品 ID 找改名条目（找不到返回 false）。</summary>
        internal static bool TryFind(int itemId, out RenameDef def)
        {
            for (int i = 0; i < Renames.Length; i++)
            {
                if (Renames[i].ItemId == itemId)
                {
                    def = Renames[i];
                    return true;
                }
            }
            def = default(RenameDef);
            return false;
        }
    }
}
