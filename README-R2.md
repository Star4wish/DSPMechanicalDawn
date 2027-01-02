# 机械黎明 / Mechanical Dawn

> [English Version Below](#english-version)

《戴森球计划》大型工业大修与玩法扩展 MOD。重构了从原矿选矿到现代化工的完整工业体系，新增 **9 座机制独特的建筑、83 种新材料、第 7 色「化工矩阵」、206 条新配方与 61 项新科技**，并对母星系生成、粒子对撞机、增产剂、岩浆冶金、黑雾白科技重构、物流、电力与采矿体验进行了全面升级。支持中英双语、全套重绘图标、独立 3D 建模与中文顾问配音。

> **R2 包名变更（2027-01-01）**：本包在 R2 / Thunderstore 上的名称由 `DSP_MechDawn` 改为 **`MechanicalDawn`**，内容与玩法延续，自 0.18.0 起继续在新包名下更新。旧包不再更新，请卸载 `DSP_MechDawn` 后安装 `MechanicalDawn`；前置的光子证券交易所与分子装配枢纽需 0.3.1 及以上。
>
> **Renamed on R2 / Thunderstore**: the package name changed from `DSP_MechDawn` to **`MechanicalDawn`** on 2027-01-01. The old package is no longer updated — uninstall `DSP_MechDawn` and install `MechanicalDawn` instead. Releases continue under the new name from 0.18.0 onward.

---

## 核心亮点

### 1. 真实感十足的选矿冶金与现代化工体系
告别原版「挖矿直接烧铁块/铜块」的极简流程，建立起 **原矿破碎筛分 → 精矿提纯 → 冶炼/合金/半导体 → 尾矿炉渣回收** 的完整闭环，并引入氯碱工业、烯烃炼化、精细氧化等现代化工产线，以及介于黄矩阵与紫矩阵之间的第 7 种研究矩阵——**化工矩阵（橙色）**。

### 2. 九座机制全新的特色建筑
不是简单的数值换皮，每座新建筑都改变了原有的基建逻辑：

| 建筑 | 定位 | 核心机制与爽点 |
| :--- | :--- | :--- |
| **无人机采矿基站** | 采集 | 放下即自动扫描 100m 内矿脉，调度最多 100 架无人机采矿入仓（内置 200 格），告别密集铺矿机拉带子 |
| **流体采集站** | 采集 | 海上物流一体巨型抽液站，吞吐量约等于 **30 台抽水机**，自带储液仓与 12 个物流端口，支持全部 7 种海洋（含熔岩海岩浆） |
| **超导粒子对撞机 Mk.II** | 生产 | 体积缩小至 **0.65×** 的 108 MW、3× 速超导环；独占 S7 终局配方与黑雾白科技重构链（Mk.I 同步缩小至 0.65×、36 MW） |
| **元素熔炉** | 生产 | 前文明风格独立 3D 模型；**4 倍冶炼速度**，独享 14 条**零炉渣原矿直熔**与**多元混合板共熔**专属配方 |
| **物质重组炉** | 生产 | 独立 3D 模型与专属面板；**无需设配方**，消耗「黎明核心」将任意物品（含流体）按图谱 1:1 重组为下一顺位物品 |
| **质量驱动器** | 物流 | 无需翘曲器与运输船，把整组货物直接弹射至同星系任意行星/星际物流塔（最高 4 秒/发，接入物流总控面板） |
| **引力弹弓** | 航行 | **红矩阵阶段即可解锁**！将机甲以 4 AU/s 弹射至其他行星甚至跨恒星系，未解锁曲速也能远航开拓 |
| **黎明引擎** | 电力 | 燃烧氢 / 氘核 / 反物质 / 奇异四种高能燃料棒的重型电站，单座最高 **10.8 GW**，建造位置与数量不限 |
| **黎明之光** | 电力 | 极地终极奇观电站（南北极各限 1 座），单座最高 **108 GW**，**建起一座即可无线覆盖全球电网** |

### 3. 定制 6 轨母星系与前文明遗迹探索
新档母星系固定由 6 颗特色天体组成：**熔岩星、气态巨星、地中海（出生星）、月球、极寒冻土、飓风石林**。其中极寒冻土与飓风石林的北极预置了前文明遗迹（**分子装配枢纽**与**元素熔炉**），首次降落将触发原版音色的中文顾问语音引导。

---

## 相比原版改动了什么？

- **v0.19.0 核心新增**：粒子对撞机 Mk.I/Mk.II 同步缩小至 **0.65×**（36 MW / 108 MW），新增 **增产剂 Mk.IV**（7 增产点，紫色，+32.5% 额外产物 / +175% 加速 / +270% 额外功耗），熔岩星开放 **岩浆海** 与 S6 **岩浆冶金** 全系列，S7 白糖解锁 **黑雾奇异材料合成与核心素重构链**，**量子化工厂与负熵熔炉** 对可增产配方赋予 **+100% 双倍产出**（不可增产闭环配方自动禁用）。
- **矿物与原版配方重构**
  - 原版基础矿物更名并调整性质（磁铁矿、黄铜矿、钛铁矿、石灰岩、烟煤、陨铁等）：常规矿石需先选矿才能入炉；出生点旁额外生成**陨铁、单质铜**供前期直熔过渡。
  - **改造 40 条原版配方**（含黄/紫/绿/白矩阵、土法炼钢开局手搓、位面熔炉与大型采矿机去除珍奇矿依赖，以及 19 条建筑配方石材/钢材再平衡），**停用 6 条原版捷径配方**（如刺笋制碳纳米管、光栅石制光子合并器、原版地基等）。
- **科技树与推进节奏重排**
  - 全树 169 项生效科技按 **6 道纵向阶段隔断**重新排布，脉络清晰。
  - **星际物流塔**后移至六色矩阵阶段，中期跨星球货运改由**质量驱动器**担纲；**驱动引擎 Lv.2+ 与空间翘曲**调整至绿矩阵阶段；**引力弹弓**提前至红矩阵主线；宇宙矩阵（白）科技精简为仅消耗白矩阵本身。
- **星球资源分布与 4 种新海洋（仅新档生效）**
  - 出生星自带 **6 种珍奇矿脉**；非地中海星球不再刷稀有矿，且母星系部分星球移除了硅/钛/煤矿，强化星球分工。
  - 无生命星球新增 **原油、卤水、石脑油、苯** 4 种液态海洋，普通抽水机与流体采集站均可直接抽取。
- **物流、采矿与电力大幅强化**
  - **物流塔双层 24 端口 & 运力提升**：行星/星际物流塔新增二层 12 个端口（共 **24 进出口**），仓储扩容至 5000 / 15000，机船数量、初始载量与速度全面上调（同装《星环 OrbitalRing》时自动兼容让出）。
  - **采集自动四堆叠**：原版矿机、大型采矿机、原油萃取站、抽水机随集装科技自动输出最高 **4 层堆叠**。
  - **电网与风光发电重做**：**卫星配电站**供电与连接距离翻倍；**风力涡轮机**发电量提升 **50%**（`300 kW → 450 kW`）；**太阳能板**改为赤道四等分点巨型阵列（**水上/陆地均可建造**，全星限 4 座，单座 **36 MW**、造价 ×10，免电线自成环网）；熔岩星光能 **200%**，飓风石林风能 **1000%**（光能 45%）。
- **界面与操作优化**
  - 机甲建筑交互距离**翻倍**（35m → 70m）；合成器与配方界面整合为「物品 / 建筑 / 熔炼 / 化工」四页签；物品筛选器新增「机械黎明」专页；新建筑自动落位建造快捷栏（支持第二排扩展，不覆盖玩家自定义布局）。

---

## 安装与开档须知

- **安装方式**：推荐使用 **r2modman / Thunderstore** 搜索 `MechanicalDawn` 一键安装（自动配置 `BepInEx 5.4.17`、`DSPCore 0.3.0`、`PhotonStockExchange 0.3.1`、`DSP_MolecularHub 0.3.1` 前置）。手动安装请务必将 `DSP-MechDawn.dll` 与整个 `Resources` 文件夹一并放入 `BepInEx/plugins/DSP-MechDawn/`。
- **强烈建议开新档**：6 轨母星系、新化工海洋、珍奇矿分布与删矿规则**仅对新宇宙生效**。
- **遗迹切勿丢弃**：遗迹星球北极预置的前文明建筑是解锁对应科技的必需材料，拆回后请妥善保管。
- **存档注意**：启用双层 24 端口物流塔并保存后，中途卸载本 MOD 会导致超出原版的端口连接丢失；联机模式暂不支持部分新建筑同步，建议单人游玩。

---

# English Version

**Mechanical Dawn** is a major industrial overhaul and content expansion for *Dyson Sphere Program*. It rebuilds the production chain from raw ore beneficiation to modern chemical engineering, adding **9 mechanically unique buildings, 83 new materials, a 7th research matrix (Chemical Matrix), 206 new recipes, and 61 new technologies**, alongside sweeping upgrades to particle colliders, Proliferator Mk.IV, magma metallurgy, Dark Fog white-science reconstruction, starting system generation, logistics, power, and mining. Fully localized in English and Chinese with custom icons and 3D models.

---

## Highlights

### 1. Deep Metallurgy & Modern Chemical Chains
Replaces vanilla's one-step ore smelting with a cohesive **Ore Crushing & Screening → Concentrate Refining → Smelting / Alloys / Semiconductors → Slag & Tailings Recycling** loop, expanded with chlor-alkali electrolysis, olefin refining, fine oxidation chemistry, and the **Chemical Matrix (Orange)** sitting between Yellow and Purple matrices.

### 2. Nine Mechanically Unique Buildings
Every new structure introduces fresh logistics, power, or production mechanics rather than mere stat bumps:

| Building | Category | What Makes It Special |
| :--- | :--- | :--- |
| **Drone Mining Base** | Mining | Automatically scans veins within 100 m and dispatches up to 100 mining drones into a 200-slot internal buffer—no belt spaghetti around veins |
| **Fluid Extractor** | Mining | Offshore logistics-integrated pumping complex with **~30× water pump throughput**, built-in tank, and 12 belt ports across all 7 ocean types (including Lava magma) |
| **Superconducting Particle Collider Mk.II** | Production | Compact **0.65×** 108 MW, 3× speed superconducting ring running exclusive S7 endgame & Dark Fog reconstruction recipes (Mk.I also shrunk to 0.65×, 36 MW) |
| **Elemental Furnace** | Production | Custom precursor 3D model; **4× smelting speed** plus 14 exclusive **zero-slag direct ore smelting** and **composite plate co-melting** recipes |
| **Matter Recombiner** | Production | Custom 3D model & UI; **recipe-free transmutation** using *Dawn Cores* to convert any item or fluid 1:1 into the next entry in the matter sequence |
| **Mass Driver** | Logistics | Launches full cargo stacks straight to any PLS or ILS in the same star system without warpers or vessels (upgradable to 4 s/shot, integrated into Control Panel) |
| **Gravity Slingshot** | Travel | **Unlocked at Red Matrix!** Launches Icarus at 4 AU/s to other planets or even across star systems before unlocking space warpers |
| **Dawn Engine** | Power | Heavy power plant burning Hydrogen, Deuteron, Antimatter, or Strange fuel rods for up to **10.8 GW** per unit, with no placement or count limits |
| **Dawnlight** | Power | Polar megastructure (max 1 per pole, 2 per planet) outputting up to **108 GW** and **providing wireless planet-wide power grid coverage** |

### 3. Custom 6-Orbit Starting System & Precursor Ruins
New games feature a curated 6-body home system: **Lava, Gas Giant, Mediterranean (Birth Planet), Moon, Ice Field, and Hurricane Stone Forest**. Precursor ruins (**Molecular Assembly Hub** and **Elemental Furnace**) await at the north poles of the Ice Field and Hurricane planets, complete with advisor tips upon first landing.

---

## What Changed Compared to Vanilla?

- **v0.19.0 Highlights**: Particle colliders shrunk to **0.65×** (36 MW / 108 MW); **Proliferator Mk.IV** (7 points, purple, +32.5% extra product / +175% speed / +270% extra power); Lava planet **Molten Magma** oceans & S6 **Magma Metallurgy**; S7 **Dark Fog exotic synthesis & Core Element reconstruction** chain; **+100% double output** on Quantum Chemical Plants and Negentropy Smelters (automatically skipped on non-productive closed-loop recipes).
- **Ores & Vanilla Recipes Reworked**
  - Base ores are renamed and reworked (*Magnetite, Chalcopyrite, Ilmenite, Limestone, Bituminous Coal, Meteoric Iron*, etc.): standard ores require beneficiation before smelting, while **Meteoric Iron** and **Native Copper** spawn near your landing site for direct early-game smelting.
  - **40 vanilla recipes reworked** (Yellow, Purple, Green, and White matrices integrate new materials, Plane Smelter and Advanced Mining Machine drop rare-mineral dependencies, plus Primitive Steel starter handcrafting and 19 building recipe stone/steel rebalances) and **6 vanilla shortcut recipes disabled** (e.g., spiniform carbon nanotubes, grating crystal photon combiners, vanilla foundation).
- **Reorganized Tech Tree & Progression Pacing**
  - All 169 active technologies are arranged into **6 clean vertical stage partitions**.
  - **Interstellar Logistics Station (ILS)** moves to the 6-matrix tier while **Mass Drivers** handle mid-game interplanetary freight; **Drive Engine Lv.2+ and Space Warpers** move to Green Matrix; **Gravity Slingshot** joins the Red Matrix main line; **Universe Matrix (White)** techs now consume only White Matrices.
- **Planetary Resources & 4 New Chemical Oceans (New Saves Only)**
  - The Mediterranean birth planet spawns **6 rare vein types**; non-Mediterranean planets no longer spawn rare veins, and selected home-system planets omit Silicon, Titanium, or Coal to encourage interplanetary specialization.
  - Lifeless planets can now generate **Crude Oil, Brine, Naphtha, and Benzene** oceans, extractable by both standard Water Pumps and Fluid Extractors.
- **Supercharged Logistics, Mining & Power**
  - **24-Port Double-Layer Logistics Towers & Rebalance**: PLS and ILS gain 12 upper-layer ports (**24 ports total**), expanded storage (5,000 / 15,000), 30 drones, and boosted vessel/drone capacity and speed (automatically yields if *OrbitalRing* is installed).
  - **Auto 4-Stack Collectors**: Miners, Advanced Miners, Oil Extractors, and Water Pumps automatically output up to **4-stacked cargo** based on your sorter stacking tech.
  - **Power Grid & Renewables Overhaul**: **Satellite Substations** have doubled connection and coverage range; **Wind Turbines** generate **+50% power** (`300 kW → 450 kW`); **Solar Panels** become equatorial 4-point mega-arrays (**buildable on land and water**, max 4 per planet, **36 MW** each, 10× cost, self-linking into an equatorial ring); Lava planets get **200% solar**, and Hurricane Stone Forests get **1000% wind** (45% solar).
- **UI & Quality of Life**
  - **2× building interaction reach** (35 m → 70 m); Replicator and recipe pickers use clean *Items / Buildings / Smelting / Chemical* tabs; Item Picker adds a dedicated *Mechanical Dawn* tab; new buildings auto-populate the build bar (using DSPCore's 2nd row when needed without overwriting custom keybinds).

---

## Installation & Save Notes

- **Installation**: Install `MechanicalDawn` via **r2modman / Thunderstore Mod Manager** (automatically pulls `BepInEx 5.4.17`, `DSPCore 0.3.0`, `PhotonStockExchange 0.3.1`, and `DSP_MolecularHub 0.3.1`). For manual installation, copy both `DSP-MechDawn.dll` and the entire `Resources` folder into `BepInEx/plugins/DSP-MechDawn/`.
- **Start a New Save**: The 6-orbit home system, chemical oceans, rare vein distribution, and vein removal rules **only apply when generating a new universe**.
- **Keep Precursor Relics**: The pre-placed buildings at the north poles of the two relic planets are required research items to unlock their respective tech chains—do not trash them!
- **Save Compatibility**: Saves made with 24-port logistics towers require this mod to retain upper-port belt connections; multiplayer mods (e.g., Nebula) are not supported for custom building sync.
