# 2706 质量驱动器 本轮实现说明（2026-11-10）

> 范围：只改 `DSPMechanicalDawn/Features/MassDriver/`。
> 对应审计：`_analysis/audit-20261110/设计实现差距报告.md` §3 P0-2、§5.3（12-e / 12-h / 12-b）。
> 设计依据：`_archive/机械黎明-历史归档-总设计-v1.11.md` §12.6、§12.8.1、§12.5.7、§12.10.4。
> 构建：**本文件作者没有运行 `dotnet build`**（按任务约定由 Lead 统一构建，避免并发写 obj）。
> 已做静态编译验证：用 SDK 自带 Roslyn（`dotnet exec csc.dll`）+ 游戏 `DSPGAME_Data/Managed` 全部程序集
> + BepInEx/CommonAPI 引用，对工程全部 46 个 `.cs` 做了**一次性临时编译**（输出到 `%TEMP%`，
> **不写工程 obj/bin**）→ **0 error**；仅有 1 条无关的 `/noconfig` warning。
> 实机行为仍需 Lead 按 §5 验证。

---

## 0. 一句话结论

本轮把 2706 从「M0 伪发射原型」推进到「**真发射观测 + 存档持久化 + 取回 + 拆返还**」：
删除了机械兜底假交付（D），补了工厂私有段存档（A，经 `Core/FactorySaveSection` 容器 `MDSE`）、`PickFrom` 取回（C）、
两条拆除路径的缓冲返还（B），并对「DevConsole 摆放导致仰角判定失真」加了最小坐标系校正补丁（E）。
另修复 P0：2705/2706 的工厂私有段收敛为单一 `MDSE` 容器，解决 0.2.0 的读档顺序错位坏档（见 `Core/IMPLEMENTATION-工厂存档容器.md`）。

---

## 1. 改动文件 / 函数清单

| 文件 | 类型 | 改了什么 |
|---|---|---|
| `MassDriverSaveState.cs` | **新增** | 存档段常量（featureMagic `MDRV`、payload version 1）、`DriverSaveEntry`、`MassDriverSave`（Write / TryRead / ParseEntries / TryTakePending / DiscardUnconsumed / ClearPending） |
| `MassDriverCore.cs` | 修改 | `DriverState` 增运行时字段；`TryRegister` 接入读档恢复；新增 `CurrentTick/TryGetState/SnapshotPlanet/ClearPlanet/ApplySavedState/TryGetEjectorBulletCount/ClampInt/ClampStatus`；`UpdateDriver` 改为「真发射双证据」；`OnFired` 加证据参数；`OnLaunchTimeout` 改为取消并**全额退帆**；`TryMechanicalFallback/OnMechanicalFallback` **删除**，替换为 `CheckLaunchStall`（只 warning + 状态）；新增 `OnLoadedDelivery`（读档补交付）、`EnsureLocalFrame`（E）、`TryPickFrom/NeedsAllows/CancelPendingLaunch`（C）、`RefundOnRemove/RefundItemToPlayer`（B）；`Scan` 末尾清理孤儿读档记录 |
| `MassDriverPatches.cs` | 修改 | `AttachPatches(Harmony)`；新增 `FindOptional`（fail-soft warning）；新增 `RegisterFactorySaveSection()`（向 `Core/FactorySaveSection` 容器注册 `MDRV` 段 + ImportBegin 清理）；新增补丁挂载：`PlanetFactory.PickFrom(int)`、`PlanetFactory.PickFrom(uint)`、`PlanetFactory.TakeBackItemsInEntity`、`PlanetFactory.RemoveEntityWithComponents`；新增对应 4 个补丁方法。**不再自己挂 `FactorySystem.Export/Import`** |
| `MassDriverFeature.cs` | 修改 | 行为补丁按 `EnableMassDriver` 挂载；工厂私有段由 `Core/FactorySaveSection` 在 `Plugin.Awake` 统一处理（与特性开关无关） |
| `MassDriverConsts.cs` | 修改 | 状态枚举新增 `LaunchBlocked = 9`（等待发射窗口/发射受阻）；新增 `LocalFrameMaxAngleDeg = 15f` |
| `NOTES.md` | 修改 | 顶部新增 v0.5 摘要，标注旧「伪发射/不落盘」段落作废 |
| `IMPLEMENTATION-20261110.md` | **新增** | 本文件 |
| `Core/FactorySaveSection.cs` + `Core/IMPLEMENTATION-工厂存档容器.md` | **新增（跨目录，P0 修复）** | 统一工厂私有段容器 `MDSE`：2705 `MRFN` 与 2706 `MDRV` 收敛为单一补丁、固定写顺序、读侧按 magic 分派，消除 0.2.0 的读档错位坏档 |

补丁点总览（全部 `try/catch`，方法不存在时 warning + 跳过，不会让插件加载失败）：

| # | 目标 | 类型 | 作用 |
|---|---|---|---|
| 1 | `PlanetFactory.InsertInto(int entityId,...)` | Prefix | 原有：输入分流 |
| 2 | `PlanetFactory.InsertInto(uint ioTargetTypedId,...)` | Prefix | 原有：分拣器实际入口 |
| 3 | `FactorySystem.SetInserterInsertTarget` | Postfix | 原有：放开目标 2706 的 `careNeeds` |
| 4 | `GameLogic.LogicFrame` | Postfix | 原有：主状态机 |
| 5 | `GameMain.FixedUpdate` | Postfix | 原有：兜底驱动 |
| 6 | ~~`FactorySystem.Export/Import`~~ | — | **已移到 `Core/FactorySaveSection`**（容器 `MDSE`，`MDRV` 为容器内 featureMagic） |
| 7 | `PlanetFactory.PickFrom(int,...)` | Prefix | **新**：devcmd `pick` / 玩家路径取回 |
| 8 | `PlanetFactory.PickFrom(uint,...)` | Prefix | **新**：分拣器从 2706 抽回帆/货 |
| 9 | `PlanetFactory.TakeBackItemsInEntity(Player,int)` | Postfix | **新**：正常拆除退还自定义缓冲 |
| 10 | `PlanetFactory.RemoveEntityWithComponents(int,bool)` | Prefix | **新**：瞬间拆除/被摧毁退还自定义缓冲 |

---

## 2. 存档私有段格式（容器 `MDSE` 内的 `MDRV` payload，version 1）

**挂载方式（v0.5.1，P0 修复）**：2706 不再自己 Postfix `FactorySystem.Export/Import`。这两个方法现在由
`Core/FactorySaveSection` **唯一容器**接管，2705 `MRFN` 与 2706 `MDRV` 都只是容器里的 featureMagic：
容器按固定注册顺序（`MRFN` → `MDRV`）写段，读侧**按 magic 分派**，与补丁注册时机/读取顺序无关。
（0.2.0 坏档根因与容器设计见 `Core/IMPLEMENTATION-工厂存档容器.md`。）

容器段（工厂级，每工厂一段）：

```
uint32 SectionMagic = 0x4D445345 ("MDSE")
byte   SectionVersion = 1
byte   FeatureCount
FeatureCount × {
  uint32 FeatureMagic             // 本特性 = 0x4D445256 ("MDRV")
  int32  PayloadLength
  byte[] Payload                  // 下面 §2.1
}
```

### 2.1 `MDRV` payload 布局（小端）

```
byte  Version = 1
int32 Count                       // -1 = 本工厂没有 2706 状态（空段，区分「空段」与「无段」）
Count × {
  int32 EntityId                  // 工厂（星球）内实体 ID；存档键 = 工厂/星球 + entityId
  int32 CargoItemId               // 0 = 无货物
  int32 CargoCount
  int32 CargoInc
  int32 SailCount                 // 0..20
  int32 TargetPlanetId            // 目标 ILS 所在星球
  int32 TargetStationId           // 目标 ILS 的 station.id（不是 gid；读档后按 planet+station 重解析）
  byte  BrakeMode                 // 0=帆模式，1=减速网模式（上一次/本次装填）
  byte  LaunchPending             // 1=待发射
  int32 SailCost                  // 本次装填成本（20 或 1）
  byte  NetTaken                  // 1=已从目标塔预扣减速网（失败要退）
  int32 NetItemId
  int32 NetInc
  int32 ReadyTicksRemaining       // 距「下次可装填」剩余 tick（相对值，不存绝对 tick）
  int32 LaunchElapsedTicks        // 待发射已等待 tick（相对值）
  byte  Status                    // MassDriverStatus
}
```

语义与兼容：

- **只存相对 tick**：本项目 tick 基准是 `MassDriverCore._logicTick`，读档后按当前 tick 重新换算，绝不写绝对 tick。
- **旧档/无段安全**：容器读侧先判 4 字节 `MDSE`，不匹配就回退并直接返回；没有 `MDRV` 段时按空状态启动。
  **0.2.0 之前的内测档**（裸 `MRFN`/`MDRV` 段）不再兼容，容器会打 `LogError` 提示（t1 作废）。
- **特性开关安全**：`EnableMassDriver=false` 时 write 回调返回空 → 容器**跳过** `MDRV` 段；读侧容器照常消费
  整段字节，不影响 FactorySystem 后续原版段。读到的状态在关闭时直接丢弃。
- **跨存档实体缺失**：读档记录先按 entityId 暂存在 `FactorySystem` 上，等 `TryRegister` 第一次扫到该实体再
  落到 `DriverState`；一轮 `Scan` 后仍没被认领的记录 → 丢弃 + `warning`（不崩）。
- **同进程重读档**：容器 `RegisterImportBegin` 回调里先 `MassDriverCore.ClearPlanet(planetId)`，避免旧 session
  的残留状态在实体 ID 复用时接到新机器上（本档没有 `MDRV` 段时也会清）。
- **待发射的读档**：原版 `EjectorComponent.Import` 会恢复 `bulletCount=1`，我们按 `LaunchPending` 继续等真发射；
  若存档瞬间实际已出膛（`bulletCount=0`）→ 置 `PendingDeliveryAfterLoad`，下一帧补一次交付（观测补偿）。
- 字段顺序即 §12.8.1 的字段表；以后加字段放末尾，`SaveVersion` 递增并在 `TryRead` 做版本兼容分支。

---

## 3. 行为变化（旧 → 新）

### 3.1 发射观测：伪发射 → 真发射（D，硬要求）

| 场景 | 旧（v0.4） | 新（v0.5） |
|---|---|---|
| 180 tick 后 `direction==0 && time==0` | `机械兜底发射成功`：**伪造交付**，货进塔，「1 张真帆视为损耗」 | 只打 warning，状态 `LaunchBlocked`（等待发射窗口/发射受阻），**不扣帆、不交付、不清弹体** |
| 1800 tick 后仍无 `fired` | 无条件兜底交付 | 同上（只 warning） |
| 观测到 `fired` | `fired` 上升沿 → 交付 | 同左，且日志标注「真实观测：fired 上升沿」 |
| 漏检 `fired` 但真出膛 | 会误判成超时/兜底 | 新增硬证据：**待发射中 `ejector.bulletCount` 归零**（原版只在真开火时自减，我们恒只写 1）→ 交付 |
| 超时（120s）取消 | 退 19 帆，1 帆记损耗 | **全额退帆**（清掉 ejector 里未消耗的 1 张，退回 20/1 帆），网模式退网 |
| 读档时已出膛未交付 | 无（本来不落盘） | 读档后补一次交付 + warning（明确写「不是伪造发射」） |

> 设计 §12.6「`InternalUpdate` 一行不改，只加 Postfix 观察 `fired`」保持成立：本轮没有 patch
> `InternalUpdate`，只是**不把观测失败当成发射成功**。货物/帆在等待期间一直留在缓冲，可随时取回（见 3.3）。

### 3.2 拆建筑/被摧毁返还（B）

| 路径 | 原版行为 | 新行为 |
|---|---|---|
| 正常拆除 `DismantleFinally` | `TakeBackItems_Ejector` 退回 ejector 里 1 张帆；自定义缓冲蒸发 | `TakeBackItemsInEntity` 后缀：退「缓冲帆 + 本次装填帆 - 已退的 1 张」+ 货物 + 减速网；`Forget` 注销状态 |
| 沙盒瞬间拆除 | `ClearItemsInEntity` + `RemoveEntityWithComponents(id,false)`，缓冲蒸发 | `RemoveEntityWithComponents` 前缀：整组帆（含 ejector 里那 1 张）+ 货物 + 网退回 |
| 被敌人摧毁 | `ThrowItemsInEntity`（**不含 ejector 子弹**）+ `RemoveEntityWithComponents(id,false)` | 同瞬间拆除，整组退回 |

退货实现：`Player.TryAddItemToPackage(itemId, count, inc, throwTrash:true, entityId)` —— 背包放不下就掉在
机器位置（`throwTrash` 语义），不静默蒸发。正常拆除路径不会白拿：那 1 张先由原版退，我们只补差额。

### 3.3 取回接口（C）

- `PlanetFactory.PickFrom(int entityId,...)`：devcmd `pick <entityId> [count]` 走这里。
- `PlanetFactory.PickFrom(uint typedId,...)`：分拣器把 2706 当**源**时走这里。
- 每次取 1 件；优先货物（filter=0 或匹配货物 ID），否则帆（filter=0 或 1501）。`needs` 只接受包含目标
  物品的请求；是本特性实体但没有可取物品时返回 0（不回落到原版，因为原版要 `bulletCount>5` 才给帆）。
- **待发射中取回**：先取消本次装填（清 ejector 弹体、退回整组帆、退网），再允许取件；若此时
  `bulletCount` 已归零（真出膛），改为按真发射交付、再取剩余。
- 成功/失败都不吞物品：取不出来就返回 0，物品留在缓冲。

### 3.4 线程/时序（保持设计 §12.8.2 风险表第 5 条）

- 目标塔 `AddItem` 仍然只在 `GameLogic.LogicFrame` 后缀（**主线程**）里执行，**不在** `InternalUpdate`
  生产并行阶段写塔存储。本轮新增的读档恢复/取回/退款同样都在主线程（Import 后缀 / PickFrom 前缀 /
  拆除前缀）。
- 对 `EjectorComponent` 的字段读写沿用原机制（v0.3 起主线程状态机 + 工作线程 `InternalUpdate`，
  `bool/int` 读写无锁，MVP 接受；本轮只是把「写 bulletCount/归零」的时机保持在主线程）。

### 3.5 E：安装坐标系校正（真发射排障）

`EnsureLocalFrame`（首次 Tick，每台一次）：

- 计算 `ejector.localRot * Vector3.up`（模型本地 Y 在星球本地系的方向）与 `entity.pos.normalized`
  （地表法线）的夹角；
- 夹角 ≤ `LocalFrameMaxAngleDeg`（15°，游戏正常建造 ≈0°）→ 不动；
- 夹角 > 15° → `ejector.localRot = Maths.SphericalRotation(ent.pos, 0f)` 并打 warning。
- 只改 `EjectorComponent.localRot`（只参与原版瞄准/仰角判定），**不改 `entity.rot`**，不旋转模型显示。

---

## 4. 为什么（E 的根因证据链）

原版 `EjectorComponent.InternalUpdate`（`_ref/EjectorComponent.cs.txt`）的窗口判定：

```
q      = astroPoses[planetId].uRot * localRot;
vector3= QInvRotate(q, 目标方向);                  // 目标方向 → 炮塔本地系
if (vector3.y < 0.08715574 || vector3.y > 0.8660254)  // 仰角 5°–60°
    targetState = AngleLimit;                      // flag=false → direction 永远进不到 1
```

`localRot` 来自 `NewEjectorComponent` 里的 `entityPool[entityId].rot`；游戏正常建造用
`Maths.SphericalRotation(pos, yaw)`（**本地 Y = 地表法线**），所以 `vector3.y` 就是仰角。
但 `Core/DevConsole.cs` 的 `build` 命令用：

```
Quaternion rot = Quaternion.LookRotation(Vector3.forward, dir);
```

`LookRotation` 只在 `dir` 与 `Vector3.forward` 垂直或玩家恰在星球本地 `z=0` 经线上时，本地 Y 才等于
`dir`（地表法线）；否则本地 Y 会被投影到垂直于 forward 的平面上。**坐标系一歪，5°–60° 就不是仰角了**，
可能出现永久 `AngleLimit`/`direction=0/time=0`（NOTES §2.3 记录的旧现象在 v0.4 固定轨道后仍有残留可能）。
`EnsureLocalFrame` 就是消除这个失真；校正后原版 `InternalUpdate` 的窗口判定恢复物理意义。

**仍可能需要人肉确认的**（本轮不硬写伪成功）：
1. 固定轨道 `orbitId` 的窗口是否真的周期性出现（受星球纬度/轨道半径/遮挡影响；极点、潮汐锁定等极端摆位可能
   长期没有窗口）——这种情况下新逻辑会持续 warning + 等超时退帆，不会假发货；
2. `ResolveOrbit` 自动 `NewOrbit(radius, Quaternion.identity)` 的轨道平面是否合适（必要时玩家手动建轨道并
   `ejectorbit <eid> <orbitId>`）；
3. 若校正后仍看不到 `fired`，用 `ejector <eid>` 看 `targetState`：
   - `AngleLimit` = 还在窗口外（等，属正常）；
   - `Blocked` = 天体遮挡（等）；
   - `None` 且 `direction=0` = power<0.1（查供电）；
   - `OK` 且 `direction=1/time` 增长 = 正常充能中。
   下一步可做（未做）：记录 `targetState` 分布、必要时按 `day` 周期给出「预计窗口」日志，或提供
   「忽略发射窗口」配置（设计 §12.6 明确 v1 默认不做，要单独开关）。

---

## 5. 实机验证步骤（DevConsole 命令序列）

> 前置：进测试存档、有电、旁边有星际物流塔（同星系）。devcmd 帮助见 `_analysis/devcmd.txt`。
> 所有 2706 日志前缀 `[MassDriver]`。

### 5.1 启动日志（BepInEx `LogOutput.log`）

应出现（新增的行为补丁 4 条 + 原有 5 条；存档段改为容器统一日志）：

```
[MassDriver] 已挂载 PlanetFactory.InsertInto(int) 前缀
[MassDriver] 已挂载 PlanetFactory.InsertInto(uint) 前缀
[MassDriver] 已挂载 FactorySystem.SetInserterInsertTarget 后缀
[MassDriver] 已挂载 GameLogic.LogicFrame 后缀（每逻辑帧驱动，主线程）
[MassDriver] 已挂载 GameMain.FixedUpdate 后缀（兜底：LogicFrame 未生效时每帧补一次）
[MassDriver] 已挂载 PlanetFactory.PickFrom(int) 前缀（从 2706 取回帆/货）
[MassDriver] 已挂载 PlanetFactory.PickFrom(uint) 前缀（分拣器从 2706 取回帆/货）
[MassDriver] 已挂载 PlanetFactory.TakeBackItemsInEntity 后缀（正常拆除返还 2706 缓冲）
[MassDriver] 已挂载 PlanetFactory.RemoveEntityWithComponents 前缀（瞬间拆除/摧毁返还 2706 缓冲）
[工厂存档容器] 已挂载 FactorySystem.Export/Import 后缀（magic MDSE，单一容器段）
[工厂存档容器] 已注册私有段 MaterialReformer(2705) magic=MRFN（第 1 个）
[工厂存档容器] 已注册私有段 MassDriver(2706) magic=MDRV（第 2 个）
```

若某条缺失且同一行是 `找不到补丁目标，跳过（功能降级，不影响加载）` → 记录并回报（不影响其它功能）。
若日志里仍出现 `[MassDriver] 已挂载 FactorySystem.Export 后缀` → 部署的是旧 dll（0.2.0），需换成新构建。

### 5.2 真发射 + 目标塔（先做这一组）

```
stationslot <sid> 0 1101 1000 0        # 目标 ILS 第 0 槽 = 铁块 1101，max 1000
build 2706                             # 记下日志里的 entity=<eid>
insert <eid> 1501 20
insert <eid> 1101 100
ejector <eid>                          # 期望 orbitId=findingOrbitId=runtimeOrbitId=N(autoOrbit=False)
drivers                                # status 从 Launching → WaitWindow/Idle；不应出现"机械兜底"
```

期望日志（按顺序）：

1. `entity=<eid> 首次 Tick 指定发射轨道 orbit=N ...`
2. （若 DevConsole 摆歪）`安装坐标系本地 Y 与地表法线偏差 xx.x°，已校正 ejector.localRot ...`
3. `装填 1 帆待发：模式=... 货物=铁块(1101) x100 目标=station ... 剩余帆=0`
4. `发射成功（真实观测：fired 上升沿；模式=...）：货物 ... 交付 N/N ...`
5. 目标塔库存应增加；日志**不应**再出现 `机械兜底发射成功`。

若 180 tick 后仍没出膛，新日志应为（不是假成功）：

```
[MassDriver] entity=<eid> 装填后 180 tick 仍未观测到真实发射（未开始充能（发射窗口/仰角/轨道条件不满足））：
保持等待，不扣帆、不伪造交付。power=... 轨道=N direction=0 time=0/... targetState=AngleLimit；
帆=0 货物=... 仍保留在缓冲（可用分拣器回抽或 devcmd `pick <entityId>` 取回；超时 7200 tick 会取消并全额退帆）
```

此时：`ejector <eid>` 观察 `targetState`（AngleLimit/Blocked/None/OK 对应 4 种原因，见 §4）；
若确认永久没窗口，可 `ejectorbit <eid> 1` 换轨道，或等 120s 超时（应看到 `退回全部 20 帆`、货物仍在）。

### 5.3 存档 → 读档恢复（A，最关键）

```
insert <eid> 1501 5                    # 让缓冲里有非满帆 + 货物
give 1101 50                           # 备货（如需）
# 用游戏菜单存档（Esc → 保存），退出到主菜单，再读回该存档
drivers                                # 期望每台 2706 显示 帆=n 货物=... 目标=station...
ejector <eid>                          # 原版组件也应恢复 orbitId/bulletCount
```

期望日志：

```
[MassDriver] 存档私有段：OK，待恢复 N 台
[MassDriver] entity=<eid> 读档恢复：帆=5/20 货物=铁块(1101) x50 目标=station <sid>@planet <pid>
             模式=全帆(20帆) 冷却剩余=<t>tick
```

再补一次「读档 → 存 → 读」确认第二次仍恢复（幂等）；把 2706 拆了再读旧档应看到
`存档记录找不到实体（planet=... entity=...），已丢弃该条`（warning，不崩）。

### 5.4 取回接口（C）

```
insert <eid> 1501 10
insert <eid> 1101 20
pick <eid> 5                            # 期望 5 条「取回货物 ... x1（剩余 ...）」
ejector <eid>                           # 若当时待发射，应先被取消并退帆（日志「玩家取回：取消本次待发射，退回 N 帆」）
drivers
```

分拣器路径：把 2706 设为某分拣器的**取货源**、目标为箱子/传送带 → 应能把帆/货抽回（`careNeeds` 为源侧无关）。

### 5.5 拆除返还（B）

```
insert <eid> 1501 7
insert <eid> 1101 33
# 手动拆除 2706（不要用沙盒瞬间拆除，先测正常拆除）
```

期望日志：

```
[MassDriver] entity=<eid> 拆除/销毁：已退回玩家 太阳帆 x7 + 铁块(1101) x33（背包满则掉落在机器位置，不静默蒸发）
[MassDriver] 注销驱动器 planet=... entity=<eid> 原因=实体被拆除（缓冲已退回玩家）
```

检查背包/地面掉落是否 +7 帆 +33 铁块。再测「沙盒瞬间拆除」→ 同样有退款日志（原版会丢弃，本 MOD 选择退还）。

### 5.6 原版 2311 回归

放一个原版 2311，喂 1501，确认照常连发；日志里**不应**出现该实体的 `[MassDriver] entity=` 条目；
用分拣器从 2311 抽帆仍应走原版（`bulletCount>5`）逻辑。

---

## 6. 已知限制 / 下一步

1. **未走正式构建、未实机**：本轮作者不运行 `dotnet build`、不操作游戏。已用 Roslyn csc 对全工程做临时
   编译验证（0 error）；但 Harmony 参数名绑定、存档段顺序、真发射/拆除/取回的实际行为仍需 Lead
   构建部署后按 §5 验证。发现编译错误/实机日志异常请贴回，我立即修。
2. **无自定义 UI**：状态码只在日志与 `drivers` 命令里可见（`LaunchBlocked` 新增）；设计 §12.5.8 的 UI 文案未做。
3. **目标塔仍是自动选最近**（同星系、非 collector、槽位够）；无玩家指定目标 UI，蓝图不复制目标（§12.8.2 未做）。
4. **物理接口仍是 1 个**（克隆 2311），靠 `itemId==1501` 前缀分流实现「帆/货分开」；设计 §12.0.3 的 2 接口未落地。
5. **E 只解决「坐标系失真」这一种不出膛原因**；若轨道窗口/遮挡/供电本身不满足，仍是诚实等待 + 超时退帆。
   未做「忽略发射窗口」配置（设计 §12.6 要求 v1 保留窗口，需单独开关，默认关）。
6. **多人（Nebula）不支持**：直接写 `StationComponent.storage` 不同步；设计 §12.8.3 已明确 v1 不承诺。
7. **退款口径**：正常拆除依赖原版 `TakeBackItems_Ejector` 先退 1 张；若它与 `TakeBackItemsInEntity`
   的调用顺序在未来版本变化，可能多退/少退 1 张（日志会写明数量，便于核对）。瞬间拆除/被摧毁路径
   直接退给玩家背包，比原版「丢弃」更宽松，属有意选择（避免静默蒸发）。
8. **存档容器**：2705/2706 的工厂私有段已收敛到 `Core/FactorySaveSection`（`MDSE` 容器），固定写顺序 +
   读侧按 magic 分派，不再依赖两个 Postfix 的注册时机。跨插件（其它插件也 Postfix `FactorySystem.Export/Import`）
   的顺序仍取决于 BepInEx 插件加载顺序，但本插件内部已无顺序耦合。
   **0.2.0 之前的内测档**（裸 `MRFN`/`MDRV` 段）不兼容：容器会明确报错提示，请用旧构建读档重存或用新构建开新档（t1 作废）。
9. **性能**：`Scan` 每 60 tick 遍历实体 + 每帧 `CheckLaunchStall` 仅在 `LaunchPending` 时跑；
   存档段只在保存时写。100 台量级无压力；塔查找仍是每帧最多 3 次 `stationPool` 遍历（旧限制未改）。

---

## 7. 与设计条款对照

| 设计条款 | 本轮状态 |
|---|---|
| §12.8.1 `Export/Import` + 字段表 + version | ✅ 已实现（工厂私有段经 `Core/FactorySaveSection` 的 `MDSE` 容器写读，`MDRV` 为容器内 featureMagic v1，字段见 §2） |
| §12.8.1 读档校验目标 / 实体缺失丢弃 | ✅ 读档恢复时懒解析目标；`Scan` 末尾丢弃孤儿记录并 warning |
| §12.8.1 拆建筑把缓冲还给玩家/掉落 | ✅ 正常拆除/瞬间拆除/被摧毁三条路径 |
| §12.10.4「货物类型切换后旧货能取出/退回」 | ✅ `PickFrom`（本 MOD 仍锁定单一货种，旧货能取回） |
| §12.6「观察真发射，不伪造」 | ✅ 删除假发射；双证据观测；等不到只 warning + 超时退帆 |
| §12.5.7 不在生产并行阶段写塔存储 | ✅ 仍在 `LogicFrame` 主线程 |
| §12.10.4 存档→读档：货物/帆/目标/模式/冷却恢复 | ✅ 已实现，待实机回归 |
| §12.10.4 蓝图 | ⬜ 未做（不在本轮范围） |
| §12.5.8 状态码 UI | ⬜ 仅日志/`drivers`（状态枚举已含 `LaunchBlocked`） |
