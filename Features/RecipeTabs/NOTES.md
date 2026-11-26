# 配方页 / 配方选择器修复（task-5，用户第 2 轮反馈 1/2/3/4/5/9）

> 本文记录「4 页签 + 机器选择器类型单页」的实现口径、根因证据与实机验证命令。
> `GameFull.cs` 行号 = `DSPMechanicalDawn/Features/Worldgen/_scratch/GameFull.cs`（0.10.35 反编译）。

## 1. 结论（先看这段）

| 反馈项 | 根因 | 修复 | 状态 |
|--------|------|------|------|
| 1 熔炼页只在合成器出现，机器选择器只有物品/建筑两页 | `UIRecipePicker.RefreshIcons` 只按 `GridIndex/1000 == currentType`（1/2）落格（:435189-435195）；MOD 配方被移出原版 1/2 页后，引擎一条都看不到 | 新增 `Features/RecipePicker/RecipePickerPageUi.cs`：`filter != None` 时接管 `RefreshIcons`，忽略 GridIndex 页号，按「该类型全部已解锁配方」112 格/页顺序铺满；`typeButton1/2` 复用为上一页/下一页（装得下 = 单页，即用户决策 Q4） | 待实机 PASS/FAIL |
| 2 熔炼页没收全「冶炼设备」类型配方、部分仍在物品页 | 页内容只按 `GridIndex` 槽位推导，漏格/错格 | 第 3 页改为**顺序铺**分类器清单：`Type ∈ {Smelt(1), 元素熔炉(20)} 且 GridIndex >= 1101`（`SmeltRecipeClassifier.CollectSmelt`） | 同上 |
| 3 建筑页第一行物品被挪位 | `Data/GeneratedRecipes.cs` 的 `Edits` 把 8 条原版冶炼配方（1/2/3/4/17/34/59/65）改 Type=20 并放到 **GridIndex 2101–2108**；而原版建筑页首行 2101–2108 是 8 座电力建筑（电力感应塔8/无线输电塔13/风力涡轮机7/太阳能板67/火力发电厂64/地热发电站118/裂变重水堆113/同位素温差发电机752），2109/2110 是射线接收站72/人造恒星43。引擎按 `dataArray` 顺序写格 → MOD 覆盖原版 | 数据层把 8 条 Edits 与 46163/46164 全部移出 2101–2110（Lead 决策）；UI 层**第 1/2 页不再清格/挪位**（旧 `RemoveSmeltFromPage` 已删除） | 同上 |
| 4 点击配方里的物品（如混凝土里的水泥）跳不到该物品配方 | 原版 `SetSelectedRecipe` 走 `OnTypeButtonClick(GridIndex/1000)` 再按 GridIndex 反算槽位读 `recipeProtoArray[num4]`（:522473-522504）；目标在自定义页（3xxx/4xxx）时页号算成 3/4、槽位算不出来 → 选中失败 | `RecipeTabsPatches.RecipeTabsSelectRecipePatch` 前缀：目标属「熔炼/制造」页时直接切页 + 按清单索引 `SetSelectedRecipeIndex` 选中（issue 4） | 同上 |
| 5 熔炼页与物品页重复 | 同上（清格只清自己算出的槽位，漏掉的仍在原页） | 第 1/2 页完全不动 + 数据层移出 MOD 配方 ⇒ 同一 `RecipeProto` 不可能同时出现在两页；`tabs` 命令内置跨页重复检测 | 同上 |
| 9 相当一部分原版物品配方消失 | ① 上述 2101–2110 覆盖（10 座原版建筑）；② 若 MOD 新配方与其它原版格重合，引擎同格后者覆盖 | 数据层把全部 MOD 配方移出原版 1/2 页（Type∈{1,20}→3xxx，其它→4xxx）；UI 层 `auditrecipes` 出全量撞格清单供核对 | 同上 |

## 2. 4 页签口径（Lead 定案）

| 页 | 名称 | 内容 | 实现者 |
|----|------|------|--------|
| 1 | 物品 | **原版**配方（GridIndex 11xx–16xx） | 引擎原样填，本 MOD 不碰 |
| 2 | 建筑 | **原版**配方（GridIndex 21xx–2xxx） | 引擎原样填，本 MOD 不碰 |
| 3 | 熔炼 | `Type ∈ {1,20}` 且 `GridIndex >= 1101`（原版 8 条 + MOD 冶炼） | `RecipeTabUi` 顺序铺格 |
| 4 | 制造 | 本 MOD 配方（运行期 ID 8001–8999）中 `Type ∉ {1,20}` | `RecipeTabUi` 顺序铺格 |

- 页签按钮：`_OnCreate` 后克隆 `typeButton2` 两次（data=3/4），文案「熔炼」「制造」，位置按 `type1→type2` 位移向量等距外推；无新美术资源。
- 单页上限 112 格（14×8）。当前熔炼 76 条、制造约 90 条，均单页装得下；超限时只显示前 112 条并 WARN（`tabs` 命令可看完整清单）。
- 按钮高亮：`OnTypeButtonClick` 后置统一修 4 个按钮（原方法只认 1/2）。

## 3. 机器选择器（UIRecipePicker）口径

- **普通机器**（`Popup(... , ERecipeType)` 原始 filter ≠ 0 且 ≠ 20）：`RecipePickerPageUi` 接管
  `RefreshIcons` / `OnTypeButtonClick` / `_OnOpen`，忽略 GridIndex 千位，按该 filter 类型全部已解锁配方
  112 格/页顺序铺；`typeButton1/2` = 上一页/下一页（`interactable` 按可用性置灰，不参与「高亮选中」语义）。
- **2713 元素熔炉**（原始 filter == 20）：**完全不接管**，交给 `ElementFurnacePickerLayer`
  （页①全部 Smelt / 页②14 条 Type=20 专属，由 Lead 改成不依赖 GridIndex 页号）。
  判定用 Lead 提供的 `ElementFurnacePickerLayer.FurnacePickerActive`（Popup 前缀优先级 300 早于
  `ElementFurnacePatches` 的默认 400，能看到原始值 20）。
- `filter == None`（2 参 `Popup`，其它 MOD 的通用选择器）：不接管，保持原版。

## 4. 诊断命令（DevConsole，`BepInEx\plugins\DSP-MechDawn\_dev\devcmd.txt`）

| 命令 | 作用 | 输出 |
|------|------|------|
| `recipepages` | 合成器第 1/2/3/4 页逐槽 dump + 数据层页分布 + GridIndex 撞格（谁赢谁被盖）+ 「本应显示却缺失」清单 | `_dev\recipepages.txt` |
| `auditrecipes` | 全量配方审计：不可显示（GridIndex<1101）/ 撞格组 / 页分布 / 不可达页配方 | `_dev\auditrecipes.txt` |
| `tabs` | 程序化逐页刷新并 dump 4 页（含跨页重复检测） | `_dev\tabs_dump.txt` + devout 摘要 |
| `smelt` | 熔炼/制造两页清单条数与会话内 ID | devout |
| `picker` | 选择器接管状态 + 当前页配方 + 该 filter 下不可达配方 | devout |
| `pickeropen [filter]` | 程序化打开选择器（默认 filter=1 Smelt），配合 `shot` 截图 | devout |
| `pickerclose` | 关闭选择器 | devout |
| `jumptest <recipeId>` | 复现「点击配方里的物品跳转」：`SetSelectedRecipe(id)` 后打印 currentType / mouseRecipeIndex / selectedRecipe（PASS/FAIL） | devout |
| `unlockalltech` | 解锁 LDB 全部科技（验收用，仅测试档） | devout |

## 5. 实机验证脚本（自建档，勿碰受保护存档）

```
devcmd:
newgame 7777 64 1          # 6 轨、64 星、1x 资源
save _ui_test              # 落正常 Save 目录
unlockalltech
openui replicator
tabs
recipepages
auditrecipes
shot <_analysis\ui-fix\shots\replicator.png>
pickeropen 1
picker
shot <_analysis\ui-fix\shots\picker_smelt.png>
pickerclose
jumptest <水泥配方 ID>
smelt
```
重启后自动读档：`BepInEx\config\org.xcm.dsp.mechdawn.cfg` → `[Dev] AutoLoadSave=_ui_test`。

## 6. 与其它 MOD/特性的关系

- `ElementFurnacePickerLayer`：同 `UIRecipePicker` 挂点多，用 `FurnacePickerActive` 隔离，互不覆盖（本类在其页面判定为 true 时全部 prefix 直接放行）。
- `DSP-RecipeSlots` / `GenesisBook`：本实现不依赖它们的改动；`GridIndex` 语义只作为排序键读取，不改任何配方数据。
- 数据边界：本特性**不修改** `RecipeProto.GridIndex/Type`，只读；因此与数据层队友的重映射完全解耦。

## 7. 残留风险

1. 第 3/4 页超 112 条时只显示前 112（当前 76 / ~90，未触发；`tabs`/`smelt` 会 WARN）。
2. 页签克隆按钮的 `localPosition` 依赖父节点没有 `LayoutGroup` 强制排版；实机截图确认。
3. `UIRecipePicker.typeButton1/2` 的原有文案（数字/图标）未改，只在多页时作为上/下页可用；单页时全部置灰。
4. 若其它 MOD 直接调 `UIRecipePicker.Popup(..., filter)` 且期望原版按页过滤语义，会看到「该类型全部配方」（这是本需求的预期行为）。
