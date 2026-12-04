# 物流总控面板 · 质量驱动器（#6）· 0.6.0 实现说明

> 目标（用户第 4 轮 #6）：删除 0.5.x 自建「质量驱动器」第 5 分页；复用原版**物流配送器（Dispenser）**机制
> 把质量驱动器（2706）作为配送器条目显示（物品格=驱动器当前货物）；点击定位；并修复「总控面板原版条目消失」回归。
> 范围：`DSPMechanicalDawn/Features/LogisticsPanel/`（本文件所在目录）。

## 1. 容器与反编译证据

| 项 | 位置（`Features/Worldgen/_scratch/GameFull.cs`） |
|---|---|
| 总控窗口 | `UIControlPanelWindow` L489595（`DetermineFilterResults` L490128） |
| 分页面板 | `UIControlPanelFilterPanel` L480007：`mainTypeButtons`、`OnMainTypeButtonClick`、`GetCurrentMainTabId` |
| 配送器条目 | `UIControlPanelDispenserEntry` L477568（`transitItemImage/transitItemText`=物品格、`dispenserIcon/NameText/IdText`、`OnSetTarget/_OnUpdate/isTargetDataValid`） |
| 条目池/结果 | `AddFilterResult(ref ControlPanelTarget,bool visible)` L490611；`ControlPanelTarget` L477468；`EControlPanelEntryType.Dispenser=5` |
| 点击定位参考 | 原版 `viewToTargetButton` 用 `UIRoot.instance.uiGame.globemap.MoveToViewTargetTwoStep`（L478018）；跨星球用 `PlayerNavigation.Navigate` |
| 打开入口 | `UIRoot.instance.uiGame.OpenControlPanelWindow()` L389274（仅测试钩子用） |

## 2. 实现（只读 Harmony 补丁，不改其它 MOD/Features/Data）

| 文件 | 职责 |
|---|---|
| `LogisticsPanelFeature.cs` | 特性入口：`Features/EnableLogisticsPanel`、`LogisticsPanelVerbose`；测试钩子 `AutoOpen/AutoSelectDispenserTab/AutoClickFirstDriver/AutoStartDelayFrames`（默认关） |
| `LogisticsPanelPatches.cs` | 10 处显式补丁：`DetermineFilterResults` 后置、`_OnOpen` 前缀、配送器条目 4 处（OnSetTarget/OnUnsetTarget/_OnUpdate/isTargetDataValid）、点击 3 处（基类 OnSelectButtonClick + view/fill 按钮）、`GameMain.FixedUpdate`（测试钩子） |
| `DispenserBridge.cs` | 注入伪配送器条目、条目显示（名字/目标塔/物品格=货物）、点击定位、0.5.x filter 污染清理、测试状态机 |

要点：
- **注入**：仅在 `filter.typeFilter & Dispenser(0x20)` 时，把 `MassDriverQuery.CollectAll(true)` 的每台 2706 作为
  `ControlPanelTarget(EObjectType.None, entityId, planetId, Dispenser)` 追加（反射调用私有 `AddFilterResult`）；其它分页完全不注入。
- **显示**：`OnSetTarget/_OnUpdate` 前缀接管（2706 没有 `DispenserComponent`，原版路径必 NPE）：`dispenserNameText`=「质量驱动器 #eid · 星球」、
  `dispenserIdText`=「目标：塔名/自动」、`transitItemImage/transitItemText`=**当前货物图标/数量**；电量/快递/警告组清空。
- **点击**：拦截 `OnSelectButtonClick` 等，直接定位（同星球用 `MoveToViewTargetTwoStep` 移相机 + `PlayerNavigation.Navigate`；跨星球建导航+地图指示器），
  不进入原版 dispenser inspector。
- **旧档/空列表**：无 2706 时 `Targets` 空、不注入，原版列表照常；所有补丁体 try/catch。

## 3. 回归修复（用户「总控面板里不显示物流塔等原版条目」）

- **原因（0.5.x）**：自建第 5 分页 `Activate` 把 `ControlPanelFilter.typeFilter` 写成未定义位 `0x80`，
  并随窗口 prefs（`SaveUIControlPanelWindowPrefs`）持久化；在 `_active` 仍为 true 的边界下 `_OnOpen` 复位未执行。
  此时原版 `DetermineFilterResults` 里 `hasStationType/hasDispenserType/hasMarkerType` 全 false → 只生成星球头、不生成任何子条目，
  看起来「物流塔/配送器/标记全没了」。
- **修复（0.6.0）**：① 彻底删除自建分页/克隆页签/`GetCurrentMainTabId` 后置/对 filter 的写入；
  ② `UIControlPanelWindow._OnOpen` 前缀 `SanitizeFilter`：若 `typeFilter` 含 `0x80` 或任何未知位（或为 0），复位为原版默认「星际物流」并记日志；幂等。
- **实机证据（首轮）**：`_analysis/v060/logistics/shots/panel-20261201-015129-04.png` —— 原版 4 分页与「星际物流」条目（天纪五-3号星：测试塔等）正常显示。

## 4. 验收（证据 `_analysis/v060/logistics/`）

- 构建：`_tooling/mechdawn-build.ps1 -Tag logistics2` → 0 错 0 警（DLL 约 685 KB）。
- 实机（TESTMD）：开面板 → 原版 4 分页正常、物流塔条目恢复（截图 04）；
  切「物流配送器」页 → 列表出现质量驱动器条目、物品格=当前货物图标/数量；
  点击条目 → 相机/导航定位（日志 `[物流面板] 已定位质量驱动器…`）；旧档不崩（TESTMD 即旧档）。
- 测试钩子：`AutoOpen` 在 `AutoStartDelayFrames` 后开面板；`AutoSelectDispenserTab` 依次切配送器页→原版第 1 页→配送器页；
  `AutoClickFirstDriver` 用 `ExecuteEvents.pointerClickHandler` 真实点击第一条驱动器（验证点击链路）。

## 5. 已知限制

- 注入条目追加在结果列表末尾（不再包一层星球分组头）；多驱动器按「目标塔/货物」在标题/物品格区分。
- 原版配送器的「补给/查看」按钮在驱动器条目上均改为「定位」（不做快递补给语义）。
- 列表排序/筛选（物品筛选、状态筛选、搜索）不影响注入条目（始终显示全部 2706）。
- 与 0.5.x 相比无兼容层：0.5.x 的自建分页已删除，升级后用户界面回到原版 4 分页 + 配送器页内的驱动器条目。
