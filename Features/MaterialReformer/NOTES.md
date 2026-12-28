# 2705 物质重组炉（ID 后继转化机）实现说明

> 特性目录：`DSP-MechDawn/Features/MaterialReformer/`
> 构建：`cd DSP-MechDawn; dotnet build DSP-MechDawn.csproj -c Release -p:IntermediateOutputPath=obj/reformer/Release/ -p:OutputPath=bin/reformer/`
> 当前状态：**构建 0 错 0 警**；9 个 Harmony 补丁目标已用反射对 `Assembly-CSharp.dll` 逐个核对存在性与签名；**尚未实机验证**（按分工由 Lead 负责）。

---

## 一、交付文件清单

| 文件 | 作用 |
| --- | --- |
| `MaterialReformerConsts.cs` | 常量：建筑/模型/核心物品/容量/节拍/功率/存档 magic |
| `MaterialReformerConfig.cs` | BepInEx 配置：`Features/EnableMaterialReformer` 等 8 个键 |
| `MaterialReformerMapping.cs` | 物品后继映射表（惰性生成、随 LDB 变化重建） |
| `MaterialReformerState.cs` | 每台机器的运行时状态 + 每工厂状态容器 + 存档私有段 payload 的读写（由 Core 容器分派） |
| `MaterialReformerLogic.cs` | 投料/取货/生产循环/功率/图标/诊断 |
| `MaterialReformerPatches.cs` | 行为 Harmony 补丁（投料 2 + 取货 2 + 注入器 1 + GameTick 1 + UI 见下）+ `RegisterFactorySaveSection()` 向 `Core/FactorySaveSection` 注册 `MRFN` 工厂私有段（不再自己挂 `FactorySystem.Export/Import`） |
| `MaterialReformerUI.cs` | `UIAssemblerWindow` 两处补丁：状态面板改写 + 拦截配方选择器 |
| `MaterialReformerFeature.cs` | `Install/OnLoadingFinished`、PrefabDesc 幂等配置、自愈、配置与映射自检 |
| `_ref/*.cs.txt` | 本次用到的反编译源码副本（`tools/game_src/` 拷贝，csproj 已排除编译） |
| `_scratch/verify_targets.ps1` / `_scratch/verify_declaring.ps1` | 反射核对补丁目标/字段/声明类型的脚本（验收证据，可复跑） |

**未改动任何特性目录之外的文件**（含 `Core/Injector.cs`、`Plugin.cs`、`_analysis/devcmd.txt`、`devout.txt`）。需要的项目级改动以「六、建议 diff」形式给出，由 Lead 合并。

---

## 二、文档依据（行号 + 原文）

### 2.1 `_analysis/spec-machines.md` §5（L634–730）

- **用户原话**（spec 引用）：让他「持续消耗某种特定物品（黎明之种），把一样东西固定转换成另一样东西……不需要设置配方，根据某个固定映射表转换」。
- **四条硬需求**：①持续消耗特定物品 ②A 固定转 B ③玩家不设配方（无配方面板）④固定映射表且避开其它 MOD 新物品干扰。
- **§5.3 prefab 结论**：`PrefabDesc.isAssembler` 的定义是 `assemblerRecipeType > ERecipeType.None`，所以必须给 2705 写一个自定义 `assemblerRecipeType`（本实现取 **21**，`ElementFurnace` 已用 20，均为「只用来打开装配器组件/缓冲/UI」的约定值，**不注册任何该类型配方**）。
- **§5.4 P2 三个补丁点**：①投料（`PlanetFactory.InsertInto` / 注入器目标判定）②循环（`AssemblerComponent.InternalUpdate` 或 `FactorySystem.GameTick` 按 protoId 分流）③存档（侧表 `entityId → 缓冲/核心/最近转化对`）。**共同难点是通配输入：原版注入器按当前配方 `needs` 投料，无配方时 `needs` 为空，注入器根本不投料。**
- **§5.5 UI 文案**：标题「物质重组：不设配方，按物品表顺序把物品推进一级」；缺核心「等待黎明核心：每 8 件转化消耗 1 个」；无可转化「无可转化目标：该物品在物品表中已是最后一位」；最近转化「{输入} → {输出}」；映射表「映射表（只读）：共 {N} 对」。→ 全部落到 `MaterialReformerUI.cs`。
- **§5.6 存档/蓝图/多人**：侧表随存档追加；只在状态变化时写；蓝图不复制缓冲；多人不承诺。
- **§5.8 验收 9+3 项**：见本文「七、实机验证步骤」，逐条对应。

### 2.2 `_archive/机械黎明-历史归档-总设计-v1.11.md`

| 位置 | 内容 |
| --- | --- |
| L1029–1062（§7.15.1） | 映射表：所有 ItemProto 加载完成后一次性生成；按物品 ID 升序，第 i 个 → 第 i+1 个；最后一个无后继；`Dictionary<int,int>`；不持久化 |
| L1063–1076（§7.15.2） | 运行规则：输入缓冲 100（混装）、核心缓冲 10、输出 100、1.0s/件、每 8 件扣 1 核心、1:1、缺核心/无可转化/输出满 停机 |
| L1077–1086（§7.15.3） | 实现约束：液体/气体不能送入，映射表排除液体 |
| L3152–3172（§21.1） | 需求还原（与 spec §5 一致） |
| L3219–3239（§21.4） | 三方案对比：**P1「生成隐藏配方」不可行**（没有已选配方时注入器不投料）；**P2 推荐**（补丁 InsertInto/GameTick/存档）；P3 自定义 FactoryComponent 为退路 → 本实现走 P2 |
| L3240–3246（§21.5） | 数值：1 核心/8 件、1.0s/件、20 MW、输入 100、输出 100、核心缓冲 10 |
| L3247–3256（§21.6） | 风险表：机制不成立 / 性能（字典查表）/ MOD 插号改链 / 蓝图多人侧表键冲突 / 抢核心 |
| L3257–3260（§21.7） | 验收清单 |
| L3261–3269（§21.8） | **不做配方面板** → 本实现拦截 `OnSelectRecipeClick` 并隐藏配方区 |

### 2.3 `Features/ElementFurnace/NOTES.md`（工程惯例来源）

- `ERecipeType` 枚举只有 None0/Smelt1/Chemical2/Refine3/Assemble4/Particle5/Exchange6/PhotonStore7/Fractionate8/Research15，**20/21 是自定义约定值**。
- `PlanetFactory` 建实体时 `if (desc.isAssembler) NewAssemblerComponent(...)` ⇒ **特性生效前已建好的 2705 没有 AssemblerComponent，必须拆除重建**（同 ElementFurnace 的结论）。
- 特性结构约定：`*Consts.cs` / `*Config.cs` / `*Feature.cs`（幂等 Ensure + 自检）/ `*Patches.cs`（补丁常挂、开关关闭时直接 return、全部 try/catch）。

---

## 三、反编译证据（类型 / 方法签名 / 行号）

反编译源：`tools/game_src/*.cs`，本次用到的 10 份已拷到 `_ref/*.cs.txt`。以下行号基于 `tools/game_src/` 同名文件。

### 3.1 关键类型与字段

| 类型 | 证据 |
| --- | --- |
| `public struct AssemblerComponent` | 字段 `public int[] served/incServed/needs/produced;`、`public RecipeExecuteData recipeExecuteData;`、`public int recipeId/recipeType/pcId/entityId;`、`public bool replicating;` |
| `public struct EntityData` | `public int id; public short protoId; public short modelIndex; ... public int powerConId; public int assemblerId; public int inserterId; ...` |
| `PrefabDesc` | `public bool isAssembler;`（L174）、`public int assemblerSpeed;`（L176）、`public ERecipeType assemblerRecipeType;`（L178）、`public long workEnergyPerTick;`（L246）、`public long idleEnergyPerTick;`（L248） |
| `PowerConsumerComponent` | `id/entityId/networkId/...`、`requiredEnergy/workEnergyPerTick/idleEnergyPerTick`；`SetRequiredEnergy(bool working, int permillage)` |
| `FactorySystem` | `public PlanetFactory factory;`、`public AssemblerComponent[] assemblerPool;`、`public int assemblerCursor = 1;`、`public InserterComponent[] inserterPool;` |
| `PlanetFactory` | `public PowerSystem powerSystem;`、`public EntityData[] entityPool;`、`public SignData[] entitySignPool;`、`public AnimData[] entityAnimPool;` |
| `SignData` | `public uint signType;`（L36） |
| `EFactoryIOTargetType` | 反射实测：`Belt=0x01000000, Assembler=0x02000000, Ejector=0x03000000, Silo=0x04000000, Storage=0x05000000, Station=0x06000000, Lab=0x07000000, PowerGen=0x08000000` |

### 3.2 被补丁的 9 个目标（反射核对：全部存在且签名一致）

```
OK PlanetFactory.InsertInto(Int32 entityId, Int32 offset, Int32 itemId, Byte itemCount, Byte itemInc, Byte& remainInc) -> Int32
OK PlanetFactory.InsertInto(UInt32 ioTargetTypedId, Int32 offset, Int32 itemId, Byte itemCount, Byte itemInc, Byte& remainInc) -> Int32
OK PlanetFactory.PickFrom(Int32 entityId, Int32 offset, Int32 filter, Int32[] needs, Byte& stack, Byte& inc) -> Int32
OK PlanetFactory.PickFrom(UInt32 ioTargetTypedId, Int32 offset, Int32 filter, Int32[] needs, Byte& stack, Byte& inc) -> Int32
OK FactorySystem.SetInserterInsertTarget(Int32 inserterId, Int32 insertTarget, Int32 offset) -> Void
OK FactorySystem.GameTick(Int64 time, Boolean isActive) -> Void
OK FactorySystem.Export(BinaryWriter w) -> Void
OK FactorySystem.Import(BinaryReader r) -> Void
OK UIAssemblerWindow._OnUpdate() -> Void        （DeclaringType = UIAssemblerWindow，虚方法）
OK UIAssemblerWindow.OnSelectRecipeClick() -> Void（DeclaringType = UIAssemblerWindow）
```

（`UIAssemblerWindow` 的 `_OnUpdate` 是 override，反射确认**声明在本类**，不会误补到基类而影响其它窗口。）

### 3.3 决定方案的三段关键代码

1. **`FactorySystem.GameTick` L964–1023**：装配器两段循环里，只有 `if (reference.recipeId != 0)` 才会调 `UpdateNeeds()` + `InternalUpdate(...)`；之后无条件 `entityNeeds[entityId] = reference.needs; reference.SetPCState(consumerPool);` 并写 `signType`。
   ⇒ **让 2705 永远保持 `recipeId == 0`，引擎就完全跳过它、不会 NRE**，生产循环由我们挂在 `GameTick` 后缀上。
2. **`PlanetFactory.InsertInto` 两个重载**：装配器分支入口 `int[] array = reference.recipeExecuteData?.requires; if (array == null) return 0;` ⇒ 无配方时原版**永远不吃料**，必须在 prefix 里接管（注入器走 `uint ioTargetTypedId` 重载）。
3. **`InserterComponent` careNeeds 检查**（L302/L360）：`if (careNeeds) { int[] array3 = needsPool[insertTarget]; if (array3 == null || 全 0) { idleTick = 10; break; } }`；`careNeeds` 唯一赋值点在 `FactorySystem.SetInserterInsertTarget` L1486。⇒ **必须在该方法后置把目标为 2705 的注入器 `careNeeds` 置 false**，否则传送带→2705 永远不投料；不能靠伪造 `entityNeeds`（会让皮带按假 needs 过滤源物品）。

### 3.4 存档对称点

- `FactorySystem.Export(BinaryWriter w)` L172 逐个 pool 写出；`Import(BinaryReader r)` L269 对称读入。
- 二者是被 `PlanetFactory.Export/Import`（L8390 附近）顺序调用的独立段，**段后还有 `enemySystem` 等段且没有长度前缀**。
- **v0.5.1（P0 修复）**：不再由本特性自己 Postfix `FactorySystem.Export/Import`。2705 与 2706 原先各自追加段，
  但两者补丁注册时机不同（`PatchAll` vs 运行时 `harmony.Patch`），不能保证写/读顺序一致，实测 0.2.0 读档坏档。
  现统一由 `Core/FactorySaveSection` 容器接管：唯一补丁、固定注册顺序、读侧按 featureMagic（`MRFN`/`MDRV`）分派。
  详见 `Core/IMPLEMENTATION-工厂存档容器.md`。
- 不用 `AssemblerComponent.Export/Import` 存状态：其 `Export` 写 `(short)recipeId`，>32767 的配方 ID 会被截断；`Import` 又会按配方长度 `Array.Resize` 并按 ID 清零，**借 served/needs 存混装缓冲会被抹掉**。

---

## 四、实现方案

### 4.1 PrefabDesc 配置（`MaterialReformerFeature.EnsurePrefabConfigured`）

对 `LDB.items.Select(2705).prefabDesc` 与（非同一引用的）`LDB.models.Select(704).prefabDesc` 幂等写：

```
assemblerRecipeType = (ERecipeType)21   // 只为拿到装配器组件/缓冲；21 不注册任何配方
isAssembler         = true
assemblerSpeed      = 10000             // 1×，真正节拍由本特性按 tick 控制
workEnergyPerTick   = 333333            // 20 MW ÷ 60（UI 显示 requiredEnergy × 60 瓦）
idleEnergyPerTick   = 33333             // ≈2 MW 待机（不随速度缩放）
// 注：以上是 prefab 初始值/基础值；运行时每实体的 workEnergyPerTick 由
// MaterialReformerLogic.AlignPowerConsumer 按“基础 × 有效速度倍率”线性覆盖，见 4.8。
```

### 4.2 运行时状态（`MaterialReformerStateStore`）

`ConditionalWeakTable<FactorySystem, FactoryReformerState>`，每个工厂一个 `Dictionary<int entityId, ReformerState>`：

```
Input  : Dictionary<int,int>   混装输入缓冲（容量 100 件，按 itemId 分组计数）
Output : Dictionary<int,int>   输出缓冲（容量 100 件）
CoreCount : int                黎明核心余量（容量 10）
Progress  : int                当前批次已转化件数（0..7；==0 时扣 1 核心）
LastInputId / LastOutputId     最近一次转化对（面板/存档用）
Accumulator (double) / LastTickTime (long)   节拍累加
Status : ReformerStatus        Idle/Running/NoCore/NoSuccessor/OutputFull/NoPower
```

> 核心物品：**`6189`**（`GeneratedItems` 里 `DocId = 45090` 那一行，游戏内实际 `Id = 6189`；spec 里写的 45090 是 DocId，代码里不能用）。同理本 MOD 材料 Id 段是 6100–6197。

### 4.3 映射表（`MaterialReformerMapping`）

- 取 `LDB.items.dataArray` 里 `proto != null && proto.ID > 0 && !proto.IsFluid` 的物品，**按 ID 升序**，第 i 个 → 第 i+1 个；最后一个无后继。
- `EnsureBuilt()` 在 `dataArray.Length` 变化时重建（LDBTool 在 `onLoadingFinished` 之后才 PostAdd MOD 物品，惰性重建可自动吸收）。
- 与规格样例一致：`1001→1002`、`2001→2002→2003`、`2011→2012→2013→2014`、`2101→2102`、`2301→2302`、`2303→2304→2305`、`2314→2315`、`1101→1102→1103`、`2201→2202→2203`、`6194→6195→6196→6197`。跨类跳变全部保留。
- 核心 6189 也在表内（→6190），但**它永远进核心缓冲、不进输入缓冲**，所以不会被当作输入转化掉。

### 4.4 补丁清单

| # | 目标 | 类型 | 作用 |
| --- | --- | --- | --- |
| 1 | `PlanetFactory.InsertInto(int entityId, ...)` | Prefix | 目标是 2705 ⇒ 写输入/核心缓冲，`__result = 接受件数`；满则 `0` 且 `remainInc = itemInc` |
| 2 | `PlanetFactory.InsertInto(uint ioTargetTypedId, ...)` | Prefix | 同上（**注入器实际走这个重载**），先判 `(EFactoryIOTargetType)(id & 0xFF000000) == Assembler` |
| 3 | `PlanetFactory.PickFrom(int entityId, ...)` | Prefix | 源是 2705 ⇒ 从输出缓冲取 1 件，`stack = 1, inc = 0` |
| 4 | `PlanetFactory.PickFrom(uint ioTargetTypedId, ...)` | Prefix | 同上（注入器路径） |
| 5 | `FactorySystem.SetInserterInsertTarget(int,int,int)` | Postfix | 目标为 2705 ⇒ `inserterPool[id].careNeeds = false`（否则注入器因 needs 为空拒绝投料） |
| 6 | `FactorySystem.GameTick(long,bool)` | Postfix | 遍历装配器池，对每个 2705 调 `MaterialReformerLogic.TickOne`；每秒做一次 PrefabDesc 自愈、状态清理、verbose 状态汇总 |
| 7 | `FactorySystem.Export(BinaryWriter)` | Postfix | 段尾追加私有段（magic `0x4D52464E` + 版本 + 条目） |
| 8 | `FactorySystem.Import(BinaryReader)` | Postfix | 读私有段；magic 不符/版本不符/异常都**回退读取位置**（兼容旧档）；读完修正目标为 2705 的注入器 `careNeeds` |
| 9 | `UIAssemblerWindow._OnUpdate()` | Postfix | 2705 时隐藏配方区、显示生产区、改写状态文案与输入/输出缓冲显示 |
| 10 | `UIAssemblerWindow.OnSelectRecipeClick()` | Prefix | 2705 时 `return false`，**彻底阻止打开配方选择器** |

所有补丁：`try/catch` 包住、异常时 `return true` 放行原逻辑（绝不把异常抛进游戏主循环）；除补丁 8（读档必须无条件执行，见 5.5）外，其余都以 `MaterialReformerConfig.Enabled` 为总开关，关闭时立即 `return true`。

### 4.5 生产循环（`MaterialReformerLogic.TickOne`）

```
1. 若发现 2705 被设了配方（老档/其它 MOD）⇒ SetRecipe(0) 清掉并告警
2. 校准功率消费者：workEnergyPerTick = round(333333 × 有效速度倍率)（线性；见 4.8），idleEnergyPerTick=33333（不缩放）；requiredEnergy 按 running 同步
3. delta = time - LastTickTime（用 GameTick 的 time，非活跃星球每 15 tick 才进一次也不失真）
4. ratio = powerSystem.networkServes[consumer.networkId]
   ratio < 0.1               ⇒ NoPower 停机（不攒时间）
5. Accumulator += delta * min(1, ratio)
   while Accumulator >= 60 (TicksPerItem):
        TryConvertOne(); 成功才 Accumulator -= 60，单 tick 上限 200 次
   没有产出但累加器已够 ⇒ 压到 59（避免恢复供料时爆一串产物）
6. replicating = (Status == Running)；signType：运行=0、待机=4、其它=6
```

`TryConvertOne()` 顺序：输入空 ⇒ `Idle`；输出满 100 ⇒ `OutputFull`；映射表里没有可转化的（表尾）⇒ `NoSuccessor`（**留缓冲、不消耗、不扣核心**）；`Progress == 0` 时 `CoreCount <= 0` ⇒ `NoCore`（**不吞物品**），否则 `CoreCount--`；搬运 1 件 `输入→输出`、`Progress++`（到 8 归零）、记录最近转化对。

✅ 这完全对应规格：**每 8 件扣 1 核心、1:1、1.0s/件、无核心停机、表尾不消耗、输出满停、缺料待机。**

### 4.6 UI（`MaterialReformerUI`）

- 隐藏 `recipeGroup`、显示 `produceGroup`，`titleText` 为建筑名 + 「物质重组」后缀。
- `stateText` 按 `Status` 显示（含核心余量、映射对数、最近转化）：
  - 运行中「物质重组中：{输入} → {输出}（核心 {n}/{10}，映射共 {N} 对）」
  - `NoCore`「等待黎明核心：每 8 件转化消耗 1 个（核心 0/10）」
  - `NoSuccessor`「无可转化目标：该物品在物品表中已是最后一位」
  - `OutputFull`「输出缓冲已满」/ `NoPower`「未供电」/ `Idle`「待机：等待投入物品」
- `productButton0/1` 的 `tips` + `productIcon0/1.sprite` + `productCountText0/1.text` 显示输入缓冲（首个物品×总数）与输出缓冲。
- 文本沿用游戏本地化风格（中文硬编码 + `Translate()` 仅在原文使用处），与其它未翻译 MOD 文本一致。

### 4.7 存档私有段格式

```
magic   int32   0x4D52464E ("MRFN")
version int32   1
count   int32   -1 = 本工厂没有重组炉状态（空段，合法）；否则条目数
count × {
  entityId   int32
  core       int32
  progress   int32
  lastIn     int32
  lastOut    int32
  input:  count int32 + count × (itemId int32, amount int32)
  output: count int32 + count × (itemId int32, amount int32)
}
```

读侧保护：条目数/缓冲条目数上限校验、`entityId <= 0` 视为非法、`core/progress` clamp 到当前配置、任何异常都 `Position = start` 回退。**写段受开关控制，读段不受开关控制**（原因见 5.5）。

### 4.8 运行功耗线性缩放（v3.0 §2.6；2026-12-28 定稿：线性）

> 方案 §2.6：`2705 物质重组炉` 基础 20 MW，运行功耗随 `1982` 速度科技/增产提速同步缩放；线性或 √speed 未定。
> **本轮决策：线性**（`work ∝ 有效速度倍率`，不做平方根）。实现位置：
> `MaterialReformerConsts.ScaleWorkEnergyPerTick` / `MaterialReformerLogic.GetEffectiveSpeedMultiplier` /
> `MaterialReformerLogic.AlignPowerConsumer`（`TickOne` 每 tick 调用）。

**公式**

```
科技倍率         = 1 + 0.10 × min(1982 科技当前等级, 10000)          // GetTechSpeedMultiplier()，与生产循环同一函数
增产剂倍率       = 1 + Cargo.accTableMilli[当前原料平均增产剂等级]     // accTableMilli = {0,0.25,0.5,0.75,1.0,1.25,1.5,1.75,2.0,2.25,2.5}
有效速度倍率     = 科技倍率 × 增产剂倍率                              // GetEffectiveSpeedMultiplier(state)
workEnergyPerTick = max(333333, round(333333 × 有效速度倍率))        // ScaleWorkEnergyPerTick(multiplier)：+0.5 取整，下限基础值
运行功率(MW)     = workEnergyPerTick × 60 / 1e6                      // WorkPowerMw(multiplier)
```

**速度来源与口径**

- 1982 科技：`MaterialReformerLogic.GetSpeedTechLevel()` → `GameMain.history.TechState(1982).curLevel`（0–10000 级；0 级 = 1.00×）。
- 增产剂：`Cargo.accTableMilli[level]` 是**加成值**（不是含 1 的总倍率，引擎按 `1.0 + accTableMilli[level]` 使用；GameFull L25741；表值见 L26922-26926）。等级 1..10 → 1.25×…3.5×。
- “当前原料” = 与生产循环同一确定性顺序（`ReformerState.PeekNextConvertibleInputId`：可转化输入里物品 ID 最小者）；平均增产剂等级 = `ReformerState.GetSprayedLevel(itemId)`（与 `ConsumeSprayed` 的口径一致，向上取整）。
- 生产循环里科技倍率乘进 `Accumulator`、增产剂倍率除进单件耗时 `baseTicks / (1 + bonus)`，二者乘积即实际吞吐倍率 ⇒ 功耗用同一个乘积线性缩放（不引入第三套倍率）。
- 无可转化输入/未涂增产剂时增产剂倍率按 1 计；科技倍率始终生效（待机时 `workEnergyPerTick` 字段仍按倍率写，但待机 `requiredEnergy` 取 `idleEnergyPerTick`）。

**待机功耗**：`IdleEnergyPerTick = 33333`（≈2.0 MW）**不随速度缩放**。方案只要求运行功耗缩放，2705 待机值文档未规定，保持既有“1/10 基础”设计；**注意 240 kW 是 2713 的待机值，不套用到 2705**。

**生效链路（每 tick，`MaterialReformerLogic.TickOne`）**

1. `TickOne` 处理配方兜底、读档首帧/供电不足等分支；每个分支在确定 `Status` 后都调用 `AlignPowerConsumer(factory, entityId, data.powerConId, state)`。
2. 正常路径在转换循环结束、`replicating = (Status == Running)` 之后调用 `AlignPowerConsumer`：
   - `consumer.workEnergyPerTick = ScaleWorkEnergyPerTick(有效速度倍率)`
   - `consumer.idleEnergyPerTick = 33333`（常量，不缩放）
   - `consumer.SetRequiredEnergy(running, 1000)`（= `requiredEnergy = running ? work : idle`）
3. 引擎 `FactorySystem.GameTick`（单线程）与 `_assembler_parallel`（多线程）每 tick 仍会调用 `AssemblerComponent.SetPCState` → `SetRequiredEnergy(replicating, 1000 + extraPowerRatio)`；2705 的 `recipeId` 恒为 0、`extraPowerRatio` 恒为 0，它读的就是本方法写好的 `workEnergyPerTick` / `idleEnergyPerTick`，**不会把功耗重置回基础值**；`replicating` 与 `Status` 同步设置，开关机实时切换 work/idle。
4. 旧存档 / `PowerSystem.Import`（`gameData.patch < 1` 时会按 prefabDesc 重写 isAssembler 的 work/idle）等复位路径：下一 tick `AlignPowerConsumer` 立即按当前倍率写回，无需迁移存档。
5. `prefabDesc.workEnergyPerTick` 始终保持 333333（基础 20 MW），**不写动态值**（`MaterialReformerFeature.ApplyToDesc` / `IsDescWrong` 均按基础值校验）；新机器初始 consumer 为基础值，下一 tick 起按倍率更新。物品 tooltip/建筑铭牌读 prefabDesc 仍显示基础 20 MW；建筑窗口实时功率读 `consumer.requiredEnergy × 60 × 电网满足率`（GameFull L467886-467890），随倍率变化。

**日志/诊断关键字（实机验证）**

- 首次生效：`[MaterialReformer] 2705 功耗生效确认：entity=… 基础 20 MW；有效速度倍率=…（1982 科技 … 级 × 当前原料增产剂等级 …） → workEnergyPerTick=…（… MW）；待机=33333 J/tick（2 MW，不缩放）；状态=…`
- 倍率变化：`[MaterialReformer] 2705 运行功耗随有效速度缩放（线性）：entity=… 基础 333333 J/tick（20 MW） × … 倍（1982 科技 … 级 × 当前原料增产剂等级 …） = … J/tick（… MW）；待机保持 33333 J/tick（2 MW），不缩放。`
- 状态摘要（`Describe` / 工厂状态）：`有效速度倍率=…×（增产剂等级…） 运行功耗=… MW`。
- 配置摘要（`DumpConfiguration`）：`基础运行功率=20 MW（运行功耗=基础×有效速度倍率，线性缩放；待机=2 MW，不缩放）`。

**UI 显示建议（按要求未改 `MaterialReformerUI.cs`）**

- 建筑窗口的功率条/已供功率读 `consumer.requiredEnergy × 60 × 电网满足率`（原版 `UIAssemblerWindow._OnUpdate`），缩放后自动反映，无需改 UI。
- 仅 `MaterialReformerUI.BuildStateText` 的 `NoPower` 文案仍是静态 20 MW（现写法 `(WorkEnergyPerTick * 60.0 / 1000000.0).ToString("0.##")`）。为方便 UI/本地化代理接入，本侧已提供：
  - `MaterialReformerConsts.FormatPowerMWNumber(double multiplier)` → 只返回数字文本（如 `"20"` / `"26.2"`），可直接替换 UI 里 `powerMW` 的计算表达式，保留后面的 `+ " MW"`：
    `string powerMW = MaterialReformerConsts.FormatPowerMWNumber(MaterialReformerLogic.GetEffectiveSpeedMultiplier(state));`
  - `MaterialReformerConsts.FormatPowerMW(double multiplier)` → 含单位文本（如 `"20 MW"`），供日志/其它文案使用。
- 物品 tooltip / 建筑铭牌读 prefabDesc，按设计仍显示基础 20 MW（prefab 不写动态值）。

**验证方法（实机，Lead）**

1. 2705 接入稳定电网并投料运行；打开装配器窗口看功率 = `20 MW × 有效速度倍率`（1982 科技 0 级、未涂增产剂 = 20 MW）。
2. 研究 1982 一级（+10%）→ 功率应为 22 MW（`round(333333×1.1)=366666` → 21.99996 MW ≈ 22.00 MW），并出现倍率变化日志；再升一级 → 24 MW（倍率 1.2）。
3. 喂涂过增产剂的原料（如等级 10：`accTableMilli[10]=2.5`，倍率 ×3.5）：科技 0 级时运行功率 70 MW（333333×3.5=1,166,665 → 69.9999 MW ≈ 70.0 MW）；同一台再换未涂原料，功率回到 20 MW。
4. 停机（无输入 / 缺核心 / 输出满 / 未供电）：窗口功率显示待机 `33333×60 ≈ 2.0 MW`，不随科技/增产剂变化；恢复运行后回到缩放值。
5. 存档/读档（旧档含 2705）：读档后首 tick 起日志/窗口恢复缩放值（旧 consumer 字段若为装配器旧值会被 `AlignPowerConsumer` 校准）。
6. 旧档里若 `PowerSystem.Import` 把 work 写回 333333：下一 tick 仍能恢复（可反复读档验证）。
7. 本轮未启动游戏，以上实机项待 Lead 执行；本轮仅静态核对常量、公式、字段类型、路径与每 tick 热路径（无新增堆分配，仅值类型字典枚举 + 数值比较）。

---

## 五、与文档规格的差异（及理由）

| 项 | 规格 | 实现 | 理由 |
| --- | --- | --- | --- |
| 装配器类型 | 需自定义值 | `(ERecipeType)21` | 20 已被 ElementFurnace 占用；21 只用于获得装配器组件/缓冲/UI，从未注册配方 |
| 功率 | 20 MW | 基础 `workEnergyPerTick = 333333`；运行时每实体按有效速度倍率**线性**缩放（见 4.8） | v3.0 §2.6 决策线性；建筑窗口实时功率读 `requiredEnergy × 60`；prefab/铭牌保持基础 20 MW |
| 待机功率 | 未规定 | `idleEnergyPerTick = 33333`（≈2 MW，不缩放） | 避免待机白嫖电网；方案只要求运行功耗随速度缩放；240 kW 是 2713 的待机值，不套用 |
| 物品 ID | 文档写 `45090`/`45095` | 代码用 `6189`/`6194..6197` | 45090 是 **DocId**，游戏内实际 Id 是 6189（`GeneratedItems` 映射） |
| 节拍 | 1.0s/件 | 60 tick/件，且按 `networkServes` 比例线性减速 | 缺电时不至于完全停摆也不至于照常满速，风险更低 |
| 物品 inc（增产剂等级） | 未提及 | 投料时**丢弃 itemInc**，只按件数计 | 装配器缓冲模型是 `served/incServed` 双数组，我们的侧表只存件数；文档未要求保留增产剂等级。若以后要支持，需在缓冲字典里加 `(itemId, inc)` 维度 |
| 缺料停机 | 「无可转化目标」只在表尾 | 输入为空显示「待机」，表尾才显示「无可转化目标」 | 更符合玩家直觉 |
| 蓝图 | 不复制缓冲 | 未做处理（私有段不写入蓝图） | 蓝图走独立链路，不经过 `FactorySystem.Export` |
| 多人 | 不承诺 | 不承诺 | 与 §5.6 一致 |

---

## 六、建议 diff（由 Lead 合并；本特性当前已能自洽运行，这些是「更干净」的收尾）

### 6.1 `Core/Injector.cs`：让 2705 不再被每帧写回 Assemble(4)

现状：`ApplyBuildingRecipeTypes` 会反复把 2705 的 `assemblerRecipeType` 写成 4（`RecipeTypeForBuilding` L417 `case 2705: return 4;`），而 `TryApplyPostEdits` 每帧重试期间会覆盖本特性写的 21。本特性已用「每秒自愈」兜住（`MaterialReformerFeature.SelfHealPrefab`，日志 `检测到 2705 的 PrefabDesc 被外部改回`），但更干净的做法是让 Injector 跳过 2705：

```diff
--- a/DSP-MechDawn/Core/Injector.cs
+++ b/DSP-MechDawn/Core/Injector.cs
@@ -374,7 +374,7 @@
-        /// 破碎机=Assemble(4)、焦炉=Smelt(1)、电解槽=Chemical(2)、单晶炉=Smelt(1)、物质重组炉=Assemble(4)。
+        /// 破碎机=Assemble(4)、焦炉=Smelt(1)、电解槽=Chemical(2)、单晶炉=Smelt(1)。
+        /// 物质重组炉(2705) 由 MaterialReformer 特性自己写自定义类型 21，这里返回 0 跳过。
@@ -414,7 +414,7 @@
                 case 2704: return 1; // 单晶炉 Smelt（区熔/单晶专用配方，靠分类过滤）
-                case 2705: return 4; // 物质重组炉 Assemble（后继转化在特性里做）
+                case 2705: return 0; // 物质重组炉：交给 MaterialReformer 特性写 21
                 default: return 0;
```

合并后本特性仍然自愈，只是正常情况下不再触发（日志里应看不到那条 Warning）。

### 6.2 `Core/DevConsole.cs`：两条只读命令，便于实机验收（可选）

```diff
                 case "assembler":
                     DumpEntityAssembler(parts, output);
                     break;
+                case "reformer":
+                    DumpReformer(parts, output);   // 打印 2705 的输入/输出/核心/状态/最近转化
+                    break;
+                case "pickfrom":
+                    PickFromEntity(parts, output); // 调用 factory.PickFrom(eid,0,itemId,new int[6],out stack,out inc)
+                    break;
```

`DumpReformer` 可直接调 `DSPMechDawn.Features.MaterialReformer.MaterialReformerLogic.Describe(factory.factorySystem, entityId)`（已 `internal`，同程序集可直接调）。
未合并也不影响验收：verbose 模式下每 5 秒会往 BepInEx 日志打一次 `[MaterialReformer] 工厂状态：[{entityId}:状态=... 输入=.../... 输出=.../... 核心=...]`。

---

## 七、实机验证步骤（Lead 执行；严禁我启动游戏）

前置：`BepInEx/config/DSP-MechDawn.cfg` 里
`Features/EnableMaterialReformer = true`、`Features/MaterialReformerVerboseLog = true`（默认 true，排查完可关）。
进游戏后看日志应出现：`[MaterialReformer] PrefabDesc 已配置：2705 assemblerRecipeType=21 ...` 与 `映射表已生成：共 N 对，覆盖 M 个物品`。

### 7.1 建造与「无配方面板」

1. `devcmd.txt` 写 `build 2705` ⇒ `devout.txt` 应给出 entityId（记为 EID）。
2. `assembler EID` ⇒ 应显示 `assembler.id > 0`（说明有 AssemblerComponent；若 `assemblerId=0` 说明机器是特性生效前建的，**拆除重建**）。
3. 手动点开 2705 面板 ⇒ **不应出现配方选择列表**；状态区显示「待机：等待投入物品」，右下显示输入/输出缓冲。
4. `insert EID 2001 8` ⇒ devout 显示 `插入=8`；面板输入缓冲显示 2001×8。
5. `insert EID 6189 1` ⇒ `插入=1`；面板核心显示 1/10。

### 7.2 生产节拍与核心消耗（对照 §5.8）

6. 给 2705 接电（或 `power` 命令看电网），等待约 8 秒 ⇒ 日志 `工厂状态` 中该机器应为 `状态=Running 输入=0/100 输出=8/100 核心=0/10 批次进度=0/8 最近转化=2001->2002`。
7. 用注入器/`pickfrom` 取产物 ⇒ 应是 **2002 × 8**（1:1，无额外消耗）。
8. 再 `insert EID 2001 8`，但不放核心 ⇒ 面板应显示「等待黎明核心：每 8 件转化消耗 1 个」，**输入缓冲保持 8 件不减少**（不吞物品）。
9. 放 1 个核心 6189 ⇒ 继续转化 8 件。

### 7.3 停机三类

10. **表尾**：`insert EID <映射表最后一个物品ID> 8`（用 verbose 日志确认，或 `dump` 看最大物品 ID）⇒ 显示「无可转化目标」，输入不被消耗、核心不被扣。
11. **输出满**：连续转化直到输出 100 件不取走 ⇒ 显示「输出缓冲已满」，输入保持。
12. **未供电**：断开电网 ⇒ 显示「未供电」，不推进。

### 7.4 液体

13. `insert EID 1000 8`（水，IsFluid）⇒ `插入=0`（若 DevConsole 用 int 重载，走我们的前缀，返回 0；实际传送带也送不进来）。

### 7.5 存档往返

14. 在输入 30 件 + 核心 2 + 输出 5 件的中间状态 F5 存档，退出重进 ⇒ 面板恢复相同数字，`最近转化` 保留。
15. 建第二台 2705，给两台不同输入，存档往返 ⇒ 两台互不串状态（侧表按 `entityId` 分键）。
16. 关闭特性开关后读上述存档 ⇒ **不应崩溃、后续存档应能正常读**（读段不受开关控制 + magic 回退兜底；这是刻意设计，见 5.5）。

### 7.6 蓝图

17. 复制 2705 的蓝图并粘贴 ⇒ 不崩（缓冲不复制，新机器从空开始）。

### 7.7 日志关键字（排查用；以下为源码中的真实字符串）

```
[MaterialReformer] 特性已挂载：2705 不设配方，按物品 ID 后继映射表 1:1 转化；…      ← Install 成功
[MaterialReformer] PrefabDesc 已配置（OnLoadingFinished）：2705 assemblerRecipeType=21 …  ← prefab 配置成功
[MaterialReformer] 后继映射表已生成（第 N 代）：非液体物品 M 个，映射 M-1 对（物品 ID 升序逐个后继）
[MaterialReformer] 映射表抽样（共 N 对，按 ID 升序前 K 对）：…
[MaterialReformer] 映射抽样（规格样例核对）：…            ← 2001→2002 等样例核对结果
[MaterialReformer] 工厂状态：[{entityId}:状态=… 输入=…/100 输出=…/100 核心=…/10 …]  ← verbose 每 5 秒
[MaterialReformer] 注入器 N → 2705（实体 M）：已放行 needs 过滤（careNeeds=false）。
[MaterialReformer] 检测到 2705 的 PrefabDesc 被外部改回（assemblerRecipeType=4），第 N 次自愈为 21。  ← 合并 6.1 后应消失
[MaterialReformer] 检测到 2705 被设置了配方，已清空（物质重组炉不使用配方面板）。entity=M        ← 出现说明有其它 MOD/UI 试图设配方
[MaterialReformer] 存档私有段已恢复：OK，恢复 N 台
[MaterialReformer] 存档私有段未读取（…），按空状态启动。
[MaterialReformer] 读档后修正 N 个注入器的 careNeeds（目标为 2705）。
```

---

## 八、未决问题与风险

1. **注入器投料方向待实机确认**：`careNeeds=false` 只解决「needs 为空就拒绝」；注入器把物品送进 2705 时还会走 `InsertInto(uint typedId,...)`，本特性的 Prefix 已接管。若实机发现注入器仍有其它前置判定（例如目标组件不存在就跳过），需再加补丁 —— 备选：给 2705 一个「虚拟配方」不可行（§21.4 P1 已否）。
2. **取货侧的 `needs` 过滤**：`TryPick` 会按下游 `needs` 过滤输出物品。若实测出现「产物取不走」，优先怀疑这里（可临时改为忽略 `needs`，只按 `filter`）。
3. **旧机器无 AssemblerComponent**：本特性只对「有装配器组件」的 2705 生效（`Tick` 遍历 `assemblerPool`）。**特性生效前建好的 2705 必须拆掉重建**（与 ElementFurnace 结论一致）。
4. **`recipeId` 兜底清零**：若其它 MOD 给 2705 设了配方，本特性每秒检测并 `SetRecipe(0)` 清掉（E 类：可能与该 MOD 冲突）。
5. **存档一致性**：写段受开关控制、读段不受控制；如果玩家在「启用→存档→关闭特性」后读档，读段仍会把字节读走（状态被丢弃），不会损坏后续 `enemySystem` 等段。若「启用→存档→**卸载整个 MOD**→读档」，则无解（所有自定义段都有此问题，非本特性独有）。
6. **性能**：`Tick` 每个工厂每 tick 遍历一次 `assemblerCursor`（与原版 `GameTick` 同量级），每台 2705 一次字典查找。`TryTakeConvertible` 每次转化会 `new List<int>` + `Sort`（60 次/分/台）。**若 Lead 实测大工厂掉帧**，改为「缓存有序 key 列表、仅在输入字典结构变化时失效」。
7. **多人未承诺**（§5.6）。
8. **`ERecipeType` 21 与其它 MOD 冲突**：ElementFurnace 用 20，若第三方 MOD 也用 21，可能互相串 UI 过滤（只会影响面板过滤，不影响本特性生产逻辑）。

---

## 九、为什么不用 P1/P3（记录，避免重复讨论）

- **P1 生成隐藏配方**：不可行 —— 原版注入器按 `recipeExecuteData.needs` 投料，玩家没有「已选配方」时 `recipeExecuteData == null`，注入器直接 `return 0`；而且隐藏配方无法表达「任意物品 → 下一个物品」这种通配输入（§21.4 已判定）。
- **P3 自定义 FactoryComponent**：可行但成本高（要接管建/拆/存档/UI/耗电/动画全套），且 `PlanetFactory` 的组件池是固定数组，新增池风险大。P2 已用 9 个补丁达成同等效果，故选 P2。
