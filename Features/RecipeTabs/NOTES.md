# 「熔炼」独立配方标签页 · 可行性研究 + 原型（task-8）

> 目标：把所有「矿物熔炼性质」的配方从原配方页移出，单开一个「熔炼」标签页（参考 ProjectOrbitalRing）。
> 本文所有 `GameFull.cs` 行号 = `DSPMechanicalDawn/Features/Worldgen/_scratch/GameFull.cs`；`POR-*` = `_tooling/dump/idscan/`。

## 1. 结论（先看这段）

**能做，且不需要任何新美术资源**：合成窗口的标签按钮是普通 `UIButton` prefab，运行时 **克隆现有按钮** 即可得到第 3 个页签（POR 同法），
页内容与「从原页移出」全部靠改写 `RefreshRecipeIcons` 填好的 8×14 数组实现。原型代码已在本目录、`dotnet build -c Release` 通过（0 警告 0 错误）。

**但必须先纠正一个前提**：引擎里**没有**「按分类动态加标签」的机制。配方页的分页规则是
`页号 = GridIndex / 1000`，且两个配方 UI 都只有 **2 个写死的标签按钮**；`RecipeProto.Type` 只影响「机器选择器能否看到该配方」，
**不影响合成页分类**。所以要「多一个页签」只能自己造 UI，造 UI 的最小代价就是克隆按钮（本原型）。

## 2. 「配方页面」是哪个 UI：三个候选与判定

| UI | 类/行号 | 分页/分类依据 | 标签按钮 |
|---|---|---|---|
| 合成（制造）窗口 | `UIReplicatorWindow` `GameFull.cs:521435` | `GridIndex/1000 == currentType`（`:522228`、`:522235`）；`GridIndex<1101` 直接跳过（`:522224`）；**不看 Type** | `typeButton1/2` 两个 SerializeField（`:521483-521487`），`_OnCreate` 写死 `data=1/2`（`:521677-521678`） |
| 机器配方选择器 | `UIRecipePicker` `GameFull.cs:434878` | 先按 `Type == filter` 精确过滤（`:435185`），再 `GridIndex/1000 == currentType`（`:435189-435195`） | 同样只有 `typeButton1/2`（`:434891-434895`），`data=1/2`（`:435007-435008`） |
| 建造菜单 | `UIBuildMenu` `GameFull.cs:383898` | `categoryButtons[]`/`categoryIcons[]`/`categoryTips[]`（`:383900-383904`），与配方无关 | 建筑分类，不在本需求范围 |

→ 用户说的「原配方页面」= **合成窗口 `UIReplicatorWindow`**（所有已解锁配方按 `GridIndex` 分两页展示，熔炼配方混在第 1 页）；
装配器选择器是「机器某配方类型」的子集（冶炼机器第 1 页本来就只有冶炼配方），不需要挪。
POR 的 `UIBuildMenuPatches.cs` 是**空类**（90 字节），也印证 POR 没有动建造菜单分类。

## 3. 证据：标签页是固定 2 个，不能动态添加

1. `UIReplicatorWindow` 只有 `typeButton1` / `typeButton2` 两个序列化字段（`:521483-521487`）；事件注册也只挂这两个（`:521785-521786`）。
2. `OnTypeButtonClick(int type)` 只处理 1/2 的高亮与可交互（`:522245-522254`）：
   `typeButton1.highlighted = type == 1; typeButton2.highlighted = type == 2;`
3. `RefreshRecipeIcons` 里页号来自 `GridIndex / 1000`（`:522228`），且只有 `num == currentType` 才落格（`:522235`）。
   → 即使把配方 `GridIndex` 改成 3xxx，**没有第 3 个按钮就永远进不去**。
4. 全部配方数组是 **8 行 × 14 列 = 112 格**（`rowCount=8`/`colCount=14`，`:521437-521441`），
   每帧 `_OnUpdate → SetBufferData()` 上传 GPU（`:521920`、`:522135-522141`），所以在刷新后改数组当帧/次帧即生效。
5. `UIRecipePicker` 同样只有 2 个按钮、同样 `GridIndex/1000` 分页（`:434891-435212`）。

## 4. 参照 POR：运行时克隆 UI，不需要新美术

`POR-UIAssemblerWindowPatch.cs:77-117` 的做法：
- `new GameObject` 挂 `Image`，把 `Power Generator Window` 里现成 `Image.sprite/color` 复制过来；
- `Object.Instantiate` 现成的 Text / icon / button prefab，`RemoveAllListeners()` 后挂自己的 `onClick`。
→ 结论：**「不加美术资源新增一页」可行**，代价是 UI 层级/布局要按父节点手动摆。

## 5. 实现方案（本原型）

新增目录 `Features/RecipeTabs/`（4 个 .cs + 本文），不修改任何既有文件；补丁走 `Plugin.cs` 的 `PatchAll(Assembly)` 自动挂载。

| 文件 | 职责 |
|---|---|
| `RecipeTabsFeature.cs` | 特性入口（`Install` 绑定配置、`OnLoadingFinished` 打印清单）；配置项 `Features/EnableRecipeTabs`（默认 true）、`RecipeTabs/TabLabel`（默认「熔炼」） |
| `SmeltRecipeClassifier.cs` | 「熔炼配方」判定：`Type==1 (Smelt)` 或 `Type==20`（本 MOD 元素熔炉专属），且 `GridIndex>=1101`；按 `(GridIndex, ID)` 稳定排序 |
| `SmeltTabUi.cs` | 克隆第 3 个标签按钮、页内容填充、把熔炼配方从原页清掉、按钮高亮修正 |
| `RecipeTabsPatches.cs` | 3 个 Harmony 后置补丁（见下表） |

| 补丁目标 | 时机 | 作用 |
|---|---|---|
| `UIReplicatorWindow._OnCreate` | 后置 | 克隆 `typeButton2` → 改名「熔炼」、`data=3`、`onClick += 切页`；摘掉 Text 上的 `Localizer`（避免文案被本地化覆盖）；位置 = `typeButton2 + (typeButton2 - typeButton1)` |
| `UIReplicatorWindow.RefreshRecipeIcons` | 后置 | `currentType==3`：按顺序填熔炼配方（图标 `iconSet.recipeIconIndex[ID]`，`state = Handcraft||instant ? 0 : 8`）；其它页：把熔炼配方按各自 `GridIndex` 反算槽位并清零（= 移出原页） |
| `UIReplicatorWindow.OnTypeButtonClick` | 后置 | 修正第 3 个按钮的高亮/`interactable`（原方法只认 1/2） |

关键私有成员通过 `AccessTools.Field` 访问：`currentType`、`recipeIndexArray`、`recipeStateArray`、`recipeProtoArray`（`:521617-521627`）。
切页通过反射调用私有 `OnTypeButtonClick(3)`，复用原逻辑（含 `SetSelectedRecipeIndex(-1)` 清选中）。

## 6. 「矿物熔炼配方」判定规则与清单

**规则（可执行）**：`(byte)recipe.Type ∈ {1, 20}` 且 `recipe.GridIndex >= 1101`；显示时再按 `history.RecipeUnlocked(ID)` 过滤（沙盒即时物品除外）。

- `1 = ERecipeType.Smelt`：原版冶炼类；
- `20 = MechDawnConst.ElementFurnaceRecipeType`：本 MOD 的「完美熔炼 / 原矿直熔」专属类型（原先也是冶炼配方，被 v1.5 改造后改类型）。

**清单（0.3.4 实测快照：运行期分类器命中 76 条）**：

| 来源 | 条数 | 明细 |
|---|---|---|
| 原版冶炼（仍 Type=1） | 6 | `37 晶格硅`、`57 玻璃`、`60 金刚石`、`61 金刚石（高效）`、`63 钢材`、`66 钛合金` |
| 原版被改为 Type=20 | 8 | `1 铁块`、`2 磁铁`、`3 铜块`、`4 石材`、`17 高能石墨`、`34 硅石`、`59 高纯硅块`、`65 钛块` |
| 本 MOD 新增 Type=1 | 56 | 原 65 条 − 6 条改用建筑专用类型（22–25）− 3 条已停用（`46003/46035/46042`，`GridIndex=0` 被过滤） |
| 本 MOD 新增 Type=20 | 6 | `46163,46164,46174,46175,46176,46177`（运行期 8163/8164/8174–8177） |
| **合计** | **76** | ≤ 单页 112 格，不需要分页 |

> 口径说明〔0.3.4〕：0.3.3 之前写「85 条」时，2701–2704 四座建筑复用 `Smelt/Chemical/Assemble` 类型、且 5 条 v1.12 停用配方仍参与分类。
> 0.3.4 起 4 座建筑改用专用类型 22–25（6 条离开 Type=1）、3 条停用配方 `GridIndex=0` 被 `IsDisplayable` 过滤，
> 所以当前正确值是 **76**（实测 `smelt` 命令一致）；另 2 条停用配方 `46002/46037` 本就不在 Type∈{1,20} 集合内。

> 若后续要收紧到「真的吃原矿」：再叠一条「`Inputs` 至少含 1 个矿石/精矿 ID（`1001–1006、1011–1016、6180`）」即可，分类器已留出改动点（`SmeltRecipeClassifier.IsSmelting`）。

## 7. 未采用的替代方案（及否掉的理由）

| 方案 | 结论 | 理由 |
|---|---|---|
| 把熔炼配方挪到 `GridIndex 3xxx`，靠现有页签 | ❌ | 没有第 3 个按钮，3xxx 永远不可达（`:521785-521786`、`:522235`） |
| 复用第 2 页当「熔炼」页 | ❌ | 第 2 页已被建筑/进阶配方占用（原版 `Assemble` 配方 `GridIndex 21xx`，本 MOD 大量配方 `2xxx`），挪走会破坏既有分类 |
| 自定义 `RecipeProto.Type` 让引擎自动分类 | ❌ | 合成页**不按 Type 过滤**（只按 `GridIndex/1000`），改 Type 不产生新页；选择器按 Type 过滤但仍只有 2 页（`:435185`、`:435195`） |
| POR 的 `ContainsRecipeType` transpiler（`POR-MegaAssemblerPatches.cs:1086-1107`） | 部分可用 | 只解决「自定义 Type 的配方能否出现在某机器的选择器」，不新增页；可作为「第 2 阶段：给 2713/冶炼机器选择器加 Type 成员判定」的现成参考 |
| **运行时克隆标签按钮 + 改数组**（本原型） | ✅ 采用 | 无新美术：克隆 `typeButton2`；页内容与「移出」都在数组层完成，零数据改动、可一键关闭 |

## 8. 原型状态

- 代码：4 个 .cs 已入库，`dotnet build -c Release` → **0 警告 0 错误**（输出 `bin/recipetabs/DSP-MechDawn.dll`）。
- 数据零改动：不碰 `Data/*`、不碰 `RecipeProto.GridIndex`，关掉 `Features/EnableRecipeTabs` 即回到原版行为。
- 局限：这一版只作用于合成窗口；装配器选择器（`UIRecipePicker`）如也要「熔炼」页，按同样三补丁换目标类即可（补丁点见 §3.5）。

## 9. 待实机验证（无交互桌面，本轮未跑）

1. 第 3 个按钮是否可见、位置是否与 1/2 对齐（父节点若带 `LayoutGroup`，会覆盖 `localPosition`，需改 `LayoutElement`/容器宽度）。
2. 按钮文案是否显示「熔炼」（已摘 `Localizer`；若仍被覆盖需换 `SetText` 路径）。
3. 点「熔炼」后：熔炼配方按序显示、悬停 tooltip、点击选中、队列/合成正常。
4. 原第 1 页：熔炼配方不再出现（槽位清零、点击无效）。
5. 科技解锁后（`OnTechUnlocked → RefreshRecipeIcons`）新配方是否出现在熔炼页。
6. 沙盒「即时物品」开关切换后清单是否正确。
7. 关窗重开是否保持第 3 页（`currentType` 持久于会话内）。
8. 与 DSP-RecipeSlots / 其它改配方 UI 的 MOD 共存无异常。

## 10. 待确认

1. 合成窗口两个原版标签的真实语义/文案（由 Prefab 决定，代码里读不到；本原型不与它们重名，只新增第 3 个）。
2. 用户所说「原配方页面」是否也包括**装配器配方选择器**。若是，第二阶段在 `UIRecipePicker` 上复制同一套三个补丁（`:434891-435212`），成本约 1 小时。
3. 是否需要在第 3 页内再做「矿石/精矿/合金」子分类（当前单页 76 条，未分）。
