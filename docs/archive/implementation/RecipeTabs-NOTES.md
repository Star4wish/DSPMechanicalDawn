# 配方页体系（0.5.0）：合成器 4 页签 + 机器选择器按类型页签

> 对应任务 task-11（用户第 3 轮 #4/#7/#8/#9/#15），口径见 `_analysis/v050/目标规格-20261129.md` §A/§B/§C。
> `GameFull.cs` 行号 = `DSPMechanicalDawn/Features/Worldgen/_scratch/GameFull.cs`（0.10.35 反编译）。

## 1. 一句话结论

- 合成器 `UIReplicatorWindow` 的 4 个页签**全部由本 MOD 自己填**（`RefreshRecipeIcons` 前缀接管），
  不再依赖 `GridIndex/1000` 的数据分页 → 才能表达「物品=制造台配方 / 建筑=只留建筑 / 熔炼=Type1+20 / 化工=Type2/3/5/8」。
- 机器选择器 `UIRecipePicker` 的页签集合**由机器可接受的配方类型决定**（`filter`），
  熔炉→熔炼、化工类→化工、制造台→物品+建筑、`filter==None`（6007 通用机）→全部 4 页签。
- 同一物品的多条配方按「解锁顺序」上下紧邻成组；112 格满时页内分页（◀ ▶ + 「第 X/Y 页」）。

## 2. 分类（互斥、无重复）

| 页 | 名称 | 判定 | 文件 |
|----|------|------|------|
| 1 | 物品 | `Type==Assemble(4)` 且产物**不是建筑**；其它未归类类型兜底（打日志） | `RecipeCategoryLayout.Classify` |
| 2 | 建筑 | 产物是建筑（`ItemProto.BuildIndex > 0` 或 `prefabDesc.isEntity`），任意 Type | 同上 |
| 3 | 熔炼 | `Type ∈ {Smelt(1), 元素熔炉(20)}` | 同上 |
| 4 | 化工 | `Type ∈ {Chemical(2), Refine(3), Particle(5), Fractionate(8)}` | 同上 |
| — | **排除** | `Exchange(6)` / `PhotonStore(7)` / `Research(15)`：**不进任何页签**（Lead 口径），启动 WARN 列出类型+配方 ID | `LogClassificationsOnce` |

> 重要实测：`ERecipeType` 的真实枚举是 `None=0, Smelt=1, Chemical=2, Refine=3, Assemble=4, Particle=5,
> Exchange=6, PhotonStore=7, Fractionate=8, Research=15` —— 规格初稿把 Fractionate 写成 7，7 其实是 PhotonStore，
> 已按实测值实现（Lead 已确认）。

## 3. 排序（§A）

1. 分组键 = 首产物物品 ID（`Results[0]`；无产物用 `-recipe.ID`）。
2. 解锁顺序 rank = `recipe.preTech?.ID ?? 0`（`RecipeProto.FindPreTech` 取「第一个 UnlockRecipes 含它的科技」）。
3. 组内：rank 升序，同 rank 用 `(GridIndex, ID)` 稳定升序 → 同物品多配方**上下紧邻**。
4. 组间：按组内最小 rank 升序，同 rank 用组内首条的 `(GridIndex, ID)`、再按组键。
5. 铺格 14×8=112（行优先），超出按页切片（跨页连续，`_subPage` 记忆每页签当前页）。

## 4. 合成器 UI（`RecipeTabUi` + `RecipeTabPageBar`）

- 页签按钮：原版 `typeButton1/2` 即「物品」「建筑」；克隆 `typeButton2` 两次得到「熔炼」（data=3）「化工」（data=4），
  位置按 `type2 - type1` 位移向量等距外推；文案走本地化，图标复用原版（熔炼=电弧熔炉图标、化工=化工厂图标，`RecipeCategoryLayout.Icon`）。
- `RefreshRecipeIcons` **前缀返回 false**：清空引擎数组后按分类清单铺当前页签（currentType 不在 1..4 时交回引擎，兼容其它 MOD 加页）。
- `OnTypeButtonClick` 后置：统一修正 4 个页签的高亮/`interactable`。
- `SetSelectedRecipe` 前缀：点击配方里的物品要跳转时，按「分类→页签→清单索引」定位并选中
  （原版按 GridIndex 千位切页，类型分页下必然失败）。
- 页内分页：页签右侧克隆 ◀ ▶ 与页码文本，单页时隐藏；`uipage <n>` 可程序化翻页。

## 5. 机器选择器 UI（`RecipePickerPageUi`）

| 机器 | filter | 页签 |
|------|--------|------|
| 电弧熔炉 56 / 位面熔炉 116 / 负熵熔炉 155 | 1 (Smelt) | 熔炼（Type=1） |
| 元素熔炉 2713 | 原始 20（被 `ElementFurnacePatches` 改写成 1） | 熔炼（**Type 1+20**） |
| 化工厂 22 / 量子化工厂 124 | 2 | 化工（本机 Type） |
| 原油精炼厂 15 | 3 | 化工（本机 Type） |
| 微型粒子对撞机 39 | 5 | 化工（本机 Type） |
| 分馏塔 110 | 8 | 化工（本机 Type） |
| 制造台 45/46/47/154 | 4 (Assemble) | 物品 + 建筑 |
| 分子装配枢纽 6007（DSP-MolecularHub） | **None**（`HubWindow.cs:954` 固定传 None） | 物品 + 建筑 + 熔炼 + 化工（全部 4 页签） |
| 未知类型（自定义建筑等） | 其它 | 全部（该 Type 单页） |

- 实现：`Popup` 前缀 Priority=300 捕获**原始** filter（早于 `ElementFurnacePatches` 的默认 400，所以 20 不会被漏掉）；
  `_OnOpen` 前缀重建页签并自动选「第一个有内容的页签」；`RefreshIcons` 前缀自渲染；`OnTypeButtonClick` 前缀接管。
- 页签按钮：隐藏原版两个按钮，用 `typeButton1` 克隆 N 个页签（等距），多页时再克隆 ◀ ▶ + 页码文本。
- 2713 已统一到本类：旧的「页①Smelt / 页②14 条专属」两页逻辑在 `ElementFurnacePickerLayer` 中**已停用**（该类只剩状态记录 + no-op）。
- `uipage/pickertab/pickerpage` 命令由 Lead 加进 DevConsole，调用本类/`RecipeTabUi` 的对应方法。

## 6. 已知行为（非缺陷）

- **6007 分子装配枢纽**：它的 `HubConst.IsRecipeTypeAllowed` 只放行自定义 Type>8（拒绝 None、Type≤8、Research），
  因此从「熔炼」页选中 **Type=20（元素熔炉专属）** 配方可被接受；选中物品/建筑/化工页的普通配方会被 hub 自己提示
  「分子装配枢纽不接受该类型配方」。按 Lead 口径保留 4 页签、不改 hub。
- `filter==None` 的通用选择器（其它 MOD 调 2 参 `Popup`）也会看到这 4 个页签 —— 这是本需求的预期行为。

## 7. 诊断命令

| 命令 | 实现 | 作用 |
|------|------|------|
| `tabs` | `RecipeTabUi.DiagnosePages()` | 4 页签条数/页内页摘要 |
| `dumptabs`（Lead 加） | `RecipeTabUi.DumpAll()` | 每页签逐槽清单 + ①跨页签重复 ②同产物是否相邻 ③rank 单调 三条检查 |
| `machinepicker`（Lead 加） | `RecipePickerPageUi.DumpMachines()` | 代表性机器 → filter → 页签数组 → 每页签配方数/首条 |
| `uitab <1..4>` | `RecipeTabUi.SelectPage` | 程序化切页签 |
| `uipage <n>`（Lead 加） | `RecipeTabUi.SelectSubPage` | 合成器页内翻页 |
| `pickertab <n>`（Lead 加） | `RecipePickerPageUi.SelectTab` | 选择器切页签 |
| `pickerpage <n>`（Lead 加） | `RecipePickerPageUi.SelectSubPage` | 选择器页内翻页 |
| `pickeropen <filter>` / `picker` / `pickerclose` / `jumptest <id>` / `recipepages` / `auditrecipes` | 0.4.x 已有 | 选择器/跳转/数据层诊断 |

## 8. 与其它 MOD / 特性关系

- `ElementFurnacePickerLayer`（本任务协调）：0.5.0 起 no-op，只保留 `FurnacePickerActive/CurrentPage` 状态与兼容方法签名；
  其旧的两页补位补丁已删除，避免与统一选择器抢 `UIRecipePicker.RefreshIcons/OnTypeButtonClick`。
- `ElementFurnacePatches`（含 filter 20→1 改写）不动：统一选择器在 Priority=300 的 Popup 前缀已先捕获原始 20。
- `DSP-MolecularHub`：只读它的 `Popup(...None)` 调用与接受白名单，不改其文件。
- 数据边界：本特性**不修改** `RecipeProto.GridIndex/Type`，分类/排序全部运行时计算 → 与数据层的格位改动解耦。

## 9. 残留风险

1. 排序 rank 用 `preTech.ID` 近似「解锁顺序」；同一科技内的多条配方靠 `(GridIndex, ID)` 稳定，可能与玩家实际解锁顺序略有差异（规格允许）。
2. 物品页兜底接受未知类型（规格要求 Exchange 等除外），若未来新增类型需回来看 `Classify`。
3. 页签/翻页按钮均为克隆原版按钮，位置依赖父节点无 `LayoutGroup` 强制排版（实机截图确认）。
4. 6007 的 hub 白名单行为见 §6（属 hub 自身策略）。

---

# 0.6.0 增补（task-19）：#3 同产物纵向成列 + #5 舰船移出建筑页

## A. #3 列布局（用户原话：所有同产物配方纵向排列；同一类别物品横向紧邻）

实现在 `RecipeCategoryLayout.BuildPagesFromRecipes`：

1. 每个**产物**一个分组（分组键 = 首产物物品 ID）；组内按解锁 rank（`preTech.ID`）升序**从上到下**；
2. 组从当前列的**第 0 行**开始纵向排列；组内超过 8 条时**换到下一列继续**（同组列相邻）；
3. 一页 14 列 × 8 行；列满 14 列换页；**组不跨页拆分**（本页剩余列放不下整组时整组换页，页尾留空列）；
4. 列顺序 = 族顺序 → 同族物品的列**横向紧邻**；同族内按组 rank 升序。

> 副作用（按规格必然）：单配方产物也各占一列（只填第 0 行），因此每页可见的**产物数**=14、总页数变多
> （e.g. 建筑页 ~86 个产物 = 约 7 页）。这是「列=产物、行=同产物变体」的表格化排版代价；
> 若要更紧凑，可后续加「同族单配方产物竖向堆叠」配置（本轮未实现，等 Lead 决策）。

诊断：`dumptabs` 按列输出（`列c: 族「X」产物 Y → 配方1 ↓ 配方2…`），并做 5 条检查：
①跨页签重复 ②同产物纵向同列 ③同族列相邻 ④rank 单调 ⑤建筑页无舰船。

## B. 类别（族）表（列顺序 = 下表顺序）

| 段 | 族 | 物品 ID |
|----|----|---------|
| 建筑 | 传送带族 | 2001,2002,2003 |
| 建筑 | 分拣器族 | 2011,2012,2013,2014 |
| 建筑 | 传送带附件族 | 2020,2030,2040,2313 |
| 建筑 | 物流仓储族 | 2101,2102,2106,2107,2103,2104,2105,2706 |
| 建筑 | 电力族 | 2201,2202,2212,2203,2204,2205,2211,2213,2206,2209,2208,2210,2710,2711 |
| 建筑 | 采集族 | 2301,2316,2306,2307 |
| 建筑 | 熔炉族 | 2302,2315,2319,2713 |
| 建筑 | 制造台族 | 2303,2304,2305,2318,2705 |
| 建筑 | 化工族 | 2308,2309,2317,2314,2310 |
| 建筑 | 发射族 | 2311,2312 |
| 建筑 | 研究/信标族 | 2901,2902,2401 |
| 建筑 | 防御族 | 3001–3010 |
| 建筑 | 地基/其它建筑族 | 1131,6007,6009 |
| 物品 | 基础部件族 | 1201–1211（齿轮/磁线圈/电动机/电磁涡轮/超级磁场环/粒子容器/引力透镜/翘曲器…） |
| 物品 | 电子元件族 | 1301–1305 |
| 物品 | 引擎/机械族 | 1401–1407 |
| 物品 | 星舰组件族 | 1501–1503 |
| 物品 | 弹药族 | 1128,1129,1130,1601–1613 |
| 物品 | 燃料棒族 | 1801–1804 |
| 物品 | 高级材料族 | 1125,1126,1127,1141,1142,1143 |
| 物品 | 物流舰船族 | 5001,5002,5003（物流运输机/太空运输船/配送运输机） |
| 物品 | 战斗舰船族 | 5101–5103,5111,5112（无人机/战斗机） |
| 物品 | 特殊部件族 | 5201–5206 |
| 物品 | 机械黎明材料族 | 6100–6197 |

**兜底规则**（表里没列出的）：建筑产物按 `BuildIndex/100`（建造菜单分类）、其它按物品 ID 百位段
（`FamilyKey` 里 `FallbackFamilyBase + key`），排在显式族之后。

## C. #5 建筑判定修正（舰船/无人机/弹药不再进建筑页）

- **旧判据（0.5.1，误判根因）**：`item.BuildIndex > 0 || item.IsEntity` —— 舰船/无人机/弹药的 `IsEntity=true`
  （它们是实体），因此被判成建筑进入建筑页。
- **新判据**：`item.IsEntity && item.CanBuild && item.BuildIndex > 0 && prefabDesc.hasBuildCollider && !IsVehicleItem`
  （引擎自己判断「手持可建造」就是 `handItem.IsEntity && handItem.CanBuild`，GameFull.cs:142975），
  并且显式排除载具 ID 段 `5001–5003 / 5101–5112 / 5201–5206`。
- 加载时日志打印「#5 建筑判定修正：旧判据产物 X → 新判据 Y；移出建筑页 Z 个」+ 每个移出物品的
  `IsEntity/CanBuild/BuildIndex/hasBuildCollider`，可直接作为修正前后差异表证据。

---

# 0.17.0 增补（WP4）：4 页签收敛、过滤器同步与缓存保护

- **4 页签收敛**：合成器最终为 `[物品]` / `[建筑]` / `[熔炼]` / `[化工]`。物品/建筑配方页回归原版 `TabSlot.Vanilla(1)` / `TabSlot.Vanilla(2)`，原版 `typeButton1/typeButton2` 不再被本 MOD 改写（`DspCoreTabPolicy` 只在对应窗口保留/隐藏 DSPCore 自定义按钮）；`[熔炼]` / `[化工]` 由 DSPCore 自定义页签承载。
- **仅 3 次 `Mod.RegisterTab`**：`mechdawn.recipe.smelt`、`mechdawn.recipe.chemical`、`mechdawn.item-picker.items`；原 `mechdawn.recipe.items` / `mechdawn.recipe.buildings` 已取消。
- **过滤器 1:1 同步**：物品选择器 `[建筑]` 页 71 条 = 63 原版 + 7 MOD 建筑 + 6007；`[机械黎明]` 页 81 种材料。`IsModItem` 修复为 `id == 6011 || (id >= 6100 && id <= 6299)`，补回 `6011` 与 `6201–6210`。
- **缓存保护**：`GridLayoutAllocator.VerifyAndEnforceAfterLoad()` 在 PostLoad 末尾复核并恢复被旧缓存（如 `LDBTool.CustomGridIndex.cfg`）改写的 GridIndex，并保护 6007/163 的 2410 格；进游戏前仍需清理旧缓存（说明见 0.17.0 基线 §6）。
- 以上口径取代本文 0.5.0–0.6.0 中「物品/建筑为自定义页签」「克隆并改写 typeButton1/2」的描述；旧文保留作历史记录。
- **2026-12-29 配方选择器页签隔离修复**：`Features/RecipeTabs/DspCoreTabPolicy.cs` 补齐 `DspCoreTabSurfacePatches` 缺失的类级 `[HarmonyPatch]`（此前 `harmony.PatchAll` 跳过整类），并补充 `UIRecipePicker._OnOpen`（`RecipePickerOpened`）与 `UIRecipePicker.OnTypeButtonClick`（`RecipePickerClicked`）两个 `[HarmonyPostfix][HarmonyAfter(DspCoreTabPolicy.DspCoreHarmonyId)]` 守卫，调用 `DspCoreTabPolicy.ShowOnly(__instance, RecipeTabsFeature.TabIdSmelt, RecipeTabsFeature.TabIdChemical)`，确保配方选择器隐藏 `mechdawn.item-picker.items`（「机械黎明」）页签而物品选择器 `UIItemPicker` 侧保持可见不受影响。已通过 Release 构建（0 Error / 0 Warning）与 Harmony 反射自检（8/8 目标方法解析通过），待下次进游戏目视复核。
