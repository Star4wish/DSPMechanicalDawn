# 变更记录（CHANGELOG）

本文件记录《机械黎明 / Mechanical Dawn》的对外变更，重点是**对旧存档的影响**与需要玩家处理的动作。
完整设计口径见 `开发文档/机械黎明-总设计-v1.11.md`；实现细节见各 `Features/*/NOTES.md` 与 `IMPLEMENTATION-*.md`。

---

## 0.2.1（2026-11-11）· 启动崩溃修复（配方 ID 越界）

### 根因

引擎 `IconSet.Create()` 内部固定分配

```csharp
recipeIconIndex = new uint[12000];
...
recipeIconIndex[recipe.ID] = ...;     // ← 按配方 ID 直接下标
```

本 MOD 的配方此前直接使用文档 ID **46xxx** → 每次启动都抛 `IndexOutOfRangeException`（ErrorAnalyzer 报错浮层；部分环境下会卡在加载/退出，表现为「进不去游戏」）。
同一批 46xxx 还会撞上 `AssemblerComponent` / `BlueprintBuilding` 的 `short recipeId`（<32767）与 `signalIconIndex[recipe.ID + 20000]`（<60000）限制。

### 修复

- **配方运行期 ID 映射**：文档 `46000–46999` → 运行期 `8001–8198`（与物品 `45000–45098 → 6100–6197` 同一套做法）。
  - `<12000`：满足 `IconSet.recipeIconIndex`；
  - `<32767`：满足装配器/蓝图的 `short` 存档与蓝图格式；
  - 科技 `UnlockRecipes`、元素熔炉专属配方自检、DevConsole 命令都走同一映射；`recipe <文档ID>` 自动换算并在输出里同时显示运行期/文档 ID。
  - 不再需要「short 占位符」兼容层（`RecipeIdSerializationCompat` 已停用）。
- **LDBTool 旧配置自愈**：LDBTool 会把每个原型 ID 持久化进 `BepInEx/config/LDBTool/LDBTool.CustomID.cfg`（按原型名），旧版本已写入 `MechDawn_Recipe_46001_Name = 46001` 等值，会在注册时把映射覆盖回 46xxx。新增 `Core/LDBToolIdCompat.cs`（`xiaoye97.LDBTool.IdBind` 后置）强制纠正为映射值；已清理本机陈旧配置（同目录 `.bak-20261111` 备份）。
- 若仍看到旧报错浮层：完全退出游戏后重开一次（配置/缓存清理在启动时生效）。

### 兼容性（重要）

- **0.2.0 及更早的存档/蓝图不要再用**：其中记录的配方 ID 是旧的 46xxx / 20xxx 占位符，升级后机器会显示「无配方」。请开新档；数据、科技、配方内容本身没有变化。
- `LDBTool.CustomID.cfg` 中本 MOD 的条目会被自动纠正；玩家无需手工改配置。

### 已验证（实机）

- 启动：Player.log 中 `IconSet` / `IndexOutOfRange` / `OverflowException` / `OutOfMemory` 均为 **0 次**；游戏正常进入主菜单并可开新档。
- 运行期 ID：日志 `Add 8001 … to RecipeProtoSet`（135 条全部 80xx，46xx=0）；`recipe 46174` 返回运行期 `8174`；科技 1976 解锁列表为 `8185,1,2,3,4,17,34,59,65,8163,8164,8174,8175,8176,8177`。
- 功能：2713 用 `46174` 配方正常生产；`save t5` → 重启 `AutoLoadSave=t5` → `assembler` 恢复 `recipeId=8174` 与产出缓冲，无任何异常。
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
  - **配方 ID 序列化兼容（`Core/RecipeIdSerializationCompat.cs`）**：引擎 `AssemblerComponent` 与 `BlueprintBuilding` 用 `short` 存配方 ID；本 MOD 的 46xxx 配方会溢出。在装配器存档读写与蓝图读写边界做正数占位符映射（46xxx↔20xxx）。本轮实机修正：Import 解码补丁必须用 `HarmonyPriority(Priority.First)`（HarmonyX 后置按优先级数值升序执行，LDBTool 的 600 会先把占位符当无效配方清空）。
  - **实测结果**：新档 → 建 2713（配方 46174）+2705+2706 并投入物料 → `save t4` → 重启 `AutoLoadSave=t4` → 成功进游戏；`assembler` 恢复 `recipeId=46174` 与 `produced`；`reformer` 恢复输出缓冲 2002×8；`drivers` 恢复帆=10/货物=1101×20；遗迹按实体存在判重不重复注入。
- **数据修正（以总表 v1.11 为准）**
  - 46180–46184（前五座建筑）与 46189–46198（单极替代）恢复 `Handcraft=true`；46096/46097/46098 三条开局配方按 §6.1 设为手搓。
  - 科技 1967 解锁补 46122/46123/46124；1914 补 46057；1921 补 46030。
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
