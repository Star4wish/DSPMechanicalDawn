# §19 前文明遗迹 + §22 前置 MOD 集成（task-6 交付笔记）

负责人：relic（并行分支）。代码目录：`DSP-MechDawn/Features/Relic/`。
本文含：文档依据（带行号）、反编译证据（带行号）、实现与补丁点、降级矩阵、给 Lead 的实机验证步骤、风险与未决、需要 Lead 合并的 diff 建议。

---

## 0. 文件清单

| 文件 | 职责 |
| --- | --- |
| `RelicFeature.cs` | 特性入口：`Install(Harmony)` 读配置 + 前置探测 + 装补丁；`OnLoadingFinished()` 用 LDB 二次确认前置、兜底改造 1993、打就绪日志；`OnFactoryLoaded(PlanetData)` 做「主题/标志位/数量」判定并调用注入。 |
| `RelicPatches.cs` | 5 个 Harmony 补丁点（显式安装，不用 `[HarmonyPatch]` 特性，保证能被配置开关整体关掉）。 |
| `RuinRegistry.cs` | `RuinTemplate`（§19.4.1 字段）+ `RuinRegistry.All` 两条模板（2713 / 6007）+ 主题匹配（关键词 + 星球类型 + 轨位，不硬编码 theme id）。 |
| `RelicPlacement.cs` | 选点（抄 `GenBirthPoints` 的切平面螺旋 + `PlanetGrid.SnapTo` 吸附）+ 占用自查（实体/预建造/矿脉/出生点/水面）+ `AddEntityDataWithComponents` 注入。 |
| `RelicSaveFlags.cs` | 「已注入」标志位的存档尾段读写（§19.4.3 方案 A），带 Magic/Version/尾哨兵与全程防御。 |
| `RelicTech1993.cs` | 科技 1993 消耗式解锁：买断材料清单（`PropertyOverrideItemArray`）+ 机甲手搓改造（`Items/ItemPoints/HashNeeded/IsLabTech`）。 |
| `RelicPrereq.cs` | 前置探测（`Chainloader.PluginInfos`）+ `PrereqState` + LDB 复核 + 缺失清单。 |
| `_ref/GameData.cs`、`_ref/IDCNT.cs` | 反编译参考（csproj 已排除，不参与编译）。`_scratch/dspmodsave.cs` 同理。 |

构建自测（两条都 0 错 0 警）：
* 整工程：`cd DSP-MechDawn; dotnet build DSP-MechDawn.csproj -c Release`
* 隔离（本分支）：`dotnet build DSP-MechDawn.csproj -c Release -p:IntermediateOutputPath=obj/relic/Release/ -p:OutputPath=bin/relic/ '-p:DefaultItemExcludes=**/obj/**'`
  （`DefaultItemExcludes` 必须加：其它并行分支 `obj/Release` 里生成的 `PluginInfo.cs`/`AssemblyInfo.cs` 会被误编进来报 CS0101/CS0579。）

---

## 1. 文档依据（行号）

* `_analysis/spec-machines.md`
  * §22 前置 MOD 与 v1.8 集成：L751-818（前置清单、manifest 6 项依赖、缺失降级、§22.4 的 1993 契约）。
  * §19 遗迹模板（RuinTemplate / RuinRegistry）：L821-975（模板字段、判定三条件、注入时机、存档标志位方案 A/B、选点三方案、2713 配置、§19.11 枢纽遗迹）。
  * 附录 12.2 #12/#13、12.5 #2/#5：明确把「6007 能否进研究材料槽」「PropertyOverrideItemArray 在 0.10.35 是否生效」列为**待真机验证**，并要求统一遗迹 kind 枚举（本实现只用 `FlagKey`，不引入第二套键）。
* `_archive/机械黎明-历史归档-总设计-v1.11.md`
  * §19 前文明遗迹：L2689-2928；§19.11 分子装配枢纽遗迹：L2904-2927。
  * §22 前置 MOD 与 v1.8 集成：L3271-3352；§22.4（1993 消耗式解锁契约）L3294-3315；§22.7（manifest/加载顺序/降级）L3320-3340；§22.8 验收 L3340-3352。
  * 注意：该文档**必须用 read 工具读**，PowerShell `Get-Content` 会因控制台代码页显示乱码。

设计与实现的**唯一有意偏差**（详见第 6 节 R1）：§22.4 设想「研究站消耗研究材料槽里的 6007」，但 0.10.35 的反编译证据表明研究站只能吃 6001–6006（`LabComponent.matrixIds` 写死，越界静默丢弃）。因此真正扣 6007 的链路改成**机甲手搓**；`PropertyOverrideItemArray` 仍按契约写入（买断面板按此显示），两层都做了。

---

## 2. 反编译证据

反编译源：`DSP-MechDawn/Features/Worldgen/_scratch/GameFull.cs`（Assembly-CSharp.dll 全量，600,974 行，行号约定 `GameFull.cs:NNNNN`）。
另：`tools/game_src/*.cs` 是单类型反编译；`tools/mod_src/*.cs` 是 POR 等 MOD 的源码反编译。

### 2.1 注入时机与实体注入

* `PlanetData.NotifyFactoryLoaded()`：`GameFull.cs:206467-206477`，body = `factoryLoaded=true; factoryLoading=false; factingCompletedStage=-1; wanted=true; if(onFactoryLoaded!=null) onFactoryLoaded(this);`。
  唯一调用点在工厂加载状态机 stage8 之后：`GameFull.cs:551191-551208`（先 `factory.LocalizeEntities()`，再 `NotifyFactoryLoaded()`，随后 `currentFactingStage=0`）。此时渲染批次/物理/模型都已就绪，主线程。
* 每次工厂加载都会触发（`UnloadFactory` → `GameFull.cs:193055`）⇒ **幂等必须**靠存档标志位，不能靠「本次进程只跑一次」。
* 陷阱证实：置空 `onFactoryLoaded` 的是 `PlanetData.GetUnloadedCopy`（`206084-206136`），不是 `Free()`。
* `PlanetFactory.AddEntityDataWithComponents(EntityData, int prebuildId)`：`209065-209098`。
  `LDB.items.Select(entity.protoId)` 为空或 `!IsEntity` → return 0；`entity.modelIndex == 0` 时自动填 `ItemProto.ModelIndex`；`prefabDesc == null` → 提前 return；`planet.factoryLoaded` 为真时立即 `CreateEntityDisplayComponents(num)`。**不扣物品、不触发施工、不 flatten 地形**（flatten 要单独调 `FlattenTerrain`）。
* `EntityData`（`190975` 起）：`short protoId; short modelIndex; Vector3 pos; Quaternion rot; float tilt; float alt; byte stateFlags; ...`；`localized` 读写 `stateFlags` 的 0x80 位。
* `PlanetData` 关键字段：`205741 radius`、`205763 waterHeight`、`205771 type(EPlanetType)`、`205775 theme(int)`、`205885 birthPoint`、`205903 factoryLoaded`、`205939 realRadius => radius*scale`、`205875 public PlanetAuxData aux;`；`205705 star`、`205719 orbitIndex`。
* `PlanetAuxData`：`205163 class PlanetAuxData`、`205167 public PlanetGrid mainGrid;`、`205173 activeGrid`。**`mainGrid` 不在 PlanetData 上**（Lead 报的 CS1061 就是这个）。
* `PlanetFactory` 池：`207559 entityPool`、`207571 entityCursor`、`207587 prebuildPool`、`207591 prebuildCursor`、`207623 veinPool`、`207627 veinCursor`。
* `PlanetGrid.SnapTo(Vector3)`：`220488-220505`，返回**单位方向向量**（按经纬格 1/5 格吸附）。
* 地形高度：`PlanetRawData.QueryHeight`（`222831-222865`，先 Normalize，返回球半径量纲）；`QueryModifiedHeight`（`222867` 起，叠加 `GetModLevel/GetModPlane`）。
  引擎判陆地的写法见 `GenBirthPoints`（`206677-206738`）：`float num6 = realRadius + 0.2f; QueryHeight(v) > num6`（连同 ±0.03 切向邻点）⇒ **高度与 realRadius 同量纲可直接比**。固体行星 `scale=1`（气巨才 `radius=80, scale=10`，`552512-552553`），故 `radius == realRadius`。
* `StarData`：`231129` 起；`GalaxyData.birthStarId`（`192361`）、`StarById`（`192430`）。

### 2.2 存档挂接（尾段追加，§19.4.3 方案 A）

* `GameData.Export(BinaryWriter)`：`193413-193486`（末尾 `w.Write(0); w.Write(0);` 两个占位 int 在 `193477-193478`）。
* `GameData.Import(BinaryReader)`：`193488` 起；`GameMain.data.Import(r)` 的唯一调用点是 `GameSave.LoadGame`（`200982`）。
* `GameSave.Save`：`data.Export(binaryWriter)`（`200824`）**之后**才 `long position = fileStream.Position; fileStream.Seek(6); binaryWriter.Write(position);`（`200826-200828`）回填 `header.fileSize` ⇒ 我们 Postfix 追加的字节**自动计入**，不必改 header。
* `GameSave.LoadGame` 在 `GameMain.data.Import` 之后直接 `return true`（`200983-200992`）⇒ 追加段不会被原版误读。
* 旧档没有本段：`r.BaseStream.Position < r.BaseStream.Length` 为假 ⇒ 天然跳过。
* DSPModSave 1.2.2（`_scratch/dspmodsave.cs`）数据写**独立 .moddsv 文件**，不碰原版 .dsv ⇒ 与本方案不冲突。
  DSPQualitySystem 也往 `.dsv` 尾部追加品质段 ⇒ **Postfix 顺序耦合**，见第 6 节 R4。

### 2.3 科技 1993（§22.4）

* `TechProto` 字段：`294041 IsLabTech`、`294049 Items`、`294051 ItemPoints`、`294053 PropertyOverrideItems`、`294055 PropertyItemCounts`、`294057 HashNeeded`、`294099 itemArray`、`294105 PropertyOverrideItemArray`、`294454 GetHashNeeded(int)`。
* `Preload()` `294474-294491` 只做 name/desc/icon 与 `Items.Length == ItemPoints.Length` 断言；`itemArray` 由 `Preload2()`（`294493-294543`）用**新的 Items** 重建，之后 `RescurCalcUnlockNeedItems`、`GenPropertyOverrideItems(this)`。
  `Preload2()` 全游戏只在启动加载协程里调用一次：`351391-351394`。
* `GenPropertyOverrideItems(TechProto proto)`：`294597-294609`，**仅当 `proto.PropertyOverrideItems.Length != 0`** 时才重建数组 ⇒ 我们写入的 `PropertyOverrideItemArray` 不会被它清空。
* 1993 被 MolecularHub 注册成：`Items={6006}`（宇宙矩阵）、`ItemPoints={2000}`、`HashNeeded=18000` ⇒ 原版要 10000 宇宙矩阵。
* **PropertyOverrideItemArray 的真实消费点只有买断**：`GameHistoryData.CheckPropertyAdequateForBuyout`（`196375-196418`）、`BuyoutTech`（`196420-196472`）、UI `UITechTree`（`460954`、`461209-461222` 显示消耗图标、`461324/461347` 按钮）。
  `PropertySystem.productIds = {6001..6006}`（`350466`），`UpdateProduction` 只给六色矩阵累计产量（`333165` 起），`AddItemProduction` 只被调试作弊调用 ⇒ **6007 没有 property 产量，买断路径对 1993 恒为「元数据不足」**。
* 研究站不能吃 6007：`LabComponent.GameTickLabResearchMode`（`99203` 起）`int num3 = techProto.Items[i] - LabComponent.matrixIds[0];`，`matrixIds={6001..6006}`（`294109`），越界**静默丢弃**（`99237-99248`、`99266-99275`），且必须 `techProto.IsLabTech`。
* 机甲手搓能吃任意物品且**不看 IsLabTech**：`Player.ManageSupply(TechProto)`（`169436-169469`）用 `player.package.TakeTailItems(ref itemId, ref count, out _)` 把背包物品搬进研究槽；`Player.GameTick`（`169485-169560`）每件物品贡献固定 3600 点（`kPointPerItem=3600`）。
* 读档时 `hashNeeded` 会被当前 proto 重算：`GameHistoryData.Import`（`197416-197418` 附近 `value2.hashNeeded = techProto.GetHashNeeded(value2.curLevel)`）⇒ 改 `HashNeeded=36` 对旧档同样生效，无需迁移。

### 2.4 前置探测

* MolecularHub / QualitySystem / StockExchange 的插件目录**只有 dll 没有 manifest.json** ⇒ 不能靠 manifest 判断。
  用 `BepInEx.Bootstrap.Chainloader.PluginInfos`（GUID + Name + Version）匹配关键词，再在 `OnLoadingFinished` 用 `LDB.items.Select(6007)` / `LDB.techs.Select(1993)` 二次确认。
* **必须写全 `BepInEx.PluginInfo`**：本项目根命名空间下也有一个 `PluginInfo` 类型，短名会解析错（Lead 报的 CS0030/CS0718/CS0723）。

---

## 3. 补丁点一览（全部显式安装，回调全 try/catch）

| 目标 | 类型 | 作用 |
| --- | --- | --- |
| `PlanetData.NotifyFactoryLoaded()` | Postfix | 工厂加载完成 → `RelicFeature.OnFactoryLoaded` 判定 + 注入 |
| `GameData.Export(BinaryWriter)` | Postfix | 存档尾段写标志位（Magic `MDLR` + Version + 条目 + 尾哨兵） |
| `GameData.Import(BinaryReader)` | Postfix | 先清空、再尝试读尾段；Magic/版本/哨兵不符就回退指针、只警告 |
| `TechProto.Preload()` | Prefix | 把 1993 改成 `Items={6007}`、`ItemPoints={100}`、`HashNeeded=36`、`IsLabTech=false`（Preload2 会据此重建 `itemArray`） |
| `TechProto.GenPropertyOverrideItems(TechProto)` | Postfix | 写 `PropertyOverrideItemArray = { 6007 × 1 }`（已有内容则不覆盖，尊重 POR 等其它 MOD） |

任一目标找不到时只 LogError 并继续装其余补丁，**不阻断加载**。

---

## 4. 注入判定与幂等

三个条件同时成立才注入（§19.3.2 / §19.4.2）：

1. **工厂已加载**：本流程只由 `NotifyFactoryLoaded` 触发；另做 `planet.factoryLoaded && factory != null && data != null` 与 `type != Gas` 检查。
2. **存档标志位没有该遗迹**：`RelicSaveFlags.Has("ruin_2713" / "ruin_6007")`。
3. **主题匹配**：`RuinRegistry.MatchesTheme` = 轨位（可配 -1 关闭）+ 星球类型（2713: Desert/Vocano；6007: Ice）+ 主题关键词（匹配 `ThemeProto.sid/SID/Name/DisplayName/MaterialPath`，大小写不敏感）：
   * 2713：`飓风/石林/hurricane/stone forest`
   * 6007：`极寒/冻土/冰原/雪/ice field/gelisol/frozen/ice`

   **不硬编码 theme id**：Worldgen 特性会按关键词重排主题（`Features/Worldgen/BirthGalaxy.cs` 的 `ResolveThemes/FindTheme`），硬编码 id 会随魔改宇宙失效。

防重复兜底：`Features/Relic.AssumeInjectedIfEntityPresent=true` 时，若标志位缺失但星球上已有同 protoId 实体，则**补写标志位而不重复注入**（防止存档尾段丢失导致重复刷）。

选点：以 `birthPoint` 方向为基准，切平面黄金角螺旋扩散（最多 160 次），`PlanetGrid.SnapTo`（`planet.aux.mainGrid`）吸附网格；`QueryModifiedHeight(dir) >= realRadius + 0.2f` 判陆地，有水的星球再加 `waterHeight + 1f` 边距；然后查「离实体 ≥6m、离预建造 ≥6m、离矿脉 ≥8m、离出生点 ≥30m」。全部通过才 `AddEntityDataWithComponents(entity, 0)`（`alt = pos.magnitude`，`localized = true`）。

---

## 5. 降级矩阵（§22.7）

| 缺失/异常 | 行为 |
| --- | --- |
| 缺 DSP-MolecularHub（或 LDB 里没有 6007/1993） | 关闭「6007 极寒冻土遗迹」与「1993 改造」；**2713 遗迹照常**；LogWarning 打缺失清单 |
| 缺 DSPQualitySystem 0.19.2 | 仅 LogWarning（无数据接缝，不阻断） |
| 缺 PhotonStockExchange 0.1.1 | 仅 LogWarning（6008-6010 是它的 ID 段，本 MOD 不碰） |
| 缺 LDBTool / CommonAPI | 不探测（本 MOD 的硬依赖，装不上本 MOD 本身） |
| `EnableRelic=false` 且 `EnableMolecularHubIntegration=false` | 不装任何补丁（连存档段也不写），LogInfo |
| `EnableRelic=false`、集成开着 | 2713 不刷；6007 与 1993 照常；存档段照写 |
| `EnableMolecularHubIntegration=false`、遗迹开着 | 2713 照常；1993 不改造、6007 不刷 |
| 检测到 Nebula 多人（默认 `SkipInMultiplayer=true`） | 本次进程**不注入遗迹**，只 LogWarning 一次；2713/6007/1993 的补丁仍装（1993 改造是数据层，安全） |
| 目标物品不是建筑（`IsEntity=false`）或模型 prefabDesc 缺失 | 该模板放弃注入并 LogWarning，不影响其它模板 |
| 某个模板抛异常 | 每个模板单独 try/catch，互不影响，游戏继续 |
| 存档尾段读失败（旧档/被顶掉/截断） | 回退读指针、LogWarning、本次按「未注入」处理（下次存档会重写本段） |

配置项（`BepInEx/config/DSP-MechDawn.cfg`，`Features` 段）：

```
EnableRelic (true)                      §19 遗迹总开关
EnableMolecularHubIntegration (true)    §22 集成开关
Relic.Verbose (false)                   遗迹详细日志
Relic.SkipInMultiplayer (true)          Nebula 环境跳过注入
Relic.BirthGalaxyOnly (true)            只在母星系刷
Relic.AssumeInjectedIfEntityPresent (true)  标志位丢失时按「已有实体」防重复
Relic.FurnaceOrbitIndex / HubOrbitIndex (-1) 轨位约束（默认不限；见 R6）
MolecularHub.Enable1993MechaCost (true)  1993 改机甲手搓
MolecularHub.Enable1993PropertyOverride (true) 写买断材料清单
MolecularHub.Tech1993HashNeeded (36) / Tech1993ItemPoints (100)  36×100=3600=1 件即满
```

---

## 6. 风险与未决（实机必须确认）

* **R1（已定偏差）1993 的扣物品链路是「机甲手搓」不是「研究站研究材料槽」。** 证据：`LabComponent.GameTickLabResearchMode` 只认 `matrixIds={6001..6006}`，6007 越界被静默丢弃（`GameFull.cs:99237-99275`）；`PropertyOverrideItemArray` 只影响买断 UI，而 6007 在 `PropertySystem` 没有产量（`350466/350524`）⇒ 买断永远「元数据不足」。
  影响：玩家必须在机甲里点「开始研究」，背包/物流站供货，1×6007 + 3600 点解锁；旧档若已用矩阵研究过 1993，`HashUploaded` 保留，不会补扣也不会回退。
  **待实测**：① 研究站 UI 是否仍显示 1993 的进度（预期不显示，因为 `IsLabTech=false`）；② 机甲手搓面板是否能吃建筑物品 6007（`Player.ManageSupply` 不筛类型，但 UI 可能过滤）；③ 拆遗迹得的 1×6007 能否直接进研究槽。
* **R2 主题 sid 未知**：`ThemeProto.SID` 字符串在 Unity 资产里，离线拿不到。已用「关键词 + 星球类型 + 轨位」三重匹配兜底；若实机某颗「飓风石林/极寒冻土」判定失败，`Features/Relic.Verbose=true` 后看日志里的 `theme=` id，再决定加关键词或加 `ThemeOverrides` 式配置。
* **R3 轨位假设**：本实现默认**不限轨位**（`OrbitIndex=-1`）。设计是「飓风石林第 6 轨、极寒冻土第 5 轨」，但 0 基/1 基口径要以实机为准（Worldgen `BirthGalaxy` 用 0 基：IceWorld=4、Hurricane=5）。若确认，可在 cfg 里设 `Relic.FurnaceOrbitIndex=5` / `Relic.HubOrbitIndex=4`（0 基）。
* **R4 存档尾段与 DSPQualitySystem 顺序耦合**：两者都 Postfix `GameData.Export/Import`，只有两侧 Postfix 顺序**相反配对**才能都读对。本 MOD 读取侧有 Magic + 尾哨兵 + 指针回退 + 失败降级；最坏情况是本 MOD 标志位丢失（→ 触发 R5 防重复兜底），不会坏档。
* **R5 标志位丢失**：靠 `AssumeInjectedIfEntityPresent` 扫实体兜底；但若玩家把遗迹拆了又没存过档，可能再刷一座（可接受）。
* **R6 Nebula 多人**：默认跳过注入（主客机会各自触发 `NotifyFactoryLoaded`，会各刷一座）。实机验证后可关 `Relic.SkipInMultiplayer`，但**只允许客机不刷**，需要时再加 host-only 判断。
* **R7 6007 遗迹的模型/预览**：`modelIndex=666` 是设计给定值；若 MolecularHub 升级换模型，注入的实体可能显示错模型（`AddEntityDataWithComponents` 用 `LDB.models.modelArray[666]`）。运行时若 `LDB.models.modelArray` 长度 ≤666，会 `prefabDesc == null` 提前 return（我们已按失败处理并 LogWarning）。
* **R8 2713 遗迹的「无配方/无原料/未接电」**：`AddEntityDataWithComponents` 不设配方、不接线，初始即「已建成但没电」；玩家自己拉电/选配方即可，符合 §19.2。
* **R9 拆除返还**：返还数量由 `ObjectAssetValue`（原版逻辑）决定，我们没改；需实机确认拆 2713 返 1×2713、拆 6007 返 1×6007。
* **R10 与数据层的接口**：本实现只读 `LDB.items/LDB.themes/LDB.techs/LDB.models`，不依赖 `Injector` 内部；1993 改造成败只取决于 MolecularHub 是否注册了 1993。

---

## 7. 给 Lead 的实机验证步骤

### 7.1 快速回归（不写存档也能看出来）

1. 启动游戏到主菜单，看 `BepInEx/LogOutput.log`：
   * 应有 `[Relic] 补丁已装：PlanetData.NotifyFactoryLoaded Postfix`、`GameData.Export/Import Postfix`、`[MolecularHub] 补丁已装：TechProto.Preload Prefix`、`GenPropertyOverrideItems Postfix`。
   * 应有 `[MolecularHub] 前置状态：MolecularHub=有(...) QualitySystem=有(...) StockExchange=有(...) Nebula=无|有 | LDB:6007=有 1993=有`。
   * 应有 `[MolecularHub] 1993 现状：Items=6007 ItemPoints=100 HashNeeded=36 IsLabTech=False ... PropertyOverrideItemArray=[6007×1]`。
   * 有 Nebula 时应有一条「跳过遗迹注入」的 Warning（默认配置）。
2. 读一个已有存档，看 `[Relic] 存档尾段没有本 MOD 标志位（旧档或其它 MOD 段）`（首次）而不是异常。

### 7.2 用 DevConsole 命令实机验证（不改代码、不联调）

`C:\XCM\DSP MOD\_analysis\devcmd.txt`（UTF-8，一行一条），结果读 `_analysis/devout.txt`。

准备（进入目标星球后再执行，`place` 是「按玩家朝向的星球表面落 1 台」）：

```
gamestate
entities 5
```

验证「遗迹给的是真机器，可拆可返还」：

```
entities 5          # 记下 2713/6007 的 eid
insert <eid> 0       # 或直接手动拆；这里用于验证缓冲区 TakeBackItemsInEntity 是否返还
```

验证 6007 独立可建造（配方 163 / 科技 1993 解锁后）：

```
build 6007
place 6007
tech 1993
item 6007
recipe 163
```

验证 1993 消耗式解锁（机甲手搓）：

```
tech 1993           # 看状态：IsLabTech/材料是否 6007
item 6007           # 背包/物流站备料
```
然后在机甲研究面板点「开始研究」1993，观察：
* 研究站面板**不显示** 1993（预期，`IsLabTech=false`）；
* 机甲面板进度条满后解锁，背包少 1×6007；
* 解锁后可 `build 6007` 造更多。

验证 2713 遗迹主题与一次性：

```
gamestate           # 看当前星球 theme / orbitIndex（与日志里的 theme= 对照）
dump                # 落地后再 dump，确认标志位段写入后读档不重复
```
再存档 → 退出 → 读档 → 看 `[Relic] 已从存档读取遗迹标志位 1 条：ruin_2713@planetN`，且星球上**仍只有 1 台**。

### 7.3 建议的验收清单（对应 §22.8 + §19.9）

- [ ] 三前置同装：日志无红字，ID 不冲突（6007/666/163/1993 各只有一份注册）。
- [ ] 新档：飓风石林恰好 1 台 2713；极寒冻土（母星系第 5 轨）恰好 1 台 6007；其它星系 0 台。
- [ ] 6007 遗迹 UI 可开、8 配方槽可用、能接电供料。
- [ ] 拆 2713 返还 1×2713；拆 6007 返还 1×6007。
- [ ] 1993 不再吃宇宙矩阵；机甲手搓消耗 1×6007 解锁。
- [ ] 旧档读入不重复注入（标志位缺失时按「已有实体」补写，不重复刷）。
- [ ] 关掉 MolecularHub 后本 MOD 不崩、只降级（可临时改 cfg：`EnableMolecularHubIntegration=false`）。
- [ ] 多人（Nebula）默认不注入；关掉 `SkipInMultiplayer` 后行为待定（**先别关**）。

---

## 8. 需要 Lead 合并的 diff 建议

### 8.1 `DSP-MechDawn/manifest.json`：dependencies

设计 §22.7 要求列 6 项。**但 manifest 的 dependencies 是硬依赖：缺任何一个 MOD，BepInEx 会直接拒绝加载本 MOD**——这与「缺前置只能降级、绝不能阻断加载」冲突。
建议：manifest 保持 3 项硬依赖（BepInEx/CommonAPI/LDBTool），把三件前置改成**软依赖**：

```diff
--- a/DSP-MechDawn/Plugin.cs
+++ b/DSP-MechDawn/Plugin.cs
@@
 [BepInDependency("xiaoye97.BepInEx", BepInDependency.DependencyFlags.HardDependency)]
 [BepInDependency("CommonAPI", BepInDependency.DependencyFlags.HardDependency)]
 [BepInDependency("xiaoye97.LDBTool", BepInDependency.DependencyFlags.HardDependency)]
+// §22.7：三件集成前置一律软依赖 —— 缺了只降级对应子功能，绝不阻断加载。
+[BepInDependency("org.xcm.dsp.molecularhub", BepInDependency.DependencyFlags.SoftDependency)]
+[BepInDependency("dsp.qualitysystem", BepInDependency.DependencyFlags.SoftDependency)]
+[BepInDependency("photon.stock.exchange", BepInDependency.DependencyFlags.SoftDependency)]
 public class Plugin : BaseUnityPlugin
```

（StockExchange 的 GUID 我没在本机 manifest 里核实到，`photon.stock.exchange` 需 Lead 用 `Chainloader.PluginInfos` 或插件 dll 元数据核对后再写；写错只会让软依赖探测失效，不影响加载。）

### 8.2 `DSP-MechDawn/Plugin.cs`：无需改动

`FeatureRegistry.InstallAll(harmony)` 与 `ProtoRegistry.onLoadingFinished += OnLoadingFinished` 已经覆盖本特性的 `Install`/`OnLoadingFinished`，**不需要新增调用点**。
（`Injector.RegisterAll()` 在 `StartModLoad` 里跑完、`Preload` 之后才到我们改 1993，时机正好。）

### 8.3 无其它 Core/ 改动

`Features/Relic` 不引用 `Injector` 内部；2705 的 `RecipeTypeForBuilding` 改 4→0 与本目录无关，不用动这里。

---

## 9. 变更记录

* 修 Lead 报的 9 个编译错误：
  * `RelicPlacement.cs:195` `PlanetData.mainGrid` → `planet.aux?.mainGrid`（`mainGrid` 属于 `PlanetAuxData`，`GameFull.cs:205163/205167`）。
  * `RelicPrereq.cs:70/72` `PluginInfo` → 全限定 `BepInEx.PluginInfo`（与本项目 `DSPMechDawn.PluginInfo` 冲突）。
* 整体构建与隔离构建均 0 错 0 警。

---

## 10. v0.3.5 遗迹「实体在但模型不可见」（用户第 2 轮反馈第 8 项）

- **现象**：新档日志显示 `[Relic] 已注入 6007 … entityId=1 模型=666 … 纬度=90.0°`、`2713 … 模型=708 … 纬度=88.6°`，
  实体/位置/模型索引全对，但飞到星球看不到模型。
- **根因**（反编译 `PlanetModelingManager.LoadingPlanetFactoryMain`）：
  * stage 4（`GameFull.cs:551120-551137`）遍历 `entityPool` 调 `factory.CreateEntityDisplayComponents(l)` 建模型（`gpuiManager.AddModel` 写入 `modelId`）；
  * stage 8（`:551191-551202`）`gpuiManager.SyncAllGPUBuffer()`；
  * 之后才 `factory.LocalizeEntities()` → `planet.NotifyFactoryLoaded()`（`:551204-551205`）；
  * **遗迹注入挂在 `NotifyFactoryLoaded` 的 Postfix** → stage 4 早已跑完、GPU buffer 已同步 ⇒ 新实体的 `modelId` 恒为 0，永不渲染。
  * 注入时 `planet.factoryLoaded = false` 的 hack 只是绕开 `CreateEntityLogicComponents` 末尾 `RefreshPowerConsumers()` 的 NRE；
    而 `AddEntityDataWithComponents`（`:209093`）`if (planet.factoryLoaded || factingCompletedStage >= 4) CreateEntityDisplayComponents(num)`
    正因为这次置 false 被跳过 —— 两个现象同源。
  * 与「极点旋转退化」无关：`Quaternion.LookRotation(Vector3.forward, dir)` 在 `dir≈up` 时 forward ⟂ up，合法。
- **修复**：`RelicDisplay.cs`（新增）
  * `EnsureVisible(planet, eid, out detail)`：注入后显式 `factory.CreateEntityDisplayComponents(eid)` +
    `GameMain.gpuiManager.SyncAllGPUBuffer()`（stage 8 已同步过，新增实例必须再同步），并校验 `modelId != 0` / `prefabDesc != null`；
  * `RepairAll(planet)`：工厂加载时把「遗迹实体在、`modelId=0`」的存量档补建显示端（不动实体/标志位/位置）；
  * `RelicPlacement.Inject` 成功后调用 `EnsureVisible`；`RelicFeature.OnFactoryLoaded` 末尾调用 `RepairAll`；
  * 顺手修 `Quaternion.LookRotation` 在 `dir ≈ Vector3.forward` 时的退化（`MakeRotation` 退用 `Vector3.right`）。
- **诊断**：`RelicDiagnostics.cs`（新增）
  * `DumpModels(StringBuilder)` → DevConsole `relicmodel`：所有已加载工厂的遗迹 `entityId/proto/模型/modelId/经纬度`；
  * `RequestGoto(...)` → DevConsole `relicgoto <planetId> [lat] [lon]`：把机甲送到遗迹旁拍截图
    （`ArrivePlanet` + UnloadFactory/LoadFactory 重建显示端 + 按 `InitLandingPlace` 同款公式摆放机甲）；
    为此新增 `PlanetData.NotifyLoaded` Postfix（只服务该诊断）。
- **可见性自检**：`relic` / `relicmodel` 里 `modelId != 0` 即「引擎已分配渲染实例」；实机截图见 `_analysis/worldgen-fix/`。
