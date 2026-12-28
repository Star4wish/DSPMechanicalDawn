# 引力弹弓（2715）v3.0 恢复实施笔记

> 对应方案：`开发文档\机械黎明-统一开发方案-v3.0-20261227.md` §1.4 / §4.2 M1 / §4.3 玩法路径 / §5.1。
> 初版为「上一轮半成品续作 + 勘误」（未构建）；**2026-12-28 修正轮**只改 `Features\Slingshot\SlingshotEnergy.cs` 与本 NOTES，把能耗/门槛/报价的计价速度固定为 4 AU/s（不再叠加机甲曲速），已通过指定构建脚本与 v3 只读校验；未启动游戏、未部署、未改游戏 cfg / Data / Core / 其它 Features / manifest。

## 1. 上一轮半成品评估结论

上一轮已落地以下主体修改，本轮逐一核对通过：

- `SlingshotBuildingCore.cs`：同星系限制已从目标校验中移除（`IsTargetValid` 只拒绝不存在的星球与弹弓自身所在星球）；新增 `CurrentStar()`、`StarDistanceLY()`、`PlanetDistanceAU()`、`CandidateStars()`、`PlanetsOfStar()`。
- `SlingshotConsts.cs`：`DefaultPowerGW` 已改为 `0.8`；速度 4 AU/s、蓄能 3 s、能量注资 true 与 v3.0 一致；`SlingshotStatus.TargetInvalid` 注释已去掉「同星系」语义。
- `SlingshotEnergy.cs`：能耗/门槛/1000 u 下限/固定 3 s 蓄能/掉电中止逻辑已按 v3.0 口径，仍按任意目标距离计算，没有跨星系假设。
- `SlingshotVoyage.cs`：航行状态机只依赖目标行星 ID 与 `uPosition`/`realRadius`，无「必须在其它恒星系」假设；已含短途（同星系/月球线）到达交还距离压缩逻辑（半成品已具备，本轮核对通过）。
- `SlingshotWindow.cs`：星系选择页包含本星系，行星下拉列所选星系全部可选行星（含卫星）并按距离排序；分页/下拉交互保留。
- `SlingshotDiag.cs`、`SlingshotEjectorGuard.cs`：诊断与炮口朝向不再做同星系过滤。

本轮补完/修正：

1. `SlingshotEnergy.DumpEnergy` 原先“ 每 1 GW=…（J/tick）”误把随 `PowerGW` 系数变化的 `PerTickJ` 当成 1 GW（0.8 时显示「每 1 GW=0.80 GW（13,333,333 J/tick）」），已改为固定 `1 GW = 16,666,667 J/tick`，并另列「当前系数基准」。
2. `SlingshotDiag.DumpTargets` 的排除星球改为优先取当前星球 2715 的建筑所在星球（与窗口一致；没有建筑时退回玩家当前星球），预计航时改用 `SlingshotVoyage.EtaText`，与窗口的有效速度口径一致。
3. `SlingshotDiag` 顶层帮助文字中过时的「2 m 内」改为「触发距离内」。
4. 新建本文件 `NOTES.md`。

## 2. 改动文件清单

| 文件 | 本轮动作 |
|---|---|
| `Features\Slingshot\SlingshotBuildingCore.cs` | 核对（上一轮已改）；无新改动 |
| `Features\Slingshot\SlingshotConsts.cs` | 核对（上一轮已改）；无新改动 |
| `Features\Slingshot\SlingshotEnergy.cs` | 核对 + 修正诊断中的 1 GW 换算标签、注释 |
| `Features\Slingshot\SlingshotVoyage.cs` | 核对（上一轮已加短途到达压缩）；无新改动 |
| `Features\Slingshot\SlingshotWindow.cs` | 核对（上一轮已改）；无新改动 |
| `Features\Slingshot\SlingshotDiag.cs` | 核对 + 修正候选列表排除项/ETA/帮助文案 |
| `Features\Slingshot\SlingshotEjectorGuard.cs` | 核对（上一轮已改）；无新改动 |
| `Features\Slingshot\NOTES.md` | 新建 |

## 3. UI 行为

- **目标星系**：`CandidateStars()` 返回全部星系（含玩家当前星系），按距当前星系由近到远排序；当前星系距离 0 排第一并标注 `（本星系）`。保留 9 行/页分页页（`_starPageIndex`、`ListPageRows`、`IndexOfStar`、`_stars`）。
- **目标行星**：选定星系后 `PlanetsOfStar(star, excludePlanetId)` 列出该星系全部行星/卫星（气态巨星也列出），排除弹弓所在星球（`state.PlanetId`）；按 `PlanetDistanceAU`（到玩家的三维中心距离）稳定插入排序，距离相同保持原轨道顺序。保留 7 行固定下拉 + 滚轮/范围提示交互。
- **打开窗口**：无存档目标时默认选中并提交列表第一项（当前星系内距玩家最近的可选行星），并回填提示；有存档目标时同步到目标所在星系与行星。
- **状态卡/按钮**：`弹射`按钮仅在 `SlingshotVoyage.Occupied`（蓄能/航行/到达）时禁用；状态判定只看总开关、建筑存在、目标合法性（存在且非弹弓所在星球）、玩家在行星表面且在触发距离内、机甲核心能量上限、电网能耗门槛；**没有用星系列表/同星系做任何拒绝**。
- **目标解析与发射**：`CommitSelection` → `IsTargetValid(planetId, state.PlanetId)` → `SlingshotVoyage.TryStartCharge`，统一走同一套校验。无目标或非法目标时提示原因，不会偷偷改选。
- **窗口能量显示**：当前窗口固定行显示「供电 = 电量 X%」，详细 MW/GW/GJ 文案出现在 `TryStartCharge` 拒绝提示（经 `SlingshotEnergy.TryQuote` 生成）和 DevConsole `slingenergy` / `slingvoyage`；换算函数 `FormatEnergy`（J/MJ/GJ/TJ）与 `FormatPowerFromPerTick`（MW/GW）已核对与 v3.0 口径一致。

## 4. 同星系航行处理核对

- 目标以 `TargetPlanetId` 记录，航行中每帧直接读目标 `uPosition` 与 `realRadius`，不查目标星系、不要求跨星系。
- 蓄能→弹射→巡航→到达各阶段没有「starmap 只能选其它星系」之类的判断；`TickCruise` 位置覆写、转向锁、E1 注资、到达判定对同星系/跨星系完全同一路径。
- 同星系超短航程：若弹射点已在默认到达球（`ArriveThreshold=8000 u`）内，`TickCruise` 会把交还距离压缩为剩余表面距离的一半（下限 200 u，且不超过剩余距离的一半），单帧步长同步钳到 `surfaceDistanceStart - handoff`，避免「原地到达」和跨过目标；下一帧按 `surfaceDistance <= ArriveThreshold` 进入到达段。
- 距离小于 1000 u 时能量报价钳到 1000 u（`SlingshotEnergy.TryQuote` 与 `DumpEnergy` 估算一致），避免 0 距离/除零。
- 蓄能期掉电：`SlingshotEnergy.Heartbeat` 在供电率 < 50% 连续 30 tick 时返回原因，`SlingshotVoyage.OnControllerPostfix` 立即 `Abort`（恢复 consumer 字段、清状态、提示，不回滚玩家位置）。
- 存档恢复：`SlingshotSaveState` 只存 `entityId + targetPlanetId`，读档恢复 `TargetPlanetId` 并重算 `TargetStarId`，不依赖目标在其它星系。读档后不续飞（0.12.0 自然继承口径）。

## 5. 能量核对结果

公式与默认值（`SlingshotEnergy.TryQuote`、`SlingshotConsts`）：

- 总能耗 `E(J) = SlingshotPowerGW × 1e9 × 计费时长 T`，`T = 距离u / 计费速度u/s`。
- 距离 = 建筑 `uPosition` 到目标行星 `uPosition` 的直线距离减去目标 `realRadius`，低于 1000 u 钳到 1000 u。
- **计费速度**（用于 E/P/门槛/预检日志，2026-12-28 修正）：固定取 `SlingshotConsts.CruiseSpeedU` = `SlingshotSpeedAU × 40000`，默认 4 AU/s = 160,000 u/s，**不叠加机甲曲速**。
- **实际航行速度**（位移/HUD 预计与剩余航时）：有效速度 = 基础 4 AU/s + 机甲曲速贡献（`SlingshotVoyage.PredictedCruiseSpeedU`）；0.10.0 行为保持不变，只影响飞多久，不影响能耗报价。
- 蓄能固定 3 s（`SlingshotChargeSeconds=3`），所需功率 `P = E / 3 s`，蓄能期把该建筑 consumer 的 work/idle 能耗临时改为 `P/60` J/tick，由原版电网真实结算；起飞瞬间恢复原字段。
- 发射门槛二选一：电网发电能力 `energyCapacity ≥ P`（均为 J/tick）或电网储能 `energyStored ≥ E(J)`。都不满足则拒绝并提示所需功率/当前发电/所需储能/当前储能。
- `DefaultPowerGW=0.8` 时的化简（计费速度固定 4 AU/s）：`P(GW)=距离(AU)/15`、`E(GJ)=距离(AU)/5`。
  - 2 ly = 120 AU → **8 GW / 24 GJ**
  - 3 ly = 180 AU → **12 GW / 36 GJ**
  - 5 ly = 300 AU → **20 GW / 60 GJ**
  - 同星系 2.36 AU = 94,400 u → **E=472 MJ、P=157.3 MW**（旧口径因叠加曲速稀释为 117.98 MJ / 39.3 MW，已修正）
  - 同星系 0.6 AU → 约 **40 MW / 120 MJ**；1000 u 下限 → 约 **1.7 MW / 5 MJ**
  - 同星系 0.05 AU（未钳制前约 2000 u）→ 约 3 MW / 10 MJ，按实际表面距离与真实相位角由 UI/诊断实时报价。
- 配置默认：`SlingshotSpeedAU=4`、`SlingshotChargeSeconds=3`、`SlingshotEnergyInjection=true`、`SlingshotPowerGW=0.8`；说明文案已更新为 v3.0 口径。

## 6. 未改游戏 cfg 的提醒

- 游戏侧 `BepInEx\config\org.xcm.dsp.mechdawn.cfg`（或对应 BepInEx 配置目录）**本轮未改**。
- 若该 cfg 在旧版本时已生成并保留了 `SlingshotPowerGW = 1`（旧默认），BepInEx 会继续使用 1.0，而不是 0.8。需手动删除该键或改为 `0.8` 后重启游戏；本轮未加入自动迁移（避免把有意自定义为 1.0 的玩家强制改回）。
- 旧 cfg 若保留 `SlingshotChargeSeconds = 1.5` 或 `SlingshotTriggerMeters = 2`，`SlingshotConfig.Init` 已有旧默认迁移逻辑（1.5→3.0、2→3.0），无需手动处理。
- 其它 `Slingshot*` 键（Enabled/ArriveThreshold/CruiseInvincible 等）未在本轮改动。

## 7. 静态自检与风险

- 初版未执行 `dotnet build`；**修正轮已按指定脚本构建（0 警告 0 错误）并运行 `mechdawn-v3-validate.ps1`（exit 0）**。已人工核对改动文件花括号配对、`using` 完整、跨文件调用签名存在（`CandidateStars`/`PlanetsOfStar`/`PlanetDistanceAU`/`CurrentStar`/`StarDistanceLY` 全仓唯一且调用点均匹配），未发现 `TODO/FIXME/NotImplemented`、重复类/方法或未完成分支。
- **能量口径与曲速已解耦（2026-12-28 修正）**：旧实现 `TryQuote`/`EstimateText` 误用“有效速度 = 4 AU/s 基础 + 机甲曲速贡献”，导致已解锁曲速的玩家能耗/门槛被稀释（新档初始曲速约 12 AU/s → 有效约 16 AU/s → 能耗约为 v3.0 口径的 1/4，2 ly 仅约 2 GW）。现 E/P/门槛/预检日志统一固定 4 AU/s 计价，2 ly=8 GW/24 GJ 恢复为硬口径；实际航行速度与 HUD 航时仍按有效速度（0.10.0 既有行为），两者不再互相影响。
- **能量报价展示位置**：窗口只在发射被电网拒绝时显示完整 MJ/GJ/MW/GW 文案；正常选中目标时窗口显示距离与预计航时，不主动展示 E/P（与既有 UI 布局一致）。如需“选中即报价”，建议在 `CommitSelection` 追加 `SlingshotEnergy` 估算，但会改变 0.13.0 已验收的提示行长度，本轮未擅自扩 UI。
- **范围外遗留文案（未改，需 Lead/后续 M4 处理）**：`Data\GeneratedText.cs` 的 2715 物品描述与 1984 科技描述/结论仍写「无法选择本星系目标 / pick a planet in another star system」「站在 2 m 内」；`Data\GeneratedItems.cs:145` 注释仍写「跨星系航行」。这些不在本轮允许修改的目录内，且与本次解除同星系限制的新行为矛盾。
- **旧诊断命令帮助**：`Core\DevConsole.cs` 若存在旧参数说明不在本轮范围内；`SlingshotDiag` 自身帮助已更新。
- **实机待验证**（本轮未启动游戏/未部署）：打开本星系 2715 窗口 → 选择同星系其它行星/月球 → 观察目标/剩余/提示显示与 `slingtargets` 列表 → 以低保底电网验证 40 MW 级同星系航线可发射/蓄能/到达；另用 `slingenergy` 复核 0.8 系数下 2 ly=8 GW/24 GJ 与同星系 2.36 AU=472 MJ/157.3 MW 等数值。

## 8. 2026-12-28 修正：能耗/功率/门槛计价速度固定 4 AU/s（v3.0 §1.4）

### 8.1 改动

| 文件 | 改动 |
|---|---|
| `SlingshotEnergy.cs` | `TryQuote` 计价速度由 `SlingshotVoyage.PredictedCruiseSpeedU()` 改为 `SlingshotConsts.CruiseSpeedU`；`EstimateText` 同步改；`quote.SpeedU`/`quote.EtaSeconds` 注释与含义明确为**计费速度/计费时长**（`EtaSeconds = distanceU / 计费速度`，仅用于 E/P，非实际航行 ETA）；拒绝文案、预检/启动/结束日志、`DumpEnergy` 标签改为「计费速度/计费时长」，短途时长格式化由 `"0"` 改 `"0.##"`（避免 0.15 s 显示成 0 s）。E 公式、`P=E/ChargeSeconds`（3 s 固定）、1000 u 下限、二选一门槛与真实扣电逻辑均未变。 |
| `SlingshotWindow.cs`、`SlingshotDiag.cs` | **未改**。窗口不直接展示 E/P（`grep SlingshotEnergy` 无引用）；`BuildEtaText`（剩余/预计）与 `SlingshotDiag.DumpVoyage`/`DumpTargets` 的 ETA 用有效速度，属实际航时，保留；诊断中的报价经 `DumpEnergy`/`EstimateText` 自动变为计费口径。 |
| `SlingshotVoyage.cs` | **未改**（不在允许范围）。`PredictedCruiseSpeedU()`/实际巡航位移/E1 注资/HUD 有效速度保持；`:224` 的 `0.8 GW × EtaSeconds` 日志随引用自动变为计费时长，语义一致。 |
| `SlingshotConsts.cs` | **未改**（默认 `PowerGW=0.8`、`SpeedAU=4`、`ChargeSeconds=3`、`EnergyInjection=true` 已正确）。 |

### 8.2 公式与预期表

```
计费速度 v = SlingshotConsts.CruiseSpeedU = SlingshotSpeedAU × 40,000 = 160,000 u/s（默认 4 AU/s，不叠加曲速）
距离 d(u) = max(|target.uPosition - buildingUPos| - target.realRadius, 1000)
计费时长 T(s) = d / v
E(J) = PowerGW × 1e9 × T
P(W) = E / max(ChargeSeconds, 0.5)     // 默认 3 s
门槛：电网发电能力 ≥ P  或  电网储能 ≥ E
```

| 目标 | 距离 | 计费时长 | E（PowerGW=0.8） | P（蓄能 3 s） |
|---|---:|---:|---:|---:|
| 同星系实机样例 | 2.36 AU = 94,400 u | 0.59 s | **472 MJ** | **157.3 MW** |
| 同星系 0.6 AU | 24,000 u | 0.15 s | 120 MJ | 40.0 MW |
| 1000 u 下限 | 1,000 u | 0.00625 s | 5 MJ | 1.7 MW |
| 2 ly（最近外星系） | 120 AU = 4,800,000 u | 30 s | 24 GJ | 8.00 GW |
| 3 ly（典型） | 180 AU = 7,200,000 u | 45 s | 36 GJ | 12.00 GW |
| 5 ly | 300 AU = 12,000,000 u | 75 s | 60 GJ | 20.00 GW |

### 8.3 UI / NOTES 处理

- 窗口不主动展示能耗报价（仅发射被电网拒绝时由 `TryQuote` 提示）；拒绝提示现包含「按 4 AU/s 计价」，例如 `本航程需要 472.00 MJ（0.8 GW × 计费时长 0.59 s，按 4 AU/s 计价，距离 2.36 AU ...）`。
- 窗口「预计/剩余」航时仍按有效速度（含曲速）显示，与能耗计的「计费时长」分开，不误导为同一时间。
- `DumpEnergy` 顶部标明「计费速度固定 4 AU/s 不叠加机甲曲速」，当前计划/下次发射估算以「计费速度/计费时长」展示；`slingvoyage`/`slingenergy` 可直接复核。

### 8.4 校验结果

- 构建：`mechdawn-build.ps1 -Tag slingshot-energy`（Release）通过，**0 警告 0 错误**，产物 `bin\Release\DSP-MechDawn.dll` = 1,207,808 字节。
- 校验：`mechdawn-v3-validate.ps1` 结果 `PASS (exit 0)`，失败 0 项；警告 2 项均为既有无关项（`tech:1982` 仅含 6006、`Recipe_8056_Desc` 旧文案「海绵钛」）。
- 数值自检（PowerGW=0.8、v=160,000 u/s、蓄能 3 s）：2.36 AU=94,400 u → T=0.59 s、E=472,000,000 J=472 MJ、P=157,333,333 W≈157.3 MW；120/180/300 AU → 24/36/60 GJ、8/12/20 GW。
