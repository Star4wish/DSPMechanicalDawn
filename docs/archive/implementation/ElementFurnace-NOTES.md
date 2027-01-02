# 2713 元素熔炉（ElementFurnace）实现说明 / 引擎事实 / 验证清单

> 归属：`DSP-MechDawn/Features/ElementFurnace/`（本目录只依赖 Core/Data 已有接口，未修改任何他人文件）
> 状态：MVP 已实现并通过编译（详见 §11 编译证据）；实机验证未做（Lead 独占游戏进程）。

> ### ⚠️ v1.11-2713（2026-11-10）更新，本文 §1/§6/§10 的部分结论已被取代
> 本轮按审计报告 P0-3 落地了四项硬契约，**请以 `IMPLEMENTATION-20261110.md` 为当前口径**，本文保留为历史取证记录：
> - **A** 新增 `slotPoses = 2`（`ElementFurnaceFeature.ApplySlotPoses`，§10.5「1 进 1 出」）——本文 §6 未提，属新增。
> - **B 两页 UI 改为「页①原生 / 页②补位」**：2713 的 `UIRecipePicker.Popup` filter 由 20 **改写为 Smelt** 打开 ⇒ 第 1 页（Smelt 层）由原版原生填充；第 2 页由 `RefreshIcons` 后置补 14 条 Type=20 专属（数据层 GridIndex 2101–2114 已就位）。本文 §6.1「Smelt 补进当前页」与 §2.4「filter=20 只显示 Type=20」已过时。
> - **C** Smelt 层不再依赖 `UIRecipePicker` 四个私有字段名：`indexArray/protoArray` 按字段类型查找、页号由 `OnTypeButtonClick(int)` 实参捕获；且页①完全走原版等值过滤。本文 §5 第 4 条、§6.1 的反射说明已过时。
> - **D** 新增输入缓冲每类 100（`UpdateNeeds` 后置）与输出 ≈200（Type=20 的 `recipeType` 改写为 Smelt 走上限分支）；本文 §6.3「缓冲深度 2 份 / 19×」已过时（关闭配置后才会回到该状态）。
> - 本文 §11 的编译证据是 2026-11-08 的旧构建，本轮改动**尚未编译**（Lead 统一构建）。

---

## 1. 一句话结论

**2713 不需要任何「让机器认识 Type=20」的补丁。** 只要把 2713 的 `PrefabDesc.assemblerRecipeType`
设成 `(ERecipeType)20`，全部行为都由原版引擎自动完成：

- `PlanetFactory` 看到 `isAssembler == true` 就创建 `AssemblerComponent`（机器成为「装配器类」机器）；
- 原版 `UIAssemblerWindow.OnSelectRecipeClick` 把 `prefabDesc.assemblerRecipeType` 当过滤器传给
  `UIRecipePicker.Popup(...)`，而 picker 的过滤是 `filter != None && filter != proto.Type ⇒ 跳过`
  ⇒ **filters=20 时只显示 Type=20 的配方**（普通电弧熔炉 filter=Smelt=1，看不到它们）；
- `AssemblerComponent.SetRecipe` 不校验类型，生产循环只按类型决定「产物堆积上限」；
- 存档 `Export/Import` 用 `(byte)recipeType`，20 可正常存取。

因此本特性 = 「改 3 个 prefabDesc 字段 + 幂等兜底 + 诊断日志」，零 Harmony 逻辑改造。

---

## 2. 引擎事实（类名 + 方法 + 行号，来自 tools/game_src 与 tools/decomp）

### 2.1 ERecipeType 与「Type=20」的性质

- `tools/game_src/ERecipeType.cs`（全文 13 行）：
  `public enum ERecipeType : byte { None=0, Smelt=1, Chemical=2, Refine=3, Assemble=4, Particle=5, Exchange=6, PhotonStore=7, Fractionate=8, Research=15 }`
  ⇒ **枚举里没有 20**。20 是「自定义配方类型」的约定值（CommonAPI 的 `ExtendedAssemberDesc.ApplyProperties`
  也硬编码写 `(ERecipeType)20`，见 `tools/commonapi_src/CommonAPI_Systems_ExtendedAssemberDesc.cs`）。
- `PrefabDesc.cs` L1386-1391：`assemblerSpeed = RoundToInt(componentInChildren14.speedf * 10000f);
  assemblerRecipeType = componentInChildren14.recipeType; isAssembler = assemblerRecipeType != ERecipeType.None;`
  ⇒ **isAssembler 的唯一判据就是 assemblerRecipeType != None**，设 20 必然变成装配器类机器。
- `ItemProto.cs` L402-420：`prefabDesc.assemblerRecipeType switch { Smelt=>"冶炼设备", … , _ => prefabDesc.minerType switch {…, _ => "生产设备" } }`
  ⇒ Type=20 落到 `_` 分支，物品分类显示「生产设备」，不抛异常。

### 2.2 机器创建与生产

- `PlanetFactory.cs` L1223-1227：`if (desc.isAssembler) { int num30 = factorySystem.NewAssemblerComponent(entityId, desc.assemblerSpeed); … }`
  ⇒ **加特性之前已经建好的 2713 没有 AssemblerComponent，必须拆掉重建**（见 §9 风险 3）。
- `AssemblerComponent.SetRecipe(int recpId, SignData[] signPool)` L426-467：无任何类型校验，
  `recipeType = recipeProto.Type; recipeExecuteData = RecipeProto.recipeExecuteData[recipeProto.ID]; served/incServed/produced = new int[...]`。
- `AssemblerComponent.UpdateNeeds()` L475-491：`num2 = speedOverride * 180 / recipeExecuteData.timeSpend + 1`（最小 2），
  `needs[i] = served[i] < requireCounts[i] * num2 ? requires[i] : 0` ⇒ 输入缓冲深度与 Type 无关（2.0s 配方 = 2 份）。
- `AssemblerComponent.InternalUpdate(...)` L493 起：产物堆积上限按 `recipeType` 分支
  —— `Smelt` 单产物为 `produced[0] + productCounts[0] > 100`；`Assemble` 为 `> productCounts[0]*9`；
  `default`（**Type=20 走这里**）为 `> productCounts[0]*19`；多产物时 `else` 同样是 19×。
- `AssemblerComponent.Export/Import` L49/L105：`w.Write((byte)recipeType)` / `recipeType = (ERecipeType)r.ReadByte()` ⇒ 20 存档兼容。
- `FactorySystem.GameTick` L845-1022（装配器段 L964-1022）：`float num = 1f/60f;`
  `float power = networkServes[consumerPool[reference.pcId].networkId];`（供电率 0~1），
  `reference.UpdateNeeds(); reference.InternalUpdate(power, productRegister, consumeRegister);`。
- `PowerSystem` L1967-1969：`networkServes[i] = (有电 ? 供电率 : 0)`。

### 2.3 时间与速度单位（**重要，决定了「2.0s」是否成立**）

- `RecipeProto.InitRecipeItems()` L150-159：`new RecipeExecuteData(..., TimeSpend*10000, TimeSpend*100000, productive)`
  ⇒ `timeSpend = TimeSpend * 10000`。
- `RecipeProto.TimeSpend` 的单位是 **1/60 秒（tick）**：原版 ID57 玻璃 `TimeSpend=120`（2.0s）、ID34 硅石 `600`（10s）、ID50 电路板 `60`（1s）。
- `AssemblerComponent` 1× 时每 tick `time += power * speedOverride`（speedOverride=assemblerSpeed），
  4× 即每 tick +40000，`timeSpend=1200000` ⇒ **120 tick = 2.0s**。
- `assemblerSpeed` 的单位：`ItemProto.cs` L1766 用 `assemblerSpeed / 10000` 显示倍率 ⇒ **10000 = 1×，40000 = 4×**。
  本特性按 `10000 × 配置倍率（默认 4）` 写，即 4×；与规格 §1.5「4×」一致（文档写「assemblerSpeed = 4」应理解为倍率 4，不是裸值 4）。

### 2.4 配方选择器

- `UIAssemblerWindow.cs` L782-806 `OnSelectRecipeClick()`：
  `ERecipeType assemblerRecipeType = itemProto.prefabDesc.assemblerRecipeType; … UIRecipePicker.Popup(pos, OnRecipePickerReturn, assemblerRecipeType);`
- `UIRecipePicker.cs` L304-330 `RefreshIcons()`：
  `if (dataArray[i].GridIndex < 1101 || !history.RecipeUnlocked(ID) || (filter != ERecipeType.None && filter != dataArray[i].Type)) continue;`
  再按 `GridIndex/1000 == currentType`（页签 1/2，只有两个）与 `(GridIndex%1000)/100-1`、`GridIndex%100-1` 放格子。
  ⇒ **等值过滤天然可用**；专属配方要显示，条件为：`Type==20` + `GridIndex ≥ 1101` + 该配方已解锁（科技 1976）。
- `UIRecipePicker.Popup(Vector2, Action<RecipeProto>)` L78 / `Popup(Vector2, Action<RecipeProto>, ERecipeType)` L97：后者直接 `filter = _filter`。

### 2.5 CommonAPI 现状（为什么**不要**走 E1）

- `Plugin.cs` 的 `[CommonAPISubmoduleDependency(new string[] { "ProtoRegistry", "LocalizationModule" })]`
  ⇒ `AssemblerRecipeSystem` 子模块**不会被请求加载**；BepInEx 实测日志（LogOutput.log L32-36）只加载了
  `LocalizationModule / PickerExtensionsSystem / ProtoRegistry / CustomKeyBindSystem / TabSystem`。
- 因此 CommonAPI 的 `AssemblerComponentPatch`（对 Type=20 校验 `BelongsToType`）与
  `UIAssemblerWindowPatch`（选择器 transpiler）**都不存在**，不会拒绝我们的配方。
- 若将来有人启用 `AssemblerRecipeSystem`，其 SetRecipe 前缀会要求
  `prefabDesc.GetProperty<int>("CommonAPI:recipeType")` 与配方绑定；届时需要：
  ① 反射调用 internal 的 `AssemblerRecipeSystem.BindRecipeToType(recipe, typeId)`（10 条 Type20 配方都在 Injector 里用
  `ERecipeType` 重载注册，**没有**进 CommonAPI 的 `recipeTypeLists`）；② 写 `PrefabDesc.customData["CommonAPI:recipeType"]`。
  **本特性按「不依赖 CommonAPI」实现，即使启用该子模块也只是需要补上面两步，不会冲突。**

---

## 3. 方案对比与裁决

| 路线 | 做法 | 结论 |
|---|---|---|
| E1（spec §1.6 首选） | CommonAPI `AssemblerRecipeSystem` 注册自定义类型 + `BindRecipeToType` + `ExtendedAssemberDesc` | **不采用**：子模块未加载；`BindRecipeToType` 是 internal；还要为 10 条配方补绑定；且运行期 CommonAPI 版本 1.6.7.1 与编译引用 1.6.5.1 不一致 |
| E2 | 自研 `ContainsRecipeType` + `UIRecipePicker.RefreshIcons` transpiler | **不需要**：原版等值过滤已经满足「只让 2713 看到 Type=20」 |
| E3 | 标记 + 黑名单 | 不需要 |
| **采用** | 只改 `PrefabDesc`（assemblerRecipeType=20、isAssembler=true、assemblerSpeed=4×） | 零 Harmony 逻辑改造；最小侵入；不改选择器、不改生产循环、不改存档 |

**遗留口径冲突（spec §10.7 / §20.4）**：文档一处要求 `Type=20`，一处要求 `ERecipeType.Custom(21)+customRecipeType`。
本项目数据层（`Data/GeneratedRecipes.cs`，`CustomType=true`）已经确定用 **Type=20**，本实现按数据层事实执行，
`ElementFurnaceConsts.CustomRecipeType = 20` 单点可改；若将来改成 21，只需改该常量（`PrefabDesc` 与过滤都由此派生）。

---

## 4. 本目录文件

| 文件 | 作用 |
|---|---|
| `ElementFurnaceConsts.cs` | 2713/708/46185/1976、CustomRecipeType=20、SpeedUnit=10000、TicksPerSecond=60、专属配方清单 |
| `ElementFurnaceConfig.cs` | BepInEx 配置：`Features/EnableElementFurnace`(默认 true)、`Features/ElementFurnaceSpeedMultiplier`(默认 4)、`Features/ElementFurnaceVerboseLog`(默认 true)、`Features/ElementFurnaceShowSmeltRecipes`(默认 true)、`Features/ElementFurnacePlanetWideDiagnostics`(默认 true) |
| `ElementFurnaceFeature.cs` | `Install(Harmony)` / `OnLoadingFinished()`；`EnsurePrefabConfigured`（幂等，可被 UI 补丁 lazy 重调）、`DumpConfiguration`、`VerifyRecipeInventoryOnce`、`LogRecipeSelected` |
| `ElementFurnacePatches.cs` | 4 个诊断/兜底补丁（下方 §5），全部 try/catch + 开关 gate |
| `ElementFurnacePickerLayer.cs` | 规格 §1.4 第二层白名单：`UIRecipePicker.RefreshIcons` postfix 给 2713 的 picker 补入已解锁 Smelt 配方（filter==20 时才生效）；顺带触发一次星球级只读观测 |
| `ElementFurnacePlanetWide.cs` | 星球级层：**只读观测 + 接口预留**（统计本星球 2713 数量、产能修正恒 1×，不参与生产，见 §7） |
| `_ref/out_ldbtool.cs` | LDBTool 3.0.3 反编译参考（csproj 的 `Compile Remove Features\**\_ref\**` 已排除，不参与编译） |

---

## 5. 补丁点（都是「兜底 + 日志」，不改游戏判定）

1. `[HarmonyPostfix] UIAssemblerWindow.OnAssemblerIdChange()` → `EnsurePrefabConfigured` + 配方清单核查。
   防 OnLoadingFinished 时 prefab 尚未就绪 / 读旧存档时补配置。
2. `[HarmonyPrefix] UIAssemblerWindow.OnSelectRecipeClick()` → 同上（点「选择配方」前再兜底一次）。
3. `[HarmonyPrefix] UIRecipePicker.Popup(Vector2, Action<RecipeProto>, ERecipeType)` → 当 `_filter == 20` 时打印
   **「2713 配方选择器以 filter=20 打开」**（一次），这是「选择器确实按 20 过滤」的可 grep 证据。
4. `[HarmonyPostfix] AssemblerComponent.SetRecipe(int, SignData[])` → 专属配方装上机器时打印
   `机台 entity=… 装上了专属配方 … Type=20 TimeSpend=…`，并做延迟的配方清单核查。

所有补丁体 `try/catch` 包裹；`Features/EnableElementFurnace=false` 时全部直接 return（补丁仍在，但不执行任何逻辑）。

---

## 6. 与设计文档 §10.3 的差距（明确交付边界）

1. **「Smelt + 14 条专属」双层白名单**：Type=20 专属层由原版等值过滤天然实现；
   Smelt 层已在 `ElementFurnacePickerLayer.cs` 实现——`[HarmonyPostfix] UIRecipePicker.RefreshIcons()`
   在 `filter == 20`（只有 2713 命中）时，把 `Type==Smelt && GridIndex>=1101 && history.RecipeUnlocked`
   的配方补进**当前页的空槽**（不覆盖专属配方格子）。postfix 在 `_OnOpen` 的 `SetBufferData()` 之前执行，
   所以图标会正常上传 GPU 缓冲；点击/悬浮走原版逻辑。开关：`Features/ElementFurnaceShowSmeltRecipes`（默认 true）。
   注：专属配方数据层的 GridIndex 是 1101/1102（第 1 页），所以当前「专属 + Smelt」都在第 1 页；
   规格 §1.7 想要「第 2 页放专属」，需要数据层把专属配方 GridIndex 改成 2xxx（Lead 决定）。
2. **星球级效果**：见 §7 的原文核对结论 —— 设计文档 §10.3 的 8 条契约里**没有任何星球级倍率/加成数值**，
   「星球级」只是 §10.1 的定位用词。因此按 Lead 要求**不编数值**：`ElementFurnacePlanetWide` 只做只读观测
   （统计星球上 2713 数量）与接口预留，`GetThroughputMultiplier` 恒 1.0，不参与生产。
3. **输入/输出缓冲深度不是规格的 100/200**：由原版 `UpdateNeeds`（2 份配方输入）与
   `InternalUpdate`（Type=20 走 default = 19×产物量，例：2 产物 → 上限 38 件）决定。
   规格要 200 总输出缓冲需要改 `AssemblerComponent`（Harmony 换 `InternalUpdate` 或自定义组件），MVP 不做。
4. **「切换配方清空缓冲」未做**：原版 `SetRecipe` 会 `served/produced = new int[...]`（清零），实际语义基本一致；
   但「多余输入不丢」这点原版是把 `served` 清掉（多余料会丢）——规格要求不丢，MVP 未处理。
5. **每星球数量无限**、隐藏科技/揭示等是数据层（Data/）职责，已由 Lead 的 41 科技数据完成，不在本特性内。

---

## 7. 星球级效果（原文核对 → 只读观测 + 接口预留，**不编数值**）

### 7.1 原文核对（决定「能不能实现」）

| 出处 | 原文 | 是否含星球级数值 |
|---|---|---|
| 设计文档 §10.1（`_archive\机械黎明-历史归档-总设计-v1.11.md` L1314–1316） | 「星球级完美熔炼工厂：任意矿物 100% 分解成对应单质，完美分离。」「无炉渣、无副产物、不卡料、后台静默。」「数量无限制。」 | **否**，是定位/玩法描述 |
| 设计文档 §10.3（同文件 L1346–1357） | 8 条契约：任意矿物（可混合投料）/100% 分解/按配方输出/无炉渣/输出满停配方不丢料/后台静默/无视副产物/14 条配方可选 | **否**：无倍率、无数值上限、无「按已建数量加成」 |
| `_analysis/spec-machines.md` §1.2（= §10.3 逐条）与 §1.9 验收 | 同上逐条 + 3 条验收（2 接口 / 白名单=全部 Smelt + 14 条 Type20 / 4× 速度 / 零渣 / 满仓停 / 数量无限） | **否** |
| 设计文档 §10.4–§10.5（L1359–1410） | 配方表、输入缓冲 100 / 输出缓冲 200、分拣器吞吐 | 有数值，但都是**单机**口径，与「星球级」无关 |

**结论**：设计文档里不存在「N 座 2713 → 全星球熔炼加成 X%」这类机制；「星球级」= 一台机器即可承担
全星球熔炼需求 + 建造数量无限制（§10.1「数量无限制」）。**按 Lead 指示不编数值**，因此本层不产生任何玩法效果，
只提供可观测性 + 将来接入点。`GetThroughputMultiplier` 恒为 `1f`（`DocumentedMultiplier`），代码里显式写死并在注释里
说明「严禁改成推测值」。

### 7.2 已实现（只读；开关 `Features/ElementFurnacePlanetWideDiagnostics`，默认 true）

| 成员 | 行为 |
|---|---|
| `CountFurnaces(int planetId)` | 只读统计：`GameMain.galaxy.PlanetById(planetId).factory.entityPool` 里 `entityPool[i].id == i && entityPool[i].protoId == 2713`（`entityCursor` 为上界；`PlanetData.factory` 不触发工厂创建）。异常/未加载返回 0 |
| `GetThroughputMultiplier(int planetId)` | 恒返回 `DocumentedMultiplier = 1f`，**不参与生产逻辑** |
| `NotifyFurnaceWindowOpened(int planetId)` | 2713 配方选择器打开时**每星球打印一次**：`[元素熔炉] 星球级观测：星球 X 已建 2713 共 N 座；星球级产能修正 = 1×（设计文档 §10.3 未定义该数值，保持 1×）。` |
| `OnFurnaceBuilt(int planetId)` | 预留 hook（当前无调用方）：清掉该星球的「已打印」标记 |
| `DescribeStatus()` | 一行状态（本地星球 id + 已建数量 + 修正 1×），由 `ElementFurnaceFeature.DumpConfiguration` 在加载完成时打印一次 |
| `DescribeAllPlanets()` / `LogStatus()` | 全星球统计字符串（`galaxy.stars[i].planets` 遍历；当前无调用方）/ 手动打印 |

调用点：`ElementFurnacePickerLayer.RefreshIcons` postfix 里，确认 `filter == 20`（**只有 2713 命中**）后调用
`NotifyFurnaceWindowOpened`；**不受** `ElementFurnaceShowSmeltRecipes` 开关影响，不改任何游戏状态。

> 引擎 API 事实（本节用到）：`GalaxyData.PlanetById(int planetId)`（`GameFull.cs` L192440）、
> `PlanetData.factory`（同上，`OnActivePlanetFactoryLoaded` L193100 用法）、
> `PlanetFactory.entityPool`（L207559）/`entityCursor = 1`（L207571）、
> `EntityData { int id; short protoId; … }`（紧邻 L207559 前的结构体定义）、
> `GalaxyData` **没有** `planets` 字段（`planets` 在 `StarData.planets`，L231191；有效上限 `StarData.planetCount` L231185）。
> ⚠️ 曾误写 `GameMain.galaxy.planets`，编译报 `CS1061 GalaxyData 未包含 planets`，已改。

### 7.3 若将来设计给出倍率，落地方式（预留说明，**未实现**）

1. 在 `GetThroughputMultiplier` 返回真实系数；
2. 让系数进入引擎唯一读速度的入口：`PlanetFactory.cs` L1223-1227
   `factorySystem.NewAssemblerComponent(entityId, desc.assemblerSpeed)` ⇒ 乘进 `prefabDesc.assemblerSpeed`
   （当前 = `10000 × ElementFurnaceSpeedMultiplier`）。注意这只对**此后新建**的实例生效；
   已建实例要改 `AssemblerComponent.speed`（`_PlanetFactory.cs` L1835-1836 的升级路径会写 `reference.speed = newProto.prefabDesc.assemblerSpeed`），属 L2 级改动；
3. 或者干脆只改配置 `ElementFurnaceSpeedMultiplier`（纯数据、按 §10.9 的 B1 退路），不动代码。

---

## 8. Lead 实机验证步骤

前置：把 `bin\furnace\DSP-MechDawn.dll`（或 Lead 自己构建的 DLL）放进
`<游戏>\BepInEx\plugins\DSP-MechDawn\`，启动游戏读存档 TEST。

1. **看日志（关键 4 行，按 `[元素熔炉]` grep）**
   - `[元素熔炉] 特性已挂载：2713 接受 Type=20 专属配方；工作速度 4×（assemblerSpeed=40000）。`
   - `[元素熔炉] 已配置 2713：assemblerRecipeType=20 … isAssembler=True … assemblerSpeed=40000（4×）。来源：OnLoadingFinished`
   - `[元素熔炉] 配置快照（OnLoadingFinished）：item=2713 model=708 buildIndex=819 assemblerRecipeType=20 isAssembler=True assemblerSpeed=40000`
   - `[元素熔炉] 专属配方核查通过：LDB 中 Type=20 配方共 10 条 […]`（若先出现「专属配方尚未全部就位」，
     属 LDBTool PostAdd 时序，按一次配方/打开一次机器窗口后会自动重查通过）
2. **建 2713**：科技 1976「元素熔炼」解锁后（`ItemPoints` 手搓），在建造栏放 2713；或 dev 控制台
   `build 2713`（走 DevConsole 的 build 命令）。
   ⚠️ **必须新放置**：本特性生效前已存在的 2713 没有 AssemblerComponent（拆掉重建）。
3. **确认配方隔离**
   - 点 2713 →「选择配方」：第 1 页应看到 **Type20 的 10 条**（铁块/磁铁/铜块/石材/高能石墨/硅石/高纯硅块/钛块 + 46163/46164）
     **加上已解锁的 Smelt 配方**（玻璃/钢材等，补在空槽里）。
     日志应出现：`[元素熔炉] 2713 配方选择器以 filter=20 打开 …` 与
     `[元素熔炉] 2713 配方选择器第 1 页补入 N 条 Smelt 配方（规格 §1.4 两层白名单的冶炼层）。`
   - 对着一台**普通电弧熔炉**点「选择配方」：**不应出现**上面 8 条原版配方（它们已被数据层改成 Type=20），
     也不应出现 46163/46164；普通熔炉只有普通 Smelt 配方。
   - 选中一条（如「铁块」）后日志应出现：`[元素熔炉] 机台 entity=… 装上了专属配方 1「铁块」：Type=20 TimeSpend=120（120 tick = 2s）…`
     （数据层已按 tick 修正；若仍见到 `TimeSpend=2`，说明装的还是旧 DLL/旧数据，见 §9 风险 1）
   - 打开 2713 选择器后应出现一次：`[元素熔炉] 星球级观测：星球 X 已建 2713 共 N 座；星球级产能修正 = 1×（…）`
     （只读观测，N 随 `build 2713` 增加；同一星球只打印一次）
4. **确认生产**：接电 + 投入磁铁矿，2713 应产出铁块（产物上限 Type20 走 default = 19× 产物量）。
5. **存档兼容**：存盘再读盘，2713 的配方与生产应保持（`(byte)recipeType` 可存 20）。
6. **DevConsole 命令通道核对数据层**（不需要点游戏窗口；每轮把一行命令写入
   `_analysis\devcmd.txt`，MOD 每秒轮询执行，结果读 `_analysis\devout.txt`）：

   | 写进 `devcmd.txt` | 期望 `devout.txt` |
   |---|---|
   | `recipe 1` | `type=Custom time=120 hand=False`（完美炼铁：原版 ID 接管、Type=20、2.0s） |
   | `recipe 46174` | `type=Custom time=240`（原矿直熔铁铜混合板：Type=20、4.0s） |
   | `recipe 46163` | `type=Custom time=120`（完美炼硅工业硅） |
   | `tech 1976` | 解锁 15 条配方（`46185` + 14 条专属） |
   | `item 2713` | 物品存在，`buildIndex=819`、`model=708` |
   | `build 2713` | 在玩家脚下创建 2713；随后日志出现 `星球级观测：… 共 N 座` |
   | `unlockall` | 便于在上述选择器里看到全部 Smelt 层配方 |

   > 说明：`recipe <id>` 的 `type=Custom` 是 DevConsole 对「非标准 ERecipeType」的显示；`time` 单位是 tick。
   > 本特性与 DevConsole 无耦合，以上只用于核对**数据层**（Data/），特性本身的行为看第 1/3 步日志。

---

## 9. 风险 / 回滚 / 数据层问题

**回滚**：`BepInEx\config\...\MechanicalDawn.cfg` 里 `[Features] EnableElementFurnace = false`
（或删掉 `Features/ElementFurnace/*.cs` 重新构建）。关闭后 2713 的 `assemblerRecipeType` 保持数据层默认（0/None），
2713 退化为「普通建筑」，Type=20 配方无机器可选（= 本特性生效前的状态），不破坏存档（配方 / 机器实体都还在）。

**风险**
1. ✅ **数据层时间单位 60× 偏差（已由 Lead 修复，m00514）**：原 `Data/GeneratedRecipes.cs` 的 `Time` 按「秒」填（2/4/6），
   但 `RecipeProto.TimeSpend` 单位是 tick（1/60 秒）⇒ 实际耗时只有标称 1/60。Lead 已在生成器 `_analysis/gen_csharp.py`
   加 `ticks(sec) = round(sec*60)`，135 条新配方 + 12 条原版编辑全部改为 tick（`46001` 1.0s→60、`46163` 2.0s→120、
   `46174` 4.0s→240、`46185` 20s→1200）。本特性代码不需要改（`Injector` 是 `TimeSpend = time` 原样写入）。
2. ✅ **GridIndex 冲突（已由 Lead 修复，m00514）**：原 `46163`(1101)/`46164`(1102) 与「原版接管配方 铁块(1101)/磁铁(1102)」
   同页同槽。生成器现在把「原版接管改类型」8 条占的格子计入已用集合，Type20 新配方重新分配到空槽
   （以 `_analysis` 生成报告为准），同类型内不再重叠。
3. ⚠️ **旧存档里已有的 2713 需要拆掉重建**（加特性前建的实体没有 AssemblerComponent）。
4. IconSet 风险：`IconSet.recipeIconIndex` 是 `uint[12000]` 却用配方 ID 直接下标，46xxx 理论上越界；
   实测日志里 `IconSet.Create` 本体未抛该异常（被其他 MOD 处理/旁路），但 CommonAPI 的**物品** IconDesc postfix
   在 PostPatch 里抛过异常（既有问题，非本特性引入）。若看到 `IndexOutOfRangeException` 且栈含 `IconSet.Create`，
   先查 `xiaoye97-LDBTool` / `starfi5h-ModFixerOne` 是否变更。

---

## 10. 未验证项（需要实机确认）

1. 2713 建成后是否真的获得 `AssemblerComponent`（`isAssembler` 是否在 prefab 生效时被引擎重新计算覆盖 —— 本实现同时显式写 `isAssembler=true` 规避）。
2. 原版 `UIAssemblerWindow` 对 2713 是否正常打开（`UIGame.cs` L2365-2376 走 `factorySystem.GetAssembler` 判定；
   若 2713 无 assembler 组件则不会打开装配器窗口）。
3. UI 上 10 条专属配方是否全部可见（Lead 已重排 GridIndex，需实机确认 14 条专属 = 8 条原版接管 + 46163/46164 + 46174~46177 都在 2713 里出现）。
4. **2.0s 实际时长**：数据层已改 tick（TimeSpend=120），需实测确认 4× 下 ≈0.5s/次。
5. 保存/读取后配方与在生产状态是否保留。
6. **星球级观测**：打开 2713 配方选择器后日志应出现一次
   `[元素熔炉] 星球级观测：星球 X 已建 2713 共 N 座；星球级产能修正 = 1×（…）`；
   `build 2713` 多建几座后 N 应递增（同一星球只打印一次，重开游戏/切星球会再打印）。
7. **Smelt 层**（`ElementFurnaceShowSmeltRecipes`）：2713 选择器第 1 页是否同时出现已解锁的普通冶炼配方（玻璃/钢材等）；
   普通电弧熔炉不应出现 14 条专属。

---

## 11. 编译证据

```
& 'C:\Program Files\dotnet\dotnet.exe' build 'C:\XCM\DSP MOD\DSP-MechDawn\DSP-MechDawn.csproj' -c Release -v m \
  -p:BaseIntermediateOutputPath=obj\furnace\ -p:OutputPath=bin\furnace\ -p:DefaultItemExcludes=obj/**
```

> ⚠️ 构建环境注意：并行开发时各成员的隔离 obj 目录（`obj\power`、`obj\worldgen`、`obj\Release` 等）会被默认的
> `**/*.cs` glob 收进来，导致 `CS0579 特性重复` / `CS0101 命名空间已包含定义`。本次通过命令行追加
> `-p:DefaultItemExcludes=obj/**` 规避；**Lead 已同时在 csproj 里加 `<Compile Remove="obj\**\*.cs" />` 与
> `<Compile Remove="bin\**\*.cs" />`，之后不必再带这个参数。**

结果：**0 个警告 / 0 个错误**，输出 `DSP-MechDawn\bin\furnace\DSP-MechDawn.dll`（当前 **206336 字节**，已确认包含
`ElementFurnaceFeature` / `ElementFurnacePatches` / `ElementFurnacePlanetWide` / `ElementFurnaceConsts` 类型）。
> 星球级层加入后重新构建通过（2026-11-08 00:42）；期间修过一处编译错误：`GalaxyData` 无 `planets` 字段（见 §7.2 末注）。

> 构建时 `Core/DevConsole.cs` 曾处于他人并行编辑的中间态（`BuildAtPlayer` 未定义）导致整体编译失败；
> Lead 修好后本特性重新编译通过。该错误与本特性无关。

### 11.1 补丁目标已在「实际安装的游戏 DLL」上反射校验（防 PatchAll 时找不到方法导致整个 MOD 崩）

对 `...\DSPGAME_Data\Managed\Assembly-CSharp.dll` 做 `Assembly.LoadFrom` + 反射，确认：

```
== UIRecipePicker
   Popup(Vector2 pos, Action`1 _onReturn) -> Void
   Popup(Vector2 pos, Action`1 _onReturn, ERecipeType _filter) -> Void      ← 本特性按 (Vector2, Action<RecipeProto>, ERecipeType) 精确绑定
   RefreshIcons() -> Void                                                   ← Smelt 层 postfix 目标
   私有字段：ERecipeType filter / Int32 currentType / UInt32[] indexArray / RecipeProto[] protoArray
== UIAssemblerWindow
   OnAssemblerIdChange() -> Void / OnSelectRecipeClick() -> Void
== AssemblerComponent
   SetRecipe(Int32 recpId, SignData[] signPool) -> Void
== GameMain
   静态属性 history（GameHistoryData，含 RecipeUnlocked(Int32)）/ 静态属性 iconSet（IconSet，含 uint[] recipeIconIndex）
```

---

## v3.0 功耗改造（2026-12-28，方案 §2.6）

- **最终数值**：工作 90000 J/tick = 90000×60/1e6 = **5.4 MW**；待机 4000 J/tick = 4000×60/1e3 = **240 kW**（ElementFurnaceConsts.WorkEnergyPerTick / IdleEnergyPerTick / WorkPowerMw / IdlePowerKw）。
- **prefab 路径**：ElementFurnaceFeature.EnsurePrefabConfigured → ApplyPowerToDesc 幂等写 2713（模型 708，由 DSPCore CloneBuilding 深克隆自模型 194 / 物品 2315 位面熔炉）的 prefabDesc.workEnergyPerTick / idleEnergyPerTick；IsSharedWithSourcePrefab 护栏确保不写源 2315/194。新机器由 PlanetFactory.BuildEntity 用 prefabDesc 建 consumer（GameFull L208469）。
- **每实体路径（旧存档/旧实体）**：
  - AssemblerComponent.SetPCState 前缀（ElementFurnacePatches.AssemblerSetPCStatePatch）→ ElementFurnacePower.AlignConsumer：按 speed==40000 识别 2713，写回 consumer work/idle，并按原版公式 SetRequiredEnergy(replicating, 1000 + extraPowerRatio) 重算 requiredEnergy。
  - **内联兜底**：SetPCState 带 [MethodImpl(AggressiveInlining)]，若被 Mono 内联绕过前缀，ElementFurnacePatches.LogicFramePowerHealPatch 在 GameLogic.LogicFrame 后缀每 64 tick 调 ElementFurnacePower.AlignAllFurnaces()，按实体 protoId==2713 精确识别并校准（约 1 秒内收敛，之后引擎每 tick SetPCState 用新 work/idle 重算）。两条路径幂等、稳态零分配。
- **UI/描述**：建筑窗口功率读 consumer.requiredEnergy × 60，随 work/idle 自动显示 5.4 MW / 240 kW；物品 tooltip 读 prefabDesc（同值）。日志换算 WorkPowerMw / IdlePowerKw 正确。
- **挂载**：两个补丁类都在 ElementFurnacePatches 内，由 Plugin.Awake 的 harmony.PatchAll(Assembly) 统一挂载，未重复安装；ElementFurnacePower 是纯静态辅助类（无 Install），不会被 FeatureRegistry 误当特性调用。
- **未实机验证**：按分工由 Lead 用 power 命令/建筑窗口复核。