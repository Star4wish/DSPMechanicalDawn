# 机械黎明 · DSPCore 双版本兼容与原油/单质铜修复 — 开发文档（2027-01-01）

> **日期**：2027-01-01　**范围**：`DSPMechanicalDawn` + `PhotonStockExchange` + `DSP-MolecularHub` 三仓库。
> 本文记录两类性质不同的改动：**① DSPCore 双版本兼容（临时，可回滚）**——同一份 Release DLL 同时适配 R2/Thunderstore 现存 `DSPModding-DSPCore-0.3.0` 与本地新版 `DSPCore 0.3.0+27ea419`；**② 世界生成与星图界面修复（永久，切勿回滚）**——地中海出生星 3 口原油涌泉、极寒冻土（主题 24）原油生成、恒星详情面板 `UIStarDetail` 显示 `1002` 单质铜（`type=15`）。
> 回滚步骤见 §3（**只回滚临时兼容层，保留 Part C 永久修复**）。关联入口：[文档索引](<机械黎明 · 文档索引.md>) · [0.17.0 基线](机械黎明-当前开发基线-0.17.0.md)。

## 1. 背景与目标

### 1.1 两份 DSPCore 0.3.0 的元数据

| 来源 | 版本标识 | 发布/构建 | Size | AssemblyVersion | SHA256 |
|---|---|---|---:|---|---|
| R2 / Thunderstore 现存 | `DSPModding-DSPCore-0.3.0` | 2026-12-23 | 1,756,160 B | `0.0.0.0` | `BB60A6F6EB24083CFBE13B55060B4C161286BC5B99F504D5685D67F9ECB394CB` |
| 本地新版 | `DSPCore 0.3.0+27ea419` | — | 1,835,520 B | `0.3.0.0` | `6C438A3042DDC9305547763DA9E377075DAE1778BCDDBA18CB132896E8CF906E` |
| 工程原引用（已备份） | `lib\DSPCore.dll`（`0.3.0+05741a4`） | — | — | — | `47654DC8470826BDB4648B1E735C8A4829368491DBDE6490558E075AED3D7C2F` |

- 工程原引用的 `lib\DSPCore.dll`（`0.3.0+05741a4`）已整体备份至 `DSPMechanicalDawn\lib\_backup_0.3.0_dev\`（PhotonStockExchange 对应 `src\refs\_backup_0.3.0_dev\`）。
- 两份 DLL 均**无强签名**，Mono 按程序集简单名 `DSPCore` 加载：工程参考库只放一份，运行期实际命中的是游戏目录里已加载的那一份。

### 1.2 双版本兼容策略

1. **三仓参考库统一切换为 R2 版编译**：编译期只引用 R2 `0.0.0.0` 中存在的公开类型/成员，天然避免新版专属的 `UiWindow::_OnClose` 等虚方法/成员在 R2 上加载即触发 `MissingMethodException`。
2. **通用 API 改用两版均公开的写法**：例如 `TabSlot.Vanilla(1)/(2)` → `new TabSlot(1)/(2)`；`UiWindow.AddComboBox` / `UiComboBox.CreateComboBox`（两版均 `internal`）→ `DSPCore.Ui.ComboBox`（两版均 `public static`）；`UiWindow.Content` → 自建同尺寸内容容器。
3. **签名/可见性不同的 API 走 `DspCoreCompat.cs` 缓存反射桥接**：运行期按已加载 `DSPCore` 的真实签名自动分发（优先新版、回退 R2），只在首次调用解析一次并缓存；反射调用用 `ExceptionDispatchInfo` 解包 `TargetInvocationException`，保持原始堆栈。

### 1.3 本次目标与顺带修复

- **兼容目标**：`DSP-MechDawn.dll` 与 `DSP-StockExchange.dll` 各一份 Release 二进制，在 R2 旧版（`0.0.0.0`）与本地新版（`0.3.0.0`）DSPCore 下均可加载、注册页签/配方/存档数据并正常运行。
- **顺带完成 3 项世界生成与星图 UI 永久修复**：
  1. 地中海出生星 3 口原油涌泉；
  2. 极寒冻土（主题 24）原油生成；
  3. 恒星详情面板 `UIStarDetail` 显示 `1002` 单质铜（`type=15`）。

## 2. 施工改动总清单

| 标记 | 含义 | 回滚策略 |
|---|---|---|
| **【临时兼容（可回滚）】** | 为同时适配 R2 旧版 / 本地新版 DSPCore 而加的桥接或写法改动 | 官方 R2 更新新版 DSPCore 后按 §3 回滚 |
| **【永久修复（切勿回滚）】** | 与世界生成、星图 UI 有关的真实缺陷修复，与 DSPCore 版本无关 | **永不回滚** |

### 2.1 文件总表

| 仓库 | 文件 | 类别 | 要点 |
|---|---|---|---|
| DSPMechanicalDawn | `lib\DSPCore.dll`、`lib\DSPCore.xml` | 临时兼容 | 原文件备份至 `lib\_backup_0.3.0_dev\`，切 R2 版（`0.0.0.0`） |
| DSPMechanicalDawn | `Core\DspCoreCompat.cs`（新建） | 临时兼容 | 反射桥接 `RegisterTab` / `CreateRecipe` / `GridIndex` |
| DSPMechanicalDawn | `Core\Injector.cs` | 临时兼容 | `CreateRecipe` 走桥接 |
| DSPMechanicalDawn | `Core\GridLayoutAllocator.cs` | 临时兼容 | `new TabSlot(1)/(2)` + 5 处 `GridIndex` 走桥接 |
| DSPMechanicalDawn | `Features\RecipeTabs\RecipeTabsFeature.cs` | 临时兼容 | `new TabSlot(1)/(2)` + 3 处 `RegisterTab` 走桥接 |
| DSPMechanicalDawn | `Features\MaterialReformer\MaterialReformerPanel.cs` | 临时兼容 | 自建 `mr-content` + `_content` 替换 8 处 `Content` |
| DSPMechanicalDawn | `Features\MassDriver\MassDriverPanel.cs` | 临时兼容 | 自建 `md-content` + `DSPCore.Ui.ComboBox` 替换 2 处 `GridDsl.ComboBoxNode` |
| PhotonStockExchange | `src\refs\DSPCore.dll`、`DSPCore.xml` | 临时兼容 | 原文件备份至 `src\refs\_backup_0.3.0_dev\`，切 R2 版 |
| PhotonStockExchange | `src\DspCoreCompat.cs`（新建） | 临时兼容 | 桥接 `RegisterTab` / `CreateRecipe` / `GridIndex` / `RegisterSave` / `RegisterGlobalData` / `SaveGlobalData` |
| PhotonStockExchange | `src\Plugin.cs` | 临时兼容 | `RegisterTab` / `GridIndex` / `CreateRecipe` 走桥接 |
| PhotonStockExchange | `src\ExchangeState.cs` | 临时兼容 | 抽出 `WriteGlobalPrefs(BinaryWriter)`；存读档与全局数据走桥接 |
| DSP-MolecularHub | `refs\DSPCore.dll`、`refs\DSPCore.xml` | 临时兼容 | 原文件备份至 `refs\_backup_0.3.0_dev\`，替换为 R2 版（`0.0.0.0`） |
| DSP-MolecularHub | `Common\DspCoreCompat.cs`（新建） | 临时兼容 | `Lazy<RecipeBinding>` 缓存反射桥接 `CreateRecipe`（5 参新版 / 4 参 R2） |
| DSP-MolecularHub | `Plugin.cs` | 临时兼容 | `new TabSlot(2)`、`CreateRecipe` 走桥接、`TryGetItem` 改 `LDB.items.Select`（3 处） |
| DSP-MolecularHub | `UI\HubWindow.cs` | 临时兼容 | `_OnClose()` 由 `protected override` 改 `public override`（修 R2 下 CS0507） |
| DSPMechanicalDawn | `Features\Worldgen\WorldgenRules.cs` | 永久修复 | 原油涌泉规则（`ItemCrudeOil=1007`，3 组，75000 L） |
| DSPMechanicalDawn | `Features\Worldgen\VeinClusterPlanner.cs` | 永久修复 | 原油组间距 0.07≈14 m、海面高度门槛、`isOil` 透传 |
| DSPMechanicalDawn | `Features\Worldgen\WorldgenFeature.cs` | 永久修复 | 出生星阶段 1c 原油 `RawSnap` 吸附 + `oilAmountMultiplier` 缩放（下限 2500） |
| DSPMechanicalDawn | `Features\Worldgen\OceanThemesFeature.cs` | 永久修复 | 极寒冻土（主题 24）补 `VeinSpot[6]=4` 等原油生成配置 |
| DSPMechanicalDawn | `Features\Worldgen\PlanetResourceUi.cs` | 永久修复 | `UIStarDetail` 稀有矿循环纳入 `type=15`（1002 单质铜）+ Postfix 兜底 |

### Part A — DSPMechanicalDawn 双版本兼容【临时兼容】

- **`lib\DSPCore.dll` & `lib\DSPCore.xml`**：原文件备份至 `lib\_backup_0.3.0_dev\`，切换为 R2 版（`0.0.0.0`）。
- **`Core\DspCoreCompat.cs`（新建，`DSPMechDawn.DspCoreCompat`）**：缓存反射桥接 3 个方法（`Lazy<T>` + `ExceptionDispatchInfo` 解包 `TargetInvocationException`）：
  1. `RegisterTab(ModContext, string, string, string)`：优先新版 4 参，回退 R2 5 参（`order = 0`）。
  2. `CreateRecipe(ProtoPhaseContext, ProtoStableId, ERecipeType, double, ItemAmount[], ItemAmount[])`：优先新版 5 参（通过 `RecipeType.op_Implicit(ERecipeType)` 显式转换枚举），回退 R2 4 参 `(id, inputs, outputs, recipeType)` 并补 `.TimeSpend(Math.Max(1, (int)Math.Round(seconds * 60.0)))`。
  3. `GridIndex(TabSlot, int, int)`：**审计新发现关键差异**——R2 为 `Public Static GridIndex(TabSlot, int, int)`（3 参），新版降级为 `Assembly Static` 并改用 `Public Instance tab.GridIndex(int, int)`（2 参）；桥接层优先调实例 2 参，回退静态 3 参。
- **`Core\Injector.cs`**：`ctx.CreateRecipe(...)` → `DspCoreCompat.CreateRecipe(ctx, ...)`。
- **`Core\GridLayoutAllocator.cs`**：`TabSlot.Vanilla(1)/(2)` → `new TabSlot(1)/(2)`；5 处 `tab.GridIndex(...)` → `DspCoreCompat.GridIndex(tab, ...)`（`proto.SetGridIndex` 未改）。
- **`Features\RecipeTabs\RecipeTabsFeature.cs`**：`TabSlot.Vanilla(1)/(2)` → `new TabSlot(1)/(2)`；3 处 `Plugin.Mod.RegisterTab(...)` → `DspCoreCompat.RegisterTab(Plugin.Mod, ...)`。
- **`Features\MaterialReformer\MaterialReformerPanel.cs`**：新增 `private RectTransform _content` 与 `EnsureContentRect()`（子对象 `mr-content`，`anchorMin=0,0 / anchorMax=1,1 / offsetMin=24,24 / offsetMax=-24,-48`，像素级对齐 `UiWindow.Content`）；`_OnCreate()` 先调 `EnsureContentRect()`；`BuildContent()` 中 8 处 `Content` → `_content`。
- **`Features\MassDriver\MassDriverPanel.cs`**：新增 `_content` 与 `EnsureContentRect()`（`md-content`，同边距 580×472 → 532×400）；`GridDsl.BuildLayout(this, _content, layout)`；2 处 `GridDsl.ComboBoxNode(fontSize: 15)` 改为 `GridDsl.Node` 内调 **`DSPCore.Ui.ComboBox(cell, 0f, 0f, 15)`**（注意：核实 `UiWindow.AddComboBox` 与 `UiComboBox.CreateComboBox` 在 R2 与新版均为 `internal`，只有 `DSPCore.Ui.ComboBox` 在两版均为 `public static`）。

### Part B — PhotonStockExchange 双版本兼容【临时兼容】

- **`src\refs\DSPCore.dll` & `src\refs\DSPCore.xml`**：原文件备份至 `src\refs\_backup_0.3.0_dev\`，切换为 R2 版。
- **`src\DspCoreCompat.cs`（新建，`StockExchange.DspCoreCompat`）**：桥接 `RegisterTab`、`CreateRecipe`、`GridIndex`、`RegisterSave`（新版 `ModContext.Save.Register(load, save, null)` vs R2 `ModExtensions.Save(mod, save, load, null)`，注意 reader/writer 顺序相反！）、`RegisterGlobalData`（新版 `ModContext.GlobalData.Load(load)` vs R2 `ModExtensions.GlobalSave(mod, save, load, null)`）、`SaveGlobalData`（新版 `ModContext.GlobalData.Save(save)` vs R2 `ModExtensions.SaveGlobal(mod)`）。
- **`src\Plugin.cs`**：`Mod.RegisterTab` → `DspCoreCompat.RegisterTab`、`MarketTab.GridIndex(1, 1)` → `DspCoreCompat.GridIndex(MarketTab, 1, 1)`、`data.CreateRecipe(...)` → `DspCoreCompat.CreateRecipe(...)`。
- **`src\ExchangeState.cs`**：抽出 `WriteGlobalPrefs(BinaryWriter)`；`RegisterSaveAndPrefs` / `SaveGlobalPrefs` 改走 `DspCoreCompat`。

### Part B-2 — DSP-MolecularHub 双版本兼容【临时兼容】

- **`refs\DSPCore.dll` & `refs\DSPCore.xml`**：原文件备份至 `refs\_backup_0.3.0_dev\`（SHA256 `6C438A30…CF906E`），替换为 R2 版（SHA256 `BB60A6F6…394CB`，`0.0.0.0`）。
- **`Common\DspCoreCompat.cs`（新建，`DSPMolecularHub.DspCoreCompat`）**：`Lazy<RecipeBinding>` 缓存反射桥接 `CreateRecipe(ProtoPhaseContext, ProtoStableId, ERecipeType, double, ItemAmount[], ItemAmount[])`：优先新版 5 参（先经 `op_Implicit(ERecipeType)` 转 `DSPCore.RecipeType` 再 Invoke），回退 R2 4 参 `(id, inputs, outputs, recipeType)` 并补 `.TimeSpend(Math.Max(1, (int)Math.Round(seconds * 60.0)))`；`ExceptionDispatchInfo` 解包 `TargetInvocationException`。
- **`Plugin.cs`（3 处）**：
  1. `.Grid(TabSlot.Vanilla(2), 4, 10)` → `.Grid(new TabSlot(2), 4, 10)`（两版均公开）；
  2. `ctx.CreateRecipe(...)` → `DspCoreCompat.CreateRecipe(ctx, ...)`；
  3. `ctx.TryGetItem(HubConst.RuntimeItemId, out hubItem)` → `hubItem = LDB.items != null ? LDB.items.Select(HubConst.RuntimeItemId) : null;`（位于 `DataPostLoad`，`LDB.items` 已就绪）。
- **`UI\HubWindow.cs:476`**：`protected override void _OnClose()` → `public override void _OnClose()`。
  - **原因**：GameLibs 引用程序集把 `ManualBehaviour._OnClose()` 公开化为 `public`；新版 `DSPCore.UiWindow` 以 `protected override void _OnClose()` 掩盖了该差异，R2 版 `UiWindow` 未重写 `_OnClose()`，直接继承 `public` 基方法触发 `CS0507`；同文件 `_OnCreate` / `_OnOpen` / `_OnDestroy` 已均为 `public override`，按 ECMA-335 / Mono 规则，`Public` 覆盖 `Family`（可见性放宽）对两版运行时均合法，且 `base._OnClose()` 指向 `ManualBehaviour._OnClose()`，两版均无 `MissingMethodException`。
- **`tools\verify-migration.ps1` 故意未改**：脚本中 5 项硬编码断言（`0.3.0.0` / `6C438A30` / `TabSlot.Vanilla` / `CreateRecipe` / `TryGetItem`）保留原样，待后期回滚到官方新版 DSPCore 后复用为验收脚本。

### Part C — 世界生成与恒星界面修复【永久修复，切勿回滚】

#### C.1 地中海出生星 3 口原油涌泉

- **`Features\Worldgen\WorldgenRules.cs`**：新增 `ItemCrudeOil = 1007`，`FullTable` 末尾追加 `new VeinRule("原油涌泉", ItemCrudeOil, 3, 75000L, 1, false, (int)EVeinType.Oil)`；`SmallMineTable` 不变。
- **`Features\Worldgen\VeinClusterPlanner.cs`**：原油组间距 `OilGroupSpreadInField = 0.07f`（≈14 m）；海面高度门槛 `height >= planet.radius + 0.5f`；`FarFieldCandidates` 透传 `isOil`。
- **`Features\Worldgen\WorldgenFeature.cs`**：`InjectBirthPlanetVeins` 阶段 1c 对 `EVeinType.Oil` 执行 `planet.aux.RawSnap` 吸附与 `oilAmountMultiplier` 缩放，储量下限 2500。

#### C.2 极寒冻土（主题 24）原油生成

- **`Features\Worldgen\OceanThemesFeature.cs`**：`OnLoadingFinished()` 调用 `EnsureIceWorldOilTheme()`，扩展 `VeinSpot/VeinCount/VeinOpacity` 至少 7 位；`VeinSpot[6] <= 0` 时写入 `VeinSpot[6] = 4, VeinCount[6] = 1f, VeinOpacity[6] = 0.7f`，走原版随机生成流程产生 3–5 口油井。

#### C.3 恒星界面 `UIStarDetail` 显示 1002 单质铜（`type=15`）

- **`Features\Worldgen\PlanetResourceUi.cs`**：
  - 根因：`UIStarDetail.OnStarDataSet()` 硬编码 `for (int j = 1; j < 15; j++)`，跳过 `15`。
  - 修复：新增 `InstallStarDetail`，主路径 Transpiler `ExtendStarRareVeinLoop` 将循环上界改为 `RareLoopUpperBound()`；兜底 Postfix `OnStarDataSetPostfix` 在 `observed && calculated && veinAmounts[15] > 0` 且无 `refId=15` 行时补行并重排索引，再调 `SetResCount` 与 `RefreshDynamicProperties`。

## 3. 后期回滚操作指南

> **触发时机**：官方 R2 发布包含新版 API 的 DSPCore 后。
> **回滚原则**：**只回滚 Part A / Part B / Part B-2 临时兼容层，保留 Part C 永久修复**；三仓分别回滚、分别构建与验证，禁止为省事整仓覆盖。

### 3.1 「切勿回滚」永久修复文件清单（5 个）

`DSPMechanicalDawn\Features\Worldgen\` 下以下 5 个文件**任何时候都不得随临时兼容层回滚**：

1. `WorldgenRules.cs` — 原油涌泉规则（`ItemCrudeOil=1007`、`FullTable` 追加原油涌泉）。
2. `VeinClusterPlanner.cs` — 原油组间距 0.07 / 海面高度门槛 / `isOil` 透传。
3. `WorldgenFeature.cs` — 出生星阶段 1c 原油 `RawSnap` 吸附与 `oilAmountMultiplier` 缩放（下限 2500）。
4. `OceanThemesFeature.cs` — 极寒冻土（主题 24）原油生成配置。
5. `PlanetResourceUi.cs` — 恒星详情面板 `1002` 单质铜（`type=15`）显示。

### 3.2 DSPMechanicalDawn 逐文件回滚 checklist

- [ ] **`lib\DSPCore.dll` & `lib\DSPCore.xml`**：从 `lib\_backup_0.3.0_dev\` 恢复；若回滚时已拿到官方 R2 新版 DSPCore，则直接替换为官方新版，并记录新的 Size / AssemblyVersion / SHA256。
- [ ] **删除 `Core\DspCoreCompat.cs`**（`DSPMechDawn.DspCoreCompat` 整个文件移除）。
- [ ] **`Core\Injector.cs`**：`DspCoreCompat.CreateRecipe(ctx, ...)` → `ctx.CreateRecipe(...)`（官方新版直调）。
- [ ] **`Core\GridLayoutAllocator.cs`**：5 处 `DspCoreCompat.GridIndex(tab, ...)` → 直接调用（官方新版为实例 `tab.GridIndex(...)`；若官方仍是 R2 静态签名则 `TabSlot.GridIndex(tab, ...)`）；`new TabSlot(1)/(2)` 可还原为 `TabSlot.Vanilla(1)/(2)`；`proto.SetGridIndex` 保持不变。
- [ ] **`Features\RecipeTabs\RecipeTabsFeature.cs`**：3 处 `DspCoreCompat.RegisterTab(Plugin.Mod, ...)` → `Plugin.Mod.RegisterTab(...)`；`new TabSlot(1)/(2)` 可还原为 `TabSlot.Vanilla(1)/(2)`。
- [ ] **`Features\MaterialReformer\MaterialReformerPanel.cs`**：若官方新版 `UiWindow.Content` 可稳定访问，删除 `_content` / `EnsureContentRect()`，`BuildContent()` 中 8 处 `_content` 还原为 `Content`；若仍不可访问，可保留本地 `mr-content` 容器（只依赖 `RectTransform`，与 DSPCore 版本无关）。
- [ ] **`Features\MassDriver\MassDriverPanel.cs`**：若官方新版 `GridDsl.ComboBoxNode` 与 `UiWindow.Content` 可正常使用，可删除 `_content` / `EnsureContentRect()`，`GridDsl.BuildLayout(this, _content, layout)` 还原为 `GridDsl.BuildLayout(this, Content, layout)`，2 处 `DSPCore.Ui.ComboBox(cell, 0f, 0f, 15)` 还原为 `GridDsl.ComboBoxNode(fontSize: 15)`；否则保留。
- [ ] **【0.18.2 新增临时改动】删除 `Features\UiFixes\OverlayOrderFixFeature.cs`（及空目录）**：待官方 DSPCore 修复 `OverlayPortalRuntime.BringTooltipToTop` 不再对 `In Game` / `Top Windows` 调 `SetAsLastSibling()` 后一并移除（详见 [开发文档 v2.0](机械黎明-开发文档-v2.0.md) §33.2；切勿回滚同期 `Injector.cs` 与 `LabAltRecipesFeature.cs` 永久修复）。
- [ ] **重新构建**：Release 构建 `DSP-MechDawn`，要求 **0 Error / 0 Warning**；记录新 `bin\Release\DSP-MechDawn.dll` 的字节数与 SHA256。
- [ ] **验证**：加载/开新档无 `MissingMethodException` / `MethodAccessException` / `TypeLoadException`；IL 审计 `missTypes=0 | missMethods=0 | missFields=0`；核对 §4.4 实机清单中的永久修复项仍生效。

### 3.3 PhotonStockExchange 逐文件回滚 checklist

- [ ] **`src\refs\DSPCore.dll` & `src\refs\DSPCore.xml`**：从 `src\refs\_backup_0.3.0_dev\` 恢复（或替换为官方 R2 新版并记录元数据）。
- [ ] **删除 `src\DspCoreCompat.cs`**（`StockExchange.DspCoreCompat` 整个文件移除）。
- [ ] **`src\Plugin.cs`**：`DspCoreCompat.RegisterTab(...)` → `Mod.RegisterTab(...)`；`DspCoreCompat.GridIndex(MarketTab, 1, 1)` → `MarketTab.GridIndex(1, 1)`（按官方新版实例 API）；`DspCoreCompat.CreateRecipe(...)` → `data.CreateRecipe(...)`。
- [ ] **`src\ExchangeState.cs`**：`RegisterSaveAndPrefs` / `SaveGlobalPrefs` 还原为直接 API（官方新版：`ModContext.Save.Register(load, save, null)`、`ModContext.GlobalData.Load(load)`、`ModContext.GlobalData.Save(save)`；R2：`ModExtensions.Save(mod, save, load, null)`、`ModExtensions.GlobalSave(mod, save, load, null)`、`ModExtensions.SaveGlobal(mod)`，注意 reader/writer 顺序）；`WriteGlobalPrefs(BinaryWriter)` 为纯内部抽取，可保留。
- [ ] **重新构建**：Release 构建 `DSP-StockExchange`，要求 **0 Error / 0 Warning**；记录新 `src\bin\Release\DSP-StockExchange.dll` 的字节数与 SHA256。
- [ ] **验证**：两版 DSPCore 下加载、打开光子交易所、买卖/托盘/全局偏好存读档回读一致；IL 审计 `missTypes=0 | missMethods=0 | missFields=0`。

### 3.4 DSP-MolecularHub 逐文件回滚 checklist

- [ ] **还原 `refs\DSPCore.dll` & `refs\DSPCore.xml`**：从 `refs\_backup_0.3.0_dev\` 恢复（或替换为官方 R2 新版并记录元数据）。
- [ ] **删除 `Common\DspCoreCompat.cs`**（`DSPMolecularHub.DspCoreCompat` 整个文件移除）。
- [ ] **还原 `Plugin.cs` 3 处**：`new TabSlot(2)` → `TabSlot.Vanilla(2)`；`DspCoreCompat.CreateRecipe(ctx, ...)` → `ctx.CreateRecipe(...)`；`hubItem = LDB.items != null ? LDB.items.Select(HubConst.RuntimeItemId) : null;` → `ctx.TryGetItem(HubConst.RuntimeItemId, out hubItem)`。
- [ ] **还原 `UI\HubWindow.cs:476`**：`public override void _OnClose()` → `protected override void _OnClose()`。
- [ ] **重新构建并验收**：Release 构建 `DSP-MolecularHub`（0 Error / 0 Warning），并执行 `tools\verify-migration.ps1 -GameDir <游戏目录>`。

### 3.5 回滚后必须补跑的验证

- [ ] 三仓 Release 构建均 0 Error / 0 Warning，新 DLL 哈希写入本文档（追加「回滚记录」小节）与 [文档索引](<机械黎明 · 文档索引.md>)。
- [ ] 仅在官方新版 DSPCore 下单版本核对：IL 审计 `missTypes=0 | missMethods=0 | missFields=0`。
- [ ] 实机：地中海 3 口油井放萃取站、极寒冻土原油生成、恒星界面 1002 单质铜、质量驱动器 / 物质重组炉 / 光子交易所面板与存读档。
- [ ] 确认 5 个 `Features\Worldgen\` 永久修复文件未被还原或删除。

## 4. 验证记录与已知风险提示

### 4.1 构建结果（2027-01-01）

| 仓库 | 配置 | 结果 | 产物 | 大小 | SHA256 |
|---|---|---|---|---|---|
| DSPMechanicalDawn | Release | 0 Error / 0 Warning | `bin\Release\DSP-MechDawn.dll` | 1,335,296 B | `FBCA640E3A6F941075E1EC38FB94CACBB6045898E50909BF195343001F94BCEE` |
| PhotonStockExchange | Release | 0 Error / 0 Warning | `src\bin\Release\DSP-StockExchange.dll` | 124,416 B | `DA22FF0AF8FE91CB5CA9512B66FF802E37F7995090A7474FF882AFE8D03BC1F5` |
| DSP-MolecularHub | Release | 0 Error / 0 Warning | `bin\Release\DSP-MolecularHub.dll` | 247,296 B | `7804244CD90A6C910A62971E7E8982BB3E81D62AAF0B2E15FF1CB61A07D56017` |

- **DSP-MolecularHub 构建说明**：`obj\Release\DSP-MolecularHub.dll` 构建时间为 `2027-01-01 12:10:27`；构建期 `bin\Release\DSP-MolecularHub.dll` 曾被空闲 DSH 会话 `pwsh.exe`（PID `21160`）短暂占用触发 Copy 阶段重试失败，解锁后已将 `obj\Release\DSP-MolecularHub.dll` 同步复制至 `bin\Release\DSP-MolecularHub.dll`（大小与 SHA256 一致；`bin\Release\` 未拷入 `DSPCore.dll`）。

### 4.2 双版本二进制精确 IL 审计

审计口径：逐类型/成员校验 **类型存在性 + 成员可见性 + static/instance + 泛型参数数 + 形参个数**。

```text
DSP-MechDawn.dll      vs R2  (0.0.0.0): types=30 | missTypes=0 | missMethods=0 | missFields=0
DSP-MechDawn.dll      vs New (0.3.0.0): types=30 | missTypes=0 | missMethods=0 | missFields=0
DSP-StockExchange.dll vs R2  (0.0.0.0): types=54 | missTypes=0 | missMethods=0 | missFields=0
DSP-StockExchange.dll vs New (0.3.0.0): types=54 | missTypes=0 | missMethods=0 | missFields=0
DSP-MolecularHub.dll  vs R2  (0.0.0.0): types=33 | missTypes=0 | missMethods=0 | missFields=0
DSP-MolecularHub.dll  vs New (0.3.0.0): types=33 | missTypes=0 | missMethods=0 | missFields=0
```

- **DSP-MolecularHub.dll（AssemblyRef `DSPCore 0.0.0.0`）**：对 R2 与 New 审计均 `types=33 | missTypes=0 | missMethods=0 | missFields=0`。
- **审计过程捕获并修复的隐藏坑**：`TabSlot.GridIndex(TabSlot,int,int)` 在新版 DSPCore 降级为 `internal`（并改用实例 `tab.GridIndex(int,int)`），若不桥接会在新版触发 `MethodAccessException`。

### 4.3 风险预警

- **DSP-MolecularHub 已于同日完成双版本兼容**：原风险项（`BepInEx\plugins\DSP_MolecularHub\DSP-MolecularHub.dll` 直接引用新版 `TabSlot.Vanilla`、`CreateRecipe`、`TryGetItem`、`UiWindow._OnClose`）已通过 Part B-2 临时兼容层消除，产物已同步至 `bin\Release\DSP-MolecularHub.dll`，详见 `DSP-MolecularHub/docs/DSP-MolecularHub-开发日志.md` §15；仍待部署并完成两版 DSPCore 实机验收。

### 4.4 实机验收待办清单

以下项目均需在 **R2 旧版 DSPCore（`0.0.0.0`）** 与 **本地新版 DSPCore（`0.3.0.0`）** 下各自开新档验证：

- [ ] 地中海出生星 3 口原油涌泉：放萃取站可正常开采。
- [ ] 极寒冻土（主题 24）原油生成：原版随机流程产生 3–5 口油井。
- [ ] 恒星详情面板 `UIStarDetail`：显示 `1002` 单质铜（`type=15`）一行及储量。
- [ ] 质量驱动器面板、物质重组炉面板、光子交易所面板：布局正常、交互可用。
- [ ] 存档 / 读档：三个面板与交易所数据（全局偏好等）回读一致，无异常日志。

---

## 5. TEST2 实机回归修复记录（2027-01-01，永久修复项）

> [!IMPORTANT]
> 本节全部 5 项均为 **永久 Bug 修复**；后期 R2 更新新版 `DSPCore` 执行双版本兼容回滚时，**切勿还原本节改动**。
> 原反馈第 4 项「五环极寒冻土的遗迹丢失，语音也没有了」经用户确认系误判，无需改动（`Features/Relic/` 已保持完全未修改状态）。

### 5.1 修复清单

| 编号 | 问题 | 根因 | 涉及文件 | 性质 |
|---|---|---|---|---|
| #1 | 合成器/选择器多出空的「证券交易所」页签且页签之间出现空档 | `PhotonStockExchange` 的 `market` 页签无配方却被 R2 DSPCore 投射到配方/信号/掉落选择器；隐藏页签（`mechdawn.item-picker.items` / `dspcore-tab-market`）后未压缩剩余自定义按钮坐标 | `PhotonStockExchange/src/Patches.cs`、`DSPMechanicalDawn/Features/RecipeTabs/DspCoreTabPolicy.cs`、`RecipeTabUi.cs`、`RecipeTabsPatches.cs` | 永久修复 |
| #2 | 大量 MOD 配方丢失不显示 | `PhotonStockExchange` 配方 `6010` 占用 `2314`（与原版配方 `39` 冲突），`GridLayoutAllocator.AssignRecipe(39)` 回退时 `TryFindFallback` 未避开后续受管配方的首选格，抢占了 `8186` 的 `2113`，触发 `InvalidOperationException` 中断整个落格循环 | `DSPMechanicalDawn/Core/GridLayoutAllocator.cs` | 永久修复 |
| #3 | 地中海 3 口原油涌泉过近，第 3 台萃取站碰撞放不下 | `VeinClusterPlanner` 将 3 口油井按 `OilGroupSpreadInField = 0.07f`（≈14m）聚在海岸边同一片矿场且无干地缓冲检查 | `DSPMechanicalDawn/Features/Worldgen/VeinClusterPlanner.cs` | 永久修复 |
| #5 | 引力弹弓退出曲速距离仍是 `8000m`，未生效为 `1800m` | `SlingshotConfig` 绑定 `SlingshotArriveThreshold` 时硬编码默认 `8000` 且下限钳制 `3000`，旧 `.cfg` 也已写入 `8000` | `DSPMechanicalDawn/Features/Slingshot/SlingshotConsts.cs` | 永久修复 |
| #6 | 光子交易所左上角标题与「星际行情」页签重叠，黄/白字发光过曝刺眼 | `UiDualNavWindow` 原生 `panel-bg/title-text` 与顶部一级页签重叠；`StockUi.AddText` 等继承原版 `widget-text-alpha-5x` HDR 材质未置空 | `PhotonStockExchange/src/UiRuntime.cs`、`StockTerminalWindow.cs`、`ExchangeInspectorWindow.cs`、`MiniTickerOverlay.cs` | 永久修复 |

### 5.2 关键实现要点

- **#1 页签隐藏与紧凑排布**：
  - `PhotonStockExchange` 新增 `DspCoreTabSurfacePatches`（`[HarmonyAfter("org.dspmodding.dspcore")]`），在 `UIReplicatorWindow`、`UIRecipePicker`、`UISignalPicker`、`UISignalTagPicker`、`UILootFilter` 隐藏 `dspcore-tab-market`（保留 `UIItemPicker` 以便筛选 `6008`/`6009`），并自带独立的 `DspCoreTabCompactor`。
  - `DSPMechanicalDawn` 在 `DspCoreTabPolicy` 新增 `CompactVisibleTabButtons`，使用 `ConditionalWeakTable<RectTransform, OriginalTabPosition>` 记录首次原始坐标，确保重复调用幂等；相关 `[HarmonyAfter]` 均覆盖 `org.dspmodding.dspcore` 与 `com.xcm.dsp.stockexchange`；`RecipeTabsPatches.cs` 补齐 `UIReplicatorWindow._OnOpen` 与 `OnTypeButtonClick` 的顺序约束。
- **#2 落格回退防抢占**：
  - `AssignFinalGridIndexes()` 预先收集 `reservedItemRaws` 与 `reservedRecipeRaws` 传给 `TryFindFallback`；`AssignItem` / `AssignRecipe` 保留 `HubRaw (2410)` 硬校验，将 `claimed.Contains(raw)` 改为走回退而非抛异常中断。
- **#3 原油井独立分散落位**：
  - 删除 `OilGroupSpreadInField`，新增 `HasOilLandClearance`（中心 + 8 方位 45° 干地环形校验）与 `BuildOilField`（3 口井各自独立落位，3 档递进放宽：`0.22 rad / 0.055 rad` → `0.15 rad / 0.035 rad` → `step*14 / 0`），避免丢井与碰撞。
- **#5 引力弹弓到达阈值修复与自动迁移**：
  - `ArriveThreshold` 下限由 `3000` 改为 `500`；`config.Bind` 默认改为 `DefaultArriveThreshold`（`1800`）；对存量配置 `8000` 自动迁移至 `1800` 并记日志。
- **#6 光子交易所 UI 修复**：
  - `StockTerminalWindow` 在 `_OnCreate`/`_OnOpen` 隐藏 `panel-bg/title-text`（不触碰 `ExchangeInspectorWindow`、`MiniTickerOverlay` 标题）。
  - `StockUi.AddText` 直接置 `t.material = null`，并新增 `StockUi.StripBloom(Component root)` 在三大窗口创建/打开及终端列表与页面刷新时清空残留 HDR 材质；`StockPalette` 亮色系微调防刺眼。

### 5.3 最新构建、双版本 IL 审计与 TEST2 部署（2027-01-01）

| 仓库 | 配置 | 结果 | 产物 | 大小 | SHA256 |
|---|---|---|---|---|---|
| DSPMechanicalDawn | Release | 0 Error / 0 Warning | `bin\Release\DSP-MechDawn.dll` | 1,340,416 B | `ABDB4C56F02F54CD454F8F0FC90BA484103E81D822977455192BA42538D56237` |
| PhotonStockExchange | Release | 0 Error / 0 Warning | `src\bin\Release\DSP-StockExchange.dll` | 129,536 B | `65D87DB28C7A10E6F30A724E839D5ED3E9E7EBF9716E88CEC58CFBCB9ACBB7D9` |

```text
AUDIT [MechDawn vs R2]       DSPCore=0.0.0.0 | missTypes=0 | missMethods=0 | missFields=0
AUDIT [MechDawn vs New]      DSPCore=0.3.0.0 | missTypes=0 | missMethods=0 | missFields=0
AUDIT [StockExchange vs R2]  DSPCore=0.0.0.0 | missTypes=0 | missMethods=0 | missFields=0
AUDIT [StockExchange vs New] DSPCore=0.3.0.0 | missTypes=0 | missMethods=0 | missFields=0
```

- 已部署至 `C:\Users\Administrator\AppData\Roaming\r2modmanPlus-local\DysonSphereProgram\profiles\TEST2\BepInEx\plugins\Star4wish-DSP_MechDawn\DSP-MechDawn\DSP-MechDawn.dll` 与 `Star4wish-PhotonStockExchange\DSP-StockExchange\DSP-StockExchange.dll`，SHA256 核对均 `MATCH=True`。

### 5.4 TEST2 第二轮实机回归修复（2027-01-01，永久修复项）

- **页签重叠修复（无状态锚点对重排）**：`DspCoreTabPolicy.cs` 与 `PhotonStockExchange/src/Patches.cs`（`DspCoreTabCompactor`）移除 `ConditionalWeakTable` 缓存与兄弟按钮扫描，改为与 `DSPCore.TabRuntime.BuildBindings` 完全一致的无状态锚点对公式（`TryGetAnchorPair` 取原生 `typeButton` 对，按 `anchor2 + (anchor2 - anchor1) * (k + 1)` 与 `b.data` 升序排列；无状态、两仓顺序无关、幂等）。
- **开局 7 条无科技（`Tech == 0`）配方自动解锁**：`Core/Injector.cs` 新增 `CollectStarterRecipeIds` 并在 `DisabledRecipeHistoryPatches` 挂 `GameHistoryData.SetForNewGame` Postfix 与 `AfterImport` 补解锁（不改动 `Configs.freeMode.recipes`，避免触发异常检测），覆盖熔炼页 5 条（`8096 陨铁熔炼`、`8097 单质铜熔炼`、`8141 分形硅提纯`、`8140 金伯利提碳`、`8200 分形硅玻璃`）及物品页 2 条（`8036`、`8098`）。`Handcraft` 属性保持 `GeneratedRecipes.cs` 原值未改动（`8140`/`8141`/`8200` 仍为 `Handcraft = false`）。

