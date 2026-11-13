# 2706 质量驱动器（Mass Driver）实现笔记

> 作者：driver（并行开发成员）  
> 版本：MVP v0.4（v0.2 减速网模式 + v0.3 驱动挂载点修正 + v0.4 发射卡死修复：固定/自动挑选太阳帆轨道 + 机械兜底）  
> 依赖源码：`tools/game_src/`（原版反编译）+ `features/MassDriver/_ref/`（本次新增反编译）  
> 构建命令（**必须用这条，见 §9**）：  
> `& 'C:\Program Files\dotnet\dotnet.exe' build 'C:\XCM\DSP MOD\DSP-MechDawn\DSP-MechDawn.csproj' -c Release -v m -p:IntermediateOutputPath=obj/driver/Release/ -p:OutputPath=bin/driver/`

---

## v0.5（2026-11-10）本轮改动摘要（**优先阅读**，旧段落中「伪发射/不落盘」的描述已作废）

本轮针对审计 P0-2 做了 5 件事（详见同目录 `IMPLEMENTATION-20261110.md`）：

1. **存档持久化（A，P0）**：新增 `MassDriverSaveState.cs`，把每台 2706 的
   `cargoItemId/cargoCount/cargoInc/sailCount/targetPlanetId/targetStationId/brakeMode/launchPending/
   sailCost/netTaken/冷却剩余/待发已等 tick/status` 写进工厂私有段（payload 版本 1，纯数据，无自带 magic）。
   **挂载方式（v0.5.1）**：由 `Core/FactorySaveSection` 统一容器 `MDSE` 在 `FactorySystem.Export/Import`
   上统一读写，`MDRV` 只是容器内的 featureMagic；不再每个特性各自 Postfix（0.2.0 的顺序错位坏档根因见
   `Core/IMPLEMENTATION-工厂存档容器.md`）。读档按「工厂（星球）+ entityId」恢复；存档里有但实体已不存在的
   记录会丢弃并打 warning。特性关闭时 write 回调返回空 → 容器跳过该段，读侧字节由容器消费，不影响对齐。
2. **伪发射诚实化（D，P0）**：删除 v0.4 的 `OnMechanicalFallback`「假发射交付」。现在只在两种
   **真实证据**下交付：① `ejector.fired` 上升沿；② 待发射中 `ejector.bulletCount` 归零
   （原版只在真开火时自减，我们恒只写 1）。超过 180/1800 tick 仍无真发射 → 只打 warning +
   状态 `LaunchBlocked`（等待发射窗口/受阻），不扣帆、不交付、不清弹体；到 `LaunchTimeoutTicks`
   才取消并**全额退帆**（旧版只退 19 张、把 1 张记成损耗）。读档时若发现 `launchPending` 但
   `bulletCount=0`，会补一次「已真实出膛」的交付（观测补偿，不是伪造）。
3. **拆建筑返还缓冲（B）**：`TakeBackItemsInEntity` 后缀（正常拆除，原版已退 ejector 里那 1 张帆）
   + `RemoveEntityWithComponents` 前缀（瞬间拆除/被敌人摧毁，原版 `ThrowItemsInEntity` 不含 ejector 子弹）。
   帆/货通过 `Player.TryAddItemToPackage(..., throwTrash:true, entityId)` 回背包，背包满掉在机器位置。
4. **取回接口（C）**：`PlanetFactory.PickFrom(int)` / `PickFrom(uint)` 前缀。原版弹射器要
   `bulletCount>5` 才给帆，我们恒为 1 → 必须自接管。取回前若是待发射，先取消并把帆/网退回缓冲，
   避免取货后仍按旧快照发货。devcmd `pick <entityId> [count]` 可直接验证。
5. **真发射排障（E，探索）**：根因分析见本文件 §1.1/§2.3 + `IMPLEMENTATION-20261110.md` §5。
   新增最小补丁：`EnsureLocalFrame` 在首次 Tick 检查 `ejector.localRot` 的本地 Y 是否等于地表法线
   （DevConsole `build` 用 `Quaternion.LookRotation(Vector3.forward, dir)` 摆放时，只有玩家在
   星球本地 z=0 经线上才相等；否则原版 5°–60° 仰角判定失真、永久 AngleLimit）。
   偏差 >15° 时用 `Maths.SphericalRotation(ent.pos, 0f)` 校正 `ejector.localRot`（只影响瞄准判定，
   不旋转模型；正常建造的建筑本地 Y=法线，不会被改）。

> 作废条目：§2.3「修 B（机械兜底）」、§6 第 2 条「缓存不落盘」、§8 表格里「v0.4 机械兜底=假发射」、
> §10 后续第 1 条，均已在本轮实现/移除。NOTES 其余历史内容（§1 引擎事实、§2.2 挂载点、§7 验证步骤）
> 仍然有效，但 §7 的「机械兜底」预期日志改为「等待发射窗口/受阻」warning。

---

## 0. 一页结论

| 问题 | 结论 | 依据 |
|---|---|---|
| 2706 的实体上有没有弹射器组件？ | **有**。2706 模型（PrefabDesc 703→705）与原版 2311 共用同一个 Unity prefab（`PrefabPath`），该 prefab 带 `EjectorDesc`，所以 `PrefabDesc.isEjector=true`，`PlanetFactory` 放置实体时会自动 `NewEjectorComponent` | `_ref/PrefabDesc.cs.txt` L1302/L1435-1440；`PlanetFactory.cs` L1284-1290；`FactorySystem.cs` L701+ |
| 需要给 2706 手动挂组件吗？ | **不需要**（MVP 走"零组件"路线）。用原版 ejector 组件驱动，只拦截输入 + 观测开火。若实测 `isEjector=false`，有反射克隆 PrefabDesc 的兜底（不写盘） | 本文件 §3 |
| P0-3「只喂 1 帆能否触发完整发射」 | **能**。`InternalUpdate` 的开火判定只看 `bulletCount > 0`，1 帆即可走完充能→`AddBullet`→`consumeRegister[1501]++` | `_ref/EjectorComponent.cs.txt` L448/L530-563 |
| 1 帆够不够"整组"？ | 够。文档要求"1 真帆 + 19 推进剂"，我们的 19 张不进原版库存（避免原版连发），仅在自定义 `SailCount` 里扣除 | 本文件 §4 |
| 发射成功怎么判定？ | 观测 `EjectorComponent.fired` 的**上升沿**（`fired` 会保持约 60 tick，不能只看 true） | `_ref/EjectorComponent.cs.txt` L271-279 |
| 货物怎么交付？ | 开火后 `StationComponent.AddItem(cargoId, count, inc)` 到同星系 ILS（先校验槽位 `slot.itemId==itemId && slot.max-slot.count>=count`） | `_ref/StationComponent.cs.txt` L4408 |
| 分拣器为什么喂不进非帆物品？ | 弹射器目标的 `careNeeds=true`，分拣器只按 `entityNeeds[]` 取货；我们在 `SetInserterInsertTarget` 后把目标为 2706 的分拣器 `careNeeds` 改成 false | `FactorySystem.cs` L1486；`InserterComponent.cs` L302-356 |
| 原版 2311 行为是否受影响？ | **不受影响**。所有补丁先判 `protoId==2706` / `ejectorId` 对应实体 protoId==2706，否则立即走原逻辑 | `MassDriverPatches.cs` |
| 减速网（45089）在 MVP 里怎么用？ | **目标塔消耗品**（规格 §12.7.5 MVP）：目标 ILS 必须有 `itemId==45089` 槽位且 `count>=1`；判定时**先 `TakeItem` 取网**再开火，成功交付即消耗，超时/交付失败自动退回目标塔。网模式下每发只花 **1 帆 + 1 网**（帆模式 20 帆）。物品 ID 由 `Data/GeneratedItems.Materials` 按 `DocId==45089` 解析（=**6188**，不是 6196），不硬编码 | 本文件 §2.1 / §5；`_ref/StationComponent.cs.txt` L4477 `TakeItem` |
| 30 秒节拍与目标选择符合设计吗？ | 大体符合，但有 3 处偏差需知晓：①**实际周期 = 30s + 原版充能/冷却时间**（≈33s+，且随供电比例变化），30s 只是"两次装填之间的最小间隔"；②首次发射无冷却（料齐即发）；③目标选择**不排除正在被拆的塔/未考虑 localOrder 占用**。详见 §4.1 | 本文件 §4.1

**状态：代码 0 错误 0 警告通过编译（`bin\driver\DSP-MechDawn.dll`，v0.4 = 291,840 字节）。基础链路（放置/组件创建/帆入库/货物入库）与状态机（v0.3 逻辑帧钩子）已由 Lead 实机验证通过（entity=739/741、ejector=1、bulletId=1501、chargeSpend=1200000、coldSpend=600000；`[MassDriver] 逻辑帧驱动已启动（GameLogic.LogicFrame）：factories=1`）。v0.4 修"装填后原版弹体不出膛"：①发射前给 `EjectorComponent` 落到一条合法太阳帆轨道（`autoOrbit=false; orbitId=findingOrbitId=runtimeOrbitId=N`，无轨道则自动新建），②180/1800 tick 双阈值机械兜底（见 §2.3）。**待 Lead 部署新 dll 后按 §7（尤其 4c）验证轨道/出膛/兜底。**

---

## 1. 引擎事实（带文件:行号）

### 1.1 `EjectorComponent`（原版弹射器组件，struct）

文件：`Features/MassDriver/_ref/EjectorComponent.cs.txt`（587 行，0.10.35 反编译）。

字段（顺序即存档顺序）：
```
int id, entityId, planetId, pcId, direction, time, chargeSpend, coldSpend,
    bulletId, bulletCount, bulletInc, orbitId, findingOrbitId, runtimeOrbitId;
float pivotY, muzzleY;
bool fired, boost, incUsed, autoOrbit;
Vector3 localPosN; float localAlt; Quaternion localRot; Vector3 localDir;
int[] needs;
const int BOOST_SCALE = 10;
double targetDist;
ETargetState targetState;
bool needFindNextOrbit;
```
- `int incLevel => bulletCount<=0||bulletInc<=0 ? 0 : min(bulletInc/bulletCount, 10)`（L90 附近）
- 存档：`Export/Import` 版本号 4；Import 兼容 v1（bulletInc）/v2（boost）/v3（incUsed）/v4（findingOrbitId、runtimeOrbitId、autoOrbit）。
- 方法（**注意签名，文档 §12.2 写的 `AstroPoses` 是错的**）：
  - `public uint InternalUpdate(float power, long tick, DysonSwarm swarm, AstroData[] astroPoses, AnimData[] animPool, int[] consumeRegister)`（L200）
  - `public int TakeOneBulletUnsafe(out byte inc)`（L520 附近，`inc = bulletInc>=0 ? bulletInc/bulletCount : 0`）
  - `public void SetOrbit(int _orbitId)`、`public void SetPCState(PowerConsumerComponent[] pcPool)`（`SetRequiredEnergy(direction!=0, 1000 + Cargo.powerTable[incLevel])`，kW）

`InternalUpdate` 关键逻辑（行号均指 `_ref/EjectorComponent.cs.txt`）：

| 行 | 事实 |
|---|---|
| L262-266 | `needs==null` 时 new int[6]；**每帧 `needs[0] = bulletCount < 20 ? bulletId : 0`**（原版只写 needs[0]） |
| L267-269 | 写 `animPool[entityId].prepare_length/working_length/power` |
| **L271-279** | **`if (fired)`：`animPool.time += 1/60`，到 11s 才 `fired=false; time=0`** ⇒ `fired` 会持续约 60 tick，必须做上升沿检测 |
| L280-291 | direction>0：`animPool.time = time/chargeSpend`；direction<0：`= -time/coldSpend` |
| L292-307 | orbit 有效性校验：`runtimeOrbitId==0` 时若 `autoOrbit` 则 `needFindNextOrbit=true`；否则 `runtimeOrbitId = orbitId`（orbitId=0 ⇒ 不开火，见 L314-341） |
| L308-310 | `num = Cargo.accTableMilli[incLevel]`；**`num2 = (int)(power*10000f*(1f+num)+0.1f)`，boost 时 ×10**（= 每 tick 充能进度） |
| L314-342 | `runtimeOrbitId==0 && !needFindNextOrbit`：只做冷却/动画，返回 1u（**不开火**） |
| L343-351 | `power < 0.1f` → 直接返回 0（**没电不开火**） |
| L353-361 | 计算世界坐标 `vectorLF`、炮口方向（`vector`=localPosN、`localAlt`、`pivotY/muzzleY`、`astroPoses`） |
| L362-435 | autoOrbit 找轨道窗口（每 30 tick 试探），仰角限制 `0.08715574 <= y <= 0.8660254`（5°–60°，L401） |
| L436-447 | 瞄准方向；`y` 越界 → `targetState = AngleLimit`，不开火（L443） |
| **L448** | **`bool flag3 = bulletCount > 0;`** ⇒ 只要有 1 张帆就"有弹" |
| L449-477 | 天体遮挡检查（挡则 `targetState=Blocked`，不开火） |
| L478-504 | autoOrbit 且 (!flag 或 runtimeOrbitId==0) → 放弃本帧 |
| L506-517 | `localDir` 平滑（`*0.9 + 目标*0.1`）；返回值 = 动画状态：4 充能中 / 3 遮挡 / 2 无弹 |
| L518-529 | **direction 状态机**：`direction==1 && !(flag&&flag3)` → 翻转 -1；`direction==0 && (flag&&flag3)` → direction=1 开始充能 |
| **L530-563** | **开火**：`time += num2; if (time >= chargeSpend) { fired=true; animPool.time=10f; swarm.AddBullet(...runtimeOrbitId); bulletCount--; if(bulletCount==0) bulletInc=0; lock(consumeRegister){ consumeRegister[bulletId]++; } time=coldSpend; direction=-1; }` |
| L564-572 | direction==-1：`time -= num2`，到 0 后 `direction = flag4 ? 1 : 0` |

⇒ **发射节奏 = (chargeSpend + coldSpend) × 60 / (每 tick 充能量 × 10000) tick**；`chargeSpend = ejectorChargeFrame*10000`，`coldSpend = ejectorColdFrame*10000`。

### 1.2 组件创建（实体放置时自动发生）

- `FactorySystem.NewEjectorComponent(int entityId, PrefabDesc desc)`（`tools/game_src/FactorySystem.cs` L701 起）：从 `ejectorPool` 取槽（回收池优先），初始化：
  `id/entityId/planetId`、`pivotY = desc.ejectorPivotY`、`muzzleY = desc.ejectorMuzzleY`、
  **`chargeSpend = desc.ejectorChargeFrame*10000`、`coldSpend = desc.ejectorColdFrame*10000`、`bulletId = desc.ejectorBulletId`**、
  `localPosN = entityPool[entityId].pos.normalized; localAlt = |pos|; localRot = entityPool[entityId].rot; localDir = Vector3.forward;`
  `direction = 0; time = 0; orbitId = 0; autoOrbit = false;`（⇒ **必须由我们打开 autoOrbit**）
  最后 `factory.entityPool[entityId].ejectorId = num`。
- `PlanetFactory` 实体创建（`tools/game_src/PlanetFactory.cs` L1284 起）：
  `if (desc.isEjector) { int n = factorySystem.NewEjectorComponent(entityId, desc); factorySystem.ejectorPool[n].pcId = pcId; }`
- **`desc.isEjector` 来自 Unity prefab 上的 `EjectorDesc` 组件**（`_ref/PrefabDesc.cs.txt` L1302、L1435-1440）：
  `GetComponentInChildren<EjectorDesc>(true)` → 设 `isEjector=true; ejectorPivotY; ejectorMuzzleY; ejectorChargeFrame; ejectorColdFrame; ejectorBulletId`。
- PrefabDesc 构造：`PrefabDesc(int _modelIndex, GameObject _prefab)`（L781），在 `ModelProto.Preload()` 里 `new PrefabDesc(ID, Resources.Load<GameObject>(PrefabPath))`（`tools/game_src/ModelProto.cs` L92-113）；`PrefabPath` 为空 ⇒ `PrefabDesc.none`。
- `ItemProto.Preload`：`prefabDesc = LDB.models.modelArray[ModelIndex].prefabDesc`（`tools/game_src/ItemProto.cs` L552-560）。
- CommonAPI `ProtoRegistry.AddModelToItemProto` **不克隆 PrefabDesc**，只设 `ModelIndex/BuildIndex/BuildMode/IsEntity/CanBuild/DescFields`（`_ref/ProtoRegistry.cs.txt` L372-415）；`OnPostAdd` 会对每个 mod 模型调 `Preload()`，再在 `InitPrefabDescArray` 时重建 `PlanetFactory.PrefabDescByModelIndex`（L108-187）。

**⇒ 结论：2706 与 2311 共用 PrefabPath（`Injector.cs` 用 `RegisterModel(705, srcModel.PrefabPath)`），因此 2706 的 PrefabDesc 也会带 `isEjector=true`，放置即自动获得弹射器组件。**
（`Logger` 里会打印实测值；若与预期不符，`EnsureEjectorPrefab` 会克隆 2311 的 PrefabDesc 补救。）

### 1.3 输入链路（分拣器 → 弹射器）

- 分拣器插入目标：`InserterComponent.SetInsertTarget(targetEntityId, entityPool)`（`tools/game_src/InserterComponent.cs` L1007 起），按组件优先级生成 **`insertTargetTypedId`**：
  belt `0x1000000|id`、assembler `0x2000000`、**ejector `0x3000000|ejectorId`**、silo `0x4000000`、storage `0x5000000`、station `0x6000000`、lab `0x7000000`、powerGen `0x8000000`。
- **插入实际调用 `PlanetFactory.InsertInto(uint ioTargetTypedId, int offset, int itemId, byte itemCount, byte itemInc, out byte remainInc)`（`PlanetFactory.cs` L9673；调用点 `InserterComponent.cs` L474）**。低 24 位是 **ejectorId**（不是 entityId）。
- 该重载 Ejector 分支（`PlanetFactory.cs` L9752 起）：
  `ref EjectorComponent e = ref factorySystem.ejectorPool[num]; if (e.id <= 0) return 0; int[] array = entityNeeds[e.entityId]; if (array == null) return 0; lock(entityMutexs[e.entityId]) { if (array[0]==itemId && e.bulletId==itemId) { e.bulletCount+=itemCount; e.bulletInc+=itemInc; remainInc=0; return itemCount; } } return 0;`
  ⇒ **原版只接收 `bulletId`（太阳帆）**，货物插不进去；且不检查容量。
- `FactorySystem.SetInserterInsertTarget(int inserterId, int insertTarget, int offset)`（`FactorySystem.cs` L1458）L1486：
  `inserterPool[id].careNeeds = entityPool[insertTarget].assemblerId>0 || labId>0 || stationId>0 || ejectorId>0 || siloId>0;`
- 分拣器取货/放货均受 `careNeeds` 控制（`InserterComponent.cs` L302-356 取货、L462-495 放货）：`careNeeds=true` 且 `needsPool[insertTarget]` 全零 ⇒ 空闲，不取货；`careNeeds=false` ⇒ `PickFrom(..., null)` 取任意物品（仍受分拣器 filter 限制）。
- 插入被拒（返回 0）时：分拣器保持 `Inserting` 状态、不丢物品、下个 `stt` 周期重试（`InserterComponent.cs` L474-495）。

### 1.4 交付链路（物流塔）

- `StationComponent.AddItem(int itemId, int count, int inc)`（`_ref/StationComponent.cs.txt` L4408）：只在 storage[0..5] 中找**已存在**同 `itemId` 的槽累加，**不检查 `max`**，找不到返回 0。
- `StationStore`：`itemId, count, inc, localOrder, remoteOrder, max, keepMode, keepIncRatio, localLogic, remoteLogic`。
- 全局塔池：`GameMain.data.galacticTransport.stationPool`（`_ref/GalacticTransport.cs.txt` L9）、`stationCursor`、`RefreshTraffic()`；`GameData.galacticTransport`（L77）、`galaxy`（L63）。
- 星系：`PlanetData.star.index`、`PlanetData.uPosition`（`tools/game_src/PlanetData.cs` L8/L104）；`GalaxyData.PlanetById(int planetId)`（`_ref/GalaxyData.cs.txt` L94）。
- `PrefabDesc` 功率字段：`workEnergyPerTick`（L246）、`idleEnergyPerTick`（L248）、`genEnergyPerTick`（L220）。

---

## 2. 方案（架构 B 的 MVP 落地）

```
分拣器（帆 1501）──InsertInto 前缀──▶ SailCount（自定义，0..20）
分拣器（任意货物）──InsertInto 前缀──▶ CargoItemId/CargoCount（自定义，容量 min(StackSize,100)）
                                          │
GameLogic.LogicFrame 后缀（每逻辑帧，v0.3）：│  冷却到、货≥1、帆≥20、找到同星系 ILS 空槽
  ① 校验实体/ejector 存活，autoOrbit=true │
  ② fired 上升沿 → 交付货物 → 进入冷却   │
  ③ 满足条件 → SailCount-=20;            ▼
     ej.bulletCount=1; ej.time=0; direction=0 ──▶ 原版 InternalUpdate 自动充能/找轨道/AddBullet
                                                  （真实消耗 1 张太阳帆，consumeRegister[1501]++）
```

- **不新增组件、不改 PrefabDesc 行为、不 patch 工厂组件池**：2706 直接复用原版 ejector 实体。
- **输入全部由我们接管**：2706 的 `InsertInto` 永远返回"已处理"，原版弹射器不会自己攒帆连发（这是与 2311 的核心区别）。
- **19 张推进剂不进原版库存**：只体现在 `SailCount`，避免原版按 bulletCount 连发、避免存档字段被原版逻辑改写。
- **v0.2 增加减速网模式**：目标 ILS 有 `45089`（运行时 6188）时，每发成本从 20 帆降为 **1 帆 + 1 张减速网**（网从目标塔扣）。两种模式的自动选择逻辑见 §2.1。
- **不触碰 2311**：所有补丁先按 `protoId==2706` / ejectorId→entityId→protoId 过滤。

---

## 2.1 减速网模式（规格 §12.7.5 MVP，v0.2 新增）

**MVP 形态 = 目标塔消耗品**（不是目的地建筑 `2707`，那个 v1.1 不做）。规则：

1. 发射判定时，若 `MassDriverEnableBrakeNet=true`、减速网物品解析成功（`GeneratedItems` 里 `DocId==45089` → **Id=6188**，堆叠 20）、且本地帆 `>=1`：先找"**同星系、槽位能收货物、且有减速网 `count>=1`**"的 ILS，找到即用**网模式**（1 帆 + 从该塔扣 1 网）。
2. 找不到这样的塔时：若帆 `>=20` 回退**全帆模式**；否则状态 `NoNet`（塔没有网且帆不够 20）。
3. **先取网再开火**（规格建议）：`TryStartLaunch` 里立刻 `station.TakeItem(ref netId, ref count, out inc)`（`count=1`）；取失败（判定后被玩家/物流取走）则本次取消、帆不动。
4. 开火成功 → 网视为已消耗（`consumeRegister` 里**没有**减速网，它只是塔库存扣除，不产生新物品）；交付失败（塔被拆/改配置）→ 把网 `AddItem` 退回原塔（退不回则 warning 损失 1 张）。
5. 装填后超时（没电/没窗口）→ 清弹、退回 `SailCost-1` 帆（网模式 0 张）、**减速网退回目标塔**。
6. `TakeItem` 反编译依据：`_ref/StationComponent.cs.txt` L4477 `public void TakeItem(ref int itemId, ref int count, out int inc)`（找同 itemId 且 `count>0` 的槽，扣至多 count，返回实际取出量与 inc；扣不到则 `itemId=0,count=0`）。
7. 网模式下**交付失败不会换塔重试**（网是在原塔扣的，换塔会让减速网与货物错位）；全帆模式保留换塔兜底。
8. 目标选择新增过滤：**跳过轨道采集器**（`station.isCollector`，它们不接收玩家交付；规格 §12.3「非 collector」）。

> 为什么不用 `station.storage` 直接扣库存？`storage` 是 `StationStore[]`，直接改 `count` 也能生效，但 `TakeItem` 会同时处理 `split_inc`（物品 inc 分摊），更正确；`AddItem` 反编译见 §1.4。

---

## 2.2 驱动挂载点（v0.3 修正：`FactorySystem.GameTick` 在多线程模式下不会被调用）

**症状（Lead 实机回归）**：2706 能注册（`entity=739 ejector=1`）、帆/货能入库，但 45 秒后 `drivers` 仍 `status=Idle pending=False`，日志里完全没有状态机日志（`打开 autoOrbit` / `装填` / `状态=` 一条都没有）⇒ 挂在 `FactorySystem.GameTick(long,bool)` 上的 Postfix 从未触发。

**根因（`Features/Worldgen/_scratch/GameFull.cs` 全量反编译证据）**：

| 事实 | 位置 |
|---|---|
| `class FactorySystem` 只有**一个** `GameTick` 重载：`public void GameTick(long time, bool isActive)` | `GameFull.cs` L98050（类起点）→ **L98890**（方法） |
| `GameMain.FixedUpdate()` → `logic.LogicFrame()` | L350202 → L350224 |
| `GameLogic.LogicFrame()` → `threadController.LogicFrame()` | **L255538** → L255555 |
| `OnGameLogicFrame` 里工厂分派 `case 1601:` | **L255707** |
| `if (flag5) FactorySystemFacilityGameTick();`（`flag5 = flag3 & flag`，`flag3 = threadCount<=1`） | **L255710**；方法 L256278，内部 `planetFactory.factorySystem.GameTick(timei, isActive)` L256284 |
| `else if (flag6) FactorySystemFacilityGameTick_Parallel(threadOrdinal, threadCount)`（`flag6 = flag4 & flag2`，`flag4 = threadCount>=2`） | **L255714**；方法 L259872 |
| 并行 worker `_ejector_parallel(...)` 直接 `reference2.InternalUpdate(power, timei, swarm, astroPoses, entityAnimPool, consumeRegister)` | **L259564** → **L259634** |

⇒ 游戏默认开多线程工厂逻辑时，**单线程的 `FactorySystem.GameTick(long,bool)` 根本不会被调用**，弹射器由 `_ejector_parallel` 直接驱动。这就是"组件正常、我们的状态机不转"的原因。

**新挂载点（v0.3）**：

| # | 目标 | 类型 | 说明 |
|---|---|---|---|
| 4a | `GameLogic.LogicFrame()`（L255538，无参） | Postfix | **主钩子**：每逻辑帧一次、主线程，单线程/多线程两种模式都覆盖 → `MassDriverCore.OnLogicFrame()` |
| 4b | `GameMain.FixedUpdate()`（L350202，无参） | Postfix | **兜底**：若本帧 `LogicFrame` 没跑到（将来版本改了调度），每帧补一次；`_logicTicksSinceFixed>0` 时跳过，避免重复处理同一逻辑帧 → `MassDriverCore.OnFixedUpdate()` |

- tick 基准改用我们自己的 `_logicTick`（每次 `LogicFrame` +1），不再依赖 `FactorySystem.GameTick` 的 `time` 参数；游戏暂停时 `LogicFrame` 停走（与原版一致）。
- 启动证据日志：`[MassDriver] 逻辑帧驱动已启动（GameLogic.LogicFrame）：factories=N tick=T`（只打一次）；两条挂载日志 `已挂载 GameLogic.LogicFrame 后缀（每逻辑帧驱动，主线程）` / `已挂载 GameMain.FixedUpdate 后缀（兜底：LogicFrame 未生效时每帧补一次）`。
- 遗留：`_ejector_parallel` 在**工作线程**里跑 `InternalUpdate`，我们的状态机现在跑在 `LogicFrame` 后缀（主线程）⇒ 对 `EjectorComponent.fired` 的读/写是跨线程的（`bool` 读写原子但无内存屏障）。MVP 接受；若实机频繁漏检 `fired`，下一步改为 patch `FactorySystemFacilityGameTick_Parallel` 或 `_ejector_parallel` 内部做发射观测（更精确、侵入更深）。

## 2.3 发射卡死修复（v0.4：轨道指定 + 机械兜底）

**症状（Lead 实机）**：能装填（帆 20→19、减速网 5→4）但 2700+ tick 卡在 `status=Launching`；`ejector 739` 显示 `direction=0 time=0 chargeSpend=1200000 coldSpend=600000 bulletCount=1`、`orbitId=0 findingOrbitId=1 runtimeOrbitId=0 fired=False autoOrbit=True targetState=OK`，供电满（networkId=1、requiredEnergy=1000、workEnergyPerTick=30000）。

**根因**（`_ref/EjectorComponent.cs.txt`）：
- **L478-504**：`if (autoOrbit && (!flag || runtimeOrbitId == 0)) { needFindNextOrbit = true; runtimeOrbitId = 0; return; }` —— autoOrbit 下只要本帧窗口/姿态/遮挡条件不满足，就把 `runtimeOrbitId` 归零并直接返回，**丢弃充能进度**；
- **L314-341**：`runtimeOrbitId == 0 && !needFindNextOrbit` 时也只做冷却并 `return`，永远进不到 L530-562 的充能分支；
- **L292-307**：`orbitId` 也参与校验（`orbitId=0` 时 `runtimeOrbitId` 校验不过、被置 0）。
⇒ 原版"自动找窗口"在目标角度不好的情况下会反复清零，组件永远到不了 `direction=1 → time+=num2 → time>=chargeSpend`。

**修 A（主修）**：首次 Tick 给 ejector 指定轨道（`MassDriverCore.ResolveOrbit`）：
- 优先复用 `ej.orbitId`（玩家在游戏内"弹射轨道"选择里指定过），否则取 `swarm.orbits[1..orbitCursor)` 里第一个 `id==i && enabled`；
- 一条都没有 → `ds.QuerySwarmRadius(ref radius)`（失败退回 `ds.defOrbitRadius`）后 `swarm.NewOrbit(radius, Quaternion.identity)` 新建（等价玩家在戴森球界面新建太阳帆轨道），日志 warning；
- 成功写 `ej.autoOrbit=false; ej.orbitId=findingOrbitId=runtimeOrbitId=N`，日志 `首次 Tick 指定发射轨道 orbit=N`。之后 `InternalUpdate` 走 L292-295（`!autoOrbit ⇒ runtimeOrbitId=orbitId`），不再被 L478 清零，只要目标在当前轨道窗口内就能正常充能出膛。
- 手动验证：`ejectorbit <eid> <orbitId>`（>0 固定轨道、=0 回 autoOrbit），再 `ejector <eid>` 看 `orbitId/findingOrbitId/runtimeOrbitId/direction/time/fired`。

**修 B（兜底，防永久卡死）**：`UpdateDriver` 每 tick 调 `TryMechanicalFallback`：
- 阈值 1：装填后超 `LaunchFallbackTicks=180` tick（3s）且 `direction==0 && time==0`（完全没开始充能）→ "未开始充能"；
- 阈值 2：超 `LaunchLongFallbackTicks=1800` tick（30s）无条件兜底 → "长时间未出膛"（给低功率留余量）；
- 两者都要求 `power>=0.1`（没电走 120s 超时取消 + 退料，不制造"假发射"）；
- 动作：清 `bulletCount/bulletInc/direction/time`（防止之后原版突然 `fired` 重复交付）→ `DeliverCargo` 正常交付（真实库存变动）→ 网模式交付失败退网 → `ReadyTick=time+IntervalTicks` 进入下一轮 → warning 日志 `机械兜底发射成功（未开始充能/长时间未出膛）...`；装填的 1 张真帆视为损耗（已进 `consumeRegister`）。**语义：补偿性"假发射"——库存会动，但不保证游戏里看到弹射动画/太阳帆入轨。**

**devcmd 验证序列（Lead）**：
```
stationslot 1 1 6188 20 5      # 目标塔配 减速网 槽（可选）
stationslot 1 0 1101 100       # 目标塔配货物槽
build 2706                     # eid 见日志
insert <eid> 1501 20
insert <eid> 1101 5
ejector <eid>                  # 应见 orbitId=findingOrbitId=runtimeOrbitId=N（非 0）、autoOrbit=False
ejectorbit <eid> 1             # 若上面为 0，手动固定到轨道 1
drivers                        # 每 10s 看 status，不应永久 Launching
```
预期日志顺序：`首次 Tick 指定发射轨道 orbit=N` → `装填 1 帆待发` → `发射成功（1 张真帆入轨 + 19 张推进剂）`；若 180 tick 后仍 `direction=0 time=0` → `机械兜底发射成功（未开始充能）`。

---

## 3. 组件挂载方案结论（回答任务 P0-2）

**结论：MVP 不需要手动挂组件。**

| 方案 | 结论 | 理由 |
|---|---|---|
| A. 靠 PrefabDesc 自动 `NewEjectorComponent`（**采用**） | ✅ 采用 | 2706 与 2311 共用 prefab（带 `EjectorDesc`），`isEjector=true` ⇒ `PlanetFactory` 自动挂组件。零存档风险、零 Harmony 侵入 |
| B. 实体创建后给 `EntityData` 塞组件（`AddEntityDataWithComponents` 等） | ❌ 不用 | 需要 patch `PlanetFactory.AddEntityDataWithComponents`/`CreateEntityLogicComponents`，且存档/删档路径要成对处理；`ejectorPool` 槽位回收（`RemoveEjectorComponent`）不在正常拆除路径里，容易留脏槽 |
| C. patch 工厂/组件池让 2706 走弹射器分支 | ❌ 不用 | 与 A 重复。A 成立时它只会增加风险面 |
| D. 若实测 `isEjector=false`（A 不成立） | ⚠ 兜底已实现 | `MassDriverFeature.OnLoadingFinished` 用 `PrefabDesc.MemberwiseClone` 反射克隆 2311 的 PrefabDesc 并回写 `item.prefabDesc`/`model.prefabDesc`/`PlanetFactory.PrefabDescByModelIndex`（内存内，重启即回滚）。**注意：已放置的实体不会自动补组件，需拆除重建**；若出现异常日志，按 §8 回滚 |

**判定依据（已验证）**：`Injector.cs` 对 2706 使用 `ProtoRegistry.RegisterModel(705, srcModel.PrefabPath)`（复制 2311 的 PrefabPath），因此 `ModelProto.Preload()` 会加载同一个 GameObject 并探测到 `EjectorDesc`。

---

## 4. P0-3 结论：只喂 1 帆能触发完整发射

**能，且这是本方案的核心前提。** 依据见 §1.1：开火唯一门槛是 `bulletCount > 0`（L448）+ 有电（L343）+ 轨道窗口/姿态/遮挡通过（L362-504）。

实现细节与坑：
1. `fired` 是"发射动画标志"，**持续约 60 tick**（L271-279）。必须用 `PrevFired` 检测上升沿，否则一次发射会被算多次（`DriverState.PrevFired` 已实现）。
2. `runtimeOrbitId` 必须非 0（L314-341），否则永远不开火。**v0.4 起**改为首次 Tick 给组件落一条固定合法轨道（`autoOrbit=false; orbitId=findingOrbitId=runtimeOrbitId=N`），不再依赖 `autoOrbit=true`——后者在窗口/姿态不满足时会把 `runtimeOrbitId` 清零并丢充能进度（见 §2.3）。
3. `ej.time=0/direction=0` 是我们主动复位：direction 状态机（L518-529）要求 `direction==0` 才开始充能；若上一发还在冷却（direction=-1）且 `time>0`，会先冷却。
4. 原版 `bulletCount` 不设上限检查；我们始终只写 1，且在开火后/超时后立即清 0，避免原版连续发射。
5. `chargeSpend/coldSpend/bulletId` 由 `NewEjectorComponent` 从 PrefabDesc 初始化（L701+）；若 `ejectorBulletId != 1501`，日志会警告（不消耗帆/消耗错物品），见 §7 验证点。

**超时兜底**：装填后 `LaunchTimeoutTicks`（默认 120s）内没迎来 `fired` 上升沿 ⇒ 清 `bulletCount`、退回 19 张帆（全帆模式；网模式退回 0 张帆 + 1 张减速网，1 张真帆视为损失），日志 warning，并顺延冷却。常见原因：没电（`power<0.1`）、轨道窗口长时间不可用（极地/仰角限制）、天体遮挡。

### 4.1 30 秒节拍与目标选择：实现 vs NOTES 第 4 步的偏差（Lead 追问，v0.2 补记）

| 项 | NOTES §7 第 4 步的说法 | 实际实现 | 偏差 |
|---|---|---|---|
| 发射间隔 | "帆满 20 后、货物 ≥1 时，30 秒内出现装填" | `ReadyTick` 初始 0（**料齐立刻发**）；每次发射成功/超时后 `ReadyTick = 本次结束 tick + IntervalTicks(30s)`。装填后还要等原版**充能+冷却**才 `fired`（`chargeSpend=1,200,000`、`coldSpend=600,000`，`num2 ≈ power×10000`，满功率约 2s+1s） | ① **第一次无冷却延迟**；② **实际节拍 ≈ 30s + 原版充能/冷却 ≈ 33s+**，且 `IntervalSeconds` 只是"两次装填的最小间隔"，不是"两次开火间隔"。供电不足时充能更慢（按比例） |
| 目标选择 | "同星系另一颗行星（或同星）的星际物流塔 ILS" | 遍历 `GameMain.data.galacticTransport.stationPool`，条件：`station.id==i`、`isStellar`、**非 `isCollector`**、`SlotCanAccept(itemId,count)`（`slot.itemId==itemId && slot.max-slot.count>=count`）、同 `star.index`、取最近（`VectorLF3` 手算距离） | 已按规格补上"非 collector"过滤（v0.2）；**未排除**正在被拆除/未通电的塔；**未考虑** `localOrder/remoteOrder` 占用（`SlotCanAccept` 只看 `max-count`，理论上可能超过物流塔自身的 `max` 语义边界，但 `AddItem` 反编译确认它不检查 `max`，MVP 可接受） |
| 槽位 itemId 匹配 + max 余量 | 同上 | `SlotCanAccept` 在发射前和交付前**各校验一次**（发射后余量可能变少 → 部分交付，剩余保留） | 无偏差 |
| 网模式 | NOTES v0.1 写"未实现" | v0.2 已实现（§2.1）：目标塔 `45089 count>=1` 才允许网模式发射，先取网后交货，失败退回 | 已补齐 |

> 备注：`SlotCanAccept` 使用 `max-count` 而不是"物流塔自己认为的容量"，是因为 `StationComponent.AddItem`（`_ref/StationComponent.cs.txt` L4408）**只做槽位 itemId 匹配、完全不检查 max**，所以余量必须由我们自己算。

---

## 5. 代码结构与补丁点

| 文件 | 内容 |
|---|---|
| `MassDriverConsts.cs` | 常量（2706/2311/1501、20 帆、容量 100、tick 数、**减速网 DocId 45089**）、`BrakeNetItemId` 解析（从 `Data/GeneratedItems` 按 DocId 查运行时 ID，不硬编码）、`MassDriverConfig`（`Plugin.Instance.Config.Bind`，section `Features`） |
| `MassDriverCore.cs` | `DriverState` + 状态机（注册/输入/每帧驱动/开火观测/交付/日志节流） |
| `MassDriverPatches.cs` | 4 个 Harmony 补丁（手工 `harmony.Patch`，**类上不能带 `[HarmonyPatch]`**，否则 `Plugin.cs` 的 `PatchAll` 会重复挂载） |
| `MassDriverFeature.cs` | `Install(Harmony)` + `OnLoadingFinished()`：PrefabDesc 核查日志、兜底克隆、功率覆盖 |
| `_ref/*.cs.txt` | 本次反编译参考（`.cs.txt` 不会被编译） |

补丁点：

| # | 目标 | 类型 | 作用 |
|---|---|---|---|
| 1 | `PlanetFactory.InsertInto(int entityId, ...)`（L9373） | Prefix | 实体 ID 重载兜底（若某路径直接按实体插入） |
| 2 | `PlanetFactory.InsertInto(uint ioTargetTypedId, ...)`（L9673） | Prefix | **分拣器实际入口**：type==Ejector → `entityId=ejectorPool[ejectorId].entityId` → 2706 则接管 |
| 3 | `FactorySystem.SetInserterInsertTarget(int,int,int)`（L1458） | Postfix | 目标为 2706 的分拣器 `careNeeds=false`（放开 needs 过滤，允许喂帆/货） |
| 4a | `GameLogic.LogicFrame()`（L255538） | Postfix | **每逻辑帧状态机**（v0.3 主钩子）：扫描注册、autoOrbit、开火观测、交付、冷却 |
| 4b | `GameMain.FixedUpdate()`（L350202） | Postfix | 兜底驱动（v0.3）：`LogicFrame` 未执行时每帧补一次，去重见 §2.2 |

所有补丁与 `Tick`/交付逻辑均 `try/catch`，异常经 `MassDriverCore.LogErrorThrottled` 限流打 `Plugin.Log.LogError`，不会影响原版 tick 循环。

**命名坑（已规避）**：`Core/FeatureRegistry.cs` 会反射扫描 `DSPMechDawn.Features.*` 下所有 static 类的 `Install(Harmony)` 并自动调用。因此 `MassDriverPatches` 的挂载方法必须叫 `AttachPatches` 而不是 `Install`——否则会被 `MassDriverFeature.Install` 和 `FeatureRegistry` 各调一次，补丁重复挂载。`MassDriverConsts`/`MassDriverConfig`/`MassDriverCore` 没有 `Install` 方法，会被静默跳过（FeatureRegistry 不会告警）。

配置（BepInEx cfg，section `Features`）：
- `EnableMassDriver`（bool，默认 true）
- `MassDriverIntervalSeconds`（int，默认 30，夹 3–120）——**两次装填之间的最小间隔**，实际开火间隔还要加原版充能/冷却（见 §4.1）
- `MassDriverLaunchTimeoutSeconds`（int，默认 120，最小 10）
- `MassDriverWorkPowerMW`（int，默认 0 = 不改，保持克隆自 2311 的功率；规格建议 30 时可设 30）
- `MassDriverEnableBrakeNet`（bool，默认 true）——减速网模式开关（§2.1）。关闭后每发固定 20 帆
- `MassDriverBrakeNetItemId`（int，默认 0 = 自动解析）——减速网运行时 ID 覆盖值。**默认不要填**：代码从 `Data/GeneratedItems.Materials` 里 `DocId==45089` 解析（当前 = **6188**，堆叠 20），避免硬编码踩 ID 重排

---

## 6. 已知限制 / 未验证项（重要）

1. **未实机验证**（我禁止启停游戏）。所有结论来自反编译源码，需 Lead 按 §7 验证。
2. **缓存不落盘**：`SailCount`/`CargoItemId`/`CargoCount` 只存在内存。读档/重进后缓存清零（已投入的帆与货会"消失"）。MVP 可接受；M1 需要 `Export/Import`（规格 §12.8）。
3. **货物类型锁定**：`CargoItemId` 非 0 时拒收其它物品；若分拣器持续送其它物品，会一直拿着物品重试（不丢，但会占着分拣器）。属于设计选择，日志有记录。
4. **目标塔选择是自动的**（同星系、非 collector、有该货物空槽、余量足够、取最近）。UI 指定目标、TPS 排序、Inc 继承均未实现；**发射成本模式**（全帆/减速网）也是自动选（§2.1），玩家只能通过"给不给目标塔配减速网"来间接选择。
5. **交付线程**：直接在逻辑帧（`GameLogic.LogicFrame`）后缀里 `AddItem`（主线程，原版同线程逻辑），未验证是否存在 `RefreshTraffic` 时序问题；已调用 `RefreshTraffic()` 包 try/catch。**注意**：原版弹射器 `InternalUpdate` 在 `_ejector_parallel` 工作线程里跑（见 §2.2），`fired` 读取跨线程，MVP 接受。
6. **部分交付**：若目标塔余量在发射后变少导致 `AddItem` 加不满，剩余货物保留在缓存（不丢）。
7. **多人/蓝图**：规格 v1 不承诺；蓝图粘贴出的 2706 实体同样会被每 60 tick 的 Scan 发现并注册，但缓存为空。
8. **`PrefabDesc.isEjector` 若为 false**（理论上不该发生）：兜底克隆已实现，但只对**新放置**的实体生效。
9. `EFactoryIOTargetType` 的常量值与反编译一致（Ejector=`0x3000000`，TypeMask=`0xFF000000`，IdMask=`0xFFFFFF`）。
10. **目标查找开销**：每台驱动每帧最多 3 次 `stationPool` 遍历（找网目标/帆目标/失败原因），塔数量大、驱动器多时会有 CPU 开销。MVP 可接受；M1 建议把目标塔缓存进 `DriverState`，只在失效时重查（类似 `TargetMissing` 的 lazy 重绑定）。
11. **减速网模式的未验证点**：①`station.TakeItem` 在逻辑帧后缀里调用是否与塔的物流线程有竞态（原版 `TakeItem` 内部 `lock(storage)`，理论安全）；②消耗减速网后目标塔的 `localOrder/remoteOrder` 需求是否会被物流逻辑立刻补货（会导致玩家看到塔持续要网，属正常）；③网模式与全帆模式混用时 `NetMode` 字段只保留"上一次模式"，仅供日志参考。
12. **v0.4 轨道与兜底副作用**：①swarm 里没有太阳帆轨道时 `ResolveOrbit` 会 `NewOrbit` 新建一条并**写进玩家存档**（戴森球界面会多一条轨道），半径取 `QuerySwarmRadius`/`defOrbitRadius`；②`autoOrbit=false` 后该实体不再自动换轨道，若目标长期不在所选轨道窗口内会一直靠机械兜底（假发射）——想恢复就 `ejectorbit <eid> 0` 或拆了重建；③机械兜底不产生 `swarm.AddBullet`（目标塔看不到太阳帆入轨），但本地 1 张真帆已在 `consumeRegister` 被真实扣除（原版统计里会看到一次太阳帆消耗）；④兜底日志是 warning，不影响后续节拍。

---

## 7. Lead 实机验证步骤（建议按顺序）

前置：游戏内需要科技 1979 解锁；或使用 Lead 的开发命令通道 `_analysis/devcmd.txt`（`unlocktech` / `place` / `give` / `power` / `dump` / `entities`）。**注意：造 2706 需要先有电、有分拣器、有太阳帆和货物、有星际物流塔。**

1. **装 MOD 并进档**：把 `bin\driver\DSP-MechDawn.dll` 部署到 BepInEx 插件目录（与 Lead 主线构建产物同名，注意备份）。启动后看 `BepInEx\LogOutput.log`：
   - `[MassDriver] 配置: Enabled=True Interval=30s ...`
   - `[MassDriver] 已挂载 PlanetFactory.InsertInto(int) 前缀` / `...(uint)` / `SetInserterInsertTarget 后缀` / **`已挂载 GameLogic.LogicFrame 后缀（每逻辑帧驱动，主线程）`** / **`已挂载 GameMain.FixedUpdate 后缀（兜底...）`**（**五条都要有**；v0.3 起不再有 `GameTick 后缀`，若还出现说明部署的是旧 dll；缺哪条看同一行的 `[MassDriver] 找不到补丁目标` / `挂载 ... 失败`）
   - 进档后几秒内应出现（**v0.3 新增，最关键的一条**）：`[MassDriver] 逻辑帧驱动已启动（GameLogic.LogicFrame）：factories=N tick=T`。**没有这一行 ⇒ 状态机仍不会跑，请回报我**
   - `[MassDriver] PrefabDesc 核查 2706: ModelIndex=705 prefabDesc=ok ... isEjector=True ejectorBulletId=1501 chargeFrame=... coldFrame=...`
   - `[MassDriver] ModelProto 核查 2706: ... PrefabDescByModelIndex=isEjector=True`
   - `[MassDriver] 2706 的 PrefabDesc 已带 isEjector=true，无需修补`（或出现"已从 2311 克隆 PrefabDesc"的 warning）
   - 若出现 `ejectorBulletId!=1501` 的 warning，记下来回报。

2. **放置 2706**：按普通建筑放置（1 格），确认能建、能通电。放置后 60 tick 内日志应出现：
   - `[MassDriver] 注册驱动器 planet=<id> entity=<eid> ejector=<n> bulletId=1501 chargeSpend=... coldSpend=... orbitId=0 autoOrbit=False`
   - 随后第一帧（v0.4）：`[MassDriver] entity=<eid> 首次 Tick 指定发射轨道 orbit=N（autoOrbit=false，绕开原版 runtimeOrbitId=0 每帧 return 的死循环）`；若 swarm 里一条轨道都没有，还会先出现 warning `[MassDriver] swarm 里没有可用的太阳帆轨道，已自动新建 orbit=N ...`。
   若没有"注册驱动器"日志 ⇒ 实体没有 ejector 组件（`ejectorId=0`），请把 `[MassDriver] PrefabDesc 核查` 与 `dump` 的实体信息发我。

3. **接分拣器**（两个）：
   - 一个从箱子/传送带取 **太阳帆 1501** → 2706；
   - 一个从箱子/传送带取 **任意货物**（如铁块 1101）→ 2706。
   接上后日志：
   - `[MassDriver] 分拣器 <id> 目标改为 2706：关闭 needs 过滤...`
   - `[MassDriver] entity=<eid> 帆入库 +n（n/20）`
   - `[MassDriver] entity=<eid> 货物入库 铁块(1101) +n（n/100）`

4. **建目标塔**：同星系另一颗行星（或同星）的**星际物流塔 ILS**，给它配一个槽位 = 该货物（例如铁块 1101），把 `max` 留出余量（比如 1000，当前 0）。
   **预期**：帆满 20 后、货物 ≥1 时，30 秒内出现：
   - `[MassDriver] entity=<eid> 装填 1 帆待发：货物=铁块(1101) x1 目标=station <sid>@planet <pid> 剩余帆=0`
   - 若干秒后：`[MassDriver] entity=<eid> 发射成功（1 张真帆入轨 + 19 张推进剂）：货物 铁块(1101) 交付 1/1 剩余 0 ...`
   - 同时游戏内应**看到一发太阳帆被弹射出去**（原版动画），目标塔库存 +1。
   - 每 10 秒（600 tick）一条状态日志：`[MassDriver] entity=<eid> 状态=... 帆=n/20 货物=... 下次可发tick=...`

4b. **减速网模式验证（v0.2 新增）**：
   - 给目标 ILS 增加一个槽位：物品 = **货物减速网（DocId 45089，运行时 6188，堆叠 20）**，塞入至少 1 张（`give 6188 5` 或从制造台进料），确认日志 `[MassDriver] 减速网物品核查: id=6188 proto=ok name=货物减速网 StackSize=20 网模式=启用`。
   - 本地只喂 **1 张帆**（`insert <eid> 1501 1`）+ 货物 ≥1。
   - **预期**（约 30s 内 + 原版充能 2–3s）：`[MassDriver] entity=<eid> 装填 1 帆待发：模式=减速网(1帆+1网) ... 已从目标塔取网 1 张 剩余帆=0` → 开火后 `发射成功（模式=减速网 1帆+1网）：货物 ... 交付 1/1`。
   - **验证点**：目标塔的**减速网库存 -1**、货物槽 **+N**；本地 1 帆被真实消耗（游戏里看到弹射动画）；`剩余帆=0`。
   - 把目标塔的减速网**拔空**（count=0）后再试：若本地帆 <20 → 日志 `没有可用减速网...帆也不足 20 → 无法发射`（状态 `NoNet`）；若本地帆 ≥20 → 自动回退全帆模式（日志 `模式=全帆(20帆)`）。
   - 网模式下若把目标塔拆除 / 槽位改掉再等开火 → `发射后交付失败，货物保留...` + `减速网 1 张已退回 station ...`（退不回则 warning 损失 1 张，属预期兜底）。

4c. **轨道/出膛验证（v0.4 最关键的回归项）**：
   - 装填后立刻 `ejector <eid>`：应见 `orbitId=findingOrbitId=runtimeOrbitId=<N>`（N>0）、`autoOrbit=False`；随后 `direction` 在 0↔1 切换、`time` 每 tick 递增（满电约 `power*10000=10000`/tick，充到 `chargeSpend=1,200,000` 约 120 tick，之后 `coldSpend=600,000` 冷却）。
   - 出膛时日志 `[MassDriver] entity=<eid> 发射成功（1 张真帆入轨 + 19 张推进剂）...`，游戏里应看到太阳帆被弹出。
   - **兜底分支**：若 180 tick 后 `ejector` 仍 `direction=0 time=0`，应出现 `[MassDriver] entity=<eid> 机械兜底发射成功（未开始充能）...`（warning），货物正常进塔，但**看不到**弹射动画（假发射，见 §2.3 修 B）。
   - **对照实验**：`ejectorbit <eid> 0` 回 autoOrbit 再喂料 → 应复现"卡在 Launching 不出膛"（v0.4 前的老 bug）；`ejectorbit <eid> 1` 应恢复正常。
   - 600 tick 状态日志里会打印 `轨道=<N>` 与 `上次模式=...`。

5. **失败分支验证**：
   - 目标塔没有该货物槽位 → 日志 `无可用目标：需要同星系 ILS 且为 铁块(1101) 预留空槽（余量>=n）`（状态 TargetMissing，节流 10 秒一条）。
   - 目标塔槽位满了 → 同上。
   - 目标塔没有减速网且帆 <20 → `没有可用减速网...（货物减速网(6188) count>=1），帆也不足 20（当前 n）→ 无法发射`（状态 NoNet）。
   - 断电 → 装填后 120 秒出现 `[MassDriver] entity=<eid> 发射超时（...）：取消本次发射，退回 19 帆`（网模式为 `退回 0 帆，减速网已退回目标塔`），损失 1 帆。
   - 极地/仰角窗口不满足 → 一直"装填中"，直到窗口出现或超时（原版行为，属正常）。

6. **拆除验证**：拆掉 2706 → 10 秒内日志 `[MassDriver] 注销驱动器 ... 原因=实体已被拆除`，无红字。

7. **原版 2311 回归**：放一个原版 2311，喂 1501，确认它照常连发、日志里**不该出现** `[MassDriver] entity=` 关于它的条目。

**回报给我的内容**：`LogOutput.log` 里所有 `[MassDriver]` 行（整段复制）、2706 放置/喂料是否成功、目标塔库存是否增加、有无红字堆栈。

---

## 8. 风险与回滚

| 风险 | 影响 | 缓解/回滚 |
|---|---|---|
| Harmony 参数名绑定失败（`remainInc`/`ioTargetTypedId`） | 该补丁加载失败（日志 error），2706 退化为原版弹射器（只能吃帆） | 日志会明确报"找不到补丁目标/失败"；可立即停用 |
| `InsertInto` 前缀接管所有 2706 插槽，若逻辑 bug 返回 false 导致原版接手 | 原版会把帆攒到 bulletCount >1 连发 | 前缀里任何异常都 `return true` 走原版；`EnableMassDriver=false` 可整体关闭 |
| `careNeeds=false` 导致分拣器送错物品 | 物品被拒、分拣器重试占位 | 设计如此；`InsertCargo` 拒收并节流日志 |
| 缓存不落盘 | 读档丢失缓存中的帆/货 | MVP 限制；M1 加 `Export/Import` |
| 在逻辑帧后缀里直接 `AddItem` | 极低概率与塔线程竞态 | 已 `try/catch`；M1 改为主线程队列 |
| 驱动钩子版本漂移（`GameLogic.LogicFrame` 改名/改签名） | 状态机不跑（静默） | 挂载失败会打 `[MassDriver] 挂载 GameLogic.LogicFrame 失败` / `找不到补丁目标`；另有 `GameMain.FixedUpdate` 兜底；启动日志 `逻辑帧驱动已启动` 可判定 |
| `fired` 保持 60 tick 误判 | 重复交付 | 已用 `PrevFired` 上升沿 |
| 减速网被 `TakeItem` 取走后发射失败 | 网丢失 | 只在 `OnLaunchTimeout`/交付失败时 `AddItem` 退回；退不回则 warning（损失 1 张）。网是廉价消耗品，可接受 |
| 减速网模式下目标塔被拆 | 货物+网都回不来 | 货物保留在缓存（不丢）、网尝试退回（塔没了就损失 1 张），日志明确 warning |
| 网模式与全帆模式自动切换 | 玩家可能没预期"为什么这次花了 20 帆" | 日志明确打印 `模式=...`；想固定成本就统一给目标塔配/不配减速网，或设 `MassDriverEnableBrakeNet=false` |
| PrefabDesc 兜底克隆 | 只影响内存，重启恢复；已放置实体不补组件 | 删除该段代码即回滚 |
| v0.4 自动新建太阳帆轨道 | 写进玩家存档，戴森球界面多一条轨道 | 半径取 `QuerySwarmRadius`/`defOrbitRadius`，玩家可手动删；不想让 MOD 建轨道就预先手动建一条 |
| v0.4 机械兜底 = 假发射 | 库存变了但看不到弹射动画；1 张真帆已真实消耗 | warning 日志明确标注；调大 `MassDriverConsts.LaunchFallbackTicks/LaunchLongFallbackTicks` 可减少触发；不建议关掉——关掉会恢复"永久卡 Launching" |

**一键回滚**：
1. 软回滚：BepInEx cfg 里 `Features.EnableMassDriver=false`（或删掉 `DSP-MechDawn.dll` 里本特性的所有类）。
2. 硬回滚：还原 `bin\driver` 之前部署的 dll（部署前请备份 Lead 主线版本）。
3. 全部代码集中在 `Features/MassDriver/` 6 个文件，删除该目录即完全移除（`FeatureRegistry` 反射扫描不到，不会报错）。

---

## 9. 构建

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' build 'C:\XCM\DSP MOD\DSP-MechDawn\DSP-MechDawn.csproj' -c Release -v m `
  -p:IntermediateOutputPath=obj/driver/Release/ -p:OutputPath=bin/driver/
```

- **不要用**任务书里的 `-p:BaseIntermediateOutputPath=obj\driver\`：会把 Lead 主线构建的 `obj\Release\**` 带进默认编译 glob，导致 `CS0579 AssemblyTitleAttribute 特性重复` + `CS0101 PluginInfo 已定义`（20 错误）。
- 已通过：**0 错误 0 警告**，v0.2 产物 213,504 字节、v0.3 产物 282,624 字节、**v0.4 产物 291,840 字节**（2026/11/8 01:57:02；v0.4 已用字节流核验含 `ResolveOrbit/IsValidOrbit/GetPower/TryMechanicalFallback/OnMechanicalFallback`、不含 `FactorySystemGameTickPostfix`）。
- 注意：`DSP-MechDawn.csproj` 用默认 `**/*.cs` glob，**Lead 的主线构建会自动编译本目录**，无需改 csproj；`_ref/*.cs.txt` 因扩展名不是 `.cs` 不会被编译。
- ⚠ **待记 `procedures/_inbox.md`**（我不方便写 workspace 根，Lead 可代记）：任务书给的隔离构建参数 `-p:BaseIntermediateOutputPath=obj\driver\` 在本工程会触发 20 个 `CS0579/CS0101`，正确姿势是改 `IntermediateOutputPath`（见上）。

## 10. 后续（M1 建议，未做）

1. `MassDriverComponent` 自定义组件 + `Export/Import`（存档缓存），把状态从 `Dictionary` 挪进 `EntityData` 风格组件池（需 patch 工厂创建/移除路径）。
2. 指定目标塔 UI（槽位 ID/货物过滤）、TPS 排序、Inc 继承。
3. ~~减速网模式（45089/世界 6189）~~ **v0.2 已实现（目标塔消耗品形态）**；剩余：目的地减速网阵列 `2707`（M3）、每发"1 个堆叠"上限的平衡调优、发射间隔/功率平衡调优。
4. 弹丸飞行动画/音效（`swarm.AddBullet` 已由原版产生太阳帆，质量驱动器的货物飞行可后续做视觉代理）。
5. 多人同步与蓝图粘贴回归。
