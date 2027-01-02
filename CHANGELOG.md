# 变更记录（CHANGELOG）

本文件记录《机械黎明 / Mechanical Dawn》的对外变更，重点是**对旧存档的影响**与需要玩家处理的动作。
完整设计口径见 `开发文档/机械黎明-设计文档-v2.0.md`；实现细节见 `开发文档/机械黎明-开发文档-v2.0.md`、各 `Features/*/NOTES.md` 与 `IMPLEMENTATION-*.md`。

---

## 0.19.0（2027-01-02）〔粒子对撞机全面扩展 / 超导对撞机 Mk.II / 增产剂 Mk.IV / 岩浆冶金 / 黑雾白糖线 / 双倍产出〕

### 变更内容

1. **粒子对撞机体系扩展（`Features/SuperCollider/`）**：
   - `2310` 微型粒子对撞机工作功耗上调至 **36 MW**（待机 1.5 MW）；新增 `2717` **超导粒子对撞机 Mk.II**（`ModelId=711`、速度 **3.0×**、工作功耗 **108 MW**、深紫青超导克隆材质、独占自定义配方类型 `27` 并兼容普通 `Particle=5`），建造栏归入生产第 2 排。
   - `2310` 与 `2717` 默认统一按 **`0.65×`** 缩小模型与碰撞体积（含 mesh/colliders/slotPoses/蓝图框/拖动间距）；提供配置开关 `Features/ShrinkParticleCollider`（默认 `true`）。
   - S7 终局高能配方（`8112/8114/8118/8119/8129`、`8268–8274`、`8282`）设为 Mk.II 专属；`8123` 合成卡西米尔迁入 `Particle=5`（Mk.I/II 通用）；6 条迁移配方同步更新中英文名称与描述。
2. **增产剂 Mk.IV（`6211`，`Features/ProliferatorMk4/`）**：
   - 克隆自 `1143`，`Ability=7`（引擎原生查表：+32.5% 额外产出 / +175% 加速 / +270% 额外功耗），`HpMax=100`，S6 科技 `1998` 解锁；已加入原版喷涂机 `2313` `incItemId`。
   - `UISpraycoaterWindow` 窗口罐体、边框与数值文字在装载 Mk.IV 时显示为霓虹紫色。3D 喷涂机罐体 shader 暂未修改（无跨能力安全独立颜色属性，避免影响原版 `1/2/4` 档显色）。
3. **双倍产物机制（`Features/DoubleOutput/`）**：
   - Harmony Transpiler 修补 `FactorySystem.GameTick` 与 `GameLogic._assembler_parallel` 共 4 处 `AssemblerComponent.InternalUpdate` 调用点，仅在 `2317` 化工厂 Mk.II / `2319` 熔炉 Mk.III 且 `recipeExecuteData.productive == true` 时追加 +100% 额外产出速度；严格跳过 `NonProductive` 配方防永动机。
4. **岩浆海洋与岩浆冶金（S6）& 黑雾白糖线（S7）**：
   - `OceanThemesFeature` 新增流体 `6212 岩浆` 并绑定熔岩星球 Theme `9`（保留原版岩浆海材质与地形），加入 `2306`/`2716` `waterTypes`。
   - 所有含岩浆配方严格执行「岩浆×20、耗时与其他料/产物×5」本地化防空运原则，取消岩浆冷却造石。
   - 新增 30 条配方（`8254–8283`）与 6 项科技（`1997–2002`；后续修订中 `2000–2002` 已迁至 `1953–1955`）；原版科技 `1142` 运行期追加解锁 `{8255, 8256, 8263, 8264}`；`NonProductiveRecipes` 增至 15 条（新增 `8261/8262/8270/8272/8282`）。
5. **去珍奇矿物 & 图标与文档**：
   - 修改原版配方 `116 位面熔炉`（去除 `1016` 单极磁石）与 `119 大型采矿机`（去除 `1014` 光栅石），中后期实现零珍奇矿依赖。
   - 新增自定义 `80×80` RGBA 透明底图标（最终随包 **155 张**，`1989` 化工矩阵科技改为复用原版 `Icons/Tech/1111`）。
   - `Data/GeneratedText.cs` 增至 **831 键**（0 重复 / 0 空 / 0 英文含中文 / 0 孤立）；新增 `2310/2317/2319` 与 `2205` 物品描述覆写。
   - 导出并校验 `0.19.0` 全量物品/配方/科技数据表，新增 [v0.19.0 设计文档](docs/机械黎明-v0.19.0-粒子对撞机与岩浆冶金扩展设计文档.md) 与 [当前开发基线 0.19.0](docs/机械黎明-当前开发基线-0.19.0.md)。

### 0.19.0 实机修复与体验优化（2027-01-02）

- **科技树修复**：
  - 将原科技 ID `2000–2002` 迁至 `1953–1955`（避免被原版 `TechProto.page` 误判到升级页导致主科技树消失与悬空连线），同步重命名 `tech_1953..1955.png` 并更新所有配方与文本引用。
  - 隐藏废弃无意义的原版科技 `1413 钛矿冶炼`，并通过 `RewireReplacedPreTechs()` 将 `1414/1812/1814` 的前置改接 `1914 钛资源利用`。
  - 修复 `2951–2955` 自动重建科技被误扫入引力矩阵层级的问题（驱动引擎范围收窄为 `2902–2906`）。
  - 开局手搓非研究站科技（`1001/1002/1401`）中的磁线圈 `1202` 全部替换为单极磁石 `1016`。
  - 化工矩阵科技 `1989` 图标改为复用原版矩阵科技图标 `Icons/Tech/1111`（移除 `tech_1989.png`）。
- **开局物资、星图与电力**：
  - 飞行舱拆除掉落调整为：1 反物质燃料棒 (`1803`)、600 传送带 (`2001`)、200 分拣器 (`2011`)、6 采矿机 (`2301`)、6 电弧熔炉 (`2302`)、4 制造台 (`2303`)、3 电力感应塔 (`2201`)、10 风力涡轮机 (`2203`)、1 太阳能板 (`2205`)。
  - 地中海分形硅 (`1013`) 移至出生点中近距离候选环（52–100 m），并在 `VeinClusterPlanner` 新增跨矿种细胞净距（14 m）与逐组中心碰撞校验（含落水抖动与兜底重试），修复分形硅与陨铁等矿脉重叠导致矿机无法采集的问题；地中海 3 座油井 (`1007`) 聚拢至出生点 100 m 半径内，单井速度提升至 `6.00/s`（`AmountPerGroup=150000L`）。
  - 风力涡轮机 (`2203`) 发电量提升 **+50%**（`300 kW → 450 kW`），兼容旧档校准。
  - 太阳能板 (`2205`) 允许建造在**水上与陆地**（`allowBuildInWater=true`、`needBuildInWaterTech=false`、`waterTypes` 覆盖全部 7 种海洋），并将说明中的赤道建造限制高亮改为与原版“加速生产”一致的柔和橙色 `<color=#FD965EB8>`（解决 `#FFD700` 过亮泛光问题）。
- **超导对撞机、图标与配方体验**：
  - 修复粒子对撞机 `2310`/`2717` 实际渲染模型未缩小的问题：新增 `ScaleVertas` / `CloneScaledVerta` 克隆并缩放 `VertaBuffer` 顶点动画数据（同步处理 `starmapVerta`/`starmapMesh`、gizmo/select/landPoints）；调整 `ScalePoses` 保持 `y` 不缩放并钳制水平外扩距离（`faceDist - 0.90f`），修复分拣器“距离太近”无法放置问题。
  - `2717` 超导粒子对撞机与 `6211` 增产剂 Mk.IV 图标改为基于原版图标色相偏移为紫色（保持原版样式）；重绘 9 张化工液体/浆料图标（卤水 `6201`、氧气 `6145`、甲醇 `6108`、合成气 `6174`、三氯氢硅 `6208`、四氯化钛 `6153`、氯化氢 `6203`、铁浆 `6178`、苯 `6109`）增强区分度。
  - 配方重排与增删：`2717`/`8283` 移至 `Buildings R4C14` 紧邻原版 `2310`/`39` (`R3C14`)；`8254` 增产剂 Mk.IV 移至 `R3C11` 紧邻 `8240`/`8245`；化工页 `R8` 从 `C1` 起顺序排列矩阵及高能配方；退役重复单质铁/铜熔炼 `8214`/`8215`（岩浆冶金顺移至 `Smelt R7 C1..C7`）；新增金伯利矿石燃烧单元前期替代配方 `8284`（`Items R7C12`，科技 `1802`）。
  - 全面润色单极替代配方及新增/修改配方描述（去除材料清单与数值堆砌），并修正 `1999` 科技描述中的无关引用。

### 对旧存档的影响与验证

- 旧存档中已有 `2310` 微型粒子对撞机会自动切换至 36 MW 功耗与 `0.65×` 视觉/碰撞缩放（如需保持原尺寸蓝图对齐，可在配置 `[Features]` 中将 `ShrinkParticleCollider` 设为 `false`）。
- 旧存档中已有 `2203` 风力涡轮机加载时会自动校准至 `450 kW` 发电功率。
- Release 构建：`0 Error / 0 Warning`（`1,411,584 B`，`FileVersion=0.19.0.0`，`SHA256=9C29662638C0569342A351DE520EC0B01645A61870857545CC5861330BC2BE8E`）；`tools/export_catalog.py --verify` 全部 **PASS（0 errors）**；待实机进档复测。

---

## 0.18.2 后续修订（2027-01-02）

### 变更内容

- **科技 2901「驱动引擎」研发消耗去掉烟煤**：`Core/TechTreeRebalance.cs` 新增 `StripDriveEngineLv1CoalCost()`（在 `Apply()` 中调用，幂等）。原版手搓科技 2901 为 `烟煤(1006)×150 + 动力引擎(1407)×50`（Items={1006,1407}、ItemPoints={30,10}、HashNeeded=18000，数量 = ceil(HashNeeded×ItemPoints÷3600)）；移除 1006 及其 30 点后仅保留 `动力引擎×50`（Items={1407}、ItemPoints={10}），HashNeeded=18000 不变，随后 `Preload2()` / `RefreshTranslation()` 刷新科技树缓存。
- **全面代码、文案、物品/配方链审核、文档归档与全量数据表更新（2027-01-02）**：
  - 修复 `Data/GeneratedText.cs` 8 处描述/术语缺陷（`2705` 支持流体、`6188`/`8188` 改为钢材、`6194` 修正用途、`8253` 修正超级磁场环与抽水站、`1979` 补超级磁场环、`8056`/`1922` 统一海绵钛熔炼、`8201` 移除历史误写金刚石碎石），删除孤立键 `MechDawn_Tech_1605_Name`（`746 → 745`）；补齐 `Data/RecipeTextOverrides.cs` 的 `8253` 条目。
  - 删除 3 份 0 引用死代码文件（`SlingshotDropdown.cs`、`GeneratedBuildBar.cs`、`RecipeTabPageBar.cs`）及关联孤立方法；修复 `RecipeCategoryLayout.IsOwnPlacedRecipe` 改用 `Injector.ResolveRecipeId` 并更新 `Families`；同步 `GridLayoutAllocator`/`TechTreeRebalance`/`HurricaneWindFeature`/`GeneratedItems`/`ItemPickerPageUi` 注释与日志术语。
  - 删除 4 张退役建筑孤立图标（`item_2701..2704.png`），补齐 `tech_1989.png`（`150 → 147` 张），`CustomIcons.cs` 跳过纯隐藏废弃壳 `1982`。
  - 清理 `_analysis/`、`.vs/`、`lib/_backup_0.2.0/`、各 `_ref/` 与 `_scratch/`、`obj/Debug/` 及 8 份旧版数据表（释放 53.74 MB；保留 `lib/_backup_0.3.0_dev/`）；将 32 份历史文档与笔记统一归档至 `docs/archive/`。
  - 新增 `tools/export_catalog.py`，导出并严格校验 `0.18.2` 全量物品表（265 项）、配方表（344 条 / 334 启用）、科技表（166 项 / 164 活跃）的 Markdown/CSV/5 页签 Excel 工作簿，更新 [当前开发基线 0.18.2](docs/机械黎明-当前开发基线-0.18.2.md)、[审核与归档报告](docs/机械黎明-审核与归档报告-0.18.2.md) 与 [文档索引](<docs/机械黎明 · 文档索引.md>)。
- Release 构建：`0 Error / 0 Warning`（`1,346,560 B`，`SHA256=B83ECD092BB8CECA14D6A616A65FDFFBBA00F993E53031590C724A0ECB330854`）。

---

## 0.18.2（2027-01-01）〔手搓链路修复 / 研究站备选蓝糖配方 / ESC 保存窗口层级临时修复〕

### 变更内容

1. **修复开局背包持单极磁石 / 单质铜无法直接手搓磁线圈与电路板**（永久修复）：
   - `Injector.RebuildAllItemRecipeLinks` 在 `PostLoad` 阶段按最新 `LDB.recipes` 重建全部物品的 `recipes / handcrafts / makes / isRaw / handcraft / handcraftProductCount`，使 `1101/1102/1104` 正确指向开局手搓配方 `8096/8098/8097`（并顺带修复失效 `maincraft`，如 `1105` 高纯硅块的原配方 `34` 改为产出 `6120`）。
2. **支持矩阵研究站选中「单极磁石 + 光栅石 → 电磁矩阵」配方（`8191`）**（永久修复）：
   - 新增 `Features/LabAltRecipes/LabAltRecipesFeature.cs`，在研究站待机模式于现有矩阵网格后追加独立克隆按钮（「珍奇制造」），悬停展示配方 `8191` 实际原料与产物，点击直接切换研究站制造配方并同步叠层；旧档若已研究科技 `1002`（电磁矩阵），读档自动补解锁配方 `8191`。
3. **【临时改动，待 DSPCore 更新后回滚】修复 ESC 点击「保存游戏」无反应、点击「继续」后保存界面与主界面重叠**：
   - 新增 `Features/UiFixes/OverlayOrderFixFeature.cs`，拦截 `DSPCore 0.3.0` `OverlayPortalRuntime.BringTooltipToTop` 把整个 `In Game` / `Top Windows` 节点 `SetAsLastSibling()` 的行为，仅在提示容器内部置顶，并在打开保存/读档/设置/ESC 菜单时自愈 `Overlay Canvas` 层级顺序（`In Game < Top Windows < DialogGroup`）。后期等 DSPCore 上游修复后直接删除该临时补丁即可。

### 验证与产物

- Release 构建：**0 Error / 0 Warning**；`DSP-MechDawn.dll`：`1,360,896 B`，`FileVersion=0.18.2.0`，`SHA256=BCDF81CCC33AEE0E6F84C9DF9FCA6879447345D47B355FC7461716AE3A1F0941`。
- 本版已完成编译与 R2 发布包校验（待实机进档复测）。

---

## 0.18.1（2027-01-01）〔土法炼钢开局手搓 / 23 条建筑配方石材与钢材调整 / 屏蔽空壳科技 1415〕

### 变更内容

- **配方 63「土法炼钢」重做为开局手搓配方**：
  - 原料由 `铁块(1101)×3` 改为 **`陨铁(1011)×2`**，产物 **`钢材(1103)×1`**，耗时 `3s`（180 tick），开启**支持手搓**（`Handcraft=true`）。
  - 从科技 `1411（钢材冶炼）` 解绑并置 `preTech=null`；加入开局无科技配方列表，开新档与读档自动解锁。
  - 通过 `GridLayoutAllocator` 的 DSPCore `TabSlot` 规范放置于熔炼标签页空白格（`row=1, index=7` → `GridIndex=4107`，`fallback=false`）。
  - 同步更新 `MechDawn_Recipe_Edit_63_Desc` 中英文描述。
- **23 条建筑配方材料调整**（新增 19 条原版编辑条目，启用 `KeepVanillaText=true` 保留原版名称、描述与图标继承；另 4 条为 MOD 建筑配方 `8185/8195/8196/8216`）：
  - **去掉石材（1108）**：`86 小型储物仓`、`91 大型储物仓`、`14 原油萃取站`、`15 原油精炼厂`、`110 分馏塔`、`22 化工厂`（原版 `22` 已使用钢材×8、无铁块，去掉石材×8 后为钢材×8/玻璃×8/电路板×2）。
  - **铁块（1101）换成钢材（1103）并去掉石材（1108）**：`64 火力发电厂`、`114 储液罐`、`49 抽水站`、`56 电弧熔炉`、`8196 单极·火力发电厂`、`8195 单极·电弧熔炉`。
  - **指定材料换成石材（1108）**：
    - `73 卫星配电站`：`框架材料×2` → `石材×20`
    - `118 地热发电站`：`超级磁场环×1` → `石材×10`
    - `113 微型聚变发电站`：`碳纳米管×8` → `石材×20`
    - `77 能量枢纽`：`钛合金×40` → `石材×80`
    - `72 射线接收站`：`处理器×5` → `石材×20`
    - `120 自动集装机`：`超级磁场环×1` → `石材×5`
    - `109 喷涂机`：`微晶元件×2` → `石材×5`
    - `93 物流运输站`：`钛块×40` → `石材×20`
    - `8216 无人机采矿基站`：`铁铜混合板×50` → `石材×50`
    - `124 化工厂 Mk.II`：`奇异物质×3` → `石材×20`
    - `8185 元素熔炉`：`钛块×200` → `石材×200`
  - 同步更新 `8195 / 8196 / 8216` 的中英文描述文案。
- **屏蔽空壳科技 `1415（移山填海工程）`**：
  - 原版地基配方 `112` 已停用，`1415` 无可解锁配方。在 `TechTreeRebalance` 中将其置为 `Published=false / IsHiddenTech=true / IsObsolete=true`，清空 `PreTechs / PreTechsImplicit / UnlockRecipes / postTechArray` 并移出坐标表（原版科技定位 `108/108`）；读档时若旧存档研究队列仍含 `1415`，自动移除。

### 验证与产物

- Release 构建：**0 Error / 0 Warning**；`DSP-MechDawn.dll`：`1,348,608 B`，`FileVersion=0.18.1.0`，`SHA256=2F26A26BF3122C39C1FBD62C766CC3E41A55CB459605B3467BDD2D64E2971D04`。
- **TEST2（r2modman 3.2.3 启动）实机验证 PASS**（未部署至 Steam 目录）：
  - 原版配方编辑 `38/38`、开局初始原版配方解绑 `1` 条、屏蔽空壳原版科技 `1` 项；
  - `GridLayoutAllocator` 最终落格校验与 `PostLoad` 校验均 **PASS**（`63` 位于熔炼页 `row=1, index=7, gridIndex=4107`）；
  - 全部 24 条配方输入输出、`tech 1415`、`tech 1411`（`unlock=[]`, `post=[1413]`）与 4 条新描述全部核对一致；
  - 非沙盒新档（seed `12345678`）实测：`开新档 解锁开局无科技配方：8 条`，`recipe 63` `preTech=null / unlocked=True / hand=True / grid=4107`；
  - 打开科技树与合成器均 **0 Error / 0 Exception**；验证后已恢复 `TEST2` 干净发布配置。

---

## 0.18.0 · R2 更名重打包（2027-01-01，版本号不变）

- R2 / Thunderstore 包名由 `DSP_MechDawn` 改为 **`MechanicalDawn`**（`manifest.json` 的 `name`）。R2 不允许修改已发布包的名称，因此以新包名重新发布，版本号保持 0.18.0；程序集 `DSP-MechDawn.dll`、插件目录 `BepInEx/plugins/DSP-MechDawn/`、BepInEx GUID `org.xcm.dsp.mechdawn` 与命名空间 `DSPMechDawn` 均不变（分子装配枢纽仍按 GUID 识别本 MOD）。
- 发布包补齐根级 `icon.png`（256×256），修复上一版 zip 缺少图标的问题。
- 依赖更新为 `Star4wish-PhotonStockExchange-0.3.1`、`Star4wish-DSP_MolecularHub-0.3.1`。
- `manifest.json` 的 `description` 重写为 141 字符摘要。

## 0.18.0（2026-12-31）〔建造快捷栏自动落位 / 前置依赖补齐 / 玩家向发布说明〕

### 概览

- 版本由 0.17.0 升至 **0.18.0**（`Core/MechDawnConst.cs`、`DSP-MechDawn.csproj`、`manifest.json`）。
- **`manifest.json` 依赖补齐为 4 项**（R2 包名）：`xiaoye97-BepInEx-5.4.17`、`DSPModding-DSPCore-0.3.0`、`Star4wish-PhotonStockExchange-0.3.0`、`Star4wish-DSP_MolecularHub-0.3.0`。
  - ⚠ R2 上 `DSP_MolecularHub` 目前最新仍是 **0.2.2**（CommonAPI/LDBTool 旧版），**须先把本地 0.3.0 上传 R2**，否则安装本包会报缺依赖。
  - 运行期硬依赖仍只有 DSPCore：未装 PSE / MolecularHub 时对应联动自动降级，不会崩溃。
- 发布包 README 改用玩家向说明 `README-R2.md`（`pack-r2.ps1` 不再把 72KB 开发 README 打进包）。

### 建造快捷栏（DSPCore 原生多排）

- 新增 `Core/BuildBarPlacement.cs`，在 `DataFinalFixes` 阶段按 `LDB.items` 的 `BuildIndex` **实测第一排占用**，用 DSPCore 作者默认绑定（`KeepExisting`）把 8 座新建筑排进建造快捷栏；目标格被占、已被其它作者声明、或第一排已满时**自动落到第二排（扩展行）**，不塞进第一排 11/12 这种没有 F1–F10 热键的格子。
- 默认落位：

  | 建筑 | 分类 | 位置 |
  |---|---|---|
  | 黎明引擎 | 电力 | 第一排第 10 格 |
  | 黎明之光 | 电力 | 第二排 |
  | 无人机采矿基站 | 采集 | 第一排第 5 格 |
  | 流体采集站 | 采集 | 第一排第 6 格 |
  | 物质重组炉 | 生产 | 第二排 |
  | 元素熔炉 | 生产 | 第二排 |
  | 质量驱动器 | 戴森球 | 第一排第 9 格 |
  | 引力弹弓 | 戴森球 | 第二排 |

  （戴森球第一排第 10 格留给分子装配枢纽；启动日志 `[DSPCore/建造栏]` 会逐座打印实际落位。）
- **停用旧默认栏位层**：`EditorFeature.Tick` 不再调用 `EditorApply.ApplyGeneratedBuildBarDefaults()`，本 MOD 启动时不再直接改写 `UIBuildMenu.protos`；玩家在建造栏上的重绑/清空不会被覆盖。`Data/GeneratedBuildBar.cs` 保留为历史数据但不再应用。
- 编辑器覆盖层（外部可视化编辑器专用）改为默认关闭：`[Editor] Enable` 默认 `false`，需要时手动改 `true`；开启且存在 `editor-config.json` 时仍会写建造栏。

### 发布态调试功能清理

排查发现 4 处开发调试功能不受开关控制、随发布包一起生效，0.18.0 起全部关闭：

- `Core/DevConsole.cs`：两个「工厂更新计数」调试探针原先带 `[HarmonyPatch]` 特性，随 `PatchAll` 无条件挂载，发布态也在每帧计数 → 改为 `InstallProbes()`，仅 `[Dev] EnableDevConsole=true` 时挂载。
- `DroneMiningBaseCrashProbe`：去掉打印前 24 次进入现场的 prefix（根因已在 0.9.0 由 `DroneMiningBaseCopyFix` 修复）；只保留 finalizer 兜底（仅对 2714 吞异常并记错误日志）。
- `VeinDiag`：`UIGame._Update` 取证后置改为仅在开发命令通道开启时挂载。
- `EditorConfig`：`[Editor] Enable` 默认值 `true` → `false`。

已核对为默认关闭、无需改动：`EnableDevConsole` / `RunInBackground` / `AutoTestScript` / `AutoLoadSave`、各模块 `Verbose` 与诊断开关、物流面板 `Auto*`、矿脉取证开关、仓储遮罩调试；无调试热键、无屏幕调试界面；落盘诊断（配方页 dump、GridIndex 报告、编辑器快照）均只在开发命令或显式开关下触发。

### 验证口径

- Release 构建 0 Error / 0 Warning；`pack-r2.ps1 -Build` 产出 zip + sha256 并通过脚本内校验。
- **本轮未执行实机测试**：建造栏落位依赖运行期实测占用，需进游戏核对日志 `[DSPCore/建造栏]` 的 8 行落位记录与「第一排 N 座 / 第二排 M 座」汇总。

---

## 0.17.0（2026-12-29）〔科技树阶段隔断重排 / 1984 主线化 / 删除 2701–2704 / 4 页签与过滤器同步〕

### 概览

- 本版是 DSPCore 0.3.0 之后的**科技树与落格整备版**：WP1–WP5 已全部通过，DSP-MechDawn 构建 **0 Error / 0 Warning**，离线校验 **100 项 PASS**，两个工程构建通过。
- 版本由 0.16.0 升至 **0.17.0**（`Core/MechDawnConst.cs`、`DSP-MechDawn.csproj`、`manifest.json`）。依赖仍为 BepInEx **5.4.17** + DSPCore **0.3.0**，不引入 CommonAPI / LDBTool / DSP-RecipeSlots。
- 本版聚焦四件事：**科技树阶段隔断重排**、**1984 引力弹弓 Y=1 主线化**、**彻底删除 2701–2704**、**合成器 4 页签与过滤器 1:1 同步**；并在 PostLoad 末尾加入防旧缓存覆盖的 GridIndex 复核。

### WP1：彻底删除 2701–2704 与 LegacyCleanup

- 删除 `2701 破碎机` / `2702 焦炉` / `2703 电解槽` / `2704 单晶炉` 的 `ItemDef`、建造/兼容逻辑与相关本地化条目，不再保留旧档兼容壳；`Features/LegacyCleanup/LegacyCleanupFeature.cs`、`Features/LegacyCleanup/` 目录及相关注册/引用同步移除。源码与数据中已无这 4 个物品定义（历史文档记录除外）。
- `GeneratedItems.Buildings` 收缩为 **7 座可建造新建筑**：`2705 物质重组炉`、`2706 质量驱动器`、`2710 黎明引擎`、`2711 黎明之光`、`2713 元素熔炉`、`2714 无人机采矿基站`、`2715 引力弹弓`。
- 影响：MOD 物品由 92 降为 **88 件 = 81 材料 + 7 建筑**；全量物品（含原版建筑与枢纽）为 **152 件 = 63 原版建筑 + 7 MOD 建筑 + 6007 + 81 MOD 材料**。旧档如仍残留 2701–2704 实体，本版不再提供兼容清理，建议先备份并实机核对，必要时开新档。

### WP2：科技树阶段隔断重排（159 科技 / 6 道隔断 / 1984 Y=1 主线）

- **全部科技重新定位**：`TechTreeRebalance` 对 **109 项原版第 0 页科技**写入精确坐标，并同步 18 项 `*CHANGED*` 科技的 `PreTechs` / `HashNeeded` / `Items` / `ItemPoints`；`1993 分子装配枢纽` 仍由 DSP-MolecularHub 注册，本 MOD 检测到后仅固定其位置到 `(125,-4)`，不触碰其研究字段。
- **阶段垂直隔断**：S1 `X=5..25`、S2 `33..45`、S3 `53..65`、S4 `73..77`、S5 `85..97`、S6 `105..117`、S7 `125..129`；**6 道隔断列** `X=29/49/69/81/101/121` 不放置科技。
- **1984 引力弹弓主线化**：`1984` 定位于 `(33,1)`（S2 红糖区），沿 **Y=1 主线**串联 `1501 → 1984 → 1502 → 1503 → 1504`；`1502` 的前置改为 `{1984}`；`1984` 保持红糖（`6001/6002` 各 20、`HashNeeded=48000`、`Unlock={8219}`）。
- **1979 质量驱动**：定位 `(53,21)`，前置 `1604 行星物流系统`，研发材料为蓝/红/黄矩阵各 600（`6001/6002/6003`），`HashNeeded=216000`。
- **1605 星际物流系统**：定位 `(105,21)`，前置 `{1979, 1414 高强度钛合金}`，研发材料改为**蓝/红/黄/橙/紫/绿六矩阵各 2000（`6001/6002/6003/6011/6004/6005`，含 6011 化工矩阵）**，`HashNeeded=360000`。
- 科技总数 **159 = 109 原版 + 49 MOD + 1993（DSP-MolecularHub）**；MOD 自有 49 项仍位于 `1905–1989` 段。

### WP3：分子装配枢纽（6007 / 配方 163 / 科技 1993）协同

- 物品 `6007` 与配方 `163` 由 DSP-MolecularHub 注册并共用 `Vanilla(2)` 的 `R4C10 = 2410`；`GridLayoutAllocator` 将 2410 设为保留格，机械黎明自身的物品/配方一律不得占用，并在落格后做 6007/163 共同占用校验。
- 科技 `1993` 纳入统一坐标体系，固定在 `(125,-4)`；本 MOD 只维护位置，不改写其研究矩阵、前置与解锁字段。
- 机械黎明侧不重复注册 MolecularHub 的 6007/163 条目；与 `DSP-MolecularHub` 的协同以对方注册为准，两个工程均需构建通过。

### WP4：合成器 4 页签 + 过滤器 1:1 同步 + 缓存保护

- **合成器 4 页签**：`[物品]` / `[建筑]` / `[熔炼]` / `[化工]`。物品/建筑配方页回归原版 `TabSlot.Vanilla(1)` / `TabSlot.Vanilla(2)`，原版 `typeButton1/typeButton2` 不再被本 MOD 改写；`[熔炼]` / `[化工]` 使用 DSPCore 自定义页签。合成器落格：`[物品] 104` / `[建筑] 78` / `[熔炼] 85` / `[化工] 67`，合计 **334 条活跃配方**。
- **仅 3 次 `Mod.RegisterTab`**：只注册 `mechdawn.recipe.smelt`（熔炼）、`mechdawn.recipe.chemical`（化工）、`mechdawn.item-picker.items`（物品筛选器）；取消 `mechdawn.recipe.items` 与 `mechdawn.recipe.buildings`。
- **过滤器 1:1 同步**：物品选择器（`UIItemPicker`）`[建筑]` 页对齐 `Vanilla(2)`，共 **71 条 = 63 原版建筑 + 7 MOD 建筑 + 6007**；`[机械黎明]` 页只收 **81 种 MOD 材料**。物品选择器合计 **152 条**。
- **`IsModItem` 修复**：判定改为 `id == 6011 || (id >= 6100 && id <= 6299)`，补回此前漏计的 `6011` 与 `6201–6210`（11 个化工物品），过滤与统计口径恢复一致。
- **PostLoad 缓存保护**：`Injector.PostLoad` 末尾调用 `GridLayoutAllocator.VerifyAndEnforceAfterLoad()`，逐项比对 expected 物品/配方表；被外部旧缓存（如 `LDBTool.CustomGridIndex.cfg`）改写的格位立即恢复并打印 Warning 统计，同时复核 6007/163 的 2410 保留格。
- **进游戏前必须清理旧缓存残留**：`BepInEx\config\LDBTool\LDBTool.CustomGridIndex.cfg` 与 `BepInEx\config\DSPCore\StableProtoIds.tsv`。旧缓存可能覆盖新表的格位或稳定原型 ID；即使 PostLoad 能恢复 GridIndex，也不能替代清理。清理前请先备份。

### WP5：构建与离线验证

- 构建：DSP-MechDawn Release **0 Error / 0 Warning**；两个工程（DSP-MechDawn 与 DSP-MolecularHub）构建通过。
- 离线：**100 项 PASS**；数据口径 **159 科技**、**334 条活跃配方 + 9 条停用/退役**（5 条停用原版 `29/32/35/69/100` + 4 条退役 MOD `8002/8035/8037/8042`）、**152 物品**（63 原版建筑 + 7 MOD 建筑 + 6007 + 81 MOD 材料）。
- 2026-12-29 已完成首轮实机修复与双场景验证，详情见下方增补与 [0.17.0 基线](docs/机械黎明-当前开发基线-0.17.0.md) §7；文档入口见 [文档索引](<docs/机械黎明 · 文档索引.md>)。

### 2026-12-30 功能扩展、平衡性与图标补齐（16 项需求 + 6 项补充）

- **物流与建筑**：
  - **`#5` 物流塔第 17 层双层 24 端口**：新增 `Features/StationDoubleLayer/StationDoubleLayerFeature.cs`。行星内（`2103`）与星际（`2104`）物流运输站在第 17 层（`17f * 1.3333333f - 0.01f` ≈ `22.657m`）新增 12 个进出口（共 24 端口）；精确替换 20 个方法中的连接池步长 `16 → 24`（专用 Transpiler 保护 `BuildTool_Path.CheckBuildConditions` 中 3 处 `EBuildCondition.TooSteep` 枚举值 `16`）；`PlanetFactory.Export` 写入版本号 `10010`（保护 `SignData` `UnsafeIO.Write` 长度 `16` 与 `ESaveDataEntry` `16`），`PlanetFactory.Import` 无损兼容旧 16 槽存档（读完 Entity 段原地从后向前解包 `16 → 24`，保留 `UnsafeIO.Read` `16` / `SetEnemyCapacity(16)` / `SetRuinCapacity(16)`）与新 24 槽存档；`PlanetTransport.Import` 与 `NotifyFactoryLoaded` 自动将旧塔 `slots` 从 `12` 扩容至 `24`；适配 `BuildingGizmo.portsGizmos` 动态扩容、`UISlotPicker._OnUpdate` 高层图标下移 `50f`、`BuildTool_BlueprintPaste.CheckBuildConditions` 跳过 `2103`/`2104` 远距离报错；检测到已安装 `OrbitalRing` 插件时自动跳过。**注：保存为 `10010` 新格式后不可脱离本 MOD 在原版中正常读回 24 槽连接。**
  - **`#9` 超级抽水机 `2716`**：新增 `Features/SuperPump/SuperPumpFeature.cs`；克隆轨道采集器 `2105` 模型为独立 `710`，紫糖科技 `1994` 解锁、配方 `8253`（造价对标大矿机）；海上物流一体形态，支持全部 6 种液态海洋，30× 普通抽水机抽液速率与功耗（约 `9 MW` 工作 / `360 kW` 待机），固定复制 `2103` 前 **12 个一层端口**（不受双层扩展顺序影响）。
  - **`#7` 采矿设备四堆叠**：新增 `Features/MinerPiler/MinerPilerFeature.cs`；Harmony Transpiler 拦截 `MinerComponent.InternalUpdate`，让钻井（`2307`）、矿机（`2301/2316`）、抽水机（`2306`）跟随 `stationPilerLevel`（1..4）自动堆叠输出（含枯竭尾料刷新）。
- **质量驱动器 / 物质重组炉 / 引力弹弓**：
  - **`#1` 物质重组炉支持流体**：`MaterialReformerMapping.cs` / `MaterialReformerLogic.cs` 移除 `IsFluid` 跳过逻辑，全部物品纳入转化范围（仅排除 `1099` 沙土与 `StackSize <= 0` 虚拟项）。
  - **`#2/#3/#4/#10/#12` 质量驱动器全面升级**：消除初次点击前 1s UI 延迟（`Resolve` 即时注册 + `UIEjectorWindow._OnOpen` 后置绑定 + 逻辑帧预热）；UI 新增冷却进度条；新增三级提速科技 `1990/1991/1992`（`16s → 12s → 8s → 4s`）；支持发射至星球内物流站（PLS `2103`，排除采集器与 `2716`）；重新启用货物减速网 `6188`（本体独立槽上限 **20**，每次发射消耗 1 个，配方 `8188` 改为 `钢材(1103)×2 + 石墨烯(1123)×4 + 碳纳米管(1124)×1 → 6188×10`）；`DispenserBridge` 修复按星球/星系/物品/搜索筛选、按星球分组、美化左上角目标 UI，并在原配送运输机位显示减速网填充（`当前/20`）。
  - **`#11` 引力弹弓退出曲速时机**：`SlingshotConsts.cs` / `SlingshotVoyage.cs` 调整 `DefaultArriveThreshold` `8000u → 1800u`、`ArrivalExitSpeedU` `50 → 450 u/s`。
- **电力 / 太阳能 / 主题海洋**：
  - **`#6` `2711` 黎明之光全球电网**：新增 `Features/PowerPlants/PowerGridAndSolarFeature.cs`，`isPowerNode=true`、`powerConnectDistance/powerCoverRadius=420f`，并在 `PowerSystemRenderer.RefreshPowerCover` 中隐藏全球覆盖视觉罩。
  - **`#13` `2212` 卫星配电站范围翻倍**：连接距离与供电半径均翻倍，并兼容旧档已建节点同步。
  - **`#14` 太阳能板重做 + 主题效率调整**：`2205` 太阳能板单块发电量提升至 **36 MW**（`600,000/tick`），配方 `67` 成本 ×10，互连范围 `295m`（相邻两块成环），限制仅在赤道 4 等分点建造（全星最多 4 座，含预览吸附与蓝图校验）；`HurricaneWindFeature.cs` 采用方案 1 改星球 `luminosity`：熔岩星球（`Theme 9`）太阳能 **`200%`**、飓风石林（`Theme 19`）太阳能 **`45%`** 且风能 **`1000%`**（显式覆写星球详情 `valueText` 防止原版 3 位数宽截断）。
  - **`#8` 新增液态海洋**：新增 `Features/Worldgen/OceanThemesFeature.cs`；无生命原版主题 `17 黑石盐滩 → 1007 原油`、`10 冰原冻土 → 6201 卤水`、`12 戈壁 → 6209 石脑油`、`7 灰烬冻土 → 6109 苯`，硫酸海洋（`1116`）仅保留火山灰（`Theme 13`）；`2306` 抽水机支持全部 6 种海洋（仅新宇宙海盆生成生效）。
- **配方停用 / 科技矩阵规范 / 图标补齐**：
  - **`#15/#16` 停用配方彻底清理**：原版停用列表增至 **6 条**（`29/32/35/69/100/112`，原版 `57` 玻璃与 `63` 钢材按用户要求搁置不动），清空 `preTech`、剔除 `ItemProto.recipes`、旧档 `GameHistoryData.Import` 清理与 `UnlockRecipe` 拦截；`1960 炉渣利用`（含 `8101 工业地基`）前移至 S2 红糖。
  - **橙糖补齐与白糖简化**：`TechTreeRebalance.cs` 新增幂等 `NormalizeMatrixRequirements()`——全部紫/绿糖实验室科技（及 `1303` 信息矩阵）按 `蓝→红→黄→橙→紫→绿` 自动补齐 `6011` 橙糖；全部含 `6006` 白糖的实验室科技（含 MOD `1966/1970/1971`）精简为仅需 `6006` 白糖（跳过 `1993` 分子装配枢纽）。
  - **耗糖 50 整数倍对齐**：`GeneratedTechs.cs` 中全部 31 项不合规实验室科技调整 `HashNeeded`（按 `HashNeeded × ItemPoints / 3600`），校验 `TECH_BAD50=0 TECH_BADWHITE=0`。
  - **补齐 21 张缺失图标**：经 DSH 调用 `byted-ark-seedream-skill`（当前可用最高画质模型 **`doubao-seedream-5.0-pro`**；skill 清单暂未发布 5.5）重绘 12 张物品/建筑图标（`item_6011`、`item_6201–6210`、`item_2716`）与 9 张纯白科技图标（`tech_1985–1992`、`tech_1994`），均为 `80×80` `Format32bppArgb` 透明底 PNG；`Resources/icons/` 现共 **149 张**。
- **验证口径**：上述 2026-12-30 改动已完成 Release 编译（**0 Error / 0 Warning**）、Batch 1–3 反射与 IL 校验（`BATCH3_IL_VERIFY=PASS`）、耗糖与白糖校验（`TECH_BAD50=0 TECH_BADWHITE=0`）、21 张新图标尺寸/透明通道校验与目视抽检；**按用户要求未执行本轮实机测试，直接更新文档并同步 GitHub**。

### 2026-12-30 增补 #2：驱动引擎/翘曲器绿糖升级、元素熔炉前文明 3D 重建模与 50 张图标重绘

- **驱动引擎与翘曲器科技升级至 6 色绿糖**：
  - `Core/TechTreeRebalance.cs` 新增幂等方法 `UpgradeDriveEngineAndWarperTechs`，于 `Apply()` 阶段（`NormalizeMatrixRequirements()` 之前）调用。
  - 驱动引擎 `2902–2999` 非白糖等级升级为 6 色绿糖 `{6001,6002,6003,6011,6004,6005}`（保留 `2901` Lv.1 及 `6006` 白糖等级），不改动升级页位置。
  - 翘曲器配方解绑重排：从原版紫糖科技 `1704` 解绑配方 `78`（保留 `101`）、从 `1705` 解绑配方 `79`（保留 `102`），在 `1705 (93,-35)` 后沿 `Y=-35` 顺次新增 `1995 空间翘曲 (105,-35)`（解锁 `78`，6 色各 1,200）与 `1996 高效空间翘曲 (109,-35)`（解锁 `79`，6 色各 1,600）；升级页翘曲相关非白糖科技（`ID>=2000`，`3404–3499` 或 `UnlockFunctions` 含 `17`/`27`）同步升级至 6 色绿糖，位置不动。
- **元素熔炉 `2713`（模型 `708`）前文明风格 3D 重建模**：
  - 新增 `Resources/models/element_furnace.obj`（`917,949 B`，`10,092` 顶点，`3,364` 三角面，3 子网格 `chassis` / `gold_trim` / `core_emissive`，适配 `3×3` 占地且 `±Z` 能量门对齐 `slotPoses`）。
  - 新增 `Features/ElementFurnace/ElementFurnaceModel.cs` 并在 `ElementFurnaceFeature.cs` 中受 `!IsSharedWithSourcePrefab(desc)` 保护接入，复用静态无 Verta 的原版 `PBR Standard` 材质模板（不影响原版 `2315`/模型 `194`）。
- **50 张图标重绘/新增（Seedream 5.5）**：
  - 经 DSH 调用 **`doubao-seedream-5-5-261028`**（Seedream 5.5，未降级，无失败/无自动重试）重绘 48 张旧深棕色 `item_*.png`（含 `item_2713` 与新 3D 模型匹配）并新增 `tech_1995.png`、`tech_1996.png`；其中 `6108`/`6115`/`6173`/`6179`/`6175` 经针对性返工统一流体敞口金属瓶口圆底烧瓶造型。
  - 50/50 通过 `80×80` `Format32bppArgb` 四角 `Alpha=0` 校验；`Resources/icons/` 现共 **151 张 PNG**（`0` 个非 PNG，其余 `101` 张非目标文件哈希未变）。
- **验证口径（实机验证 PASS）**：Release 编译 **0 Error / 0 Warning**（`1,285,632 B`，SHA256 `4A6633EF41F42DD7B8E2BABBA892A5BCED7AF710EF79FB80F5A371520BA5F373`）；在 `test_ai_v1` 存档静默启动 `DSPGAME.exe` 完成实机校验：`[元素熔炉/模型] 已将前文明自定义 3D 模型应用到 2713（verts=10092, submeshes=3, bounds=(2.55, 4.06, 2.78)）`、`[科技配平]` 驱动引擎/翘曲升级绿糖 12 项并解绑 2 条、`1704`/`1705`/`1995`/`1996`/`2901–2906`/`3404–3407` 实机原型校验全部 PASS、`BAD_WHITE=0 BAD_DRIVE=0 BAD_WARP=0`、`物品 89/89、科技 55/55` 独立自定义 PNG 自检 PASS（`缺图 0 个`，`ITEMS_ICON_CHECK=50/50 BAD=0`）、`DSP-MechDawn` 运行期异常/错误 `0`（唯一 `get_exceptions` 条目为原版 `leaderboard not found!`）。另顺带观察到 `8253 超级抽水机` 配方描述仍为键名 `MechDawn_Recipe_8253_Desc`，已在 2026-12-31 增补 #3 修复。

### 2026-12-31 增补 #3：14 项综合修复、物流再平衡、原版音色遗迹顾问语音与实机验收

- **矩阵命名与图标规范（#1 / #2）**：
  - 清除全部矩阵、科技、配方与描述文本中的俗称及颜色括注（`蓝糖`/`黄糖`/`橙糖`/`紫糖`/`绿糖`/`白糖` 及英文等价词），非注释糖类俗称命中数为 `0`。
  - `Resources/icons/item_6011.png` 改为直接基于原版矩阵图标 `c-matrix.png` 进行橙色 HSV 染色（保留原版几何与高光，80×80 RGBA）；删除自定义 `Resources/icons/tech_1989.png`，科技 `1989 化工矩阵` 直接复用原版 `Icons/Tech/1111`。`Resources/icons/` 现共 **150 张 PNG**。
- **遗迹星球首次降落顾问语音引导（#3，原版中文男声克隆）**：
  - 提取原版中文男声顾问 FSB5 Vorbis 音频 `tip-5-zh` 作为参考，使用 F5-TTS (`F5TTS_v1_Base`) 在 RTX 4060 本地克隆生成两条引导语音并经 FFmpeg 去削波响度标准化（44.1 kHz 单声道 16-bit PCM WAV）：
    - `Resources/audio/relic_2713_zh.wav`（`17.66s`，`1,558,044 B`）：首次降落 2713 元素熔炉遗迹星球（第 6 轨）触发 `AdvisorTipProto 1901`；
    - `Resources/audio/relic_6007_zh.wav`（`17.26s`，`1,522,292 B`）：首次降落 6007 分子装配枢纽遗迹星球（第 5 轨）触发 `AdvisorTipProto 1902`。
  - 新增 `Features/Relic/RelicVoiceFeature.cs`（零依赖 WAV 解析器、放行 `UIAdvisorTip.RunAdvisorTip`/`PlayAdvisorTip` 对 `1901/1902` 的跳过、`RelicSaveFlags` + `featureKey` 防重复持久化、`GameData.SetForNewGame`/`Import`/`Destroy` 状态复位）；同步更新 `pack.ps1` 与 `pack-r2.ps1` 打包 `Resources/audio/*.wav`。
- **建筑更名、描述去数值化、堆叠与配方文案（#4 / #5 / #12 / #13）**：
  - `2716` 超级抽水机更名为 **「流体采集站 / Fluid Extractor」**，重写 COSMO 风格中英描述，`DescFields` 改为本地采集站字段并置 `stationCollectSpeed=0`（消除继承轨道采集器的 `8x` 采集速率显示），`FractAccum` 在 `Import`/`SetForNewGame`/`Destroy` 清零；**补齐缺失的 `MechDawn_Recipe_8253_Desc` 中英文描述**。
  - 重写 `2715` 引力弹弓、`2714` 无人机采矿基站、`2710` 黎明引擎、`2711` 黎明之光描述，去除数值化内容并对齐原版 COSMO 风格。
  - 全面排查并去数值化重写全部 `199` 条配方描述，实机校验 `181` 条 MOD 配方中数值/比例描述命中为 `0`、`MechDawn_*` 原始键名泄漏为 `0`。
  - 堆叠上限调整：`2710 黎明引擎` `1 → 10`，`2711 黎明之光` `1 → 5`。
- **质量驱动器 / 引力弹弓 / 配送面板 / 黎明引擎迁移 / 物质重组炉（#6 / #9 / #10 / #11 / #14）**：
  - **#6 质量驱动器 `2706`**：同时支持 **行星物流运输站 (`2103`) 与星际物流运输站 (`2104`)** 作为投送目标（排除采集器、矿机与 `2716`），塔标签区分 `行星物流塔#`/`星际物流塔#`（`PLS#`/`ILS#`）；冷却进度条改用实心 sprite + `anchorMax` 驱动，修复始终满格不动问题；同步更新物品与科技描述。
  - **#9 引力弹弓 `2715`**：在 `EjectorComponent.InternalUpdate` 后置补丁中，仅当已选定目标行星（`TargetPlanetId > 0`）时清除白色闪烁齿轮（`signType == 5`），未选目标保留提示。
  - **#10 配送物流界面减速网 `6188`**：`DispenserBridge` 复用普通物品材质并缓存/还原 `UIButton.transitions`，消除高亮发光。
  - **#11 黎明引擎迁移**：科技 `1965 机械黎明` 迁移至紫糖阶段（`Pre={1942,1977,1305}`、`Items={6001,6002,6003,6011,6004}`、`HashNeeded=288000`、`Pos=(93,-75)`）；配方 `8186` 建材数量保持不变。
  - **#14 物质重组炉速度科技 `1982`**：修正为原版无限科技口径（`Level=1`、`MaxLevel=10000`、`HashNeeded=0`、`LevelCoef1=14400000`），同步 `assemblerPool[assemblerId].speed`/`speedOverride`，增加 `GameHistoryData.Import` 旧档异常状态迁移并在 UI 显示等级/倍率/动态功率（实机 `TESTMD` 实测 `科技=20级 有效速度倍率=3.00× 运行功耗=60 MW`）。
- **物流体系再平衡（#7，对标 OrbitalRing，不含提前翘曲器）**：
  - 新增 `Features/LogisticsRebalance/LogisticsRebalanceFeature.cs`（检测到 `OrbitalRing` 插件时自动跳过）：`2103` 最大运输机 `30` / 仓储 `5000`；`2104` 最大运输机 `30` / 运输船 `10` / 仓储 `15000`；新档与旧档一次性增加初始载量与速度（配送 `+20`、运输机 `+300` / 速度 `+0.5×`、星际运输船 `+1800` / 速度 `+1.0×`）；科技 `3501–3510` 解锁值全部对齐星环并校验数组长度。
- **构建配置**：更新 `nuget.config` 移除失效的相对离线缓存路径，使用本机默认 `%USERPROFILE%\.nuget\packages` 以支持标准 `dotnet build`。
- **实机验证（`TESTMD`，PASS）**：Release 构建 **0 Error / 0 Warning**（`1,291,264 B`，SHA256 `D212AF1D7657047B2D2229014E1C4BE75649FD0560FD70F1BFC872C14B3539FC`）；经 `DSP-runtime-debug` 后台静默启动加载 `TESTMD` 核验：`exceptions tracked=0 total=0`、`[RelicVoice]` 注册 `1901(17.66s)/1902(17.26s)` 音频与样本成功、`[LogisticsRebalance]` 更新 `2103/2104` 及 `3501–3510`（跳过 `0`）、`[DSPCore/Injector]` 图标自检 PASS（`物品 89/89、科技 54/54`）、`SUGAR_SLANG_ITEMS=0 SUGAR_SLANG_TECHS=0`、`MOD_RECIPES_TOTAL=181 NUMERIC_RATIO_HITS=0 RAW_RECIPE_KEYS_COUNT=0`、`Recipe 8253` 中文描述正常、`2716` `isCollectStation=False`、`2710` `stack=10`、`2711` `stack=5`、`1965` 与 `1982` 参数准确、关键 Harmony 补丁全部在位。

### 2026-12-29 实机修复与验收增补

- **运行期配方 ID 重映射防御与 `DataFinalFixes` 故障隔离（修复实机 38/49 MOD 科技被拒隐藏与元素熔炉配方泄漏）**：`Core/Injector.cs` 新增 `recipeRuntimeIds` 与 `ResolveRecipeId(int)`，`RegisterRecipes` 记录 DSPCore 实际运行期 ID 并在重映射时改打 Warning 不抛异常；`RegisterTechs` 通过 `ResolveRecipeId` 解析并去重 `UnlockRecipes`；`FinalizeData` 将 `AssignFinalGridIndexes` 异常降级为 `LogError` 隔离，确保后续 `ApplyRecipeEdits`、`ApplyRecipeFlags`、`DisableRetiredModRecipes`、`AppendRecipeUnlocksToTechs`、`RepairModItemMaincraft` 必执行；`Core/GridLayoutAllocator.cs` 改为本地字典校验通过后再原子提交 `expectedItemGrid`/`expectedRecipeGrid`（避免半途失败导致误报 PASS），并与 `Core/CustomIcons.cs`、`Core/DevConsole.cs`、`Features/ElementFurnace/*`、`Features/MaterialReformer/V050DataPostPass.cs`、`Features/Slingshot/SlingshotFeature.cs` 一并统一通过 `ResolveRecipeId` 查询 MOD 配方。
- **元素熔炉输出缓冲写回与启动自检**：修复 `Features/ElementFurnace/ElementFurnaceBuffers.cs` 中 `ApplyOutputBuffer(ref AssemblerComponent)` 误写局部值副本 `a.recipeType` 未回写 `assembler.recipeType` 的 struct 副本缺陷；`ElementFurnaceFeature.VerifyRecipeInventoryOnce` 在 14 条专属配方中任一条非 `Type=26` 时升级为 `LogError` 输出具体 ID 与实际 `Type`。
- **配方选择器隐藏「机械黎明」页签（不影响物品筛选器）**：`Features/RecipeTabs/DspCoreTabPolicy.cs` 补齐 `DspCoreTabSurfacePatches` 缺失的类级 `[HarmonyPatch]`（此前 `harmony.PatchAll` 跳过整类），并补充 `UIRecipePicker._OnOpen`（`RecipePickerOpened`）与 `UIRecipePicker.OnTypeButtonClick`（`RecipePickerClicked`）两个 `[HarmonyPostfix][HarmonyAfter(DspCoreHarmonyId)]` 守卫，仅在配方选择器显示 `[熔炼]` / `[化工]` 而隐藏 `mechdawn.item-picker.items`（「机械黎明」）；物品选择器 `UIItemPicker` 侧保持显示「机械黎明」页签不变。
- **验证口径**：前两项（9 个 `.cs` 文件）已在 `TESTMD` 存档完成**双场景实机验证 PASS**（干净 `StableProtoIds.tsv` + 保留 39 条脏 `11xxx` 行回归场景）：配方 `180/180`、科技 `49/49`、`Rejected prerequisite=0`、机械黎明 `[Error]=0`、`DataFinalFixes` 异常 `0`、原版改造 `19/19`、`NonProductive=10/10`、元素熔炉 14 条专属配方全为 `Type=26` 且 `GridIndex>=1101`、GridIndex 与 PostLoad 校验 PASS、科技树可见 `48/48` 非隐藏 MOD 节点（`1976` 按设计 `Hidden=true`），蓝炉 `2302` / 红炉 `2315` / 黑炉 `2319` 配方选择器「熔炼」页仅显示 16 条常规熔炼配方，元素熔炉 `2713` 显示 16 条常规 + 14 条专属配方。第三项（`DspCoreTabPolicy.cs`）已通过 Release 构建（0 Error / 0 Warning）与 Harmony 反射自检（类级 `[HarmonyPatch]` 与全部 8 个补丁方法均在 `Assembly-CSharp.dll` 中解析通过），待下次进游戏顺带目视复核。

### 关键数据口径

| 口径 | 数量 |
|---|---:|
| MOD 物品 | **89 = 81 材料 + 8 建筑**（含 `2716 流体采集站`） |
| `NewRecipes` | **181 = 177 活跃 + 4 退役** |
| 活跃配方 | **334 = 156 原版 + 177 MOD + 1 枢纽（配方 ID 163，即「163 枢纽」）** |
| 停用/退役配方 | **10 = 6 原版（29/32/35/69/100/112）+ 4 MOD（8002/8035/8037/8042）** |
| 科技 | **165 = 109 原版 + 55 MOD + 1993** |
| 6 道垂直隔断 | **X = 29 / 49 / 69 / 81 / 101 / 121** |
| 过滤器建筑条目 | **72 = 63 原版 + 8 MOD + 6007** |
| 材料 | **81 种** |
| 全量物品 | **153 = 63 原版建筑 + 8 MOD 建筑 + 6007 + 81 材料** |
| 自定义图标 | **150 张**（`80×80` 透明底 PNG，`item_6011.png` 为原版矩阵直染，移除 `tech_1989.png` 改用原版 `Icons/Tech/1111`） |
| 遗迹引导语音 | **2 条**（`Resources/audio/relic_2713_zh.wav`、`relic_6007_zh.wav`，原版中文男声克隆 WAV） |

> 说明：`334 活跃配方` 中的「163 枢纽」是**配方 ID 163 这 1 条**（DSP-MolecularHub），不是 163 条；等价算式为 `156 + 177 + 1 = 334`。同理，`165 科技 = 109 原版 + 55 MOD + 1993` 中的 `1993` 是**科技 ID**（DSP-MolecularHub 的 1 项），不是 1993 条科技；等价算式为 `109 + 55 + 1 = 165`。

### 2026-12-31 增补 #4：9 项实机缺陷修复、物质重组炉 3D/UI 重做、交互距离翻倍与速度科技迁移升级页

- **`#1` 元素熔炉 `2713` 放置崩溃修复**：`Features/ElementFurnace/ElementFurnaceModel.cs` 将 `desc.lodDistances` 从长度 1 补齐为长度 4（`{ 300f, 300f, 300f, 300f }`），消除 `ObjectRenderer.Render (IL_00AF)` 的 `IndexOutOfRangeException`。
- **`#2` 默认与各类建筑交互距离翻倍（×2）**：新增 `Features/InteractionReach/InteractionReachFeature.cs`，Postfix `PlayerAction_Inspect.GetObjectSelectDistance` 乘 `2f`（配置项 `Features/EnableDoubleInteractRange`，默认 `true`）。
- **`#3` 黎明之光 `2711` 说明高亮**：`Data/GeneratedText.cs` 在 `MechDawn_Item_2711_Desc` 末尾追加 `<color=#FD965E>此建筑提供全球范围电网覆盖。</color>`（中英双语）。
- **`#4` 物质重组炉 `2705` UI 重设计与实时速率修复**：新增 `Features/MaterialReformer/MaterialReformerPanel.cs`（DSPCore 0.3.0 `UiWindow`），隐藏原版 `UIAssemblerWindow`；三列输入/速率/输出卡片、动态 `60 * mult / min` 速率、动画箭头与周期条、黎明核心槽与 8 点批次进度、增产与功率遥测、可展开分页映射抽屉；修复原生标题 5× Bloom 过曝（改用 `FeUiText.Apply`）、文本 `Truncate` 裁剪与字体缺失 `⚡` 字符。
- **`#5` 物质重组炉 `2705` 自定义 3D 建模**：新增 `Resources/models/material_reformer.obj`（6,072 三角面 / 18,216 顶点 / 5 子网格）与 `Features/MaterialReformer/MaterialReformerModel.cs`（`lodDistances` 长度 4、与原版 `2303` 共享预制体保护）；`pack.ps1`/`pack-r2.ps1` 同步打包 `Resources/models/*.obj`（保留 UTF-8 BOM）。
- **`#6` 质量驱动器 `2706` 可选择行星内物流站 `2103`**：修复原版 `2103` 的 `station.planetId` 恒为 `0` 导致筛选漏掉的问题（`MassDriverCore.cs` / `MassDriverWindow.cs` / `MassDriverFlight.cs` / `MassDriverQuery.cs`）。
- **`#7` 引力弹弓 `2715` 待机齿轮闪烁修复**：在 `GameLogic.LogicFrame` Postfix 与 `EntitySignRenderer.Draw` Prefix 中统一清除已选目标星球的 `signType`（`SlingshotBuildingCore.cs` / `SlingshotEjectorGuard.cs` / `SlingshotPatches.cs`）。
- **`#8` 物质重组速度科技迁至升级页 `3994` + 效果描述 + 旧档兼容**：迁移至升级页 `3993(9,-55)` 右侧 `3994(13,-55)`（隐式前置 `{1963, 1508}`，保留 `1982` 为隐藏/废弃 DSPCore 兼容桩避免侧车校验拦旧档），图标重命名为 `tech_3994.png`；`PatchSpeedTechUnlockText` Postfix `TechProto.UnlockFunctionText` 输出 `+10% 物质重组炉转化速度`；`PatchHistoryImportTechMigration` 自动将旧档 `1982` 无损迁入 `3994`。
- **`#9` 极寒冻土遗迹 `6007` 模型修复**：`Features/Relic/RuinRegistry.cs` 将 `6007` `ModelIndex` 从硬编码雕像 `666` 改为 `0`（运行期取 `proto.ModelIndex = 1451`），并在 `RelicFeature.cs` 增加 `TryRepairWrongRelicModel` 旧档自愈。

### 2026-12-31 增补 #5：物质重组炉喷涂物品卡死修复、增产计算修正与输入/输出取回按钮

- **喷涂物品卡死根因修复（与 `DSPQualitySystem` 无关）**：HarmonyX 2.5.5 会依次执行同一目标上的全部 Prefix 而不短路；`MassDriverPatches.InsertIntoEntityPrefix`/`InsertIntoTypedPrefix` 原先在未判断 `2706` 之前无条件写了 `remainInc = itemInc;`，覆盖了前面 `MaterialReformerPatches` 返回 `false` 时已置零的 `remainInc = 0`，导致集装分拣器误判为未送完（`stackCount` 不减、仅扣 `itemCount`），最终 `itemCount / stackCount == 0` 永久死锁。已改为 `bool __runOriginal` 早退 + `ref byte remainInc` 仅在确实接管 `2706` 时写入。
- **同步修复 `MassDriverPatches.PickFrom*Prefix`**：同样改为 `bool __runOriginal` 早退，仅在接管 `2706` 时写 `stack`/`inc`，避免覆盖 `DSPQualitySystem` 等其他前置补丁的结果。
- **修正 `MaterialReformerState.AddSprayed` 增产点数重复相乘**：DSP 的 `itemInc` 已是整堆总增产点数，移除误乘 `itemCount` 的逻辑并按 `itemCount * ProliferatorMaxLevel` 封顶；MK.III 喷涂满堆现在精确显示 `+100.0%`（`6.00×`、`360.0 / min`、`120 MW`）而非虚高至 `10.50×`。
- **旧档卡死分拣器自愈**：读档与每 64 tick 自动修复指向 `2705` 且 `stackCount > itemCount` 的分拣器（`stackCount = itemCount`，`itemInc` 按每件最高 4 封顶）。
- **新增「取回输入」「取回输出」UI 按钮**：`MaterialReformerPanel` 的输入/输出缓冲卡片新增 `取回输入` / `取回输出` 按钮（空槽自动置灰禁用），保留输入侧增产点数并安全退回玩家背包（`throwTrash: false`，背包满时保留剩余并弹窗提示）。

### 产物

- 最终 DLL 元数据（0.17.0 / 2026-12-31 增补 #5 构建）：

```text
DSP-MechDawn.dll | 字节大小=1,321,472 | FileVersion=0.17.0.0 | SHA256=C1F3C5DF8FBF3A893275718C58061E755A275BE857A20544BDD14DF332895523
```

- 发布包哈希以最终打包结果为准。

## 0.16.0（2026-12-28）〔统一开发方案 v3.0〕

### 依赖与版本

- 版本号提升到 **0.16.0**：`Core/MechDawnConst.cs` `Version`、`DSP-MechDawn.csproj` 的 Version/AssemblyVersion/FileVersion/InformationalVersion（0.16.0.0）、`manifest.json` `version_number`。
- 依赖不变：BepInEx **5.4.17**（`xiaoye97-BepInEx-5.4.17`）+ **DSPCore 0.3.0**（`DSPModding-DSPCore-0.3.0`，唯一硬依赖），不引入 CommonAPI / LDBTool / DSP-RecipeSlots。
- 数据与逻辑按《机械黎明-统一开发方案 v3.0（2026-12-28 决定修订）》实施；不新增模型 ID，不改变存档结构。

### 新增内容

- **11 个物品**：`6011 化工矩阵`（橙糖；克隆 6003、`EItemType.Matrix`，`mod.RegisterMatrix` 登记为自定义矩阵，槽位 6、矩阵总数 7，以启动日志 `[DSPCore/矩阵]` 为准；图标暂用 `Icons/ItemRecipe/t-matrix`）与 `6201–6210` 化工材料（卤水、氯气、氯化氢、烧碱、乙烯、环氧乙烷、过氧化氢、三氯氢硅、石脑油、对二甲苯；除 6204 烧碱外均为流体）。
- **5 项科技**：`1985 氯碱工业`、`1986 现代炼化与烯烃`、`1987 精细氧化化工`、`1988 绿色氧化与碳循环`、`1989 化工矩阵`（黄糖 1985/1986/1989、橙糖 1987、紫糖 1988；`1923` 的 `Pre` 追加 1985，`1924/1961` 的 `Pre` 追加 1989）。
- **33 条配方** `8220–8252`：氯碱（8232–8236）、现代炼化/烯烃（8222/8223/8225/8227–8230/8247/8248）、精细氧化（8231/8239/8240/8249/8250）、绿色氧化与碳循环（8226/8241–8243/8245/8246）、硅氢氯化 8244、再生金属回收 8251、化工矩阵 8252（仅 8252 可手搓）。
- **7 条原版配方改造**（`Edits`：25/27/55/75/81/83/102）：25 有机晶体加原油；27 黄糖改为 `1112×1 + 1117×1 → 6003`（无硅无钛）；55 紫糖绑定 `6166`；75 白糖 7 输入加入 `6011`；81/83 分别绑定 `6171`/`6197`；102 绿糖绑定 `6168`。
- **图标**：新增 11 物品与 5 科技暂用原版复用图标占位（`Resources/icons` 仍 128 张），后续单独绘制 80×80 PNG。

### 配方与科技

- **§2.4 全表配平**：既有 MOD 配方统一收敛到整拍（1/2/3/4/6/8/10 s），并调整原料/产出/科技归属；要点包括 8004/8005、8014/8015/8016/8020 直连配比，8024 改良西门子法，8038 迁入精炼厂，8045/8033/8029 钙守恒，8054/8055/8056 钛链 4 s，8118 加环氧乙烷，8120 移至 1967，8130/8186 建材重配，8216 耗时 `21474 → 3600` tick（60 s，修复 600 s 异常耗时），8175–8177 的钛铁矿（1004）数量统一由 2 改为 1。
- **定稿配方**：引力弹弓 `8219` = `1103×50 + 1101×80 + 1202×40 + 1203×20 + 1110×40`（删除 `2311`）；质量驱动器 `8187` = `1103×100 + 1101×100 + 1301×60 + 1205×20 + 1110×60`（删除量子芯片/混合板与重复的钢材 60）。
- **科技层级**：`1984 引力弹弓` 改红糖（`Items={6001,6002}`、`ItemPoints={20,20}`、`Pre={2102}`、`Unlock={8219}`、`HashNeeded=48000`）；`1930 区熔提纯` 下移橙糖（`Items={6001,6002,6003,6011}`、`HashNeeded=108000`）；`1942 高熵合金` 下移紫糖（`Items={6001,6002,6003,6004,6011}`、`HashNeeded=180000`）；`1920 湿法冶金` 留在黄糖（`Pre={1913}`，不追加 1989）；`1923` 的 `Pre={1920,1985}`。
- **防永动机**：`8029/8032/8033/8244/8024/8234/8218/8217/8226/8251` 共 10 条写 `NonProductive=true`，禁止增产剂额外产出。
- **既有科技 `Unlock/Pre` 纠偏**：按方案 §2.6 同步 1905/1906/1907/1911/1912/1922/1923/1941/1950/1967/1974 等（`8114/8123` 保留原 `1970/1967`，不强制改挂；原版 28/52/101 保底路线保留）。

### 玩法机制

- **引力弹弓**：解除 `SlingshotBuildingCore`/`SlingshotWindow` 的同星系目标限制，目标下拉同时列出同星系与跨星系行星并按距离排序；能耗采用 `DefaultPowerGW = 0.8` 距离报价（最近外星系 2 ly ≈ 8 GW / 24 GJ，星系内按距离自然分层），蓄能 3 s、巡航速度 4 AU/s、巡航注资保留。
- **母星系删矿表**：101/106 删钛，104 删硅+钛+煤，105 删硅+钛，并对出生恒星系兜底删钛；珍奇矿仍仅地中海；只在新宇宙生成期生效，旧档不追溯删矿。
- **2713 元素熔炉**：工作功耗 **5.4 MW**（90000 J/tick，方案 4.8–6.0 MW 区间内取中值）、待机 **240 kW**；每实体校准（含旧档已建实体）。元素熔炉专属配方数据表仍写 Type=20、运行时映射 26 不变。
- **2705 物质重组炉**：基础 20 MW，运行功耗随 1982 速度科技/增产倍率**线性缩放**（`ScaleWorkEnergyPerTick`，四舍五入、下限基础 20 MW；待机 240 kW 不缩放）。
- **数据口径**：物品 92（材料 81 + 建筑 11）；`NewRecipes` 180（含 Retired 4、`Placement=None` 5 条，其中 8191 为研究排除，启用入页 175）；`Edits` 19；科技 49；`Type=3` 精炼配方 9 条（8038/8218/8222/8225/8227/8231/8232/8247/8248）。
- **新 ID 段**：物品 6011、6201–6210；配方 8220–8252；科技 1985–1989。

### 文案与本地化

- 按方案 §3/§4.4 补齐并重写本轮新增与改动的中英文案：11 物品、33 配方、5 科技、7 条原版改造与既有改配方的名称/描述/完成提示；`8096` 旧名「可燃冰」改「陨铁」；`8056` 名称维持「四氯化钛还原」；150/151 为护卫舰/驱逐舰。文本整合已落盘并通过离线校验（`TextDef=732`、`RecipeTextDef=199`；文案类 3309/3309 PASS）。
- **UI 双语化与英文补全**：`RecipeCategoryLayout`、`MaterialReformerUI`、`MassDriverWindow`、`DispenserBridge`、`PoleBuildGuardPatch` 等界面/提示改为 `UiText.T(中文, English)` 成对双语，统一英式→美式拼写并清理英文界残留中文（实机中文环境已核验；英文界面切换未实机，静态 validator 已验证 En 无 CJK 且全 key 覆盖）。
- 原版改造配方（`Edits` 19 条）的名称/描述回归：实机中文抽检 27/55/75/102/8056/8120/8201/8219/8252 等 PASS；19 条全量字段与英文键由离线校验覆盖（`Edits=19`），未做 19 条逐条实机回归。

### 兼容与验证

- **兼容**：物品/配方/科技运行期 ID 与 0.15.0 兼容（仅新增段与数值调整），存档结构未变；删矿只对新宇宙生效；旧档已建 2713/2705 实体由每实体功耗校准覆盖；旧档不因新物品表产生未知物品。
- **离线校验**（`_tooling/mechdawn-v3-validate.ps1`，最终源码复跑，日志 `docs\evidence-0.16.0\validate-final.log`，原工作区版本见 `_analysis\mechdawn-v3-pack\validate-final2.log`）：解析 6/6、物品 310/310、配方 1814/1814、科技 768/768（警告 1）、防永动机 5/5、文案 3309/3309（警告 1）全部 **PASS**，**0 失败 / 2 警告，exit 0**；解析统计 `ItemDef=92 (Materials=81, Buildings=11) | NewRecipes=180 (Retired=4) | Edits=19 | TechDef=49 | TextDef=732 | RecipeTextDef=199`。2 条警告为 `tech:1982` 仅含 6006（白糖无限速度科技，不追加 6011，属设计预期）与 `MechDawn_Recipe_8056_Desc` 含「海绵钛」（6154 是合法原料名，禁词「海绵钛熔铸」已清零）。
- **构建（最终，发布态）**：Release，**0 警告 / 0 错误**；DLL = **1,209,856 B**，SHA256 `08AE94ED679517327DC80A264C6E947059D5337604B818C7C8A87C2A9D82B764`，FileVersion **0.16.0.0**，2026-12-28 09:41:38（`_tooling\mechdawn-build.ps1 -Tag lead-nodebug`；`pack.ps1` 打包时再构建一次，同 DLL 哈希、0 警告 0 错误）。此前中间构建（含首轮实机部署的 `4B5D0DC2…` 与聚焦复验所用的上一最终构建 `10B4EF72…`）均已被取代。
- **部署**：发布态 DLL 已部署到游戏目录且哈希一致（1,209,856 B / `08AE94ED…`，manifest 0.16.0，Resources 128/128；本代理复核，见 `docs\evidence-0.16.0\nodebug-startup-evidence.txt`）。上一构建的部署校验 `_analysis\mechdawn-v3-live\retest\deploy-verify.txt` 对应 `10B4EF72…`（中间构建）。本机构建前须设 `$env:NUGET_PACKAGES="$env:USERPROFILE\.nuget\packages"`（`nuget.config` 的 globalPackagesFolder 指向不存在路径）。
- **打包（按发布态重新生成）**：
  - 扁平包 `dist\DSP_MechDawn-0.16.0.zip`：131 条目（DLL + manifest + icon.png + 128 图标）；包内 DLL 哈希 = 最终哈希，manifest version=0.16.0，无旧版本残留、无反斜杠条目；大小/SHA256 见 0.16.0 基线文档 §1/§6.4（不写入包内文件，避免哈希自引用）。
  - R2 包 `dist\DSP_MechDawn-0.16.0-r2modman.zip` + `.sha256`：134 条目（manifest/icon/README/CHANGELOG + `BepInEx/plugins/DSP-MechDawn/` 下 DLL、128 图标、内置编辑器）；包内 DLL 哈希 = 最终哈希，README/CHANGELOG 与仓库一致；包大小/SHA256 记录在 0.16.0 基线文档 §1/§6.4（不写入包内 CHANGELOG，避免 SHA256 自引用）。
- **实机验收（两轮，2026-12-28）**：
  - 第一轮（02:37–02:53，部署当时构建 `4B5D0DC2…`；报告 `docs\evidence-0.16.0\live-round1-report.md`，原 `_analysis\mechdawn-v3-live\report.md`）：启动主菜单 + `newgame 20261228` 成功；`Mechanical Dawn 0.16.0` + `DSPCore 0.3.0` 加载；6011 矩阵槽 6 / 总数 7；材料 81/81、建筑 11/11、配方 180/180、科技 49/49、原版配方编辑 19/19；NonProductive 10/10（导出全表 15 条 = 5 原版 + 10 目标）；图标自检物品 81/81、科技 44/44（缺图 16 沿用原版）；落格 物品 92/92、启用配方 175/175（分类 Items 35 / Buildings 15 / Smelt 71 / Chemical 54）、越界/页签错配/MOD 重复均 0；新档删矿 101/104/105/106、103 仅 6 类珍奇 14 组/112 细胞无 1004、外星系 203 保留 1004、工厂禁产残留 0、`[禁产自检] PASS`；2713 `workKw=5400 / idleKw=240`，2705 `workKw=20000 / idleKw=2000`；中文 `tr` 与无 Missing localization；运行 tick 17139+ 未崩溃，MD `[Error]` 0。
  - 聚焦复验（08:50–09:22，上一最终构建 `10B4EF72…`，现为中间构建；报告 `docs\evidence-0.16.0\live-retest-report.md`，原 `_analysis\mechdawn-v3-live\retest\retest-report.md`）：旧档 TESTMD（`banTable=0`）不追溯 PASS（跳过 §1.2 删矿表与钛兜底，仅沿用稀有矿过滤；101/104/105/106 保留 1004/1003/1006；`veins` 显示「§1.2 删矿表未启用（旧档不追溯）」）；新档 seed 20261228 删矿表与 103 自检 PASS；弹弓 `SlingshotPowerGW=0.8`、同星系 Sartan 目标与 105 报价 **2.35 AU → 469.19 MJ / 156.4 MW（4 AU/s 计价、固定蓄能 3 s）**（首轮 117.98 MJ/39.3 MW 为旧口径，已修正）；该构建启动日志同样确认矩阵/注册计数/落格/NonProductive/图标自检 PASS；MD `[Error]` 0。
  - **未验证与外部阻塞**：真实新档保存+重载未完成——`save test_mech_v3` 返回 False，日志已写标记 `fixedLayout=1 rareFilter=1 banTable=1` 后外部 DSPCore 0.3.0 sidecar 保存抛 `BirthResourcePointFields AmbiguousMatchException`（环境既有问题，含自动存档，非本 MOD 引入）；`test_mech_v3.dsv` 未生成。以 TESTMD 复制件改 MDWG flags `0x03→0x07` 并重算 FNV 的合成副本 `test_synth_ban1`（已删除）仅补证读档 `banTable=1` 分支 PASS，不等同真实新档保存/重载端到端。未实机：弹弓实际蓄能/发射/扣电/到达、2705 高等级线性功耗实测与 2713/2705 接电网带载耗电、英文界面切换（静态 validator 已验 En 无 CJK 且 key 全覆盖）、UI 逐像素截图、6011 研究站实际上传与白糖 75 实际带料运转、8 GW / 45 台满电池门槛实测。

### 发布态：调试输出默认关闭（2026-12-28 收尾）

- **默认值**：Dev 命令通道发布默认关闭（`EnableDevConsole=false`）、后台保活关闭（`RunInBackground=false`）；`Worldgen.Verbose`、`ElementFurnaceVerboseLog`、`ElementFurnacePlanetWideDiagnostics`、`MaterialReformerVerboseLog` 默认 `false`（`Relic.Verbose`、`LogisticsPanelVerbose`、`Editor.Verbose` 同为 `false`）。
- **`_dev` 不再生成**：关闭时 `DevConsole` 不创建/写入 `_dev`；`gridindex-runtime-report` 等落格报告仅在 `EnableDevConsole=true` 时写；关闭 `RunInBackground` 后不强制游戏失焦后继续推进。
- **本机 cfg 最终值**（`org.xcm.dsp.mechdawn.cfg`）：`EnableDevConsole=false`、`RunInBackground=false`、`AutoLoadSave=`（空）、`AutoTestScript=`（空）、`DevDir=`（空）、`Worldgen.Verbose=false`、`ElementFurnaceVerboseLog=false`、`ElementFurnacePlanetWideDiagnostics=false`、`MaterialReformerVerboseLog=false`、`Relic.Verbose=false`、`LogisticsPanelVerbose=false`、`Editor.Verbose=false`、`SlingshotPowerGW=0.8`。
- **开发自测**：需要 Dev 命令/落格报告/后台保活时，手动把 `EnableDevConsole=true`、`RunInBackground=true`、对应 `Verbose=true` 后重启游戏；测试结束改回发布默认值。
- **无调试输出启动自检（PASS）**：2026-12-28 09:43，主菜单启动（pid 26720，最终 DLL 1,209,856 B / `08AE94ED…`，部署哈希一致）；日志含 `Loading [Mechanical Dawn 0.16.0]`、`Loading [DSPCore 0.3.0]`、`[DSPCore/矩阵] 6011 化工矩阵已登记：矩阵槽 6，矩阵总数 7`、本地化 732/732、RegisterTab 槽 4/5/6/7/8；无 Mechanical Dawn `[Error]`、无 Mechanical Dawn `[Dev]` 命令通道/后台运行日志；插件目录未生成 `_dev`、未生成落格报告。证据：日志 `DSP-runtime-debug\logs\LogOutput-20261228_094352-final-pid26720.log` / `...094336-ready-pid26720.log`，归档摘要 `docs\evidence-0.16.0\nodebug-startup-evidence.txt`。该自检仅主菜单启动，注册/落格计数以两轮实机复验为准（见上）。

### 已知限制

- **图标占位**：新增 11 物品与 5 科技沿用原版复用图标，`Resources\icons` 仍 128 张，后续替换为 80×80 专属 PNG。
- **6188 货物减速网无消耗**：造出后无用途，玩法链路未闭环，另立设计单决定消耗/改用途/隐藏。
- **2705 线性功耗**：随 `1982` 无限科技（+10%/级）与增产提速线性上升；基础 20 MW / 待机 2 MW 已实机确认，高等级线性缩放仅静态/公式验证。
- **旧档不追溯与 `banTable` 位**：删矿表位为 0.16 新增；旧存档标记 `banTable=0`（如 TESTMD）跳过 §1.2 删矿表与母星系钛兜底，仅沿用稀有矿过滤，母星系矿脉与新建档不同；仅新宇宙按表删矿。
- **旧 cfg 覆盖新默认**：`org.xcm.dsp.mechdawn.cfg` 若已有 `SlingshotPowerGW=1`，会覆盖代码默认 `0.8`；需把 cfg 改为 `0.8` 或删除该键。本机 cfg 发布态最终已设为 `0.8`（见「发布态：调试输出默认关闭」）。
- **打包差异**：重新打包后扁平包仍未含内置编辑器（`pack.ps1` 搜索路径未命中），R2 包已含 `editor/DspRecipeEditor.exe`；编辑器用户说明源文件在本机路径不存在，两包均未含。

---

## 0.15.0（2026-12-28）〔DSPCore 0.3.0 迁移〕

### 依赖与版本

- 底层框架由 DSPCore 0.2.0 升级到 **0.3.0**（`lib\DSPCore.dll` / `DSPCore.xml`；SHA256 `47654DC8470826BDB4648B1E735C8A4829368491DBDE6490558E075AED3D7C2F`）；`manifest.json` 依赖改为 `DSPModding-DSPCore-0.3.0`，版本 0.15.0（保留 BepInEx 5.4.17 运行时）。本 MOD 不再硬依赖 CommonAPI / LDBTool / DSP_RecipeSlots。
- 本地化/资源/数据阶段改用 0.3.0 公开接口：`mod.Localization.SetText`、`Mod.Resources.MountIconDirectory`、`mod.Data/DataFinalFixes/DataPostLoad` 的 options 回调；移除 `DSPCore.Icons.Atlas*` 等不可公开访问的自检统计。`Plugin.Awake` 声明 `SetDefaultLanguage("zh-CN")`；页签文案原 8 语言声明收敛为 zh-CN/en-US（避免 0.3.0 对仅双语词条逐条报 `localization.language.incomplete`，其它语言由框架回退）。

### 页签与配方/物品格位

- 所有 `mod.AddTab` 改为 `mod.RegisterTab(本地 Id, titleKey, iconPath)`；本地 Id 不含冒号，现为 `mechdawn.recipe.smelt` / `mechdawn.recipe.chemical` / `mechdawn.recipe.items` / `mechdawn.recipe.buildings` / `mechdawn.item-picker.items`。显示顺序 = 首次注册顺序：**熔炼 → 化工 → 配方·机械物品 → 配方·机械建筑 → 物品筛选器**。
- 图标：熔炼/化工用原版 `Icons/ItemRecipe/smelter`、`Icons/ItemRecipe/chemical-plant`；其余用已挂载虚拟路径 `mechdawn/item_2710`、`mechdawn/item_2705`、`mechdawn/item_6100`。旧 `DSPCore.Icons.FromFile/FromResources` 不再使用。
- 格位改用 `tab.GridIndex(row,index)`；DataFinalFixes 仍由 `GridLayoutAllocator` 用 `SetGridIndex(tab,row,index)` 一次落格，数据表保留 **8×14 稀疏** preferred 行列（不扩到 0.3.0 允许的 9×99）。**不再写死 1xxx 物品 / 2xxx 建筑 / 3xxx 熔炼 / 4xxx 化工页号**；运行期实际页号由 DSPCore 动态分配（本次运行日志：熔炼=4、化工=5、配方·机械物品=6、配方·机械建筑=7、物品筛选器=8；随安装集合变化，不是常量）。
- 合成器/物品页签：移除 MOD 旧 `RefreshRecipeIcons` 全量接管前缀与 `SetSelectedRecipe` 前缀，交回 DSPCore 0.3.0 原生按 GridIndex 动态行列填充/跳页；保留 `dspcore-tab-<localId>` 按钮绑定、高亮修正与 `DspCoreTabPolicy` 显隐过滤。物品选择器旧 Fill 先运行，0.3.0 原生 RefreshIcons 后置覆盖。

### 构建器与数据注册

- `CreateItem` 迁移到 0.3.0 公开签名：`ProtoStableId`（稳定键 `item.<id>`、`preferredId=def.Id`）+ `EItemType` + 堆叠 + 图标 + `iconTag`（`md<id>`，1–6 位字母数字）+ `gridIndex=0`；克隆时校验实际 ID 与 `def.Id` 一致。
- `CloneItem` / `CloneBuilding` 改用 `ProtoStableId`、移除 `.Build()`、补 `IconTag`，模板继承的 `GridIndex` 清 0；2715 继续共享原版模型 72。
- `CreateRecipe` 改用 `(ProtoStableId, RecipeType, seconds, ItemAmount[] inputs, ItemAmount[] outputs)`；`CreateTech` 改用 `(ProtoStableId, ResearchCost.Hash(HashNeeded, ItemAmount[]))`。

### 配方 8216 耗时调整（DSPCore 0.3.0 上限）

- DSPCore 0.3.0 的 `RecipeProtoBuilder.MaxTimeSpend = int.MaxValue / 100000 = 21474` tick；超过会在发布校验被**硬拒绝，并连带拒绝依赖它的科技**。
- 无人机采矿基站配方 **8216** 的 `Time` 由 36000 tick（600 s）改为 **21474 tick（约 357.9 s）**；科技 1983 恢复可发布。设计文档中的旧 600 s 记录属历史，以本条为准。

### 元素熔炉：数据仍写 20，运行时使用 26

- DSPCore 0.3.0 把数值 **20** 保留为自定义配方类型的投影标记，并禁止以 20 注册 matcher；公开 API 也无法把已存在的原版配方追加进自定义 `RecipeType` 的 `RecipeIds`。因此数据表的 `Type=20` **保留为「元素熔炉专属」语义标记（数据文件不改）**，运行时统一映射到旧式独立枚举槽 **26**（`ElementFurnaceConsts.DataMarkerRecipeType=20`、`CustomRecipeType=26`、`MechDawnConst.ElementFurnaceRecipeType=26`）。
- 6 条新专属配方（8163/8164/8174–8177）在 Data 阶段以原生 `Smelt(1)` 登记，避免被 0.3.0 发布检查拒绝，DataFinalFixes 再切到 26；8 条原版编辑配方（1/2/3/4/17/34/59/65）同样落 26；`8214`/`8215` 仍为 `Type=1`。
- `ElementFurnaceFeature` 注册公开 matcher：机器类型 26 接受 26，并按 `ElementFurnaceShowSmeltRecipes`（默认开）决定是否接受普通 `Smelt(1)`；`Injector` 在 Data 阶段提前写 2713 `assemblerRecipeType=26 / isAssembler=true`、2705 `21 / isAssembler=true`，供 0.3.0 `RecipeTypeRuntime.Apply` 重建机器类型表。`SmeltRecipeClassifier`/`RecipeCategoryLayout` 识别 26；物质重组炉保持 21。
- 兼容性：配方 ID、数据文件与存档结构不变；2713 的 14 条专属配方清单不变；旧存档无需迁移（旧 `.dspcore` 档实机加载受其它未迁移 MOD 原型快照限制，见基线 §6）。

### 界面（质量驱动器）

- `MassDriverPanel` 重写为 0.3.0 公开 UI：`Ui.FlatButton`、链式 `GridDsl`（`.At/.Span/.Name`）、`GridDsl.ComboBoxNode(fontSize).OnBuilt(...)`、`UiComboBox.WithItems/WithIndex/OnSelChanged`；窗口改用 `Plugin.Mod.CreateWindow<MassDriverPanel>(name, title)`。
- 0.3.0 收回 `UiTextTone/UiTextStyle/UiPageLayout/UiRoundedSpriteFactory/UiWindowManager`，改用 MOD 自带 `FeTextTone/FeUiText/FeRoundedSprite/FeRect`；`MassDriverUiModel` 色调字段由 `UiTextTone` 改为 `FeTextTone`。
- 装填货物选择器由 `DSPCore.Pickers.OpenItem` 改为 `Plugin.Mod.PickItem().Position(...).Filter(...).OnSelected(...).Open()`。

### 存档 / 旧版保存兼容

- 配方、物品、科技运行期 ID 不变（`ProtoStableId` 以 `def.Id` 为 preferredId，启动校验实际 ID）；存档不写入页签编号或 `GridIndex`。
- `GridIndex` 仍由运行期 `TabSlot` 生成，不固化进存档或静态表；页签本地 Id 变更只影响页签身份，不影响原型 ID。
- 本轮未改玩法数据（仅 8216 Time）；编辑器载体现只回放数值/科技位置，不再用旧 GridIndex 覆盖布局；旧 `editor-config.json` 中的页签/页号配置不再对应 0.3.0 动态页签（编辑器交互兼容性待确认）。

### 构建与验证状态

- 构建：Release，**0 警告 / 0 错误**；DLL **1,018,880 B**，SHA256 `B52F50E7CCD1360A56562C1CF3ACBC52B1B5F7B97EB6D7EE7ED80B210801D8A7`（FileVersion 0.15.0.0；`bin\Release`，2026-12-28 00:34:50）；游戏目录部署 DLL 哈希相同。
- 运行期验证（最终构建，2026-12-28 00:37 日志 + DevConsole + 截图）：加载 DSPCore 0.3.0 + Mechanical Dawn 0.15.0，`TESTMD` 读档成功；五页签 TabSlot=4/5/6/7/8；落格校验 PASS（物品 81/81、启用配方 142/142；Items 32 / Buildings 15 / Smelt 72 / Chemical 23；越界/页签错配/涉及本 MOD 重复均 0）；`proto.gridIndex.duplicate` / `tabMissing` 0 条；本地化配对告警 0 条；2713 类型 26、Type=26 专属配方 14 条；合成器 4 页签、`uitab 3` 切页、`jumptest 8163` 跳转选中 PASS；2713 `pickeropen 26` 选择器返回 14 条候选；物品筛选器「机械黎明」页签可见；质量驱动器 0.3.0 面板创建/打开成功（built=True active=True 580x414）。证据：`DSP-runtime-debug\logs\LogOutput-20261228_003702-ready-pid27348.log` 与 `DSPMechanicalDawn\_analysis\round-150\`（日志副本、截图、devout/recipepages/gridindex 报告）。**未完成**：旧 `.dspcore` 存档含其它未迁移 MOD 原型快照（DSPCore 拒载，待那些 MOD 迁移后复验）；未生成 `dist` 0.15.0 打包产物。

---

## 0.9.0（2026-12-10）〔引力弹弓 + 无人机采矿基站修复〕

### 新增：引力弹弓（建筑 2715 / 配方 8219 / 科技 1984）

- **建筑 2715「引力弹弓」**：复用原版电磁轨道弹射器 2311 的模型 **72**（`ItemDef.ReuseModelId`，不注册新模型、不消耗模型 ID；PrefabDesc 与 2311 同一实例，血量/功率继承 2311）。
- **配方 8219**：钢材×100 + 钛合金×40 + 处理器×40 + 超级磁场环×10 + 框架材料×20 + 太阳帆×100 → 2715×1，20 s，GridIndex=4407（页 4 / 行 3 / 列 6）。
- **科技 1984「引力弹弓」**：**紫糖阶段**；前置 1604 行星物流系统 + 2102 机甲核心Ⅱ；消耗 6001–6004（信息矩阵等）各×10，Hash 240,000；科技树坐标 (61,-55)。
- **航行链路**：站在建筑 2 m 内 → 窗口选目标（只列**其他恒星系**行星）→ 点「弹射」→ 1.5 s 蓄能 → 弹射离地 → **4 AU/s = 160,000 u/s** 确定性巡航（每帧位置覆写；`warpSpeedControl=1`、`warpCommand=false`、曲速快捷键屏蔽、每 tick 注资 2.56×10⁸/s、巡航无敌）→ 距目标表面 8,000 u 复刻原版退出动作（`uVelocity=前进×50`、`warp-end` 音效、`warpState` 4.0/s 衰减 ≈0.25 s）→ 原版接管进场。
- **UI**：改写 `UIEjectorWindow`——行1 星系下拉（只列其他恒星系 + ly 距离）、行2 行星下拉（类型 + AU + 预计航时）、行3「弹射」按钮；原版轨道/自动轨道/加速/货舱/信息列/太阳帆总数全部隐藏，切回原版 2311 窗口精确还原。
- **永不发射太阳帆**：`EjectorComponent.InternalUpdate` 前缀按 protoId=2715 清空弹射状态（实机 `bulletCount=0`、`consumeRegister[1501]` 不增长）。
- **配置**（`[Features]` 节）：`EnableSlingshot` / `SlingshotSpeedAU=4` / `SlingshotChargeSeconds=1.5` / `SlingshotTriggerMeters=2` / `SlingshotEnergyInjection=true` / `SlingshotCruiseInvincible=true` / `SlingshotArriveThreshold=8000`。
- **已知 MVP 限制**：航行状态不做玩家级存档（工厂私有段 `SLNG` 只持久化每座弹弓的目标行星）；航行中读档会把残留高速削到 50 u/s；到达后需玩家手动飞入大气/落地（自动进场属打磨项）。

### 无人机采矿基站（2714）修复（用户 0.8.5 反馈 #1–#5）

1. **shift 复制落地崩溃**（`IndexOutOfRangeException @ BuildingParameters.ApplyPrebuildParametersToEntity`）：
   - 根因：原版战场分析基站的参数数组布局**硬编码假设 60 格仓储**。过滤模式下，复制把设置块写在 `parameters[70..]`；落地时过滤格循环 `j < storage.size && j < 70` 在 200 格时会读 `parameters[70..79]` 的能耗配置值（如 3,500,000）并当作 `StorageComponent.itemStackCount`（`int[12000]`）下标 → 越界。原版 3009 是 10×6=60 格，恰好永远读不到 70+，所以只有 2714 崩。
   - 修复：`ApplyPrebuildParametersToEntity` Prefix 只对 2714 过滤模式生效——备份前 60 格过滤、把设置块从 `[70..]` 平移到 `[10..]`、置 `parameters[1]=0` 让原版走 Default 分支（不读 `itemStackCount`），Postfix 再用带边界校验的 `SetFilter` 回填过滤。
   - 同族缺陷一并修复：`PasteToFactoryObject`（Ctrl+V / 面板粘贴到已存在的 2714）原版按 `l < storage.size` 读过滤、按 `10+size` 取设置块，200 格同样越界；已对 2714 接管粘贴实现（返回 true）。
   - 另加 Finalizer 兜底：仅对 2714 捕获 apply 异常并打印完整现场，避免未来版本漂移再次整局崩溃。
2. **200 格仓储面板显示**：改为**居中显示 + 竖向滚动条**（视口 504×304 = 原版 6 行；内容 504×1004 = 20 行；stencil 裁剪视口外行；滚轮/拖拽滚动条可用）；删除旧版「0.30 缩放 + 左上角锚点」方案。兜底配置 `StorageUiMode=scroll|scroll-noclip|fit`、`StorageUiDebugMask`。
3. **自动化输入限制（bans）自动恢复 200**：根因是 MOD 每帧强制 `storage.SetBans(0)`；已删除该强制逻辑，bans 完全交给玩家（默认 10；采矿产出入库改为 `AddItem(..., useBan:true)`，尊重玩家的「输入输出分区」设置）。
4. **只采集第一种矿物**：改为**范围内所有矿种同时采集**——每种矿先分配 1 个最近矿点、再在各矿种之间轮转补足到 100 架（每矿点最多 4 架）；每个目标各自记录矿点/矿种；仓储按矿种分别入库；诊断与状态栏显示矿种数。
5. **可见无人机飞行采矿渲染**：按可行性报告 §3.6 路线 A 复用原版建造无人机 craft——每基站 `constructionDroneCount` 默认 **24**（配置 `ConstructionDroneCount`），视觉层最多驱动 **20** 架（`VisualDroneCount`）执行 Idle→去程→采矿（1.5 s 悬停+浮动）→返航循环；球面插值 + 弧线抬升防穿地形 + 相位/速度抖动；不破坏原版自动建造（有建造/修理目标时返航让位，`stage!=0` 立即释放）；读档/拆建/切星球自动清理。
- **诊断命令**：`dronebase`（含可见无人机各状态架数）、`dronestorage`、`dronebans`、`dronefilter`、`dronecopy`、`dronepaste`、`prebdump` / `prebbuildall`（200 格复制/粘贴崩溃复现与验证）。

### 构建与验收（0.9.0）

- 最终构建：**DLL 897,536 B / 0 错 0 警**（FileVersion 0.9.0.0），SHA256 `B860D2C901901DBE4203BB0BF8BC9005CC3695D21FBCF40951D61881C3FF6C04`。
- 发布包：`dist/DSP_MechDawn-0.9.0.zip`（扁平包，131 条目/126 图标）与 `dist/DSP_MechDawn-0.9.0-r2modman.zip`（R2/Thunderstore，133 条目，含内置编辑器 1.0.2）；SHA256 见 `dist/*.sha256` 与《当前开发基线 0.9.0》。
- 实机验收：200 格仓储 shift 复制崩溃在 `_autosave_errored` 上复现并由探针捕获（参数 110/type=Filtered/parameters[70]=3,500,000）；修复后过滤复制/粘贴均通过；200 格面板居中+滚动条截图确认；bans 持久、多矿种（3 种）同时采、可见无人机状态机运行；引力弹弓实机 174 AU / 43 s（4 AU/s），到达段 6,972 u 触发降速并正常结束。证据目录：`_analysis/drone-fix/run1–run13`、`_analysis/slingshot-impl/NOTES.md`。
### 计数

- 物品 **81 注册 / 77 可获取**（材料 70 + 建筑 11，其中 2715 为新增）；配方 **147+12=159**；科技 **44**；文案 **612** 键；图标资源保持 **126** 张（2715 直接使用原版电磁轨道弹射器图标/模型）。

---

## 0.8.5（2026-12-05）〔可视化编辑器支持 + 质量驱动器修复〕

### 2026-12-09 补丁：GridIndex 唯一标准 / 质量驱动器动画 / UI 假锁定

- **配方位置**：所有配方位置只认 `recipes.csv`（最新 `export-20261206-124016`，300 条启用）的 GridIndex；删除“Type=2/4 必须 4xxx”的文档硬限制；重复槽 1305/1509/2501 与越界槽 8218 在同页空格落位并保留显示。
- **配方页**：页 1/2/3/4 全部按 GridIndex 千位显示，不再按物品/建筑/冶炼/化工分类过滤；页分布 101/76/86/37（文档 300 条）。
- **质量驱动器投递**：不再生成 TrashObject 货物实体；星球内瞬时 `AddItem`，跨星球按中心距 10 秒/AU 预约到货；到货拒收退回货舱。
- **发射动画**：先 `entityAnimPool[entityId].time = 10f`，再 `ej.fired = true`，只播放原版 10→11 的约 1 秒尾段，不再从 0 播满 11 秒。
- **UI 假锁定**：手动锁定物流塔（`TargetStationId>0` 且塔存在）时清 `entitySignPool[entityId].signType=5`，即使货舱空/槽满也不显示白色闪烁齿轮；目标失效或解除锁定后恢复。
- **单质铜**：资源面板中排在最后一条珍奇矿之后，`highlightLabel=true` 亮黄。
- **构建**：DLL 780,800 B / 0 错 0 警；包 `dist/DSP_MechDawn-0.8.5-grid.zip`，SHA256 `A9D95438A608C1119105F88000F7812A100A4F3509220046E120211D9D47F9EA`。
- **验收限制**：测试存档 `_lastexit_` 不存在（Save 目录为空），游戏启动进入主菜单 demo，未能完成动画/齿轮实机截图；构建与代码验证通过。


> 本版新增可选外部编辑器；同时修复用户反馈的质量驱动器待命/目标塔/频率/动画/弹道问题。
> 计数不变：ItemProto **80 注册 / 76 可获取**、配方 **146+12=158**、科技 **43**、文案 **605 键**、图标 **126**；最终构建 **DLL 773,120 B（0 错 0 警）**。

### 新增：可视化编辑器运行期覆盖层

- `Features/Editor/`：读取 `BepInEx\config\MechDawn\editor\editor-config.json`，在 LDB 后置编辑（`Injector.PostEditsApplied`）完成后一次性应用：配方（时间/数量/GridIndex/手搓）、科技位置、建造快捷栏 `UIBuildMenu.protos`、筛选器 `ItemProto.GridIndex`、三类 UI 页签（名称/图标/页索引/显隐）。
- 零依赖 JSON 解析器（`Json.cs`）：绕开 Unity `JsonUtility` 不支持自定义类数组的限制。
- 新增 `Data/GeneratedUiLayout.cs`：页签默认布局数据，供覆盖层与源码写回共用。
- DevConsole 新增 `edump`（导出快照）、`estatus`（状态）、`eapply`（热重放配置）。
- BepInEx cfg 新增 `[Editor] Enable/ConfigPath/SnapshotPath/AutoSnapshotOnStart/ApplyBuildBar/ApplyItemGrid/Verbose`，默认 `Enable=true` 但无配置文件时跳过。

### 新增：发布包内置编辑器

- `BepInEx/plugins/DSP-MechDawn/editor/DspRecipeEditor.exe`：WPF 编辑器（.NET 10 框架依赖单文件，约 245 KB；需 .NET 10 桌面运行时）。
- 另提供自包含版 zip（无需安装运行时，约 65 MB）。
- 包内新增 `可视化编辑器-用户使用说明.md`（安装/配置/五页签操作/排错/卸载）。
- **编辑器 0.3.0**：新增「配方布局」拖拽网格（按页 14×8 拖动改 GridIndex/交换）；科技树按研发(page 0)/升级(page 1)分页显示，节点框按文字自适应宽度、列距 8px（不遮名、视距紧凑）+ 整体缩放滑块 + 节点坐标行；页签从游戏 UI 回读实际名称/图标，支持添加/删除（合成器 4 槽、筛选器 3 槽、建筑页签可隐藏）；快照新增 `replicatorLayout` / `itemPickerLayout`（三套 UI 实际布局）；**v0.4 通用化**：新增独立 BepInEx 运行时桥 `DSP_EditorRuntime`（通用快照/配置应用/原生页签克隆，快照带 `provider=generic` 与 `itemPickerPages`）；机械黎明检测到桥时自动让出编辑覆盖层；源码写回支持“指定任意源码工程 + `editor-source-map.json` 适配清单”（通用写回器），无源码 MOD 仅运行期生效；编辑器页签容量 1–16、可写回列按目标工程扫描；离线自检移除已废除的范围限制（Type2/4、Type1/20）与 6 条纯计数断言（80/146/12/43/14/6）；合成器 4 页与生产建筑选择器全部改为 GridIndex 千位选页、行/列落格（不再按分类排序）；源码写回改为白名单+宽容跳过（原版/其它 MOD 配方与科技仅运行期生效、不再整批失败），配方表加“可写回”列与统计，写回页加“严格模式”开关；导出改为按编辑器当前状态生成 JSON+CSV（含 `recipes/techs/build-bar/itemgrid/meta`）；编辑器新增「游戏实际布局（只读）」与筛选器第9页实际顺序视图；源码写回增加工程目录选择（`editor-settings.json`）；源码写回日志统一 UTF-8（修复中文乱码）；筛选器第9页支持拖拽虚影动画；源码写回新增 `GeneratedBuildBar.cs`（快捷栏分配固化进源码，启动时写入 UIBuildMenu.protos），科技位置/物品格位/页签写回保持。
- 计数：DLL **765,952 B**（新增编辑器回读与快捷栏默认层，0 错 0 警）。

### 修复

- 编辑器窗口在 200% 缩放 / 小屏幕（工作区小于 1480×920 DIP）启动时超出屏幕：标题栏落在屏幕外，表现为窗口“贴在左上角”、无法拖动、顶部工具栏按钮点不到。编辑器 v0.2.1 改为启动时按工作区自适应尺寸并居中，运行中越界自动拉回。

### 验证

- 构建 `mechdawn-build.ps1 -Tag v085` → **763,904 B / 0 错 0 警**。
- `_analysis/design-drift/selfcheck-084.py` **ALL CHECKS PASSED**（计数与数据一致性不受影响）。
- 编辑器 `--smoke/--uitest/--savetest/--writeback` 与实机 P0–P5 验收见 `_analysis/editor-p0..p5/REPORT.md`。

---

### 元素熔炉 / 配方选择器 / 科技树

- 元素熔炉 14 条专属配方（8 条原版编辑 + 8163/8164/8174–8177）加入 `GameHistoryData.recipeUnlocked`，新档/旧档开局即解锁，不再依赖隐藏科技 1976。
- 生产建筑配方选择器改为与合成器相同的行优先单页/续页排列；新增 `RecipeTipPatch` 让 isRecipe 提示走配方名称/描述，而不是产物物品的名称/描述；158 条配方名称/描述重新翻译。
- 科技：1979 质量驱动前置 1604（行星物流系统），消耗 1200 蓝 + 1200 红 + 600 黄，216K 哈希；1605 星际物流系统前置 1979 + 1414（高强度钛合金），消耗 5×2000（蓝红黄紫绿），360K 哈希。
- 物流总控面板点击质量驱动器只保留同星球相机定位，删除 `PlayerNavigation.Navigate` 自动导航，避免机甲移动卡死。

### 质量驱动器修复

- **白色待命齿轮**：不再永久隐藏。自动/手选目标有效时清 `entitySignPool.signType`，无满足条件的目标时保留原版 `signType=5`，显示原版「未指定轨道」待命齿轮（该齿轮会随质量驱动器待命动画闪烁）。
- **目标塔列表**：第三层只读取第二层所选星球上的 PLS/ILS（排除轨道采集器）；自动选择也只在该星球内按塔实体距离取最近，不再全星区选最近。
- **发射频率**：`MassDriverIntervalSeconds` 默认 **16 秒**，旧配置 30 自动迁移为 16。
- **整堆叠动画**：不再借用原版太阳帆炮口蓝光动画（300 件会重复/溢出）；每次发射只创建 **1 个货箱包裹**（视觉 count=1，实际交付 300），由 `MassDriverFlight` 从炮口飞向目标塔顶。
- **本星球弹道**：包裹从 `DriverMuzzlePos` 出发、`StationTopPos` 落地，飞行时长 3.5–10 秒；落地失败/部分接收退回货舱。

## 0.8.4（2026-12-04）〔0.8.3 回滚 + 实机缺陷修复〕

> 用户 2026-12-04 反馈的 5 项；代码/构建/离线自检完成，**实机验收 PASS（2026-12-05 00:02）**；证据 `_analysis/v084-acceptance/REPORT.md`。
> 计数：ItemProto **80 注册 / 76 可获取**（70 材料 + 10 建筑）、配方 **146+12=158**、科技 **43**、文案 **605 键**、图标 **126**、构建 **DLL 731,136 B（0 错 0 警）**。

### 回滚：极寒小仓库 / 6190 黎明之种

- 删除 `6190 黎明之种`（ItemProto/文案/图标）与 `2101 / ruin_2101_dawnseed` 小仓库遗迹；`RuinPlacement` 的 2705 锚点、8 m 环带、仓储写入一并删除。
- 极寒冻土恢复只有 `2713`/`6007` 两条原遗迹；旧档中已生成的 2101/6190 不再由本 MOD 注入或维护。
- 计数回到材料 **70**、ItemProto **80/76**、图标 **126**、文案 **605**。

### 地中海单质铜资源行

- 新增 `Features/Worldgen/PlanetResourceUi.cs`：星球资源统计在普通矿 1..6 后补 vein type=15「单质铜」行；无该矿脉的星球不显示。

### 合成器配方单页

- `RecipeCategoryLayout.BuildSinglePage`：四个页签按既有排序行优先铺满一页，不再按列分页；单页时隐藏「第 X/Y 页 · N 条」控件。机器选择器仍保留分页（其配方可能 >112）。

### 建造快捷栏

- `2705/2706/2710/2711/2713/2714` 的 `BuildIndex` 改为 **0**；删除自动分配器，MOD 不再抢占建造快捷栏，玩家后续自行分配。

### 质量驱动器

- 目标塔列表改为「行 2 所选星球上的全部 PLS/ILS（排除轨道采集器）」，本星球塔可选；目标解析去掉 `isStellar` 限制。
- 选塔后写入 `EjectorComponent.localDir` 使模型转向；发射恢复原版炮口动画（不产生太阳帆）。
- 窗口货舱格显示实际输入的货物数量；同星球包裹从炮口飞到塔顶；跨星球即时入库，避免错误落点；交付失败/部分接收自动退回驱动器货舱。

### 验证

- 构建 `mechdawn-build.ps1 -Tag v084-final` → **731,136 B / 0 错 0 警**。
- `_analysis/cleanup-081/selfcheck-084.py` **ALL CHECKS PASSED**（计数/回滚/风电/改名/铜行/单页/BuildIndex）。
- 实机验收 PASS：`icons` 80/43/146/缺图0；`buildmenu` MOD 建筑 BuildIndex=0；铜行/配方单页/质量驱动器本星球塔列表/货舱数量 74/同星球 49m·39m 包裹落地均有截图或日志；`_lastexit_` 只读未覆盖。

---

## 0.8.3（2026-12-04）〔飓风风电 / 极寒仓库 / 精炼厂改名〕

> **已实机验收 PASS（2026-12-04 22:19）**；部署 DLL **732,160 B / 0 错 0 警**，证据 `_analysis/v083-acceptance/REPORT.md`。
> 计数：ItemProto **81 注册 / 77 可获取**（71 材料 + 10 建筑）、配方 **146+12=158**、科技 **43**、文案 **607 键**、图标 **127**、构建 **DLL 732,160 B（0 错 0 警）**。

### 飓风石林风电 800%

- `Features/ThemeBonus/HurricaneWindFeature.cs`：`ThemeProto.Wind = 8`（新宇宙风能利用率 800%）；`PlanetData.NotifyFactoryLoaded` 后置给旧档/已生成星球补 `windStrength=8`。
- 星球界面预览 `UIPlanetDetail.OnPlanetDataSet` Prefix/Postfix：显示 800%，并把「风能利用率」标签与数值的颜色改成 `UIResAmountEntry.highlightColor`——与稀有资源相同的亮黄色高亮。

### 极寒冻土小仓库遗迹（100 黎明之种）

> **0.8.4 已回滚**：6190 黎明之种与 2101 小仓库全部删除；以下仅为 0.8.3 历史记录。

- 新物品 `6190 黎明之种 / Dawn Seed`（材料，Stack 100，无配方，仅遗迹内容；文案/图标已补）。
- `RuinRegistry` 新模板：小型储物仓 `2101`、极寒冻土 / orbit 4 / 每档一次、`ruin_2101_dawnseed`；`AnchorProtoId=2705`、`StorageItemId=6190`、`StorageItemCount=100`。
- `RelicPlacement` 支持锚点候选（2705 附近 8 m 环带，找不到则极点/出生点兜底）与注入后写仓储（`factoryStorage` + `NotifyStorageChange`）。

### 改名

- 原版 `2308 原油精炼厂` → **精炼厂 / Refinery**（`GeneratedVanilla.Renames` + `LocalizationModule.EditTranslation`）；本 MOD 的 8218 描述/配方树机器名同步。


### 计数

- 材料 **71**；ItemProto **81**（可获取 **77**）；配方 **146+12=158**；科技 43；文案 **607**；图标 **127**；构建 **732,160 B**。
- 自检：`_analysis/cleanup-081/selfcheck-083.py` **ALL CHECKS PASSED**。

### 实机验收（PASS，2026-12-04）

- 部署 `BepInEx\plugins\DSP-MechDawn`（DLL 732,160 B / 127 icons）加载 `TESTMD`；`icons` → 物品 81 / 科技 43 / 配方 146 / 缺图 0。
- `item 2308` → 运行时 `name=精炼厂`；启动日志「原油精炼厂→精炼厂」。
- `openplanet 106` → `theme=19(飓风石林) windStrength=8`；截图「风能利用率 **800%**」标签与数值亮黄色（`_analysis/v083-acceptance/evidence/wind-800pct.png`）。
- `ruininfo 105` → 2101 小仓库 storage 6190×100；该档无 2705，按设计回退北极点。
- 锚点路径：`placeat 2705 89 0` + 验收专用 `reinject 105 2101` → 新仓库距 2705 **7.9 m**（≤8 m），6190×100；截图 `evidence/warehouse-at-2705.png`。
- 备注：`TESTMD` 极寒星原本无 2705，首次自动注入只能验证极点兜底；锚点路径用验收命令补测。cfg/进程/lock 已还原，存档未覆盖。

---

## 0.8.2（2026-12-04）〔配方/物品再平衡 + 回收配方〕

> 用户指定的一批配方调整；已编码、构建、离线自检通过，**未启动游戏**。
> 计数：ItemProto **80 注册 / 76 可获取**（70 材料 + 10 建筑）、配方 **146+12=158**、科技 **43**、文案 **605 键**、图标 **126**、构建 **DLL 720,384 B（0 错 0 警）**。

### 配方变更

- `8204 熔融玻璃`：石英砂 → **石英粉(6172)**（补全 8203 石英粉下游）。
- `8020 电解沉积`：删除 **阳极泥(6114)** 副产物。
- `8072 再生金属`：删除 **尾矿(6117)** 副产物。
- `8041 洗选`：副产物 **尾煤(6144) → 尾矿(6117)**；尾煤物品彻底删除。
- `8045 甲醇制塑料`：**硫酸 → 熟石灰(6132)×2**。
- `8154 氢基炼钢`：增加 **生石灰(6131)×2** 原料。
- `8029 石灰岩碳化`：石灰石产出 **3 → 2**。
- `8184 物质重组炉建造`：**钢材×100 → 再生金属(6161)×100、钛块×40 → 金属玻璃(6167)×40**。

### 新增配方

- `8217 物理分选回收`（制造台）：硅渣(6124)×10 → 工业硅(6122)×2，2.0s，科技 `1913`，Grid 4115。
- `8218 选择性絮凝`（原油精炼厂，Type=3 Refine）：铁泥浆(6179)×10 → 铁精矿(6101)×2，3.0s，科技 `1910`，Grid 4116。
- 新增中英文名称/描述，`RecipeTextOverrides` 注册；科技 `1913/1910` 解锁清单同步。

### 物品删除

- 彻底删除 `6114 阳极泥`、`6144 尾煤`（ItemProto/文案/图标/分类表）；无配方再引用。
- 材料 72→70；ItemProto 82→80；可获取 78→76；图标 128→126。

### 旧档影响

- 旧档中已有的 6114/6144 会变成「未知物品」（原版对未知 proto 的行为），不报错；含这两个物品的旧产线需按新配方调整。
- 其余物品/配方/科技 ID 未变。

---

## 0.8.0（2026-12-01）〔基线同步 + itemID 对调 + 2711 两座 + 8214/8215 全熔炉〕

> 依据用户 2026-12-01 决定：以设计文档 v2.0 为当前基线；补写 0.7.0 无人机基站章节（设计 §8.6）；**2705 物质重组炉不动**；**2713 产物下调方案已废弃**（2026-12-02，用户正常游戏未观测到瓶颈）；**2711 恢复南北极各 1 座（全星球最多 2 座）**；**黄铜矿/单质铜 itemID 对调**；**8214/8215 改为全熔炉 + 手搓可用**。本轮**未启动游戏**，只做代码/数据/构建/离线自检。
> 计数：ItemProto **82 注册 / 78 可获取**（72 材料 + 10 建筑）、配方 **144+12=156**、科技 **43**、文案 **605 键**、图标 **128**、构建 **DLL 719,872 B（0.8.0 清理后，0 错 0 警）**。

### 变更

- **itemID 身份对调**：`1002 = 单质铜 / Native Copper`、`6180 = 黄铜矿 / Chalcopyrite`（原版 1002 不能重新编号，实装为身份 + 全部引用对调）。同步：`GeneratedVanilla` 改名、`GeneratedText` 6180 改黄铜矿、配方 `8011/8097/8174/8176/8177/8215` 与原版编辑 `3` 的输入、世界生成普通铜脉产物→6180 / 出生星单质铜脉 type=15 产物→1002、`VeinProtoSet.veinTypeByItemId` 反向映射、`RareVeinProducts` 默认值（旧 cfg 自动迁移）、图标 `item_1002.png`/`item_6180.png`、`CustomIcons` 原版 1002 图标覆盖。
- **2711 黎明之光**：恢复南北极各 1 座、全星球最多 2 座；按极点分别扫描 `entityPool`/`prebuildPool`，同极已有或同批预览重复 → 拒绝；蓝图预检按「蓝图数量 + 已有数量 > 2」拦截；文案改「该极点已建有黎明之光（南北极各限 1 座，全星球最多 2 座）」。
- **8214/8215**：改为 `Type=1 Smelt + Handcraft=true`（保留 1976 解锁、GridIndex 3704/3705）——电弧熔炉 / 元素熔炉 / 手搓三处可用；名称改「单质铁熔炼 / 单质铜熔炼」。2713 专属配方清单从 16 条回到 **14 条**（8 原版接管 + `8163/8164` + `8174–8177`）。
- **2713 产物数量下调**：〔2026-12-02〕用户反馈正常游戏未观测到「单产物 >100」瓶颈，**A/B 计划废弃**，本轮及后续均不改产出数值。
- **文档与配方列表清理（0.8.0）**：设计/开发文档、README/CHANGELOG、总表全部改用运行期 ID；删除旧文档号映射、`MapRecipeId` 恒等映射、`RecipeIdSerializationCompat.cs`、旧文档号换算说明；旧 `配方科技总表-v2.0.xlsx` 归档到 `_archive`，新总表 `机械黎明-配方科技总表-v2.1.xlsx`；新增当前版本配方树 `机械黎明-配方树-0.8.0.md`。设计文档 v2.0 补 0.7.0 无人机基站章节与 §12 0.8.0 决策；开发文档新增 §18。

### 对旧存档的影响

- **itemID 对调**：旧档背包/容器/矿脉里的 `1002` 与 `6180` 物品身份互换（不迁移、不报错）；旧档地中海单质铜脉仍存 `productId=6180`，读档后显示为黄铜矿，属已知接受风险。
- **2711**：旧档已建 1 座不受影响，新增第 2 座（另一极）恢复允许；同一极仍限 1 座。
- **8214/8215**：Type/手搓变化不删除原型；旧档机器上已选配方的实体不受影响。
- **2705**：本轮完全未改。

### 验证状态

- **离线**：`_analysis/design-drift/selfcheck-080.py` **ALL CHECKS PASSED**（itemID/8214/8215/2711/2713 专属清单/GridIndex/科技/图标/世界生成）。
- **实机**：**未启动游戏**；itemID 对调新档/旧档、2711 南北各 1 座、8214/8215 三处可用均未实机验收，不写 PASS。

---
## 0.7.0（2026-12-01）〔无人机采矿基站 P0〕

> 目标：新增「无人机采矿基站」（依据 `开发文档/无人机采矿基站-可行性评估报告-v1.1-20261201.md`，本轮交付 **P0 逻辑可玩**；P1 可见无人机 / P2 自定义 UI 未做）。
> 计数：物品 **82 注册 / 78 可获取**（72 材料 + 10 建筑）、配方 **144+12=156**、科技 **43**、文案 **605 键**、图标 **127**、命令 **74+**；构建 **DLL 729,600 B（0.7.0，0 错 0 警）**。

### 新增

- **建筑 `2714 无人机采矿基站`**：克隆原版战场分析基站 `3009`（`ModelId=709`、`Stack=20`、`BuildIndex=205` cat2 采集、`GridIndex=4110`、`PreTech=1983`）；配方 `8216`（600.0s：钢材 `1103`×40 + 电路板 `1301`×60 + 微晶元件 `1302`×20 + 动力引擎 `1407`×30 + 铁铜混合板 `6194`×50 + 高熵合金 `6168`×20 → `2714`×1）；科技 `1983`（`Pre={1826,1977}`、`Unlock={8216}`、`HashNeeded=200000`、坐标 23,−59、LabTech）。
- **采矿逻辑**：100 m 半径扫矿；每矿点最多 4 架（对齐原版 4 环，可配置 1–6）；每基站最多 100 架；单架 180 矿/分钟；产出写入 `battleBase.storage`（**200 格 = 10×20**），同时扣 `veinPool` / `veinGroups`；矿种自动锁定范围内矿点数最多的一种；仓满/电力不足/范围内无矿停机，矿点失效下一轮扫描自动改派。
- **动态功耗**：待机 **60 kW** + 每架 **1.26 MW**（`BattleBaseComponent.SetPCState` / `InternalUpdate` 双后置按实际出动架数计费）；实机 64 架时网点 `required=1,431,549`（其中额外 1,344,000）。
- **战斗模块**：组件保留（`BattleBaseComponent.Init` 硬依赖），运行时 `combatModule.moduleEnabled=false`。
- **存档**：不写自定义存档段；读档后按实体/组件自动重建并重扫。
- **文案/图标**：7 个新 key（中英）；`item_2714.png`（彩色 80×80）、`tech_1983.png`（纯白剪影 80×80）。
- **调试命令**：`dronebase [v]`、`dronebasereset`、`openbattle [eid]`。

### 对旧存档的影响

- **新增物品/配方/科技**，不删除、不改写任何既有原型；旧档直接读取，缺的科技需按 `1983` 研究解锁。
- **2714 基站**：旧档放置后由逻辑帧自动发现；拆除/读档不会留下自定义存档段（无 `MDSE` 子段），不存在段错位风险。
- **不改变** 0.6.0 及以前任何配方/建筑/矿脉/存档段；0.6.0 旧档可无缝升级。
- 卸载 MOD 后 2714 变成「未知物品/建筑」，属原版对未知 proto 的既有行为（与 6102 同类）。

### 已知限制（P0 边界）

1. **无可见无人机**：只有逻辑与数值，无 craft 实体/动画；P1 计划复用原版建造无人机 craft（评估报告 §3.6 路线 A）。
2. **200 格窗口已部分适配（P0 修复）**：`UIBattleBaseWindow._OnOpen` 后置把 `storageGrid.localScale` 设为 **0.30** 并锚左上 **`(16,−198)`**（日志 `200 格仓储 UI 缩放：… scale=0.3 anchor=top-left pos=(16,-198)`；截图 `run6/shots/window-050838.png`）。**如实限制**：原版对存储网格有固定遮罩，仍只显示约 **2 行（≤20 格）**可点，完整 200 格滚动/分页属 **P2**；**数据层 200 格、分拣器进出、存档均正常**（`dronebase` storageSize=200、累计 9520、读档继续采矿）。
3. **不参与 Nebula 联机同步**：v1 仅建议单人；联机需另做同步层（评估报告 §4.8）。
4. **矿点失效自动改派**：`vein.id` 失效/抽空/低于 1000 → 下一轮扫描改派；范围内无合格矿点时不产出。
5. **矿种自动锁定 1 种**：取范围内矿点数最多的一种，不支持多矿种混采（避免输出混带堵塞）。

### 验证

- **离线（PASS）**：`_analysis/dronebase/selfcheck.py` exit 0、0 失败——计数 82/144+12/43/605/156/127；2714 Model 709 / BuildIndex 205 / GridIndex 4514 唯一合法；8216 六输入存在；1983 前置/解锁无悬空；xlsx 同步。
- **实机（PASS，`_analysis/dronebase/run/` + `run3/`）**：`place 2714` → eid=58/model 709；`icons` 物品 82 / 科技 43 / 配方 144 / 缺图 0；`buildmenu` 2714 在 cat2 idx5；`tech 1983` Pre=[1826,1977]/unlock=[8216]/hash=200000；`dronebase v` → 200 格 / 64 架 / 16 矿点 / 陨铁，6s≈1152、26s≈5040、51s≈9872（≈192/s）；`power` → `net#1 required=1,431,549 served=1,431,549`；战斗模块禁用；`openbattle` 开窗成功；**存档重载后自动重建并继续采矿（仓储持久化，累计 9520）**；200 格 UI 已用 `storageGrid.localScale=0.30` + 锚左上 `(16,−198)` 让存储区可见（约 2 行可点，完整滚动/分页属 P2；数据层正常；截图 `run6/shots/window-050838.png`）。
- **最终构建**：DLL **729,600 B（0.7.0，0 错 0 警）**；发布包 **`dist\DSP_MechDawn-0.7.0.zip`：1,099,160 B / 130 条目**（DLL 729,600 B + manifest 0.7.0 + icon.png + 127 图标）；zip 内 DLL **SHA256 `36f6372c644e4b563a54ec179727af6a379af2983b19a02137173021ed359616`**（与部署一致）。

---

## 0.6.0（2026-12-01）〔用户第 4 轮 15 项反馈〕

> 目标：配方页可读性、质量驱动器语义/动画、物流面板回归、科技图标、单质铜脉、2710/2711 规则、快捷栏冲突、停用失效配方、幽灵物品。
> 计数：物品 **81 注册 / 77 可获取**（72 材料）、配方 **143+12=155**、科技 42、文案 **598**、图标 **125**、命令 71+；构建 **DLL 710,656 B（0 错 0 警）**。

### 按用户反馈逐项

1. **质量驱动器目标解析/动画（#1）**：手选塔严格不替换、自动=同星系内「有该货槽位且余量足够」的最近塔；删除 300 道太阳帆蓝光，改**每批 1 个货物包裹**抛物线入库（同一驱动器同时只 1 个）；每帧守卫清零原版弹射字段、读档清残留，`sail=0` 全程。
2. **质量驱动器 UI（#2）**：行1 锁定本星系、行2 点击循环本星系行星、行3「自动选择（→最近塔）/无可用目标」；自动模式每发重新解析、不落手选字段。
3. **配方页排版（#3）**：每产物一列、同产物纵向成组、同族横排相邻；终验实测物品 **93** 条/6 页、建筑 **77**/5、熔炼 **86**/4、化工 **37**/2（合计 **17 页**）；跨页重复/同产物断列/同族隔开/rank 逆序全 0。
4. **替代配方名称/描述/图标（#4）**：8031→石矿破碎、8036→石矿切石、8035→石英砂制玻璃、6175/6176→二级铁/三级铁；配方图标恢复为**产物物品图标**（根因在懒加载抑制）。
5. **舰船移出建筑页（#5）**：建筑判据 `CanBuild && BuildIndex>0 && !载具段`，移出 9 个舰船/无人机/火箭，地基 1131 保留。
6. **物流总控面板（#6）**：删除 0.5.x 自建第 5 分页；修复 `typeFilter=0x80` 污染导致的「原版条目消失」；复用**原版配送器条目**显示 2706（物品格=当前货物、点击定位）。
7. **科技图标（#7）**：懒加载期间只抑制物品、放行科技（42 张白色剪影）与配方（143 条产物图标）；`icons` 缺图 0。
8. **地中海单质铜（#8）**：新增 `EVeinType=15「单质铜脉」` 原型（克隆 Copper 模型/图标）；新档出生星铜 **220,000（2×110,000）/产物 6180 单质铜/悬停「单质铜脉」**；月球仍黄铜矿（设计正确）。
9. **新配方（#9）**：`8214 元素熔炉·铁块（单质铁）`（陨铁×1→铁块×1）、`8215 元素熔炉·铜块（单质铜）`（单质铜×1→铜块×1），Type20/1976/1.0s，GridIndex **G3704/G3705**（初版 G3701/G3702 与 61/63 撞格，已修），文案与覆盖表齐全；终验 `pickeropen 20`「熔炼」页可见（Type1+20 共 81 条）。
10. **黎明引擎 2710（#10）**：无建造/放置限制、任意位置不限数量；外观互换为原 2711（克隆 `2211 微型聚变站`）。
11. **黎明之光 2711（#11）**：**每星球限 1 座**、仍锁南北极，**放置预览即吸附最近极点**（点下鼠标前）；外观互换为原 2710（克隆 `2210 人造恒星`）。
12. **功率（#12）**：2710 基准 1.8 GW、2711 18 GW（×10），72 MW 热耗，`fuelMask=32` 吃 4 种燃料棒、档位 1/2/4/6。
13. **快捷栏（#13）**：第一行满时用 BuildBarTool 扩展行 `cat*100+idx+20`（扫描伪位）；本存档 5 座落第一行 300/800/500/110/111 且可依次放置。
14. **停用 4 条原版高效配方（#14）**：29/35/69/100（GridIndex=0、原型保留、旧档产线继续跑），科技 `UnlockRecipes` 同步剔除；顺带清掉 `1015 刺笋` 引用。
15. **幽灵物品审计（#15）**：真幽灵 **0**；2701–2704 旧档兼容壳设计有意；用户「烧结矿」为 ≤0.5.0 旧构建现象（0.5.1 已删除、0.6.0 无此物品）。

### 对旧存档的影响

- **#14 停用**：旧档已建高效配方机器继续生产（recipeId 可解析），仅配方选择器/科技列表不再出现；材料仍有普通配方，不构成死档。
- **2710/2711**：2710 不再受限制；2711 变「每星球 1 座」（旧档已建的不会删，仅新放置受限）；外观互换。
- **单质铜脉 type=15**：只对新宇宙注入；旧档不补刷（仍 type=2/219,998）。
- **新增 8214/8215**：新配方随 1976 解锁出现；旧档不影响。
- #9/#8 名称变化为显示层，存档数据不变。

### 终验回填（2026-12-01）

- `icons`：物品 **81** / 科技 42 / 配方 143 / 缺图 0。
- `dumptabs`：物品 **93**/6 页、建筑 **77**/5 页、熔炼 **86**/4 页、化工 **37**/2 页（合计 17 页）；跨页签重复 0、rank 逆序 0、建筑页非建筑 0。
- `buildmenu`：5 座建筑 300/800/500/110/111；原版空槽信息正常。
- `item 6102` 物品不存在；`item 6180` name=单质铜、miningFrom=单质铜脉（稀有）；`recipe 8214` 1011×1→1101×1、`8215` 6180×1→1104×1；29/35/69/100 grid=0；`tech 1982` 正常。
- TESTMD 旧档 `veins`：铜仍类型=2（黄铜矿脉）219,998（不补刷）；`vein#15` 原型已注册；`_wg050_test` 夹具加载正常（当前 4 号星，出生星读回待验证·低风险）。
- 8214/8215 改 G3704/G3705 后 **157 条配方 GridIndex 全唯一/合法（撞格 0 组）**；`_analysis/v060/final2/`（03:51）复核 `recipe 8214` grid=3704、`8215` grid=3705、`auditrecipes` 撞格 0 组。

### 待验证 / 待人工（不写 PASS）

- #11「飞到极点后点击建造」：规则/预览吸附 PASS，点击受 DSP 建造距离限制 → **待人工 5 秒**。
- #8 出生星 type=15 存档读回持久化 → **待验证（低风险，2 分钟）**。
- #2 行星循环点击、#13 建造菜单点选截图 → **待人工 5 秒**。
- 发布包 `dist\DSP_MechDawn-0.6.0.zip`：**1,081,215 B / 128 条目**（DLL 710,656 B + manifest 0.6.0 + icon.png + 125 图标）；zip 内 DLL **SHA256 `3fcfd98c7a36f6c9cfac50373ee6f24099e81016e4b370914fbcea4ae2b392a4`**（与部署一致）。

### 最终构建

- **DLL 710,656 B（0.6.0，0 错 0 警）**；`icons` 物品 81 / 科技 42 / 配方 143 / **缺图 0**；157 条配方 GridIndex 全唯一/合法（**撞格 0 组**）；发布包 `dist\DSP_MechDawn-0.6.0.zip`：**1,081,215 B / 128 条目**（DLL 710,656 B + manifest 0.6.0 + icon.png + 125 图标）；zip 内 DLL **SHA256 `3fcfd98c7a36f6c9cfac50373ee6f24099e81016e4b370914fbcea4ae2b392a4`**（与部署一致）。

---

## 0.5.1（2026-12-01）〔幽灵物品删除 + maincraft 修复〕

> 用户截图反馈：物品「烧结矿」详情页显示「制造于 冶炼设备」+「该版本尚未加入」。用户选择 **C 彻底删除**，并要求全量排查同类幽灵物品。

### 问题与根因

- **现象**：`6102/6102 烧结矿` 在物品详情里显示「制造于 冶炼设备 / 该版本尚未加入」。
- **根因**：引擎 `ItemProto.FindRecipes()` 只按产出顺序挑 maincraft；配方被停用（`GridIndex=0`）后 maincraft 仍指旧配方；`FindPreTech()` 在科技 `UnlockRecipes` 里找不到它 ⇒ `missingTech=true`，UI 显示「该版本尚未加入」。
- **同类风险**：0.5.0 停用的 `8002/8035/8037/8042` 会让 `6101 铁精矿`、`6141 焦炭`、`6142 煤焦油` 的 maincraft 指向停用配方（6134/6143 已有效）。

### 修复

1. **彻底删除**：物品 `6102/6102 烧结矿` + 配方 `8003/8003 烧结`（不是停用）；`RetiredModRecipes` 移除 8003（5→4：`8002/8035/8037/8042`）；删除 4 条本地化 key（598→594）；`RecipeTextOverrides` 154→153；xlsx 同步 17 处（备份 `_recovery/xlsx-backup/…before-0.5.1.xlsx`）；**清理孤儿图标 `Resources/icons/item_6102.png`（图标 126→125）**。
2. **maincraft 修复**（`Core/Injector.cs` 新增 `RepairModItemMaincraft()`，`OnLoadingFinished` + `TryApplyPostEdits` 两处调用、幂等）：maincraft 属于停用集或 `GridIndex<1101` → 重指到第一条有效配方（非停用、GridIndex≥1101、Results 含该物品）并重算 preTech；无有效配方（6180 天然铜=矿脉来源）→ `maincraft=null; missingTech=false; preTech=null`。实机日志：`[幽灵清理] maincraft 重指 3 条：6101→8209，6141→8044，6142→8044`。
3. **幽灵审计**（`_analysis/v051/ghost-items.md`）：删除后唯一「无有效产出」材料 = `6180 天然铜`（矿脉来源，设计有意保留）；真幽灵只有 6102，已清。


### 计数

| 项 | 0.5.0 | 0.5.1 |
|---|---|---|
| 材料 | 73 | **72** |
| 物品注册 / 可获取 | 82 / 78 | **81 / 77** |
| MOD 配方 | 142 | **141**（+12 Edits = 153） |
| 本地化键 / 覆盖表 | 598 / 154 | **594 / 153** |
| 科技 | 42 | 42 |

### 对旧存档的影响

- **旧档里的 6102 会变成「未知物品」但不会崩溃**：0.5.1 不再注册该 ItemProto；已用含 100×6102 的夹具 `_ghostpre_050.dsv`（现归档 `_analysis/v051/fixture/`）实测（`loadErrored=False`、`item 6102`=物品不存在、自检 0 缺失、`icons` 81/42/141/缺图 0）。未知条目显示属原版对已卸载物品的既有行为。
- 6102 没有任何配方消耗，删除不影响现有产线；`6101/6141/6142` 的 maincraft 由修复函数自动重指。
- xlsx 已同步（物品 77 / 配方 153 / 键 594）；旧版 xlsx 已备份。

### 最终构建

- **DLL 690,176 B（0.5.1，2026-12-01，0 错 0 警）**；`icons` 物品 81 / 科技 42 / 配方 141 / **缺图 0**；图标资源 **125 张**；离线自检 exit=0。
- 发布包：`dist/DSP_MechDawn-0.5.1.zip`（**1.02 MB / 128 条目** = DLL 690,176 B + manifest 0.5.1 + icon.png + 125 图标；zip 内 DLL SHA256 `bd4e2952…`，与部署目录/构建产物一致）。

---

## 0.5.0（2026-11-30）〔用户第 3 轮 16 项反馈〕

> 本轮按用户 16 项反馈逐项落地。**验证口径**：有实机/离线证据的写 PASS，未实机的写「待验证」；逐项见 `_analysis/v050/verify/验收报告.md`。
> 计数（0.5.0）：物品 82（78 可获取 + 4 旧档兼容壳）/ 配方 142 新增 + 12 原版编辑 = 154 / 科技 **42**（新增 1982）/ 本地化键 **598** / 图标资源 126 张。

### 按用户反馈逐项

1. **加载黑屏优化（#1）**：本 MOD proto 跳过 LDBTool `IdBind/GridIndexBind`（各 275 次、写盘 0）＋图标懒加载（启动跳过 268 张 PNG）。**本 MOD 注册 1,791ms→32ms（−98.2%）**、Awake 段 −61.7%；整体启动 63.0s→59.3s（−5.9%，未达 ≥50%，大头在其它 MOD/引擎）。`icons` 缺图 0。
2. **科技名去开发后缀（#2）**：`1966 →「黎明之光」`、`1981 →「磁线圈工业」`，名称与结论同步去掉「（v1.2 由「黎明之种」改建）」「（v1.5 新增；v1.7 调整；v1.8 由 1993 改号…）」等后缀。
3. **地中海黄铜矿 → 单质铜（#3）**：出生星天然铜矿脉产物 = `6180`（2 组 / 110,000/组 / 8 细胞 / 近出生点），Replace 模式整批重灌、不残留原版铜矿脉（1002）。旧档不补刷。**终验 PASS**：TESTMD `veins` 14 组、铜组产物=6180；旧档 109,998/110,000 属旧注入残留，新档按 `SplitAmount` 恒 110,000。
4. **合成器 4 页签 + 分组排序（#4）**：页签 = 物品 / 建筑 / 熔炼 / 化工；同物品多配方上下紧邻、组间按解锁 rank 排序；112 格/页自动翻页。实机 `dumptabs`：84 / 86 / 79 / 37（已解锁），**跨页重复 0、同产物不相邻 0、rank 逆序 0**。
5. **同物品多工艺配方改名/描述 + 元素熔炉前缀（#5）**：154 条配方名称/描述重写（高炉炼铁/直接还原/氢基炼铁…可区分），14 条专属统一「元素熔炉·X」；新增 `RecipeTextOverrides.cs` + 收尾应用。
6. **元素熔炉专属配方修正（#6）**：`3 铜块` = 黄铜矿×2→**铜块×2**；`65 钛块` = 钛铁矿×2→**钛块×2**（删除错误铁副产品）；其余 12 条逐条核对。
7. **元素熔炉选择器与熔炉一致（#7）**：2713 改为单页签「熔炼」（Type1+20，与电弧熔炉同款外观/交互），不再用旧页①Smelt/页②专属两页方案。
8. **机器选择器按机器类型生成页签（#8）**：电弧/位面/负熵熔炉 → 熔炼；化工厂/量子化工厂/原油精炼厂/微型粒子对撞机 → 化工；制造台 → 物品+建筑；选择器改为「已解锁」口径。
9. **物品筛选页页签名（#9）**：分拣器/物流塔筛选页 MOD 页签 =「机械黎明 / Mechanical Dawn」，注册 zh/en/fr/de/es/ja/ko/ru 8 语言（缺失回退中文）。**终验 PASS**：`tr MechDawn_ItemPickerTab`=「机械黎明」，截图 `_analysis/v050/final/shots/itemfilter-tab.png`。
10. **质量驱动器 UI（#10）**：顶部文字去发光/描边；三个下拉左对齐原红框位置（随缩放）；目标改**三级下拉（星系→星球→物流塔）**，未访问星系隐藏；删压右栏的两条宽按钮；无戴森云存档窗口崩溃加 3 层兜底。**终验 PASS**：窗口截图 `_analysis/v050/massdriver/shots/81-md-window.png`（01:01 终版：三级下拉到位、右栏货物 174（每发 300）、无太阳帆；旧 `final/shots/massdriver-window.png` 为无效图已废弃）。小残留：顶部自绘状态行不渲染（不阻塞）。
11. **质量驱动器功能（#11）**：去俯仰/太阳帆/戴森云检查；发射配置货物、**每次 = 1 个堆叠**；终点 = 选中物流塔；减速网可被分拣器/filler 填入；2706 堆叠 30、减速网堆叠 200。实机：`sail=0` 发射、货 374→74、目标塔 +300、30s 节拍。
12. **物质重组炉无限科技 + 增产剂（#12）**：新增 `1982 物质重组速度`（每级 +10% 加算、上限 10000 级 = 1001×，成本对标原版 3904 首级/每级 14.4M）；增产剂按 `Cargo.accTableMilli` 提速；`MRFN` 存档 v2（v1 兼容）。**终验 PASS（实机）**：Lv0 `科技=0级 1.00×` → `unlocktech 1982` 后 `10000级 1001.00×`，剩余输入瞬间转化（输出 1→23、核心→0，<4s）；`insert 6189 8` 返回 `remainInc=1`（Mk.I≈1.25×）。说明：`unlocktech` 命令会把 curLevel 直接设 maxLevel（命令特性）。证据 `final/devout-reformer-20261130-010615.txt`。
13. **质量驱动器加入物流总控面板（#13）**：原版 `UIControlPanelWindow` 新增「质量驱动器」主分页（`typeFilter=128`），列表显示位置/目标塔/货物/减速网/发射次数，点击定位；自动点击/定位测试 PASS；**页签标题 Localizer 修复后未再实机截图 → 待验证（低风险）**，不写成 PASS。
14. **建筑放入快捷栏（#14）**：修复 `BuildIndex=815–819` 越界被引擎静默丢弃；运行期扫描全量 BuildIndex 找同分类空槽：2706→**300**(运输)、2713→**800**(COSMO/cat8)、2705→**500**、2710→**110**、2711→**111**；`buildmenu` 实证 5 座均进栏。
15. **6007 分子装配枢纽页签（#15）**：6007 以 `ERecipeType.None` 打开选择器 → 识别为通用机显示 **4 页签（物品/建筑/熔炼/化工）**，实机 `pickertab 3/4` 通过；未修改 DSP-MolecularHub 任何文件。
16. **矿脉名称改新矿名（#16）**：磁铁矿脉 / 黄铜矿脉 / 硅石矿脉 / 钛铁矿脉 / 石灰岩脉 / 烟煤矿脉（中英双语，运行时改 `VeinProto` 译文）。已知限制：天然铜与黄铜矿同属 Copper 类型 → 共享显示名，产物按 `productId` 区分。**终验 PASS**：`veins` 矿名自检 **6/6** 生效（磁铁矿脉/黄铜矿脉/硅石矿脉/钛铁矿脉/石灰岩脉/烟煤矿脉）；另 6180「来源」文案同步改为「黄铜矿脉（稀有）」。

### 对旧存档的影响

- 建造栏槽位变化，无存档风险；已建建筑/配方/科技不变。
- 2706 语义变化：不再吃太阳帆，发射「配置货物整堆叠」到选中物流塔；旧档自动按新语义工作。
- 科技/配方名称文案重写（含元素熔炉前缀）；`1982` 为新增科技，旧档未研究即 Lv0（1.00×）。
- `MRFN` 2705 段升级 v2，旧档 v1 自动兼容读取。
- 0.4.0 的四建筑删除/旧档实体清理逻辑保持不变（见 0.4.0 段）。

### 最终构建

- **DLL 690,176 B（0.5.0，含 #10 最后修复；旧 688,640 包作废）**；`icons` = 物品 82 / 科技 42 / 配方 142 / **缺图 0**；`buildmenu` 5 座建筑全部进栏（300/800/500/110/111）；`recipe 3/65`、`tech 1966/1981/1982` 数值符合口径。

### 仍存风险

- `2713 ↔ 1976` 元素熔炉链自锁（P1，仅记录，0.5.0 未改数据）。
- 2713 单产物输出上限 ≈100（引擎 Smelt 分支限制，设计口径 200 的已知偏差）。
- 加载整体 −5.9% 未达「≥50%」；剩余可压缩空间不在本 MOD。

---

## 0.4.1（2026-11-28）〔按用户 13 项反馈修复〕

> 本轮为「反馈修复版」：不改配方/物品数量，只修显示、布局、ID 与三处交互。

1. **合成器「太空战舰」**：150/151（太空战斗机-A/F 型）名字恢复正常，配方格位写死 **1704/1705**（第 VII 行第 4、5 列空格）。
2. **删除「制造」分页**：MOD 非冶炼配方（69 条）按 ID 顺序迁回物品/建筑页空格；熔炼页保留，同一配方不再跨页重复。
3. **电弧熔炉选择器只显示「熔炼」**：选择器改为按 `GridIndex` 页分组，单页时只显示该页名。
4. **机器配方选择器顺序与合成器一致**：按原格位摆放（保留空洞），不再挤满 112 格。
5. **新物品名称**：新增 `ProtoLocalization`（含看门狗）统一调用 `RefreshTranslation()`，物品/科技/配方名落地。
6. **矿物名称**：同上，磁铁矿/黄铜矿/钛铁矿/石灰岩/烟煤/陨铁 全部恢复显示。
7. **稀有铜**：6180 更名「稀有铜矿」+ 金色图标 + 「铜矿脉（稀有）」来源；1002 为「黄铜矿」占普通铜矿位。
   （独立稀有矿脉外观受引擎 `EVeinType` 固定枚举限制，见开发文档说明。）
8. **配方 ID 直接使用 8001–8216**（0.8.0 清理 起彻底删除映射层）。
9. **科技名称 + 图标**：41 项科技重绘为白色剪影（seedream），科技名全部显示。
10. **黎明引擎极点吸附**：建造 2710 时落点自动吸附到最近极点格点（`Features/PowerPlants.PoleSnapEngine`）。
11. **筛选界面**：物品选择器新增「MOD」页签，列出 82 件本 MOD 物品。
12. **质量驱动器窗口**：新增货/帆/目标信息行与「目标星球 → 目标物流塔」两级选择；2706 隐藏无意义的轨道控件。
13. **投递动画**：同星球投递改为飞行物品实体（抛物线飞向目标塔、落点入库）；跨星球保留太阳帆动画，目标星球已加载时补再入抛物线。

顺带修复：原版 6 条冶炼配方 `3615–3617` 列号越界（不显示）改为 `3701–3703`。

---
## 0.4.0（2026-11-26）· 用户第 2 轮 11 项反馈集中修复

> 本轮按用户 11 项反馈逐项处理：配方 UI 与选择器、删 4 座自建建筑、图标重绘、遗迹可见性、矿脉聚簇、死档自查。
> 版本号已统一 **0.4.0**（`manifest.json` / `DSP-MechDawn.csproj` / `MechDawnConst`）；本文件中的「已验证」只写**有实机或离线证据**的结论，其余标「待验证」。

### 按用户反馈逐项

**① 机器配方选择器只有两页、看不到全部冶炼配方**（用户决策 Q4：熔炉打开后**单页显示全部冶炼配方**）
- 接管 `UIRecipePicker`：`filter==Smelt(1)` 时按类型收集全部已解锁配方直接铺页（不再受原版 2 页/`GridIndex` 千位限制），`typeButton1/2` 变上一页/下一页。
- 实测：电弧熔炉 Type=1 **65 条单页**、翻页按钮置灰；制造台 Type=4 **170 条 2 页**（第一页 112 格满）；2713 元素熔炉**不接管**，保留页①Smelt/页②14 条专属。〔PASS〕

**② 熔炼页未收录全部冶炼配方、部分仍在物品页**
- 合成窗口新增「物品 / 建筑 / 熔炼 / 制造」**四页签**；第 3 页「熔炼」=`Type∈{1,20}` 且 `GridIndex≥1101`；第 4 页「制造」= MOD 其余配方；**第 1/2 页完全不碰**（保持原版）。
- 同时把 MOD 配方 GridIndex 全量移出原版页：`Type∈{1,20}`→**3xxx**（3101–3611，81 条）、其它→**4xxx**（4101–4513，69 条），原版 6 条冶炼配方只移到 3612–3617。
- 实测：熔炼页 **84** 条（已解锁 **79**）、制造页 **67**（已解锁 **65**）。〔PASS〕

**③ 建筑页第一行物品被挪位**
- 0.4.0 起第 1/2 页**完全不写入**（0.3.4 的清格/填格逻辑已移除），只增量填第 3/4 页。
- 实测：建筑页 62 格、首行为电力建筑（电力感应塔/无线输电塔/卫星配电站/风力涡轮机/火力发电厂/太阳能板/蓄电器/地热/微型聚变/能量枢纽/射线接收站/人造恒星/分子装配枢纽）；物品页 84 格、前 12 格全为原版 ID<1000。〔PASS〕

**④ 点击配方里的物品不能跳转到该物品的配方**
- 新增 `SetSelectedRecipe` 前缀：点「熔炼/制造」页方向的目标时切页并选中，其它配方走原版 1/2 页逻辑。
- 实测 3 例：`8034 水泥`→切熔炼页并选中；`8100 混凝土`→切制造页并选中；原版 `5 齿轮`→原版第 1 页选中。〔PASS〕

**⑤ 熔炼页与物品页配方重复**
- 第 1/2 页不写入 + 第 3/4 页分类互斥；实测三组跨页交集（page3∩page4、page3∩(page1∪page2)、page4∩(page1∪page2)）均为 **0**。〔PASS〕

**⑥ 删除破碎机 2701 / 焦炉 2702 / 电解槽 2703 / 单晶炉 2704 四座自建建筑，配方并入原版机器**
- 删除 4 条建造配方（8180–8183）；27 条配方类型合并：2701→制造台 `Assemble(4)`（14 条）、2702+2704→电弧熔炉 `Smelt(1)`（6+2 条）、2703→化工厂 `Chemical(2)`（5 条）；撤销自定义类型 22–25（`Core/CustomRecipeTypes.cs` 删除）。
- 玩家可获取物品 82→**78**（73 材料 + 5 建筑）；4 座建筑 ItemProto/模型保留为**旧档兼容壳**（`BuildIndex=0`、建造菜单不出现、建造配方已删、禁止新建）。
- 旧档已建实体清理：新特性 `Features/LegacyCleanup/`（`PlanetFactory.Import` 后置为主 + `NotifyFactoryLoaded` 后置兜底 + `AddPrebuildDataWithComponents` 前缀禁建）。
- 实测（夹具，旧构建 4 座 → 0.4.0 读档）：日志「删除 2701–2704 旧实体 4 个 / 旧预建造 0 个（不返还物品，失败 0）」、读档后 `entityCount=0`、再次载入无清理日志（幂等）。〔PASS〕

**⑦ 图标全部是默认图标 / 需要重绘**
- 125 张 80×80 PNG 全部用 `qwen-image-3.0-pro` 重绘：73 材料 + 9 建筑 + 41 科技（纯白扁平字形）+ `vein_1011` + `item_1011`；旧图备份 `_analysis\icons2\backup-old\`。
- 离线自检 125/125（尺寸 80×80、RGBA、科技 RGB 恒 255、覆盖率 8%–88%、无缺图/多余）。〔资源 PASS〕
- **「图标全默认」根因已定位**：插件目录缺 `Resources\`（只拷了 DLL），启动日志「未找到图标目录」后静默回退；README 安装步骤已加红字要求整目录部署，校验用 `icons` 命令。
- **游戏内验证（PASS）**：最终构建部署后 `icons` = 物品 82 / 科技 41 / 配方 142 / **缺图 0**；制造页与机器选择器实机截图可见新绘图标（`_analysis\acceptance-0.4.0\`）。

**⑧ 遗迹实体存在但 3D 模型不可见**
- 根因：遗迹注入挂在 `NotifyFactoryLoaded` 后置，此时引擎建模协程 stage 4（`CreateEntityDisplayComponents`）与 stage 8（GPU instance 同步）都已跑完，后写入的实体 `modelId` 恒为 0；原「临时置 `factoryLoaded=false`」的 hack 又跳过了显示端创建。
- 修复：新增 `Features/Relic/RelicDisplay.cs`——注入成功后显式 `CreateEntityDisplayComponents` + `GameMain.gpuiManager.SyncAllGPUBuffer()`，并校验 `modelId`/`prefabDesc`；工厂加载时 `RepairAll` 对旧档 `modelId=0` 遗迹补建显示端；极点 `LookRotation` 退化加兜底。诊断命令 `relicmodel` / `relicgoto`。
- **实机验证（PASS）**：`relicmodel` 显示 `105 6007 modelId=1 → 有模型（可见） lat=90.00°`、`106 2713 modelId=2 → 有模型（可见）`；`relicgoto 105/106` + `shot` 截图肉眼可见北极遗迹（`_analysis\worldgen-fix\v3-20261126-021123\shots\`）。

**⑨ 相当一部分原版配方在配方选择器/合成窗口消失**
- 根因：0.3.4 及更早 MOD 配方 `GridIndex` 落在原版物品页（1101–1603）与建筑页（2101–2114），按格写入把原版配方盖掉；且旧「熔炼页」会把 `Type=1` 从原页清掉。
- 修复：MOD 配方全部移出原版 1/2 页（3xxx/4xxx）+ 第 1/2 页不碰 + 原版 6 条冶炼配方只移页（37/57/60/61/63/66 → 3612–3617）。
- 实测：page1/2 内 `Type∈{1,20}` 配方数 = **0**，原版配方恢复；数据层审计确认「疑似误伤 **0** 条」。
- 残留（0.4.0 最终构建已清零）：`150/151` 由运行时 `ApplyVanillaGridFixups` 挪到 G1101/G1102，原版 `41/44` 恢复可见；`8118` 已从 G4310 移至 G4601，不再覆盖 PhotonStockExchange 的 `6010`；最终构建 `recipepages` 撞格 **0 组**。

**⑩ 地中海矿脉散乱，UB 蓝糖矿物应集中在出生点附近**
- 新增 `Features/Worldgen/VeinClusterPlanner.cs`：复刻原版 `GenerateVeins` 的「场→组→细胞」三层聚簇（8 细胞/簇、6/0.85/0.2 常量、贴地校验），同类矿组集中在同片矿场；`1014 光栅石` 设为近出生点矿种。
- 实测（v3 新档）：**14 组 / 112 细胞**、储量与设计表一致、**最大簇半径 5.0 m**（原版 2–8 m 量级；旧实现散落 ±34 m）；**1011/6180/1016 离出生点 14.8–35.2 m**。〔PASS〕
- 1014 光栅石就近（最终构建复验 PASS）：近出生点候选扩为 8 半径 × 17 方位全向扫描 + 陆地校验兜底后，`veins` 实测 1014 离出生点 **32.9 / 31.2 m**（簇半径 4.7 / 3.9 m），其余组 3.1–5.3 m。

**⑪ 自查是否有「没有获取来源的物品」防死档**
- 只读审计 `_analysis/item-source-audit/report.md`：MOD 物品「无来源且非设计有意」**0**；旧档兼容壳 4 个（P2）、历史工艺记录 1 个（P2）；科技解锁/前置悬空 0；配方输入无来源 1 项（1015 刺笋，仅影响原版替代配方 35）。
- **P0 实证并修复**：原版 `1099 沙土` 是引擎特例（`kSoilPileId=1099`，永不进背包），被 `8071 城市矿山`、`8100 混凝土` 当输入 → 6160/6161/6184/2710/2711 永久不可得。已改：`8071` 沙土×10 → **尾矿×10**（+水×5）；`8100` 沙土×2 → **石英砂×2**。数据层已无 1099 作为配方输入/输出。〔PASS〕
- **P1 仅记录**：`2713 ↔ 1976` 元素熔炉链自锁（1976 研究材料=遗迹拆的 2713；2713 建造配方又需 1976），按 Lead 决策不改数据，已写入设计/开发文档风险表。

### 数据与工程变更

- **GridIndex 全量重映射**：150 条 MOD 配方写入 3xxx/4xxx（脚本 `_analysis/data-fix/remap_gridindex.py`，映射表 `gridindex-remap.md`）；原版 6 条冶炼配方用 `VanillaGridMoveIds/VanillaGridMoveGrids` + `Injector.ApplyVanillaGridMoves()` 只移页（不新增 `RecipeEditDef`，避免 `EditRecipe` 覆盖原版内容）。
- **计数**：材料 73 / 建筑 ItemProto 9（5 可建造 + 4 兼容壳）/ 玩家可获取 78；MOD 配方 142（Type1 67、Type2 23、Type4 45、Type15 1、Type20 6）+ Edits 12 = 总表 154；科技 41；文案 281 条 / 429 键。
- **停用**：MOD 5 条（8002/8003/8035/8037/8042）+ 原版 32（`GridIndex=0`、`Handcraft=false`、原型保留）。
- **离线自检**：`_analysis/data-fix/selfcheck.py` 0 失败（计数/类型/GridIndex 唯一/科技悬空/文案键/代码不变量）；xlsx 已同步（备份 `_recovery/xlsx-backup/`）。
- **调试命令**：新增 `veins`、`relicmodel`、`relicgoto`、`recipepages`、`auditrecipes`、`uitab`、`picker`、`pickeropen`、`pickerclose`、`jumptest`、`tabs`、`unlockalltech`；`btypes`/`smelt`/`tabs` 适配四页签与 3xxx/4xxx。

### 对旧存档的影响（重要）

- **旧档已建的 2701–2704 会被直接删除、不返还物品**：读档或星球工厂加载完成时由 `LegacyCleanup` 清理（幂等）；它们上面的 27 条配方已并入原版制造台/电弧熔炉/化工厂，请在原版机器上重放。
- **原版配方页恢复，MOD 配方改到第 3/4 页**：旧档里在「物品/建筑」页找 MOD 配方的习惯要改；原版配方（含 37/57/60/61/63/66 冶炼）已回到合成窗口第 1/2 页或第 3 页。
- **图标换新**：125 张全部重绘；旧图备份不随包发布。若仍见旧图标，先检查 `Resources\icons` 是否完整部署（见 README 安装第 5 条）。
- **1099 死档修复**：旧档里未完成的城市矿山/混凝土产线，读档后输入按新配方（尾矿/石英砂）执行，原有 1099 库存不会进背包（引擎特例）。
- 0.3.4 及更早存档：遗迹会北迁一次（不返还拆除物品）、星球名「极寒冻土/飓风石林」清理回原版「<星名> - N号星」（详见 0.3.4 段）。

### 已验证（0.4.0 本轮）

| 项 | 结论 | 证据 |
|---|---|---|
| 合成窗口四页签 | PASS（84 / 62 / 84(79) / 67(65)，交集 0） | `_analysis/ui-fix/EVIDENCE-task5.md` + `run1/tabs_dump.txt` |
| 机器配方选择器 | PASS（熔炉 65 单页 / 制造台 170 两页 / 2713 不接管） | `run1/devout-picker-dump*.txt` |
| 点击配方物品跳转 | PASS（3 例） | `run1/devout-jumptest.txt` |
| 旧档 2701–2704 清理 | PASS（4/4 删除、幂等） | `_analysis/data-fix/live-legacy-test-report.md` |
| 数据层离线自检 | PASS（0 失败） | `_analysis/data-fix/selfcheck-report.md` |
| 地中海矿脉聚簇 | PASS（14 组/112 细胞、最大簇半径 5.0–5.3 m） | `_analysis/worldgen-fix/v3-20261126-021123/run.log`、`_analysis/acceptance-0.4.0/devout-lead-final2-*.txt` |
| P0 1099 死档 | PASS（离线，已无 1099 配方输入） | `_analysis/item-source-audit/report.md`、`data-fix/README.md` |
| 遗迹模型可见性 | **PASS**（105 `6007 modelId=1`、106 `2713 modelId=2`，北极截图可见） | `_analysis/worldgen-fix/v3-20261126-021123/` |
| 1014 光栅石就近 | **PASS**（离出生点 32.9/31.2 m） | `_analysis/acceptance-0.4.0/devout-lead-final2-*.txt` |
| 图标游戏内显示 | **PASS**（`icons` 缺图 0；制造页/选择器截图可见新图标） | `_analysis/icons2/report.md`、`_analysis/acceptance-0.4.0/` |
| 配方同格覆盖 | PASS（150/151→1101/1102，8118→4601，撞格 0 组） | `_analysis/acceptance-0.4.0/devout-lead-final2-*.txt` |

---

## 0.3.4（2026-11-16）· 配方隔离 / 熔炼页签 / 遗迹北迁 / 主题收尾

> 本轮把上一轮「已实现未部署」的 4 项功能部署并实机验证，同时修复 0.3.3 之前遗留的两个体验问题（遗迹位置、主题错配）。

### 配方隔离：4 座自建建筑改用专用配方类型

- 2701 破碎机、2702 焦炉、2703 电解槽、2704 单晶炉不再复用原版 `Assemble/Smelt/Chemical` 类型，改为独立自定义类型 **22/23/24/25**（`Core/CustomRecipeTypes.cs`）；`assemblerRecipeType` 与配方 `Type` 同步改写。
- 效果：每台机器只显示自己的配方（破碎机 14 / 焦炉 6 / 电解槽 5 / 单晶炉 2），不再混入原版配方。
- 2705 物质重组炉仍为 21、2713 元素熔炉仍为 20，原版配方 `Type` 一律未改。

### 「熔炼」独立标签页（合成窗口第 3 页）

- 合成窗口新增「熔炼」页签（克隆原版第 2 个标签按钮，无新美术）；`Type∈{Smelt(1), 元素熔炉(20)} 且 GridIndex>=1101` 共 **76 条**熔炼配方从原第 1 页移入该页（62 条本 MOD 新增 + 6 条原版 + 8 条 Type20 改造；旧的「85 条」口径含已停用的 `8003/8035/8042` 与改用建筑专用类型的 6 条）。
- 配置 `Features/EnableRecipeTabs`（默认开）可一键回到原版行为；不再往原页显示熔炼配方。

### 遗迹位置：北极点 + 旧档自动北迁

- 0.3.3 及更早把遗迹刷在出生点附近（实测纬度 −8°~−14°），玩家在赤道侧看不到。新逻辑：候选点 = **极点本身** → 极点附近螺旋（≤14°，90 个候选）→ 出生点螺旋兜底。
- **旧档自动迁移**：工厂首次加载时，若目标星球上只有 1 座同 ID 遗迹且纬度 < 80°，删除旧实体（**不返还物品**）→ 清标志位 → 在北极点重新注入并重写标志位。多座同 ID 时不迁移（无法区分玩家自建），只记警告。
- 注入日志新增「位置纬度/经度」，`solar` 命令可直接看 `lat≈+90°`。

### 星球主题收尾（不再改名）

- **不再给星球改名**：星球显示名保持原版「<星名> - N号星」；「飓风石林 / 极寒冻土」作为**星球类型**通过主题选择实现。
- 主题必须按**本地化后的名字**匹配（游戏更新后 `ThemeProto.DisplayName` 仍是旧键：17=黑石盐滩、19=飓风石林、24=极寒冻土、20=猩红冰湖、18=樱林海）。
- 显式优先：第 5 轨（冰原）命中「极寒冻土」+6000、第 6 轨（石林）命中「飓风石林」+6000；找不到时退回类型/温度/矿数评分，不阻断开局。

### 调试命令（DevConsole，新增 10 条）

- `solar`（母星系 6 轨 + 遗迹坐标纬度）、`relic`（模板/标志位/本会话注入数）、`vein <产物ID>`（矿脉名与图标）、`themes`（主题 ID/键/译名/类型/分布）、`openui tech|inventory|replicator`、`selecttech <科技ID>`、`tr <键>`（查本地化实际文本）。
- 本轮新增取证命令：`btypes`（各建筑配方类型与可选配方数）、`smelt`（熔炼页分类器命中/已解锁/页签注入状态）、`tabs`（程序化切页并 dump 第 1/2/3 页实际槽位，验证「第 3 页只含熔炼、第 1 页不再出现」）。
- `icons` 增加原版复用物品 1011 与矿脉图标统计；`item <ID>` 增加燃料字段输出（fuelType/reactorInc/descFields/miningFrom）。

### 科技研究材料补齐（0.3.4 关键修复）

- 审计发现 40/41 条 MOD 科技的 `TechProto.Items/ItemPoints` 为空 → 游戏「机甲研究」路径会对空材料科技**零消耗加研究点**（等价免费研究），科技树退化。
- 已按原版 315 条科技数据推导补齐：按阶段使用**累计矩阵**（能量=6001,6002；结构=+6003；信息=+6004；引力=+6005；宇宙=+6006），`ItemPoints` 按 `HashNeeded` 档位 20/20/12/10；`1976 元素熔炼` 保持手搓（`Items={2713}`、`ItemPoints={100}`、`IsLabTech=false`，1 件点满）。
- 矩阵组合为推导值（v2.0 设计/总表只给 `HashNeeded`），后续可按实际产线节奏调整数据，无需改代码。

### 其它修复

- **2706 功率**：默认改为工作 **30 MW** / 待机 **1 MW**（`MassDriverWorkPowerMW=30`，0=回退原版 1.8MW），与设计 §8.3 一致。
- **2705 UI**：补「只读映射表」（装配器窗口 `transferTipText` 显示前 8 对 + 总对数）。
- **`loadplanet` 调试命令**：改为分帧加载（`Load()` 异步建模完成后再 `LoadFactory()`），修复 `bodyObject` 未建好时的 NRE。
- **旧档星球改名清理**：`GameData.Import` 后置 + `GamePrefsData.EarlyRestore/Restore` 两个后置，把旧版本写入的 `overrideName`（极寒冻土/飓风石林）清空并同步删除 prefs 里的 key，显示名恢复原版「<星名> - N号星」（否则 Restore 会把旧名重新写回）。
- **遗迹标志位可读**：`RelicSaveFlags.TryRead` 改为**尾窗 64KB 倒扫 MDLR + 结构校验**——存档尾段现在同时有品质系统/世界生成/本 MOD 三段，按「流当前位置」读会撞到别的 MOD 段头（实测「写得出、读不回」）；修复后实测读到 `ruin_2713@106, ruin_6007@105`。
- **2706 旧配置迁移**：老 cfg 里 `MassDriverWorkPowerMW=0`（旧默认=原版 1.8MW）会在启动时自动迁移为 30MW 并保存；需要保持原版功率请显式改成 -1。

### 对旧存档的影响（重要）

- **27 条配方需改选机器**：旧档里选在 2701–2704 上的配方，因这 4 台机器已改为专用类型，读档后会显示「缺少配方」；把这 27 条配方改选到对应新机器即可恢复生产（原版制造台/熔炉不受影响）。
- **遗迹会移动一次**：旧档首次加载时，5 号星（极寒冻土）的 6007 与 6 号星（飓风石林）的 2713 会从出生点附近迁到北极点，且不返还拆除物品；迁完后标志位重写，之后不再移动。
- 星球名不再被 MOD 覆盖；已有存档里由旧版本写入的显示名可能会随重建恢复为原版名。
- 主题变更会按存档 `MDWG` 标记重建 6 轨；矿脉/地形仍以存档工厂数据为准。

### 已验证（本轮实机，2026-11-16）

- **主题（PASS）**：日志 `第 5 轨 主题 → 24（极寒荒漠/极寒冻土）`、`第 6 轨 主题 → 19（三色荒漠/飓风石林）`；`solar` 实测 theme=24/19，`themes` 复核译名一致。
- **不改名（PASS）**：读档后 `solar` 显示 `display=房宿四 - 5号星 / 6号星`；启动日志 `清除旧档星球改名：planet 105「极寒冻土」→「房宿四 - 5号星」`（且已挂 `GamePrefsData.EarlyRestore/Restore` 后置，避免旧名被 Restore 写回）。
- **遗迹北迁（PASS）**：`loadplanet 105/106` 后 `solar` 显示两座遗迹 `pos=(0.0,202.3,0.0)/(0.0,201.4,0.0) lat=90.0° lon=180.0°`；`relic` 标志位 `ruin_6007@planet105, ruin_2713@planet106`；重启后尾窗扫描可读回 2 条。
- **配方隔离（PASS）**：`btypes`：2701→22（14/14）、2702→23（6/6）、2703→24（5/5）、2704→25（2/2）、2705=21、2713=20。
- **熔炼页（页签/数量 PASS）**：截图确认合成窗口出现「物品/建筑/熔炼」3 页签、重开保持；`smelt` 分类器命中 **76 条**（62 新增 + 6 原版 + 8 条 Type20 改造）；`tabs` 命令（自开窗、程序化切第 1/2/3 页并 dump 槽位）已实现，最终实机确认被外部脚本反复杀进程干扰未取得输出——页面内容的鼠标点击回归需人工 10 秒确认。
- **科技研究材料（PASS）**：`tech 1905` labTech=true items=[6001,6002] pts=[20,20]；`tech 1976` labTech=false items=[2713] pts=[100]；游戏内研究面板实证 1905 消耗 2 种矩阵×16 + 3000 研究点（不再免费完成）。
- **2706 功率（PASS）**：`item 2706` 显示 `workEnergyPerTick=500000`、`idleEnergyPerTick=16666`（=30MW/1MW）；旧配置 0 已自动迁移。
- **其它**：`icons` 缺图 0（物品 82 / 科技 41 / 配方 146 / 原版复用 1 / 矿脉 1）。

---

## 0.3.3（2026-11-16）· v1.12 数据落地（玻璃 / 煤化工 / 铁矿分级）

### 新增配方与物品（P1 + P2）

- **玻璃三步链**：`8203` 球磨石英粉 → `8204` 熔融玻璃 → `8205` 玻璃成型；原版 `57 玻璃` 不动（新链是效率路线）。新增物品：石英粉、熔融玻璃。
- **煤化工三步链**：`8206` 煤转焦炭（两产物：焦炭 + 焦炉煤气）→ `8207` 急冷制合成气 → `8208` 合成气蒸馏（氢 + CO₂）；停用旧的三产物 `8042` 与两步氢路线 `8037`。新增物品：合成气。
- **铁矿分级五步链**：`8209` 筛分分级（**3 产物**：铁精矿 + 2级铁 + 3级铁）→ `8210` 二次破碎 → `8211` 冲击破碎 → `8212` 球磨制粉 → `8213` 水力分级（流体进出）；停用 `8002/8003`。新增物品：2级铁、3级铁、铁矿尘、铁浆、铁泥浆。
- **`8004 高炉炼铁` 输入改为铁浆×4**（原为铁精矿/烧结矿路线）。
- 计数：材料 65 → **73**（物品总数含 9 建筑 = 82）；MOD 配方 135 → **146**（含 12 条原版改造 = 总表 158）；科技 41 / 建筑 9 不变。
- 停用清单（原型保留、`GridIndex=0`、`Handcraft=false`）：`8002`、`8003`、`8035`、`8037`、`8042`；原版 `32` 仍停用。

### 实机验证

- 11 条新配方逐条验证产出；`8209` 实机产出 `[3,3,3]`，确认 DSP-RecipeSlots 的多产物生效；`8213` 验证了流体进料/产出。
- 硬前置 `DSP_RecipeSlots 1.2.0` 必需（>6 原料 / >2 产物的容量上限突破）。

---

## 0.3.2（2026-11-16）· 五项实机缺陷修复

- **遗迹不生成（根因：装了 Nebula 被误判为联机）**：原实现用「是否安装 Nebula」当多人判据，装了 Nebula 的单人存档也跳过注入。改为反射探测**会话状态**（`IsInMultiplayerSession` 等标志），探测不到按单人处理照常注入。
- **第 6 轨遗物星命名**：显示名改为「飓风石林」、第 5 轨「极寒冻土」（0.3.4 起改为**不做改名**，由主题实现）。
- **可燃冰 → 陨铁补全**：只改文本不够，`HeatValue`/`FuelType`/`ReactorInc`/`DescFields` 必须一起归零，并**重建 `InitFuelNeeds()`**（`Core/VanillaItemCompat.cs`）；新增 `item_1011.png` 与 `vein_1011.png`。
- **289 条物品与科技描述实装**、41 项科技图标改为原版**白色字形**（对照原版单色扁平风格）。
- 新增 7 条调试命令：`themes`、增强版 `solar`（含遗迹纬度/经度）、`relic`、`vein`、`openui`、`selecttech`、`tr`。

---

## 0.3.1（2026-11-15）· v1.12 开发案合并 + 全量自定义图标

> 本轮改**设计文档与数据表**，并落地**图标管线**（代码）；`Data\Generated*.cs` 的 v1.12 配方/物品仍未实现。

### 自定义图标（115 张 + 8 张预留）

- **覆盖**：65 个材料、9 座建筑、41 项科技共 **115 张**图标全部改为自绘；另**预留** v1.12 新增 8 个物品（运行期 `6172–6179`）的图标，等 `Data\Generated*.cs` 落地即可直接生效。
- **画风**：统一为「半写实绘制 3D 道具、单主体居中、暖主光 + 冷轮廓光、纯黑背景」，与 DSP 原版物品图标同一路数；针对本作 UI 深色底做了**边缘补光 + 轮廓外发光**，避免深色矿石/黑沥青类图标糊在背景里。
- **尺寸**：**80×80**（`IconSet.kIconSize`），不是随便定的——`IconSet.Create()` 用 `Graphics.CopyTexture(..., 80, 80, ...)` 按 80 像素从 `iconSprite.texture` 左下角截图集，非 80 尺寸会被裁错位（皮带/货物图标会花）。
- **实现**：`Core\CustomIcons.cs` 从插件目录 `Resources\icons\{key}.png` 读 PNG → `Texture2D.LoadImage` → `Sprite.Create` → 反射写 `ItemProto._iconSprite` / `TechProto._iconSprite`（这两个类的 `iconSprite` 属性直接返回该私有字段，写入即全局生效）；配方图标跟随产物，写 `RecipeProto._iconSprite`，所以**配方选择器/图鉴与背包一致**。
- **失败降级**：缺图或反射失败只回退原版图标并打一条日志，不影响加载；启动日志打印 `[图标] 自定义图标已应用：物品 74 个 / 科技 41 个 / 配方 135 个；缺图 0 个`。
- **安装变化（重要）**：`Resources\icons\` 必须与 `DSP-MechDawn.dll` 一起拷进 `BepInEx\plugins\DSP-MechDawn\`；只拷 DLL 会全部回退原版图标（日志会提示「未找到图标目录」）。
- **自检命令**：DevConsole 新增 `icons`，打印已应用数量与若干原型的实际 sprite/纹理名，用于确认反射是否真的生效。

### 文档与数据表

- **两份 v1.12 提案合并为唯一口径**：`开发文档\机械黎明-总设计-v1.12.md` = 文案库版（§23）+ PY 借鉴版（§24，含 `DSP-RecipeSlots` 硬前置）；同步 `开发文档\机械黎明-配方科技总表-v1.12.xlsx`（`文案库` 工作表 289 条）。
- **精简废弃内容**：v1.0–v1.11 逐版变更记录压成 §0.1「历史变更摘要」（20 行）；移除 3 条作废决策项与 4 条已解决开放问题；顶层 9 段历史状态收拢为 1 段 + 1 行历史指针（正文 3949 → 4044 行，但历史叙述减少约 200 行，同时新增 §24 十章与 19 条文案）。
- **补全中英文案**：新增 8 物品（`6172–6179`）+ 11 配方（`8203–8213`）双语 `Description`；`8004 高炉炼铁` 因输入改铁浆、`6101 铁精矿` 因磁选停用各改写一句；`6102 烧结矿` 标注为孤儿物品（号位保留）。
- **计数（目标值，代码尚未实现）**：MOD 配方 135 → **146**（停用 5 + 新增 11；含 12 条原版改造 = 总表 **158**）；材料 65 → **73**（物品总数含 9 建筑 = 82）；科技 41 / 建筑 9 不变。

**下一轮**：把上述 11 条配方与 8 个物品写进 `Data\Generated*.cs`（P1 玻璃+煤 → P2 铁），停用 5 条旧配方，并把 289 条文案灌进 `GeneratedText.cs`，随后实机回归（图标已就绪，无需再补图）。

---
## 0.3.0（2026-11-15）· PY 配方树借鉴 + RecipeSlots 硬前置

> 说明：本轮**只落设计文档与前置声明**，`Data\Generated*.cs` 的配方生成与实机回归在下一轮（P1 玻璃+煤，P2 铁）。因此下文的配方/物品数量是**目标值**。

### 新增硬前置 `DSP_RecipeSlots 1.2.0`

- `manifest.dependencies` 增加 `Star4wish-DSP_RecipeSlots-1.2.0`；`Plugin.cs` 增加 `[BepInDependency("star4wish.dsp.recipeslots", HardDependency)]`。
- 新增 `Core\RecipeSlotsCompat.cs`：启动探测插件是否加载、版本号，打印 `[前置检查] DSP-RecipeSlots 已就绪 v…`；提供 `SupportsWideRecipes` 供内容层判断。探测失败只打 error 指引，不抛异常。
- **为什么是硬依赖**：引擎把容量写死——`UpdateNeeds` 只写 `needs[0..5]`、`PlanetFactory.InsertInto` 装配器分支只比对 `requires[0..5]`（**第 7 种原料彻底收不到，属功能坏**）；产物槽 2 个、`UIRecipeEntry` 图标 `if (num >= 7) break`（**属 UI 残**）。装它之后 >6 原料与 >2 产物才真正可用。

### 设计文档 v1.12（`开发文档\机械黎明-总设计-v1.12.md`）

- 新增 **§0.11 变更记录**、**§23「PY 配方树借鉴与矿物链重构」**（23.1–23.10）、§22.7 依赖表、§17.1 号段、附录 E.1 的 **M5'** 验收段、目录条目与顶部状态行。
- 借鉴 4 段（替换现役）：A 石英熔融→玻璃（替 `8035`）、B 煤→焦炭→合成气→氢（替 `8042`/`8037`）、C 铁矿分级+湿法分级（替 `8002`/`8003`，并改 `8004` 输入为铁浆）、D 尾矿闭环（P3 预留）。
- 号位：物品 `6172–6179`（运行期 `6172–6179`）、配方 `8203–8213`（运行期 `8203–8213`）、**零新增科技**（全部挂 `1905/1907/1910/1911/1912`）。
- 数据依据：`_analysis\py-port\out\chains-for-mechdawn.md`（PY 六链逐步表 + 4 候选）、`_analysis\mechdawn-py\rework-baseline.md`（现役链盘点 + 代码硬引用 + ID 预算）。

### 两个已记录的副作用（实现时必须处理）

1. **`2713` 页①会吸纳全部 `Type=1` 新配方**：新增的玻璃/焦化冶炼配方会出现在元素熔炉页①（这是期望行为，但需在 README 说明「白糖期可用 2713 4× 跑玻璃/焦化」）。
2. **`2705` 后继链顺移**：新增 8 个物品插在运行期 `6172–6179`，按「物品 ID 升序取后继」的映射会让该区间及下游目标整体顺移；旧档转化目标会变（§21.4 已声明的副作用）。

---
## 0.2.1（2026-11-11）· 启动崩溃修复（配方 ID 越界）

### 根因

引擎 `IconSet.Create()` 内部固定分配

```csharp
recipeIconIndex = new uint[12000];
...
recipeIconIndex[recipe.ID] = ...;     // ← 按配方 ID 直接下标
```

早期版本曾用旧文档号，导致 `IndexOutOfRangeException`（ErrorAnalyzer 浮层/卡加载）以及 `short recipeId`、`signalIconIndex` 越界；0.2.1 起改为运行期 ID，0.8.0 清理已彻底删除映射层。

### 修复

- **配方 ID 直接使用 `8001–8216`**：满足 `IconSet.recipeIconIndex`（<12000）、装配器/蓝图 `short`（<32767）；科技解锁、DevConsole、自检统一使用运行期 ID。
- **LDBTool 旧配置自愈**：`Core/LDBToolIdCompat.cs` 在注册前纠正旧配置里残留的旧文档号 ID，保证运行期 ID 不被改写；0.8.0 清理后不再依赖映射层。
- 若仍看到旧报错浮层：完全退出游戏后重开一次（配置/缓存清理在启动时生效）。

### 兼容性（重要）

- **0.2.0 及更早的存档/蓝图不要再用**：其中记录的配方 ID 是旧的文档号/占位符，升级后机器会显示「无配方」。请开新档；数据、科技、配方内容本身没有变化。
- `LDBTool.CustomID.cfg` 中本 MOD 的条目会被自动纠正；玩家无需手工改配置。

### 已验证（实机）

- 启动：Player.log 中 `IconSet` / `IndexOutOfRange` / `OverflowException` / `OutOfMemory` 均为 **0 次**；游戏正常进入主菜单并可开新档。
- 运行期 ID：日志 `Add 8001 … to RecipeProtoSet`（135 条全部 80xx，46xx=0）；`recipe 8174` 返回运行期 `8174`；科技 1976 解锁列表为 `8185,1,2,3,4,17,34,59,65,8163,8164,8174,8175,8176,8177`。
- 功能：2713 用 `8174` 配方正常生产；`save t5` → 重启 `AutoLoadSave=t5` → `assembler` 恢复 `recipeId=8174` 与产出缓冲，无任何异常。
- 世界生成 `MDWG` 标记、容器段 `MDSE`、2705/2706 存档恢复沿用 0.2.0 已验证结果。

---
## 0.2.0（2026-11-10）· 首个内测完整版

相对内部原型 0.1.0，本轮按总设计 v1.11 把剩余硬契约补齐并完成实机回归。

### 新增 / 补齐

- **元素熔炉 2713（§10）**
  - 物理接口按 §10.5 收敛为 **2 个（1 进 1 出）**：`slotPoses` 从克隆源 12 个裁到 2 个，日志会打印两点位置/朝向。
  - **配方两页 UI（§10.6）**：页① = 全部已解锁 `Smelt` 熔炉配方（原版路径，零反射）；页② = 14 条专属 `Type=20` 配方（`GridIndex 2101–2114`）。
  - 输入缓冲**每类 100**（`UpdateNeeds` 后置）；输出缓冲走 Smelt 上限分支（双产物合计 ≈200、单产物 ≈100，单产物 200 为已知偏差，见 §10.9 备选）。
  - 专属配方自检 10→14 条；新增「14/14 是否都在第 2 页」核查日志。
- **质量驱动器 2706（§12）**
  - **存档持久化**：`FactorySystem.Export/Import` 私有段（magic `MDRV` v1）保存每台机器的帆/货/目标/模式/冷却/待发/网记账，读档按星球 + 实体恢复；旧档安全回退。
  - **取回**：玩家/分拣器可从 2706 取回未发射的帆与货物（`pick <eid>` 可验）；待发射时先取消再退帆。
  - **拆除返还**：正常拆除与瞬间拆除都会把帆/货退回玩家背包（满则掉落）。
  - **诚实化**：删除「机械兜底伪发射」，只在 `fired` 上升沿或 `bulletCount` 归零（真出膛证据）时交付；等不到窗口只告警并保持 `LaunchBlocked`，超时全额退帆，不再伪造成功。
  - 修正 DevConsole/异常蓝图摆位下 `localRot` 本地 Y 与地表法线偏差导致的仰角判定失真（只校正瞄准判定，不旋转模型）。
- **黎明之光 2711（§11.5）**
  - 极点建造拦截补齐到 **8 个补丁点**：`BuildTool_Click/_Path/_Inserter/_Addon.CheckBuildConditions`、`BlueprintPaste.CheckBuildConditions`、`BlueprintPaste.CheckBuildConditionsPrestage`、`BuildPreview.conditionText`、静态 `BuildPreview.GetConditionText`。
  - 极点唯一性同时扫 `entityPool` 与 `prebuildPool`（堵「同极点连点两次」），南北极各限 1 座。
- **世界生成（§6.2 / §22.8⑦）**
  - 新增 `RareVeinPolicy`：**稀有矿只在地中海类型星球生成**，其他星球（含其它星系）在生成阶段移除稀有矿、保留全部普通矿；出生星球仍按 §6.5 注入 14 组 / 112 细胞 / 806,800 珍奇矿。
  - 判定依据（主题分布 / 星球类型 / 名称关键词）写入日志，便于排查。
- **存档兼容（本轮实机回归发现并修复的两个 P0）**
  - **工厂级私有段容器化（`Core/FactorySaveSection.cs`，magic `MDSE`）**：2705/2706 原先各自在 `FactorySystem.Export/Import` 尾部追加私有段，补丁注册时机不同导致导出顺序与导入顺序不一致 → 读档字节流错位（`GameStatData.Import` 抛 `OverflowException`/`OutOfMemoryException`、卡在 `GameMain.isNull`）。现改为唯一容器段：Export 按固定顺序写、Import 按 featureMagic 派发（与顺序无关），单段异常隔离、长度/数量上限保护。
  - **世界生成读档重建（`Features/Worldgen/WorldgenSaveFlag.cs`，magic `MDWG`）**：存档里的银河是「固定 6 轨」布局，但读档时世界生成原本跳过重建，`UniverseGen.CreateGalaxy(gameDesc)` 生成的是原版 4 行星布局 → `galaxy.ImportRuntimeData` 按 astroId 找不到 105/106 → 跳过读取 → 字节流错位 → 同样坏档。现改为：`GameData.Export` 尾部写 18 字节世界生成标记，`GameData.Import` 前缀尾窗扫描该标记并**按标记重建同一套固定 6 轨**（新版没有标记的原版旧档仍保持旧行为，零影响）。
  - **配方 ID 序列化**：历史占位符兼容层已于 0.8.0 清理 删除；现代码直接使用 `8001–8216`。旧说明：本轮实机修正：Import 解码补丁必须用 `HarmonyPriority(Priority.First)`（HarmonyX 后置按优先级数值升序执行，LDBTool 的 600 会先把占位符当无效配方清空）。
  - **实测结果**：新档 → 建 2713（配方 8174）+2705+2706 并投入物料 → `save t4` → 重启 `AutoLoadSave=t4` → 成功进游戏；`assembler` 恢复 `recipeId=8174` 与 `produced`；`reformer` 恢复输出缓冲 2002×8；`drivers` 恢复帆=10/货物=1101×20；遗迹按实体存在判重不重复注入。
- **数据修正（以总表 v1.11 为准）**
  - 8180–8184（前五座建筑）与 8189–8198（单极替代）恢复 `Handcraft=true`；8096/8097/8098 三条开局配方按 §6.1 设为手搓。
  - 科技 1967 解锁补 8122/8123/8124；1914 补 8057；1921 补 8030。
  - 新增「配方 → 科技 UnlockRecipes 闭环」：新档研发对应科技后，单极替代与漏收配方可正常解锁（此前只在读档时被 LDBTool 补丁补上）。
  - 原版改造 57（玻璃）恢复手搓（原版即为可手搓）。
- **开发工具**
  - DevConsole 命令目录改为「配置 → 环境变量 `MECHDAWN_DEV_DIR` → 插件目录 `_dev`」，不再硬编码某台机器的路径。
  - 新增开发命令：`save <名>` / `load <名>` / `remove <eid> [0|1]` / `station <eid>`；`tickdebug` 同时统计串行与并行工厂 tick。

### 对旧存档的影响（重要）

- 本 MOD 自 0.1.0 起就改写了原版配方（类型/原料/解锁科技），**旧档里正在跑被改原版配方的熔炉/制造台需要拆掉重放**；
  改类型的 8 条（`1/2/3/4/17/34/59/65` → 元素熔炉专属 `Type=20`）影响最大。
- 元素熔炉 2713 的接口由「克隆源原样」改为 **2 接口**：旧档里已建成的 2713 建议拆掉重建（投料/取货逻辑不看插槽索引，不拆也能跑，但分拣器连线高亮可能缺失）。
- 质量驱动器 2706 新增存档段；旧档首次保存后自动补齐。旧档里已存在的 2706 缓冲为空属正常（旧版本本就不落盘）。
- 稀有矿规则只对**新宇宙**生效；本 MOD 不回溯删除旧档已有矿脉（§16.1 口径）。
- 移除配方 32（石墨烯高效）与煤相关配方：旧档对应产线需改线。

### 已知限制

- 2706 无自定义 UI（状态看日志/`drivers`）；目标塔自动选最近；物理上仍是单接口按物品 ID 分流；多人（Nebula）不承诺。
- 2713 单产物输出缓冲上限约 100（设计口径 200 的偏差），见 §10.9。
- 2713 配方选择器两页、2711 极点 UI 摆放/蓝图拦截、遗迹拆除返还：代码与规则层已验证，**尚未做一次真实鼠标 UI 回归**（`guardtest` 覆盖规则层）。
- 遗迹标志段与其它「存档尾部追加段」的写入顺序存在耦合：读取失败时有兜底（发现实体已存在会补写标志位、不重复注入），功能不受影响；后续可改为尾窗扫描。
- 61 个物品仍用原版近似图标占位；英文名 55 条回退中文；法语本地化未提供。
- 遗迹默认在检测到 Nebula（联机）时跳过（`Features/Relic.SkipInMultiplayer`，默认 true）。
- 成就/元数据：改原版配方可能导致部分成就判定异常，建议用测试档体验。
- **0.2.0 之前的内测存档不要再用**：旧档缺少 `MDWG` 世界生成标记与 `MDSE` 容器段，读档可能错位；请开新档。

### 验证环境

- DSP `0.10.35.29151` + BepInEx `5.4.17` + Doorstop `3.4.0` + CommonAPI `1.6.7` + LDBTool `3.0.3`
- 前置实测：DSP-MolecularHub `0.1.9`、DSPQualitySystem `0.19.3`、PhotonStockExchange `0.1.1`
- 实机回归：数据自检「缺失 0」；新档 6 轨重建；出生星球 14 组/806,800；非地中海稀有矿 0 组；2713 双页/2 接口/输入 100/4×；2710 四档燃料（30M/60M/120M/180M/tick）；2706 诚实等待与取回；遗迹注入与判重；配方 ID 存档兼容。

---

## 0.1.0（内部原型）

- 数据层：65 材料 + 9 建筑 + 135 配方 + 41 科技；原版 12 条配方改造（8 条元素熔炉专属化 / 10 条改挂 1981 / 2 条改原料 / 2 条描述）。
- 固定开局 6 轨星系；出生星球三片小矿 + 珍奇矿注入。
- 2713 元素熔炉（4× 速度 / 14 条专属）、2710 黎明引擎（燃料档位）、2711 黎明之光（10× 输出 / 极点限制雏形）。
- 2701–2706 建筑与配方入口；2705 物质重组炉转化机；2706 质量驱动器 M0 形态。
- 遗迹注入（2713 / 6007）与存档标志位；1976 手搓链路。
