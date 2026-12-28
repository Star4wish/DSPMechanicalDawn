# 世界生成：v3.0 §1.2 固定出生星系删矿表 + 母星系钛兜底（2026-12-28）

> 实现日期：2026-12-28
> 负责范围：仅 `Features/Worldgen/`：`RareVeinPolicy.cs`、`WorldgenFeature.cs`、`VeinDiag.cs`、`WorldgenSaveFlag.cs`、`NOTES.md`、本文件、`IMPLEMENTATION-20261110.md`（仅加指针说明）、`IMPLEMENTATION-读档重建.md`（标记位说明同步）；未改其它目录。
> **2026-12-28 修订（旧档不追溯）**：新增存档标记位 `FlagBanTable=0x04`（bit2）与 `WorldgenFeature.BanTableActive`/`ModWorldgenBanOrigin`；
> §1.2 删矿表与母星系钛兜底只在新宇宙与带该位的 v0.16 存档执行，0.15.0 旧 MOD 档（只有 `rareFilter`）读档只沿用稀有矿过滤。
> 已执行 `mechdawn-build.ps1 -Tag worldgen-flag`（0 警告 0 错误）与 `mechdawn-v3-validate.ps1`（exit 0，失败 0 / 既有警告 2 条）；未启动游戏。

## 1. 结论摘要

| 项 | 本轮实现 |
|---|---|
| 固定出生星系布局 | 核对 `BirthGalaxy.cs` 与 v3.0 §1.2 完全一致，**未改**（id 101–106、0.4/0.7/1.0/≈0.05/1.4/1.9 AU、月球绕地中海、103 为出生星） |
| 按行星 id 禁产表 | `101/106` 禁 `{1004}`；`104` 禁 `{1003,1004,1006}`；`105` 禁 `{1003,1004}`；硬编码在 `RareVeinPolicy.PlanetBanTable` |
| 母星系钛兜底 | 出生恒星系内**所有**行星（含卫星/气态巨星/非常规行星）删 `1004`；外星系普通矿脉不动 |
| 唯一注入点 | 仍只在 `PlanetData.SummarizeVeinGroups` 前缀改 `PlanetRawData.veinPool`；`RareVeinPolicy.FilterRaw` 扩展为 4 参数（稀有矿 + id 表 + 母星系钛兜底一次遍历） |
| 两阶段提交/幂等 | `RemovedCells==0 && BannedCells==0` 不改 raw；先在内存算 kept/groupIndex 重排，成功后才 `veinCursor=1` + `AddVeinData`；异常 raw 原样 |
| 新档/旧档 | 新宇宙 / 带 `FlagBanTable` 位的 v0.16 存档：应用稀有矿过滤 + §1.2 id 表 + 母星系钛兜底；0.15.0 旧 MOD 档（仅 `rareFilter`）：只沿用稀有矿过滤，跳过 §1.2；原版旧档：不动 |
| 开关 | 仍由 `EnableWorldgen` 与 `Worldgen.OnlyMediterraneanRareVeins` 控制；未新增配置项；存档标记 flags 新增 bit2（仍为 18 字节、version=1） |
| 日志/诊断 | 生成阶段日志增加母星系/生效禁产/禁产计数与按产物明细；工厂加载增加禁产矿残留统计与告警；`veins` 增加 `[禁产规则]` 与 `[禁产自检]` |

## 2. 规则表

产物 item id：`1003` 硅石、`1004` 钛石、`1006` 煤（与 `PlanetModelingManager.veinProducts` 的 MiningItem 一致；`NOTE` 的 `1011/1012/1013/1014/1016` 是珍奇矿，不属本表）。

| 行星 id | 角色 | 禁产 | 保留 |
|---:|---|---|---|
| 101 | 熔岩（1 环） | 1004 | 1003 硅石、铁/铜/煤等 |
| 102 | 气态巨星（2 环） | —（引擎不生成矿脉） | 氢/重氢采集 |
| 103 | 地中海（出生星，3 环） | 只保留 §6.5 的 6 珍奇（Replace）；兜底删 1004 | 既有 `WorldgenRules.Full` 14 组/112 细胞/806,800 |
| 104 | 月球（地中海卫星） | 1003、1004、1006 | 铁/铜/石油等 |
| 105 | 极寒冻土（4 环） | 1003、1004 | 煤、铁/铜/石油、冰/水 |
| 106 | 飓风石林（5 环） | 1004 | 1003 硅石、铁/铜/煤/石油 |
| 母星系任意其它行星 | 兜底 | 1004 | 其它普通矿 |
| 外星系任意行星 | — | 无（仅既有 §6.2 稀有矿过滤） | 普通矿包含 1004 原样 |

`101/104/105/106` 的 `1004` 同时满足 id 表与母星系兜底，`FilterRaw` 优先记入 `TableBanned*`，不会重复删除/计数；母星系内其它行星（如 103、非常规行星）的 `1004` 记入 `FallbackTitanium*`。

## 3. 母星系判定（`RareVeinPolicy.IsInBirthStarSystem`）

```csharp
if (galaxy.birthStarId > 0 && star != null) return star.id == galaxy.birthStarId;   // 首选：出生星所属恒星
if (galaxy.birthPlanetId > 0) return planet.id / 100 == galaxy.birthPlanetId / 100; // 兜底：planet.id = star.id*100 + index + 1
return star != null && star.index == 0;                                           // 再兜底
```

- `galaxy.birthStarId` 由 `UniverseGen.CreateGalaxy` 在扫描 `Distribute==Birth` 主题的出生星时写入（`_ref/UniverseGen.txt:118-133`）。
- `planet.star` 对卫星（`orbitAround>0`）同样指向母星；因此「含卫星/任何非常规行星」不需要遍历 `star.planets` 或依赖轨道。
- 读取存档同样由 `CreateGalaxy` 重新生成星系并填充 `birthStarId`；扫描副本 `GetUnloadedCopy` 共享 `GalaxyData`/`StarData` 引用，判定一致。
- 外星系行星 id ≥ 201（`star.astroId = id*100`），不会命中 101/104/105/106 表；`removeHomeTitanium=false` 时 `FilterRaw` 不碰普通矿。

## 4. 执行时序与幂等

`PlanetData.RegenerateRawDataImmediately`（`_scratch/GameFull.cs:207371-207392`）、`PlanetComputeThreadMain`（`:551609-551615`）、`PlanetScanThreadMain`（`:551726-551732`）三条路径都是：
`GenerateVeins() → SummarizeVeinGroups() → …`，随后 `PlanetFactory.Init` 把 `PlanetRawData.veinPool` 整体拷进工厂（`:207890-207899`）。

`WorldgenFeature.BeforeSummarizeVeinGroups`（`SummarizeVeinGroups` Prefix）：

1. 非出生星 → `TryFilterRareVeins`：
   - `verdict = RareVeinPolicy.Evaluate(planet)`；
   - `removeRare = !verdict.Is`（保持既有 §6.2 行为：非地中海删稀有矿，地中海保留）；
   - `planetBans = GetPlanetBannedProducts(planet.id)`；`removeHomeTitanium = IsInBirthStarSystem(planet)`；
   - 无任何规则时（如外星系地中海）→ 仅打保留日志；否则 `FilterRaw(raw, removeRare, planetBans, removeHomeTitanium)`。
2. 出生星（`planet.id == _pendingBirthPlanetId`）：
   - `_pendingUniverse=true` 时走既有 §6.5 注入（幂等标记 `productId==1002`，最多 3 次；factory 已存在时清除 `_pendingUniverse`）；
   - 随后总是 `TryFilterBirthPlanetBans`（只删禁产，`removeRare=false`）：Replace 表无 1004 时为 no-op；AddOnly/注入失败/读档 raw 重生时仍保底。

`FilterRaw` 两阶段提交：

1. 阶段 1（只算不改）：遍历 `veinPool[1, veinCursor)`，跳过 `id != i` 的空槽；按优先级判定
   `removeAsRare` → `removeAsTableBan` → `removeAsHomeTitanium`；保留细胞重排 `groupIndex=1..N` 并清运行期字段；
2. 阶段 2（提交）：仅当 `RemovedCells>0 || BannedCells>0` 时 `raw.veinCursor=1` 后逐个 `raw.AddVeinData(kept[i])`；
3. 幂等：同一 raw 再次调用 `RemovedCells==0 && BannedCells==0` 直接返回不改；被引擎重生成后会再次应用。

统计按星球 id 记录到 `_rareStats`（`RareFilterStat`，`Merge` 保留最近一次数值并累加 `RunCount`），`ResetRareState` 在新宇宙/读档时清空。

## 5. 新档 / 旧档边界

| 场景 | 行为 |
|---|---|
| 新宇宙（`GameMain.NewGame → CreateGalaxy`） | `BanTableActive=true`；应用稀有矿过滤 + §1.2 id 禁产 + 母星系钛兜底 |
| v0.16 本 MOD 存档（`MDWG`，`rareFilter=1 banTable=1`）读档 | `_pendingGalaxy` 指向重建星系；`BanTableActive=true`；落地/扫描/工厂 Init 重生成 raw 时继续全套；已保存工厂 `veinPool` 不改写 |
| 0.15.0 旧 MOD 存档（`MDWG`，`rareFilter=1 banTable=0`）读档 | `_pendingGalaxy` 仍设置（既有稀有矿过滤继续）；`BanTableActive=false` → `planetBans=null`、`removeHomeTitanium=false`；跳过 §1.2 删矿表与钛兜底（旧档不追溯） |
| 原版旧档（无 `MDWG` 标记） | `_pendingGalaxy=null` → 不判定、不改矿脉（旧档不追溯） |
| `Worldgen.OnlyMediterraneanRareVeins=false` | 稀有矿过滤与 §1.2 删矿表都不执行（同为 `RareVeinPolicy.Enabled` 控制） |
| `EnableWorldgen=false` | 全部 Worldgen 补丁不装 |

存档标记（`WorldgenSaveFlag`，2026-12-28 修订）：

- 18 字节格式不变，`MarkerVersion` 仍为 1；`flags` 新增 bit2 `FlagBanTable=0x04`，`KnownFlags=0x07`；旧标记（只有 bit0/bit1）仍合法。
- 读档：`SavedBanTable = (flags & 0x04) != 0`（旧档 false）；`ResetParsedState` / `ResetForNewGame` / `ClearAfterUse` 清零。
- 写标记：`banTable = RareVeinPolicy.Enabled && WorldgenFeature.ModWorldgenBanOrigin`；
  `ModWorldgenBanOrigin`：新宇宙=true；读带位存档=true；读 0.15 旧档 / 原版旧档=false。
  因此读 0.15 旧档再存盘保持 `banTable=0`（不升级成 v0.16 档），`rareFilter` 位仍按 `ModWorldgenSaveOrigin` 原意保留。
- 读档日志增加 `banTable=0/1`；旧档额外打印
  「旧 MOD 存档标记不含删矿表位（v0.16 新增）→ 跳过 §1.2 删矿表与母星系钛兜底，仅沿用稀有矿过滤」。
- 会话状态：`BanTableActive` 控制 §1.2 执行（新宇宙=true；读档=`SavedBanTable && RareVeinPolicy.Enabled`；旧档/原版=false）；
  `ModWorldgenBanOrigin` 只用于写标记，防止旧档重存被升级。

## 6. 日志与 `veins` 诊断

新增/变更：

- 安装日志：`[Worldgen] 固定出生星系删矿表（§1.2）：行星101 禁{1004}；…；出生恒星系…全部行星兜底禁{1004}（外星系普通矿脉不动）`
- 生成阶段：`[Worldgen] 生成阶段过滤：星球 id=… 是否地中海=…；母星系=…；生效禁产=… → 移除稀有矿 X 组/…；移除禁产矿 Y 组/…（id表 a 细胞 / 母星系钛兜底 b 细胞）；保留矿 …`
- 禁产明细：`[Worldgen] 禁产矿明细（已移除，按产物）：产物1003 = … | 产物1004 = … | 产物1006 = …`
- 工厂加载：`… → 生成阶段已过滤 N 次：稀有矿 …；禁产矿 …；factory 稀有矿 …；禁产矿 0 组 / 0 细胞；普通矿 …`
- 残留告警：`⚠ 星球 id=… 仍有禁产矿 …（生效禁产=…）…`
- 读档标记：`检测到本 MOD 世界生成标记（fixedLayout=… rareFilter=… banTable=… starCount=… homePlanetCount=…）`；写标记 `已写入存档标记：fixedLayout=… rareFilter=… banTable=… starCount=… homePlanetCount=…`
- 读档分支：v0.16 `banTable=1` 打印继续全套；旧 MOD 档打印「旧 MOD 存档标记不含删矿表位（v0.16 新增）→ 跳过 §1.2 删矿表与母星系钛兜底，仅沿用稀有矿过滤」
- `veins`：`[禁产规则] 母星系=是/否 生效禁产=… 过滤=…`；新宇宙/v0.16 显示 `生效禁产=…`、`过滤=稀有矿过滤+§1.2删矿表生效`，
  `[禁产自检] 生效禁产=…：残留 无（PASS）/ …（FAIL）`；旧 MOD 档显示 `生效禁产=无（§1.2 删矿表未启用：旧 MOD 存档标记不含删矿表位，v0.16 新增，旧档不追溯）`、
  `过滤=稀有矿过滤生效；§1.2 删矿表未启用（旧档不追溯）`，`[禁产自检]` 只提示状态、不判 PASS/FAIL；原版旧档/未启用显示 `过滤=未生效（旧档/未启用）`

## 7. Lead 实机验证步骤（新档）

1. 启动游戏（部署由 Lead 统一完成），DevConsole `newgame 777`（或任意 seed）；确认安装日志/轨道日志。
2. `loadplanet 101` → 等 facting → 日志应有 `生成阶段过滤`（母星系=是、生效禁产=id表{1004}+母星系钛兜底{1004}、禁产明细 1004）、`工厂加载 … factory 禁产矿 0 组 / 0 细胞`；`veins` 应列出 1003 硅且无 1004，自检 PASS。
3. `loadplanet 104` → 禁产 {1003,1004,1006}，工厂禁产 0；`veins` 应无 1003/1004/1006，自检 PASS。
4. `loadplanet 105` → 禁产 {1003,1004}，工厂禁产 0；应保留 1006 煤；`veins` 自检 PASS。
5. `loadplanet 106` → 禁产 {1004}，保留 1003 硅；自检 PASS。
6. `loadplanet 103` → 既有 6 珍奇（14 组/112 细胞/806,800），无普通矿、无 1004；自检 PASS。
7. `loadplanet 102` → 无矿脉、无告警。
8. 任意外星系普通行星 `loadplanet <id>` → `veins` 显示母星系=否/生效禁产=无；若原版有 1004 应保留；稀有矿仍按 §6.2 过滤（既有规则）。
9. 旧档：装载无标记原版旧档，日志应无删矿/过滤行（`veins` 与存档前一致）。
10. 新档 `save` → 重启读档 → 日志 `读档：本 MOD 存档标记含删矿表位（banTable=1）→ 继续做稀有矿过滤 + §1.2 删矿表与母星系钛兜底…`；尾标记 `banTable=1`；再 `loadplanet 101/105`，`veins` 仍 PASS；再次存档仍 `banTable=1`。
11. 0.15.0 旧 MOD 档（`TESTMD`，`fixedLayout=1 rareFilter=1 banTable=0`）→ 日志 `banTable=0` + `旧 MOD 存档标记不含删矿表位（v0.16 新增）→ 跳过 §1.2 删矿表与母星系钛兜底，仅沿用稀有矿过滤`；不再出现删矿表移除/`禁产矿明细 … 产物1004`；`veins` 显示稀有矿过滤生效、§1.2 删矿表未启用（旧档不追溯），自检不判 PASS/FAIL；`save` 后尾标记仍 `banTable=0`。

## 8. 静态自检（已做 / 未做）

- ✅ 三个改动 `.cs` 的 `{}`/`()`/`[]` 与字符串/字符/注释状态机平衡扫描通过。
- ✅ 新符号交叉核对：`FilterRaw(raw, bool, int[], bool)` 调用点仅 `TryFilterRareVeins` / `TryFilterBirthPlanetBans`（旧 `FilterRaw(raw)` 调用已全部更新）；`RareFilterStat` 新字段在 `Merge` 与日志全部有读写。
- ✅ 引擎 API 核对：`GalaxyData.birthStarId` / `birthPlanetId`、`PlanetData.star` / `id`、`StarData.id` / `index` / `astroId`、`PlanetRawData.veinPool/veinCursor/AddVeinData`、`PlanetFactory.veinPool/veinCursor`。
- ✅ `string.Format` 占位符与实参数逐一核对（`LogRareStage` 16 项、`OnFactoryLoaded` 15 项）。
- ✅ 构建：`mechdawn-build.ps1 -Tag worldgen-flag` → 0 警告 0 错误（dll 1,209,344 bytes）。
- ✅ 校验器：`mechdawn-v3-validate.ps1` → exit 0（失败 0 / 警告 2 条既有）。
- ✅ 新符号交叉核对：`FlagBanTable` / `SavedBanTable` / `BanTableActive` / `ModWorldgenBanOrigin` / `DescribeSessionBans` / `IsBanTableActiveForPlanet`。
- ❌ 未启动游戏（由 Lead 按 §7 实机验证）。

## 9. 变更文件

| 文件 | 变更 |
|---|---|
| `Features/Worldgen/RareVeinPolicy.cs` | 新增 `PlanetBanTable`、`IsInBirthStarSystem`、`GetPlanetBannedProducts`、`IsProductBanned`、`EffectiveBanList`、`DescribeBanTable`、`DescribeEffectiveBans`；`FilterRaw` 扩展 4 参数并记录禁产统计；`RareFilterStat` 新增 `Banned*` 字段；新增 `CountFactoryBannedVeins`、`DescribeBannedProducts`、`JoinIntArray` |
| `Features/Worldgen/WorldgenFeature.cs` | 增设 `BanTableActive`（§1.2 执行门控）与 `ModWorldgenBanOrigin`（写标记来源）；读档分流：旧 MOD 档只留稀有矿过滤、`BanTableActive=false`，v0.16 新档/新宇宙全套执行；`TryFilterRareVeins` 按 `BanTableActive` 传 `planetBans`/`removeHomeTitanium`；`TryFilterBirthPlanetBans` 旧档直接跳过；新增 `DescribeSessionBans`、`IsBanTableActiveForPlanet`；`OnFactoryLoaded` 旧档不计禁产残留、不误报；安装日志增加删矿表描述（原功能保留） |
| `Features/Worldgen/WorldgenSaveFlag.cs` | 新增 `FlagBanTable=0x04`（`KnownFlags=0x07`）、`SavedBanTable`；读档解析与日志 `banTable=0/1`；写标记按 `RareVeinPolicy.Enabled && ModWorldgenBanOrigin` 置位（旧档重存保持 0）；`ResetParsedState/ResetForNewGame/ClearAfterUse` 清零 |
| `Features/Worldgen/VeinDiag.cs` | `veins` 增加 `[禁产规则]` 行与按产物 `[禁产自检]`（PASS/FAIL）；旧 MOD 档显示“稀有矿过滤生效；§1.2 删矿表未启用（旧档不追溯）”，不误报 PASS |
| `Features/Worldgen/NOTES.md` | 追加 §14（布局核对、规则、判定、时序/旧档、日志、实机验证、风险）；2026-12-28 修订补充存档门控与旧档分流 |
| `Features/Worldgen/IMPLEMENTATION-20261228-删矿表与母星系钛兜底.md` | 本文件 |
| `Features/Worldgen/IMPLEMENTATION-20261110.md` | 顶部加指针说明（FilterRaw 签名已扩展） |
| `Features/Worldgen/IMPLEMENTATION-读档重建.md` | 标记 flags 说明同步 bit2 与旧档兼容 |

未修改 `BirthGalaxy.cs`、`WorldgenRules.cs`、`PlanetResourceUi.cs`、`VeinNaming.cs`、`NativeCopperVein.cs`、`WorldgenPatches.cs`、`Data/*`、`Core/*` 或其它 Features 目录。
