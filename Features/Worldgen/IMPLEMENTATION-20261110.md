# 世界生成：稀有矿只在「地中海类型」星球生成（§6.2 / §22.8 ⑦ / E.1 v1.8⑤、v1.11①）

> **2026-12-28 后续变更**：`RareVeinPolicy.FilterRaw` 已扩展为“稀有矿过滤 + v3.0 §1.2 按行星 id 禁产表 + 出生恒星系钛兜底”（签名改为 `FilterRaw(raw, removeRare, planetBans, removeHomeTitanium)`），新增统计/日志/`veins` 自检；存档标记新增 `FlagBanTable=0x04`：§1.2 只在新宇宙与带该位的 v0.16 存档执行，0.15.0 旧 MOD 档（仅 `rareFilter`）读档只沿用本文的稀有矿过滤，旧档不追溯、重存不升级。详见 `IMPLEMENTATION-20261228-删矿表与母星系钛兜底.md`、`IMPLEMENTATION-读档重建.md` 与 `NOTES.md` §14。本文其余内容保留作 2026-11-10 稀有矿过滤的历史记录。

> 实现日期：2026-11-10
> 负责范围：`Features/Worldgen/`（本轮只改这个目录：`RareVeinPolicy.cs` 新增，`WorldgenFeature.cs` / `WorldgenPatches.cs` 修改，本文件新增）
> 对应审计：`_analysis/audit-20261110/设计实现差距报告.md` §2.6 v1.8⑤、§5.7（P1）
> 未运行 `dotnet build`（按纪律由 Lead 统一构建）；未启动游戏（按纪律由 Lead 实机验证）。

---

## 1. 结论摘要

| 项 | 本轮实现 |
|---|---|
| 稀有矿只在地中海 | 新宇宙生成阶段，对**所有非地中海星球**把 6 种稀有矿脉从矿脉池里过滤掉；**普通矿原样保留**（§6.2 只要求删稀有矿，其他星球必须留普通矿供开采） |
| 判定依据 | `PlanetData.theme → LDB.themes(ThemeProto)`：`Distribute==Birth` / `PlanetType==Ocean` / 名称关键词「地中海/mediterranean」，另可 `Worldgen.MediterraneanThemes` 显式指定 id；三项分别可开关 |
| 处理时机 | **`PlanetData.SummarizeVeinGroups` 前缀（聚合前改 `PlanetRawData.veinPool`）**，不是工厂加载后（理由见 §3） |
| 工厂加载后 | `PlanetData.NotifyFactoryLoaded` Postfix：**只读校验 + 诊断日志**（星球 id / theme / 是否地中海 / 移除 N 组 / factory 残留稀有矿数），不改 factory 数据 |
| 幂等 | 过滤是「纯筛除」：同一份 raw 再跑一次 `RemovedCells==0` 即不改动；被 `RegenerateRawData` 重新生成后会再次自动过滤（结果确定一致） |
| 新档/旧档 | 沿用现有 `UniverseGen.CreateGalaxy` + `GameInit.Import` 判定：**只有本次会话新建的宇宙生效**；读旧档时清空 `_pendingGalaxy`，一个矿脉都不动（§16.1「旧档不补刷、不删不减」） |
| 存档 | 过滤结果落在 `PlanetRawData.veinPool` → `PlanetFactory.Init` 整体拷贝 → `PlanetFactory.Export` 写入存档（`veinPool` 随工厂持久化；扫描摘要走 `PlanetData.ExportScannedData` 的 `veinGroups`）。属预期持久化，不是「改存档」 |

---

## 2. 判定依据（可配置规则函数）

实现：`RareVeinPolicy.Evaluate(PlanetData)`，结果带 `Reason`（日志会原样打出来，方便实机确认判定走了哪条依据）。

判定顺序（命中即「是」）：

1. `Features/Worldgen.MediterraneanThemes` 显式列表包含 `planet.theme` → 是；
2. `Features/Worldgen.MediterraneanByDistribute=true` 且 `ThemeProto.Distribute == EThemeDistribute.Birth` → 是；
   - 引擎事实：Birth 分布主题全库唯一，原版地中海（主题 id=1、Ocean）就是它；`CreateGalaxy` 末尾就是按该分布扫 `birthPlanetId`（`_ref/UniverseGen.txt:118-134`）。`BirthGalaxy.ScoreTheme` 已用同一依据解析第 3 轨（见 NOTES §11.3），本实现复用之。
3. `Features/Worldgen.MediterraneanByPlanetType=true` 且 `ThemeProto.PlanetType == EPlanetType.Ocean` → 是；
   - 引擎侧「地中海类型」= Ocean 星球（`EPlanetType`：Vocano/Ocean/Desert/Ice/Gas）。
4. `Features/Worldgen.MediterraneanNameKeywords`（默认 `地中海,mediterranean`）命中 `DisplayName/Name/SID` 任一 → 是（兼容正式版本地化改名 / 未来主题改名）。
5. 以上都不满足 → 否，`Reason` 里带「主题 X(名称/类型) 非地中海：分布=…，名称未命中关键词」。

附加规则：
- `planet.type == EPlanetType.Gas`（气态巨星）直接判否并说明「引擎不生成矿脉」——避免日志里把气巨当成异常；
- 判定结果按 theme id 缓存（`LDB.themes` 会话内不变）；工厂线程/扫描线程反复问也不会重复查表。

## 3. 稀有矿定义

设计原话（§6.2 / §22.8⑦）的 6 种：陨铁 1011、金伯利 1012、分形硅 1013、光栅石 1014、单极磁石 1016、天然铜 6180。
实现取「引擎类型 ∪ 产物 item」并集（`RareVeinPolicy.IsRareVein`）：

| 判定 | 依据 | 说明 |
|---|---|---|
| `EVeinType >= Fireice(8)` | `_ref/EVeinType.txt`：`Iron=1..Oil=7` 为普通矿，`Fireice=8..Mag=14` 为原版 7 种珍奇矿脉 | 覆盖 1011（可燃冰矿脉→MOD 改名陨铁）/1012/1013/1014/1016，也顺带覆盖设计未使用但同属「珍奇」的刺笋等类型 |
| `productId ∈ Worldgen.RareVeinProducts`（默认 `1011,1012,1013,1014,1016,6180`） | `VeinData.productId` 才是矿机产出（`GameFull.cs:208919`） | 兜住天然铜：本 MOD 借 Copper(2) 外观 + `productId=6180`，只看类型抓不到 |
| 其他（`Iron..Oil` 且产物不在集合） | — | **一律保留**：设计只要求删 6 种稀有矿 |

⚠ 明确保留：铁矿 1001 / 铜矿 1002 / 硅 1003 / 钛 1004 / 石 1005 / 煤 1006 / 原油 1007 等普通矿（`EVeinType 1..7`）**不删**。「地中海无普通矿」只由 §6.5 的出生星 `Replace` 注入实现，**不**扩散到其他星球。

## 4. 处理时机：为什么是 `SummarizeVeinGroups` 前缀，而不是工厂加载后

设计 §15.1 的原话是「生成阶段无 `PlanetFactory`，**不能加实体/改矿脉**」——它限制的是「加实体」和「通过工厂 API 改矿脉」。本工程 §6.5 出生星注入已经实证了安全路径（NOTES §2 / §4.1）：**在 `PlanetData.SummarizeVeinGroups` 前缀改 `PlanetRawData.veinPool`，此时工厂尚未创建，随后聚合/工厂/哈希/矿机/存档全部自动继承**。本轮把同一机制推广到「所有星球的稀有矿筛除」，理由是引擎事实：

| 事实 | 证据（`_scratch/GameFull.cs` / `_ref/`） |
|---|---|
| 工厂矿脉全部来自 `PlanetRawData.veinPool` | `PlanetFactory.Init`：`SetVeinCapacity(data.veinCursor+2); veinCursor=data.veinCursor; Array.Copy(data.veinPool, veinPool, veinCursor); InitVeinHashAddress(); InitVeinGroups(planet)`（207890-207899） |
| 3 条生成路径都会先 `GenerateVeins()` 再 `SummarizeVeinGroups()` | `RegenerateRawDataImmediately` 207385-207390；`PlanetComputeThreadMain` 551609-551614；`PlanetScanThreadMain` 551726-551731（扫描用 `GetUnloadedCopy`，`MemberwiseClone` 共享同一 `GalaxyData` 引用 → 我们的实例判据照样成立；随后 `CopyScannedDataFrom` 只拷 `veinGroups` 等摘要） |
| 原版所有 `GenerateVeins` 都走 `data.AddVeinData`（id 连续、`id==index`） | `_ref/PlanetAlgorithm.txt:328,438` + 5 个子类 `GameFull.cs:545250/546692/547153/547970/550288` → 过滤时用 `id != i` 跳空槽是安全的 |
| `SummarizeVeinGroups` 只统计 `id==i` 的格子，按 `groupIndex` 聚合 | 206577-206619 |
| 工厂数据会随存档持久化 | `PlanetFactory.Export` 写 `veinCapacity/veinCursor/veinPool[i].Export/veinAnimPool`（215966-215983）；`Import` 读回后 `InitVeinGroups + RecalculateAllVeinGroups`（216393-216426） |
| 扫描摘要也随存档持久化 | `PlanetData.ExportScannedData/ImportScannedData` 写读 `veinGroups`（207429-207494） |

**为什么不在工厂加载后删**：`PlanetFactory.RemoveVeinWithComponents`（211054-211121）会同时牵动 GPUI 模型、碰撞体、矿机绑定、`hashSystemStatic`、技能系统、`factorySystem.NotifyVeinRemoved`、物理通知——而 `NotifyFactoryLoaded` 时这些组件**已经建好**（facting step 3 建矿脉模型/物理），事后再删容易漏拆模型、且 `PlanetData.veinGroups`（扫描摘要）与 `factory.veinGroups` 会出现两套口径。NOTES §6 已把这条列为「blast radius 大」。在聚合前筛除则**零额外同步成本**：模型/物理/哈希/统计从一开始就不存在这些矿脉。

因此本轮的实现分层：
- **主路径（真正移除）**：`SummarizeVeinGroups` 前缀 → `RareVeinPolicy.FilterRaw`；
- **诊断路径（只读）**：`NotifyFactoryLoaded` Postfix → 打印每颗星球的判定/移除统计/factory 残留，供 `loadplanet` 实机核对；非地中海仍残留稀有矿时打 `LogWarning`（正常新宇宙应恒为 0）。

## 5. 过滤算法（两阶段提交 + 幂等）

`RareVeinPolicy.FilterRaw(PlanetRawData)`：

1. **阶段 1（只算不改）**：遍历 `veinPool[1, veinCursor)`，跳过 `id != i` 的空槽；
   - 稀有矿 → 计入 `RareFilterStat`（细胞/组/储量/产物明细），丢弃；
   - 普通矿 → 复制，`groupIndex` 按「旧组号 → 新组号（1..N 连续）」重排（避免留下空组），清掉运行期字段（`hashAddress/modelId/colliderId/miner*` 置 0，生成阶段本就是 0，这里是防「工厂已存在时再生成」把旧句柄带进新 raw）。
2. **阶段 2（提交）**：只有 `RemovedCells > 0` 才 `raw.veinCursor = 1` 后逐个 `raw.AddVeinData(kept[i])`；任何异常都不会出现「删完没补」的死档。
3. **幂等**：同一份 raw 再调用一次 → `RemovedCells == 0` → 直接返回、不改动。星球被 `RegenerateRawDataImmediately` 重新生成后稀有矿会回来，下一次 `SummarizeVeinGroups` 前缀会再自动过滤（确定性结果一致），无需注入标记。

统计按星球 id 记录在 `WorldgenFeature._rareStats`（`RareFilterStat`，累计 `RunCount`）；开新宇宙/读档时清空。

## 6. 新档 / 旧档判定（存档安全）

沿用现有 §6.5 注入的新宇宙判据，不改口径：

- `UniverseGen.CreateGalaxy` 的 **Postfix** 拿到 `GalaxyData` 实例引用 `_pendingGalaxy`；
- 过滤只在 `ReferenceEquals(planet.galaxy, _pendingGalaxy)` 时执行。**读旧档会反序列化出另一个 `GalaxyData` 实例**，即使 seed 相同也绝不命中（NOTES §4.1 的存档硬保证）；
- 读档（`GameMain.Import`）时：`_pendingUniverse=false`、`_pendingGalaxy=null`、清空统计 → 旧档**一个矿脉都不动**，日志明说「§16.1 旧档不补刷、不删不补」；
- `Worldgen.OnlyMediterraneanRareVeins=false`（需重启）→ 不装任何过滤逻辑，行为回到原版。

## 7. 配置项（全部走 `Features` 段、`Worldgen*` 前缀）

| 键 | 默认 | 含义 |
|---|---|---|
| `Features/Worldgen.OnlyMediterraneanRareVeins` | `true` | 本特性总开关；false → 不判定、不过滤（回到原版稀有矿分布） |
| `Features/Worldgen.MediterraneanThemes` | `""` | 显式指定「地中海类型」主题 id（逗号/分号分隔）；留空 = 自动判定。主题表见启动日志「主题表」行 |
| `Features/Worldgen.MediterraneanByDistribute` | `true` | 自动判定依据：`ThemeProto.Distribute == Birth` |
| `Features/Worldgen.MediterraneanByPlanetType` | `true` | 自动判定依据：`ThemeProto.PlanetType == Ocean` |
| `Features/Worldgen.MediterraneanNameKeywords` | `地中海,mediterranean` | 自动判定依据：主题名关键词（DisplayName/Name/SID） |
| `Features/Worldgen.RareVeinMinType` | `8` | 稀有矿类型下限（`8`=Fireice；`1..7` 是普通矿） |
| `Features/Worldgen.RareVeinProducts` | `1011,1012,1013,1014,1016,6180` | 按产物 item 追加判定稀有矿（与类型判定取并集） |

仍复用已有开关：`Features/EnableWorldgen`（总开关）、`Features/Worldgen.Verbose`（日志详细度）。

## 8. 日志格式

启动（安装）：
```
[Worldgen] 稀有矿过滤（§6.2）：启用=是；稀有矿判定=EVeinType>=8（Fireice）或产物∈{1011,1012,1013,1014,1016,6180}；地中海判定=主题分布=Birth | 星球类型=Ocean | 主题名关键词 {地中海、mediterranean}
[Worldgen] 补丁已应用：UniverseGen.CreateGalaxy + PlanetData.SummarizeVeinGroups + PlanetData.NotifyFactoryLoaded（诊断） + StarGen.CreateStarPlanets。
```

生成阶段（每颗非地中海星球首次过滤；重算受 `Verbose` 控制）：
```
[Worldgen] 稀有矿过滤（生成阶段）：星球 id=105 theme=5(极寒冻土/Ice) 是否地中海=否（主题5(极寒冻土/Ice) 非地中海：分布=Default，名称未命中关键词）→ 移除稀有矿 7 组 / 58 细胞 / 1,200,000；保留普通矿 6 组 / 142 细胞。
[Worldgen] 稀有矿明细（已移除）：产物1011 = 400,000 | 产物1012 = 300,000 | ...
[Worldgen] 稀有矿过滤：星球 id=103 theme=1(地中海/Ocean) 是否地中海=是（主题1(地中海/Ocean) 分布=Birth（引擎唯一出生主题））→ 保留珍奇矿（本轮不复制 §6.5 矿表）。   ← Verbose 且非出生星的地中海
```

工厂加载（**每次** `NotifyFactoryLoaded`，实机验证主要看这一行）：
```
[Worldgen] 工厂加载：星球 id=105 theme=5(极寒冻土/Ice) 是否地中海=否（…依据…）→ 生成阶段已移除稀有矿 7 组 / 58 细胞 / 1,200,000（过滤 2 次）；factory 稀有矿 0 组 / 0 细胞 / 0；普通矿 6 组 / 142 细胞。
[Worldgen] 工厂加载：星球 id=103 theme=1(地中海/Ocean) 是否地中海=是（主题1(地中海/Ocean) 分布=Birth（引擎唯一出生主题））→ 出生星球：按 §6.5 注入规则表（珍奇矿允许，不参与过滤）；factory 稀有矿 14 组 / 112 细胞 / 806,800；普通矿 0 组 / 0 细胞。
[Worldgen] 工厂加载：星球 id=102 theme=13(气态巨星/Gas) 是否地中海=否（气态巨星（引擎不生成矿脉））→ 生成阶段未记录到过滤（可能为气态巨星或矿脉池为空）；factory 稀有矿 0 组 / 0 细胞 / 0；普通矿 0 组 / 0 细胞。
```

读旧档：
```
[Worldgen] 读取存档（GameMain.Import）：跳过开局星系重建、矿脉注入与稀有矿过滤（§16.1 旧档不补刷、不删不补），保持存档原样。
[Worldgen] 工厂加载：星球 id=xxx … 不属于本次新宇宙（旧档/读档）→ 保持原样；factory 稀有矿 N 组 / M 细胞。
```

异常告警（正常新宇宙不应出现）：
```
[Worldgen] ⚠ 星球 id=xxx 非地中海但 factory 仍有 N 组稀有矿：若为读档前旧生成结果属预期（§16.1 旧档不回溯）；新宇宙内出现请上报 Lead。
```

## 9. Lead 实机验证步骤

> 前置：Lead 统一构建 `bin/.../DSP-MechDawn.dll` 后装进游戏；日志过滤 `[Worldgen]`。
> 全程**用新档**（`newgame 777`，`DevConsole` 已内置该命令：`GameDesc.SetForNewGame(algo, seed, starCount, 1, 1f)`）。

1. 主菜单/任意场景打开 DevConsole，执行 `newgame 777`（默认 64 星；也可 `newgame 777 64`）。等加载进入游戏。
2. 日志确认三件：
   - `[Worldgen] 稀有矿过滤（§6.2）：启用=是；…`（安装行）；
   - `[Worldgen] 检测到新宇宙：seed=777 birthPlanetId=103`；
   - `[Worldgen] 固定开局星系重建完成：6 轨…` + `[Worldgen] 轨道明细：1:熔岩 id=101 … 3:地中海 id=103 …`。
3. `loadplanet 101`（熔岩）→ 等 5–20 秒（异步 facting），日志应出现：
   - `稀有矿过滤（生成阶段）：星球 id=101 … 是否地中海=否 … → 移除稀有矿 N 组 / M 细胞 …；保留普通矿 K 组 / L 细胞`（N>0 说明原版给它刷了稀有矿并被删；N=0 说明原版本来没刷，属正常）；
   - `工厂加载：星球 id=101 … 是否地中海=否 … → 生成阶段已移除稀有矿 N 组 …；factory 稀有矿 0 组 / 0 细胞；普通矿 K 组 / L 细胞`。
   - **验收**：`factory 稀有矿 0 组`；落地/矿物面板里**仍有普通矿**可采（铁/铜/硅/钛/石/煤/油中该主题有的）。
4. `loadplanet 105`（极寒冻土）、`loadplanet 106`（飓风石林）各重复一次，同上验收「稀有矿 0 组、普通矿 > 0」。
5. `loadplanet 102`（气态巨星）→ 期望 `是否地中海=否（气态巨星…）`、`factory 稀有矿 0 组 / 普通矿 0 组`（原版气巨无矿脉）。
6. `loadplanet 103`（出生星球/地中海）对照：
   - `稀有矿过滤：… 是否地中海=是（…分布=Birth…）`；
   - `工厂加载：星球 id=103 … → 出生星球：按 §6.5 注入规则表…；factory 稀有矿 14 组 / 112 细胞 / 806,800；普通矿 0 组 / 0 细胞`；
   - 与 NOTES §8 的「14 组 / 112 细胞 / 806,800」一致；矿物面板只有 6 种珍奇、没有普通矿（§6.5 口径）。
7. （可选）其他星系任意 `loadplanet <id>`（星图上任选 non-birth 行星）：应同样打出「是否地中海=否 → 移除 N 组…；factory 稀有矿 0 组」。
8. 旧档回归：装载一个**改造前**的旧存档 → 不应出现任何 `稀有矿过滤`/`工厂加载 … 移除` 行，只有 `读取存档…跳过…`；矿脉与存档前一致（§16.1）。
9. 回滚验证（可选）：配置 `Features.Worldgen.OnlyMediterraneanRareVeins=false` 重启 → 安装行显示「启用=否」→ 新档非地中海星球恢复原版稀有矿分布（对照 `loadplanet 105` 的 factory 稀有矿 > 0）。

**快速核对矿脉数的小技巧**：`工厂加载` 行里 `factory 稀有矿 X 组 / Y 细胞 / Z` 与 `普通矿 K 组 / L 细胞` 就是从 `factory.veinPool` 现场统计的（`veinCursor` 遍历、`id==i` 有效格、按 `groupIndex` 去重），不需要额外命令。

## 10. 已知边界 / 本轮未做

1. **「其他地中海类型星球是否复制 §6.5 矿表」未做**（任务明确本轮只做「非地中海 = 0 稀有矿」）。当前其他地中海星球保留其原版珍奇矿，日志会打「地中海类型：保留珍奇矿（本轮不复制 §6.5 矿表）」。
2. **存档重载口径**：读档被判定为「旧档」，不再过滤（§16.1 / 任务口径）。已扫描/已落地的星球其 `veinGroups`（`PlanetData.ExportScannedData`）与工厂 `veinPool`（`PlanetFactory.Export`）已随存档持久化，读档后保持过滤结果；**从未扫描过**的星球在重载后会按原版重新生成 → 可能再次出现稀有矿。若后续要把「本 MOD 新档」也持久识别，需要在存档里落一个标志（例如复用 `PlanetData.modData` / 全局 ModData），属独立一步，本轮未做。
3. **工厂加载后不做实际删除**：只做只读校验 + 告警（理由见 §4；`RemoveVeinWithComponents` 的模型/哈希/物理副作用风险大）。生成阶段覆盖全部 3 条生成路径 + 扫描副本，正常新宇宙的 `factory 稀有矿` 恒为 0。
4. **气态巨星**无矿脉（原版 `GenerateVeins` 被跳过），日志会明确写「气态巨星（引擎不生成矿脉）」。
5. **其他 MOD 若把稀有产物写进普通矿类型**：会被本过滤删掉（产物集合命中即稀有），属预期口径；可用 `Worldgen.RareVeinProducts` 调整。
6. **天然铜 6180 只在出生星注入**；其他星球即使有 `Copper` 外观 + `productId=6180` 的矿脉也会被判稀有删除。
7. **性能**：只在 `SummarizeVeinGroups` 前遍历一次矿脉池（通常 < 1000 项，两阶段提交多一次 List 分配）；判定结果按 theme id 缓存。工厂加载统计同样 O(veinCursor)。可忽略。

## 11. 变更文件清单

| 文件 | 变更 |
|---|---|
| `DSPMechanicalDawn/Features/Worldgen/RareVeinPolicy.cs` | **新增**：`MedVerdict` 判定（可配置规则）、`IsRareVein`、`FilterRaw`（两阶段提交 + 幂等 + 组号重排）、`CountFactoryVeins`（只读统计）、描述/配置辅助 |
| `DSPMechanicalDawn/Features/Worldgen/WorldgenFeature.cs` | 新增 7 个配置项与 `RareVeinPolicy.Configure`；`BeforeSummarizeVeinGroups` 增加「非出生星球 → 稀有矿过滤」分流；新增 `TryFilterRareVeins` / `LogRareStage` / `OnFactoryLoaded` / `ResetRareState`；`OnGalaxyCreated` 读档分支清 `_pendingGalaxy` 并重置统计；安装 `PlanetData.NotifyFactoryLoaded` Postfix（找不到只告警，不阻断加载） |
| `DSPMechanicalDawn/Features/Worldgen/WorldgenPatches.cs` | 新增 `NotifyFactoryLoadedPostfix` 补丁入口（异常隔离） |
| `DSPMechanicalDawn/Features/Worldgen/IMPLEMENTATION-20261110.md` | 本文件 |

`BirthGalaxy.cs` 未改（6 轨重建逻辑保持已验证版本）；未改 csproj / manifest / README / 其它目录。

## 12. 静态自检（本轮已做 / 未做）

- ✅ 花括号/圆括号/方括号平衡扫描（跳过字符串与注释）通过：`RareVeinPolicy.cs` / `WorldgenFeature.cs` / `WorldgenPatches.cs`。
- ✅ 引擎 API 逐一核对（见 §4 表；`AddVeinData` 前提、`id==i` 有效性、`veinGroups` 聚合口径、工厂 Export/Import）。
- ✅ 判定顺序与日志字段对照任务书 B 项（星球 id / theme / 是否地中海 / 移除 N 组）逐项确认。
- ❌ 未 `dotnet build`（按纪律，由 Lead 统一构建）。
- ❌ 未启动游戏（按纪律，由 Lead 按 §9 实机验证）。
