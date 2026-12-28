# 《机械黎明》DSP MOD v0.16.0 实机部署验收报告

- 验收时间：2026-12-28 02:37–02:53（+08:00）
- 工作根：`C:\WorkWork\DSP MOD`
- 游戏目录：`C:\Games\Steam\steamapps\common\Dyson Sphere Program`
- 验收代理：live-tester
- 独占锁 tag：`mechdawn-v3-live-20261228`（验收结束已删除锁文件）
- 结论：**部署、启动、新档数据、世界生成删矿、弹弓配置/同星系目标/报价、2713/2705 基础功耗、文案均通过实机验收**。旧档 `TESTMD` 回归**未按预期**：该存档自带 `MDWG` 世界生成标记，读档时过滤被激活（详见 §10），加载本身成功且无 Mechanical Dawn 错误。可选的 UI 截图、2705 线性缩放高等级实测、弹弓蓄能/发射/实际扣电未执行或未验证。
- 测试后已恢复：两份 cfg 已从备份还原（`SlingshotPowerGW` 恢复为 **1**、DspBridge `AutoLoadSave = test_disp_v21`）；游戏已关闭，无 DSPGAME / icarus-ii-sidecar 残留，runtime.json 已删除。

## 0. 结果速查

| 验收项 | 结果 | 摘要 |
|---|---|---|
| 安全独占与启停 | PASS | 启动前无 DSPGAME；抢锁成功；全程仅用 `dev-loop.ps1`；两次启停均干净 |
| 备份/配置/部署 | PASS | cfg 已备份；测试用 `SlingshotPowerGW=0.8`、DevConsole 有效；DLL 哈希一致；Resources 128/128 一致 |
| 版本与注册计数 | PASS | Mechanical Dawn 0.16.0 + DSPCore 0.3.0；材料 81/81、建筑 11/11、配方 180/180、科技 49/49、原版配方编辑 19/19 |
| 矩阵/落格/本地化 | PASS | 6011 矩阵槽 6/总数 7；GridIndex 物品 92/92、配方 175/175、越界/错配/重复 0；本地化缺译 0 |
| NonProductive | PASS | 日志 10/10 条；导出 10 条目标配方 `nonProductive=true`（全表共 15 条，含 5 条原版） |
| 图标自检 | PASS | 物品 81/81、科技 44/44；缺图 16 个沿用原版；无报错 |
| 新档开档 | PASS | `newgame 20261228` 执行成功；`gameLoaded=true`；seed=20261228 / 64 星 |
| 物品 6011 / 6201–6210 | PASS | 11 个物品全部存在，中文名/中文描述，6011 Type=Matrix(11)、图标 t-matrix |
| 配方 27/55/75/102/8056/8120/8187/8201/8219/8220–8252 | PASS | 逐个字段核对通过；8252 Type=Research(15)、hand=true、grid=5403 |
| 科技 1984/1930/1942/1920/1923/1924/1961/1985–1989 | PASS | Items/Pts/Hash/Pre/Unlock 与方案一致；1974 Pre 也含 1988 |
| 母星系删矿 101/104/105/106 | PASS | 运行时工厂残留禁产矿均为 0；103 保留 6 类珍奇矿 14 组、无 1004 |
| 外星系 203 | PASS | `母星系=否 生效禁产=无`；保留 1004 钛等普通矿 21 组/363 细胞 |
| 弹弓 0.8 GW/同星系目标 | PASS | `PowerGW=0.8`；目标列表含本星系 Sartan 并按距离列出 104/101/102/106/105；105 报价 117.98 MJ / 39.3 MW |
| 弹弓蓄能/发射/扣电 | 未验证 | 新建 2715 为孤立建筑，能量校验提示“未接入任何电网节点”；仅验证了报价与目标合法性 |
| 2713 功耗 | PASS | `game_get_entity`：workKw=5400（5.4 MW）、idleKw=240（240 kW）；日志 `workEnergyPerTick=90000 / idle=4000` |
| 2705 基础功耗 | PASS | `workKw=20000`（20 MW）、`idleKw=2000`（2 MW）；日志 1982 等级 0 → 333333/tick、待机 33333/tick |
| 2705 线性缩放（1982 高等级/增产剂） | 未验证 | 仅确认基础 20 MW 与代码/日志的线性规则；未升科技实测 |
| 文案与本地化 | PASS | `tr` 全部解析中文；无 Missing localization / `localization.language.incomplete`；未切英文实机核验 |
| 稳定性和异常 | PASS | 新档运行到 tick 17139+，无 Mechanical Dawn Exception；Error 均为外部组件；有 5 条非阻塞 Warning |
| 旧档 TESTMD | 未按预期 | 加载成功、无 MOD 错误；但 TESTMD 自带 MDWG 标记，`veins` 显示“过滤=生效”、PASS，不是“旧档过滤未生效” |
| 收尾 | PASS | 已关游戏、无 sidecar、cfg 恢复且哈希一致、锁释放 |

## 1. 安全独占与启停

- 开工前检查：`Get-Process DSPGAME,icarus-ii-sidecar` 均无进程；`_tooling\game-lock.txt` 不存在。
- 抢占锁：写入 `mechdawn-v3-live-20261228`，sleep 2s 后回读一致；再次确认无 DSPGAME。
- 启动只使用：
  `dev-loop.ps1 -Mode up -LoadSave none -Background -TimeoutSec 300`
  - 结果：`ready after 53s: port 17890 pid 14620 gameLoaded=False`（主菜单，未自动读档）。
  - Token 未写入报告；`/health` 返回 `status=ok, pid=14620, gameLoaded=false`。
- 新档验收结束后：`dev-loop.ps1 -Mode down` → `OK game stopped`，归档 final log；无进程与 runtime.json。
- 旧档回归结束后：`dev-loop.ps1 -Mode down` → `OK game stopped`；无 DSPGAME / icarus-ii-sidecar；runtime.json 不存在；锁已删除。
- 未用 r2modman Start modded，未修改 MOD 源码，未保存任何玩家正式存档。

## 2. 配置、备份与部署

### 2.1 备份
- `backup\org.xcm.dsp.mechdawn.cfg.bak`（20,961 B）
- `backup\org.yourname.dspbridge.cfg.bak`（2,273 B）

### 2.2 测试前修改
- MechDawn cfg（UTF-8 无 BOM，首字节 `23 23 20`）：
  - `SlingshotPowerGW = 0.8`
  - `AutoLoadSave = `（空）
  - `AutoTestScript = `（空）
  - `EnableDevConsole = true`
  - `DevDir = `（空）
  - 其余键与 section 保留；启动前后检查无重复 `[section]`。
- DspBridge cfg：`AllowWrites = false`；启动参数 `-LoadSave none` 将 `AutoLoadSave` 清空。
- 启动后实际值核对：`SlingshotPowerGW = 0.8`、`AllowWrites = false`、`AutoLoadSave = `、`EnableDevConsole = true`、`DevDir = `。
- 测试用两份 cfg 原文保存于 `config_used_during_test\`。

### 2.3 部署
- 复制 `bin\Release\DSP-MechDawn.dll`、`manifest.json`、`Resources\*` 到 `BepInEx\plugins\DSP-MechDawn\`，保留 `_dev`。
- DLL 哈希：
  - 发布版：`4B5D0DC2F2B07807BB2CA72ABB9BB874117D0A906BEF7709C3AD27612C93B313`
  - 部署版：`4B5D0DC2F2B07807BB2CA72ABB9BB874117D0A906BEF7709C3AD27612C93B313`
  - 一致；`manifest.json` version=0.16.0。
- Resources：源目录/部署目录均 128 个文件，相对路径+长度逐一比较一致。
- 证据：`deploy-verify.txt`、`config_used_during_test\`、日志 `LogOutput_startup.log`。

### 2.4 收尾恢复
- 已用备份覆盖还原两份 cfg，SHA256 与备份逐一相同：
  - `org.xcm.dsp.mechdawn.cfg` SHA256 `9922C89E...D75286DB`，**`SlingshotPowerGW = 1`（原始值）**
  - `org.yourname.dspbridge.cfg` SHA256 `07E434F3...C742A7C`，`AllowWrites = false`、`AutoLoadSave = test_disp_v21`
- 因此后续复验需重新设置 `SlingshotPowerGW = 0.8`；备份与测试期间 cfg 均已留档。

## 3. 启动日志验收（主菜单 + 进新档）

### 3.1 版本与加载
```
[Info   :   BepInEx] Loading [Mechanical Dawn 0.16.0]
[Info   :   BepInEx] Loading [DSPCore 0.3.0]
[Info   :Mechanical Dawn] Mechanical Dawn 0.16.0 loading on DSPCore 0.3.0... | 路径=C:/Games/Steam/steamapps/common/Dyson Sphere Program/BepInEx/plugins/DSP-MechDawn
```
- Mechanical Dawn 与 DSPCore 无 `Could not load` / 绑定失败。
- 外部项（非本 MOD）：`[Error : BepInEx] Could not load [BuildBarTool_RebindBuildBarCompat 0.1.0]`（缺 `org.kremnev8.plugin.RebindBuildBar`）；Icarus II 侧车 EPERM 错误。

### 3.2 矩阵、注册计数、落格、NonProductive（进新档后输出）
```
[Info   :Mechanical Dawn] [DSPCore/矩阵] 6011 化工矩阵已登记：矩阵槽 6，矩阵总数 7。
[Info   :Mechanical Dawn] [DSPCore/Injector] 材料注册完成：81/81（其中研究矩阵 1 个；6011=CloneItem(6003)/EItemType.Matrix）
[Info   :Mechanical Dawn] [DSPCore/Injector] 建筑注册完成：11/11（DSPCore CloneBuilding 深克隆模型；2715 共享原版模型 72；旧档兼容壳 4 个）
[Info   :Mechanical Dawn] [DSPCore/Injector] 配方注册完成：新增 180/180（DSPCore 原生多产物/宽输入投影；本 MOD 不再依赖 DSP-RecipeSlots）
[Info   :Mechanical Dawn] [DSPCore/Injector] 科技注册完成：49/49
[Info   :Mechanical Dawn] [DSPCore/Injector] 原版配方编辑完成：19/19
[Info   :Mechanical Dawn] [DSPCore/Injector] 配方标志回填完成：新配方类型/手搓 180/180；防永动机 NonProductive=true 实际设置 10 条、原已为 true 0 条、找到 10/10 条
[Info   :Mechanical Dawn] [DSPCore/GridIndex] 最终落格校验 PASS：物品 92/92、启用配方 175/175；越界0、页签错配0、涉及本MOD的重复0；外部原有重复组(未参与本MOD)=0；preferred避让 物品0/配方0；未入页：Research排除1 / 已停用4。
```
- 矩阵/注册计数在**进入新档后**才出现；主菜单阶段仅见 `[DSPCore/矩阵]` 等 startup 日志。
- 全部日志中 `proto.gridIndex.duplicate` = 0、`proto.gridIndex.tabMissing` = 0。
- `localization.language.incomplete` = 0；`Missing localization` / `找不到本地化` = 0。
- 6011 图标/描述：`item 6011` 输出 `icon=Icons/ItemRecipe/t-matrix`、`name=化工矩阵`、`desc=MechDawn_Item_6011_Desc`；`tr MechDawn_Item_6011_Desc/Name` 解析为完整中文。

### 3.3 图标自检
```
[Info   :Mechanical Dawn] [图标] 自定义图标已应用：物品 81 个 / 科技 44 个 / 配方 180 个 / 原版复用物品 2 个 / 矿脉 1 条；缺图 16 个（缺图沿用原版）。
[Info   :Mechanical Dawn] [DSPCore/Injector] DSPCore 图标自检 PASS：物品 81/81、科技 44/44 均为独立自定义 PNG 精灵；LDB 最终精灵名 item_* 物品 83 个（含原版复用位）、tech_* 科技 44 个。
```
- 实际自检计数为物品 81/81、科技 44/44（非 92/92）；另有 16 个缺图沿用原版，无报错。未做 UI 目视截图。

### 3.4 Worldgen 删矿表安装日志
```
[Info   :Mechanical Dawn] [Worldgen] 固定出生星系删矿表（§1.2）：行星101 禁{1004}；行星104 禁{1003,1004,1006}；行星105 禁{1003,1004}；行星106 禁{1004}；出生恒星系（galaxy.birthStarId 所属星系，含卫星/非常规行星）全部行星兜底禁{1004}（外星系普通矿脉不动）
```
- 工厂加载日志（101/104/105/106/203）与 103 注入日志见 §5 与 `logs\LogOutput_newgame_final.log`。

### 3.5 本地化/文案 PASS 关键输出
- `item 1002`：
  - 原始字段：`Name=铜矿 name=单质铜 desc=I铜矿 ... miningFrom=MechDawn_CopperVein_Rare`（完整输出见 `devout\static_checks.txt`）。
  - 日志：
    - `[原版物品语义] 物品来源（FinalFixes）1002：键「铜矿脉」→「MechDawn_CopperVein_Rare」；显示「黄铜矿脉」→「单质铜脉（珍奇）」... [自检] PASS`
    - `[原版物品语义] 物品来源（PostLoad）1002：键「MechDawn_CopperVein_Rare」→「MechDawn_CopperVein_Rare」；显示「MechDawn_CopperVein_Rare」→「单质铜脉（珍奇）」... [自检] PASS`
  - `tr MechDawn_CopperVein_Rare` → 「单质铜脉（珍奇）」。
- `tr` 批量解析（原文见 `devout\localization_tr.txt`）：
  - `MechDawn_Recipe_Edit_27_Name` → 结构矩阵（黄糖）
  - `MechDawn_Recipe_Edit_75_Name` → 宇宙矩阵（白糖）
  - `MechDawn_Recipe_Edit_102_Name` → 引力矩阵（绿糖）
  - `MechDawn_Recipe_46056_Name` → 四氯化钛还原
  - `MechDawn_Recipe_46063_Name` → 接触法制硫酸
  - `MechDawn_Recipe_46201_Name` → 尾矿压砖
  - `MechDawn_Recipe_46252_Name` → 化工矩阵（橙糖）
  - `MechDawn_Tech_1930_Name` → 区熔提纯；`1984` → 引力弹弓；`1942` → 高熵合金；`1985` → 氯碱工业；`1989` → 化工矩阵（橙糖）
  - `MechDawn_Item_6201_Name` → 卤水；`2713` → 元素熔炉；`2705` → 物质重组炉
  - `MechDawn_Tech_1984_Desc` → 完整中文描述
- HTTP 导出中指定配方/科技 name/description 也均为中文（`http\recipes_raw.json`、`http\techs_raw.json`）。

## 4. 新档与数据核对

### 4.1 开新档
- 写 `_dev\devcmd.txt`：`newgame 20261228`，执行时间 2026-12-28 02:40:57；文件被消费删除。
- `devout.txt` 输出：
  - `当前已在一局游戏中；newgame 会 EndGame 后重开...`
  - `开新档：seed=20261228 starCount=64 resourceMultiplier=1x（algo=20200403）→ StartGameSkipPrologue`
- `/health` 变为 `gameLoaded=true`；后续进档生成日志完整。
- 证据：`devout\newgame_result.txt`、`http\health_after_newgame.json`、`logs\LogOutput_after_newgame.log`。

### 4.2 物品（HTTP `game_export_prototypes set=items`，total=270、done=true、locale=zh-CN）
- `6011`：`name=化工矩阵`、`type=11`（EItemType.Matrix）、`gridIndex=8502`、`iconTag=md6011`、`icon= Icons/ItemRecipe/t-matrix`（来自 `item 6011`），`productive=true`，描述为中文。
- `6201–6210` 全部存在且名称正确：卤水、氯气、氯化氢、烧碱、乙烯、环氧乙烷、过氧化氢、三氯氢硅、石脑油、对二甲苯。
- `1002`：`name=单质铜`，描述为中文；`miningFrom` 原始 key 与解析值见 §3.5。
- 6011/6201 描述长度 73/63，HTTP 导出均为完整中文，不是 `MechDawn_*` 裸 key。
- 证据：`http\items_raw.json`、`devout\static_checks.txt`。

### 4.3 配方（`set=recipes`，total=344、done=true）

| ID | 名称 | Type | Hand | 时间 tick | 输入 | 输出 | 结论 |
|---:|---|---:|---|---:|---|---|---|
| 27 | 结构矩阵（黄糖） | 15 | true | 480 | 1112×1 + 1117×1 | 6003×1 | PASS（输入 [1112,1117]/[1,1]） |
| 55 | 信息矩阵（紫糖） | 15 | true | 600 | 1303×2 + 1402×1 + 6166×1 | 6004×1 | PASS（含 6166） |
| 75 | 宇宙矩阵（白糖） | 15 | false | 900 | 6001+6002+6003+6011+6004+6005+1122（各 1） | 6006×1 | PASS（7 项，含 6011） |
| 102 | 引力矩阵（绿糖） | 15 | true | 1440 | 1209×1 + 1305×1 + 6168×1 | 6005×2 | PASS（含 6168） |
| 8056 | 四氯化钛还原 | 1 | false | 240 | 6154×2 | 1106×2 | PASS |
| 8201 | 尾矿压砖 | 4 | false | 120 | 6117×2 | 1108×2 | PASS |
| 8219 | 引力弹弓 | 4 | false | 1200 | 1103×50 + 1101×80 + 1202×40 + 1203×20 + 1110×40 | 2715×1 | PASS（无 2311） |
| 8187 | 质量驱动器 | 4 | false | 1200 | 1103×100 + 1101×100 + 1301×60 + 1205×20 + 1110×60 | 2706×1 | PASS（仅一份 1103×100） |
| 8252 | 化工矩阵（橙糖） | 15 | true | 600 | 6123×1 + 6206×2 + 6204×1 | 6011×1 | PASS（GridIndex=5403 > 0，来自 DevConsole） |

- 8220–8252 全部存在，无缺失。
- 8120 的解锁科技通过科技表搜索为 **1967**（`8120 unlocked by tech(s): 1967`）。
- 额外确认：`recipe 8020` 实际是「电解沉积」（6107×3→1104×2），任务中“尾矿压砖 8201”对应 8201，正确；未发现 8201 异常。
- 配方导出不含 `gridIndex` 字段；8252 的 GridIndex 由 DevConsole `recipe 8252` 得到 `grid=5403`。
- 证据：`http\recipes_raw.json`、`http\techs_raw.json`、`devout\static_checks.txt`。

### 4.4 科技（`set=techs`，total=366、done=true）

| ID | 名称 | Items | ItemPoints | HashNeeded | Pre | Unlock | 结论 |
|---:|---|---|---|---:|---|---|---|
| 1984 | 引力弹弓 | [6001,6002] | [20,20] | 48000 | [2102] | [8219] | PASS |
| 1930 | 区熔提纯 | [6001,6002,6003,6011] | [10,10,10,10] | 108000 | [1923] | [8025,8075] | PASS |
| 1942 | 高熵合金 | [6001,6002,6003,6004,6011] | [10,10,10,10,10] | 180000 | [1932] | [8078] | PASS |
| 1920 | 湿法冶金 | [6001,6002,6003] | [12,12,12] | 180000 | [1913] | [8018] | PASS（Pre 仅 1913） |
| 1923 | 多晶硅 | [6001,6002,6003] | [12,12,12] | 200000 | [1920,1985] | [8024,8027,8244] | PASS（含 8244） |
| 1924 | 直接还原 | [6001,6002,6003,6011] | [10,10,10,10] | 200000 | [1910,1989] | [8008,8009] | PASS（Pre 含 1989） |
| 1961 | 铸石与矿棉 | [6001,6002,6003,6011] | [10,10,10,10] | 200000 | [1960,1989] | [8102,8103,8104] | PASS（Pre 含 1989） |
| 1985 | 氯碱工业 | [6001,6002,6003] | [12,12,12] | 72000 | [1906,1912] | [8232,8233,8234,8235,8236] | PASS |
| 1986 | 现代炼化与烯烃 | [6001,6002,6003] | [12,12,12] | 90000 | [1911,1985] | [8222,8223,8225,8227,8228,8229,8230,8247,8248] | PASS |
| 1987 | 精细氧化化工 | [6001,6002,6003,6011] | [10,10,10,10] | 108000 | [1989] | [8231,8239,8240,8249,8250] | PASS |
| 1988 | 绿色氧化与碳循环 | [6001,6002,6003,6011,6004] | [10,10,10,10,10] | 180000 | [1987,1972] | [8226,8241,8242,8243,8245,8246] | PASS |
| 1989 | 化工矩阵（橙糖） | [6001,6002,6003] | [12,12,12] | 108000 | [1923,1986] | [8238,8252] | PASS |

- 1985–1989 的 Items / HashNeeded / Pre / Unlock 与《机械黎明-当前开发基线-0.16.0.md》§2.2 表一致。
- 额外：`1974` 的 Pre=[1972,1988]（已追加 1988）。
- 证据：`http\techs_raw.json`、`http\techs_1985_1989.txt`、`devout\static_checks.txt`。

### 4.5 NonProductive
- HTTP 导出字段为 `nonProductive`。全表 `nonProductive=true` 共 **15** 条：`40,44,58,74,121`（5 条原版）+ `8024,8029,8032,8033,8217,8218,8226,8234,8244,8251`（10 条目标配方，全部命中）。
- 日志原文见 §3.2：`实际设置 10 条、原已为 true 0 条、找到 10/10 条`。
- 证据：`http\recipes_raw.json`、`logs\key-evidence-newgame.txt`。

## 5. 世界生成删矿（Worldgen）

- 说明：`veins` 命令实现只读取 `GameMain.localPlanet`，不接收行星 ID；`loadplanet <id>` 只异步加载该行星工厂，不改变 `localPlanet`。因此 **103 用 `veins` 直查**，其余行星用 `loadplanet` + DspBridge `game_get_planet {veins:"all"}` 读取已加载工厂的运行时矿脉；同时用日志中的 `[Worldgen] 工厂加载` 行交叉核对。此实现差异已记录。

| 行星 | 读取方式 | 组数/细胞 | 产物（HTTP 汇总） | 禁产残留 | 结论 |
|---:|---|---:|---|---|---|
| 103 | DevConsole `veins`（当前星球） | 14 / 112 | 1002 单质铜、1011 陨铁、1012 金伯利、1013 分形硅、1014 光栅石、1016 单极磁石 | 1004 无；无普通矿 | PASS（`[禁产自检] 生效禁产=母星系钛兜底{1004}：残留 无（PASS）`） |
| 101 | `loadplanet 101` + `game_get_planet` | 40 / 721 | 6180 黄铜矿、1001 磁铁矿、1005 石灰岩、1003 硅石、1006 烟煤 | 1004 无；有 1003 | PASS |
| 104 | `loadplanet 104` + `game_get_planet` | 15 / 262 | 1001 磁铁矿、1005 石灰岩、6180 黄铜矿 | 1003/1004/1006 均无 | PASS |
| 105 | `loadplanet 105` + `game_get_planet` | 15 / 229 | 1001 磁铁矿、1005 石灰岩、6180 黄铜矿、1006 烟煤 | 1003/1004 无；有煤 1006 | PASS |
| 106 | `loadplanet 106` + `game_get_planet` | 18 / 390 | 6180 黄铜矿、1005 石灰岩、1001 磁铁矿、1003 硅石、1006 烟煤 | 1004 无；有 1003 | PASS |
| 203（外星系） | `loadplanet 203` + `game_get_planet` | 21 / 363 | 1001、**1004 钛**、1003、1005、6180、1006 | 无禁产 | PASS（母星系=否；生效禁产=无；保留 1004） |

- 103 的 `veins` 显示：`[禁产规则] 母星系=是 生效禁产=母星系钛兜底{1004} 过滤=生效`；14 组全部为珍奇矿，无普通矿。
- 工厂加载日志（详见 `logs\LogOutput_newgame_final.log`）：
  - 103：`factory 稀有矿 14 组 / 112 细胞 / 806,800；禁产矿 0...`
  - 101：`factory 稀有矿 0...；禁产矿 0...；普通矿 40 组 / 721 细胞`
  - 104：`factory 稀有矿 0...；禁产矿 0...；普通矿 15 组 / 262 细胞`
  - 105：`factory 稀有矿 0...；禁产矿 0...；普通矿 15 组 / 229 细胞`
  - 106：`factory 稀有矿 0...；禁产矿 0...；普通矿 18 组 / 390 细胞`
  - 203：`母星系=否；生效禁产=无 → ...；禁产矿 0...；普通矿 21 组 / 363 细胞`
- 所有 `loadplanet` 均成功完成（`[Dev] 星球 X ... 工厂加载完成（factoryLoaded=true）`），未出现 NRE 或异常。
- 证据：`devout\veins_103.txt`、`devout\loadplanet_*_cmd.txt`、`http\planet_*_veins.json`、`logs\key-evidence-newgame.txt`。

## 6. 引力弹弓

- `sling`：
  - `Enabled=True Installed=True Speed=4AU/s Charge=3s Trigger=3m Arrive=8000u`
  - `Energy: PowerGW=0.8 enabled=True active=False ...`
- `slingenergy`（初始）：
  - `配置: SlingshotPowerGW=0.8（默认 0.8） 启用=True 蓄能时长=3 s（固定，不随距离延长）`
  - `当前无航行能耗计划`
- `slingtargets`（无需建造即可执行）：
  - 当前星系 `Sartan id=1（本星系）` 被包含；排除当前星球 #103。
  - 同星系行星按距离：104（0.0 AU）→ 101（1.4 AU）→ 102（1.5 AU）→ 106（1.6 AU）→ 105（2.4 AU）。
  - 未出现“只允许其他恒星系”或目标非法报错。
- 放置与目标设置：
  - `place 2715` → `entityId=1 protoId=2715 modelIndex=72`；`slingbuildings` 显示 1 座，`target=105 status=Idle`，ejector `bulletId=1501`。
  - `slingtarget 105` → `[Slingshot] 已设置目标 entity=1 → Sartan - V号星`。
- 同星系 105 报价：
  - `下次发射估算: 距离=2.36 AU（0.039 ly） 能耗=117.98 MJ（固定蓄能 3 s，所需功率 39.3 MW；0.8 GW × 预计航时 0 s）`
  - 电网校验：`不通过 → 电网能量不足：引力弹弓未接入任何电网节点（孤立建筑）`。
  - 结论：配置 0.8 GW、同星系目标合法性、报价与固定蓄能功率换算均通过；**未验证实际蓄能/发射/扣电/航行**（需接电网与足够机甲核心，本次未搭建电网）。
- 证据：`devout\slingshot_basic.txt`、`devout\slingshot_place_target.txt`、`logs\LogOutput_newgame_final.log`。

## 7. 功耗

| 实体 | Proto | `game_get_entity` power 字段 | 期望 | 结论 |
|---:|---:|---|---|---|
| eid=2（本次 place 2713） | 2713 元素熔炉 | `requiredKw=240, workKw=5400, idleKw=240` | 运行 5.4 MW（90000/tick）、待机 240 kW（4000/tick） | PASS（字段一致） |
| eid=3（本次 place 2705） | 2705 物质重组炉 | `requiredKw=2000, workKw=20000, idleKw=2000` | 基础 20 MW（333333/tick）、待机 2 MW（33333/tick） | PASS（基础值） |

- 日志原文：
  - `[元素熔炉] 2713 功耗生效确认：entity=1 pcId=1 workEnergyPerTick=90000（5.4 MW） idleEnergyPerTick=4000（240 kW）；requiredEnergy 按 replicating/extraPowerRatio 重算。`（该 entity=1 是 106 星球上的 2713 遗迹；本次新放的 2713 为 eid=2，由 `game_get_entity` 验证）
  - `[MaterialReformer] 2705 功耗生效确认：entity=3 pcId=3 基础 20 MW；有效速度倍率=1（1982 科技 0 级 × 当前原料增产剂等级 0） → workEnergyPerTick=333333（20 MW）；待机=33333 J/tick（2 MW，不缩放）；状态=Idle。`
- `power` 命令原始输出：
  - `genPool=8 netPool=8 networkServes/Generates 数组长度=8/8`（新放置的 3 座建筑均未接电网，所以无 net 明细）。
- `estatus` 正常（Editor 配置已应用；recipe=5 等）。
- 未验证：2713/2705 带载运行、实际耗电与 2705 在 1982 科技 >0/增产剂下的线性缩放（仅确认基础 20 MW 与代码中线性规则）。
- 证据：`http\entities_1_2_3.json`、`devout\power_place.txt`、`logs\key-evidence-newgame.txt`。

## 8. 异常与稳定性

- 新档从 02:41 运行到 02:48（tick 17139+），进程 PID 14620 未崩溃；`/health` 正常。
- Mechanical Dawn 无 `[Error]`、无未处理异常、无 `[异常]`。
- 新档最终日志 4 条 Error 均为外部/非本 MOD：
  1. BepInEx `Could not load [BuildBarTool_RebindBuildBarCompat 0.1.0]`（缺依赖）。
  2. Icarus II `[sidecar:err] ... EPERM ... runtime.json`。
  3. Icarus II `sidecar 准备失败：sidecar 进程提前退出（exit=1）`。
  4. DSPCore `DSPCore.BirthResourcePoints IntoOtherSave failed: ... AmbiguousMatchException`。
- `get_exceptions` 聚合（`http\exceptions.json`）：
  - `Scanning Thread Error: ... DSPCore.BirthResourcePointFields ... AmbiguousMatchException`，count=327（外部 DSPCore；从 18:41:02 持续到 18:47:20）。
  - `leaderboard not found!`，count=4（外部）。
- Mechanical Dawn 自身 Warning（新档日志 5 条）：
  - 3× `[PlanetResourceUi] Transpiler 未命中（候选 0 处，期望 1 处）... 由兜底后置补 type=15 行`（已有兜底补丁，不阻断）。
  - 1× `[MaterialReformer] 检测到 2705 的 PrefabDesc 被外部改回（assemblerRecipeType=0），第 1 次自愈为 21`（自愈成功）。
  - 1× `[MolecularHub] 缺失前置清单（按 §22.7 降级，不阻断加载）`；随后日志显示 `6007 物品有 / 1993 改造=开`（加载顺序导致的降级，后续就绪）。
- 退出时外部 DSPCore 还有 `_autosave_errored failed: ... AmbiguousMatchException`；未导致崩溃。
- 证据：`http\exceptions.json`、`logs\error-scan.txt`、`logs\md-warnings-newgame.txt`、`logs\LogOutput_newgame_final.log`。

## 9. 本地化与文案补充

- 所有新物品/新科技/新配方名称、描述在 HTTP 导出中均为中文；`tr` 原始键解析均为中文（见 §3.5）。
- 未发现 `Missing localization` / `找不到本地化` / `localization.language.incomplete`（计数 0）。
- 未切换英文实机验证；英文内容依赖静态 validator（不在本次验收范围）。
- `item 1002` 的 `miningFrom` 原始 key 为 `MechDawn_CopperVein_Rare`；FinalFixes 与 PostLoad 自检均 PASS，`tr` 解析「单质铜脉（珍奇）」。
- 未做 UI 目视截图（可选）；6011/科技图标的实际渲染未目视确认，仅有日志自检与导出 iconIndex/iconRenderable=true。

## 10. 旧档 TESTMD 只读回归（未按预期）

- 存档列表（`http\list_saves.json`）：
  - `TESTMD`：user，2026-12-13 13:01:42，tick 234564，10,751,219 B，`hasModDsv=true`，`hasDspCore=false`，`corrupt=false`。
- 启动：`dev-loop.ps1 -Mode up -LoadSave TESTMD -Background -RequireSave -TimeoutSec 300`
  - 77 秒后：`ready ... pid 44756 gameLoaded=True`；`/health` pid=44756、gameLoaded=true。
  - 旧档会话无 Mechanical Dawn Error（`[Error : Mechanical Dawn]` 计数 0）。
- 关键日志（`logs\LogOutput_testmd_afterload.log`）：
  - 启动时 GameMain.Start 的先导 Import 无标记：
    `[Worldgen] 读档：尾窗未找到世界生成标记（按原版旧档处理，不重建固定布局、不动矿脉）。`
    `[Worldgen] 读取存档（GameMain.Import）：未检测到本 MOD 世界生成标记（原版旧档）→ 跳过开局星系重建、矿脉注入与稀有矿/删矿表过滤（§16.1 旧档不补刷、不删不补），保持存档原样。`
  - 随后 DspBridge AutoLoadSave 加载 TESTMD：
    `[DspBridge] AutoLoadSave 已自动发起读档：'TESTMD' ...`
    `[Worldgen] 读档：检测到本 MOD 世界生成标记（fixedLayout=1 rareFilter=1 starCount=64 homePlanetCount=6）。`
    `[Worldgen] 读档：本 MOD 存档标记允许继续做稀有矿过滤与 §1.2 删矿表 ...`
    `[Worldgen] 禁产矿明细（已移除，按产物）：产物1004 = 8,517,441`
    `[Worldgen] 工厂加载：星球 id=103 ...（读档）：... factory 稀有矿 13 组 / 104 细胞 / 679,728；禁产矿 0...`
- `veins`（`devout\veins_testmd_old.txt`）：
  - `[禁产规则] 母星系=是 生效禁产=母星系钛兜底{1004} 过滤=生效`
  - `矿组 13 组 / 细胞 112 个`
  - `[禁产自检] 生效禁产=母星系钛兜底{1004}：残留 无（PASS）`
- 存档尾标记核验（`logs\save_tail_*.txt`）：
  - `TESTMD`: `tailHasMDWG=True`
  - `TESTMD2`: `tailHasMDWG=True`
  - `_lastexit_`: `tailHasMDWG=False`
- 结论：
  - 旧档**加载 PASS**，无本 MOD 错误，未执行任何 save 命令。
  - **“过滤未生效”预期未满足**：TESTMD 并非无标记旧档，它自带 `MDWG` 标记，因此按当前代码走“已标记存档读档”流程并执行删矿表；`veins` 显示过滤生效、自检 PASS。任务所要求的“旧档过滤未生效（不追溯删矿）”在 TESTMD 上**无法验证**；本次只在启动先导的无标记 Import 日志中观察到“跳过”路径。
  - 若验收口径要求“即使是带旧标记的存档也不应在读档时删矿”，请主代理确认这是否符合设计（TESTMD 已有 MDWG 标记）；这不是本次新档功能失败，但属于旧档回归预期不符项。

## 11. 未验证 / 未执行清单

1. 弹弓蓄能、发射、扣电、巡航、到达/降速（新建 2715 孤立无电网，仅能验证报价与目标；`slingenergy` 电网校验不通过）。
2. 2705 在 1982 科技等级 > 0 或增产剂加速下的线性缩放（仅验证基础 20 MW、待机 2 MW 字段及日志规则）。
3. 2713/2705 接入电网后的实际带载功耗/耗电（仅验证 `workKw/idleKw` 与日志字段）。
4. 英文语言实机切换（仅当前中文环境验证；静态 validator 不在本次范围）。
5. UI 截图/目视检查（可选，未执行）；6011/科技图标渲染仅依据日志自检与导出字段。
6. 真正的无标记旧档完整回归（TESTMD 自带 MDWG 标记；只验证了无标记 Import 跳过日志路径）。
7. `6220` 这个 ID 在 items/recipes/techs 中均不存在；本次按任务实际清单核验了 6011 与 6201–6210。

## 12. 证据文件索引（相对 `_analysis\mechdawn-v3-live\`）

- `report.md`（本文件）
- 部署：`deploy-verify.txt`、`config_used_during_test\`、`backup\`
- 启动/新档/旧档日志：`logs\LogOutput_startup.log`、`logs\LogOutput_after_newgame.log`、`logs\LogOutput_newgame_final.log`、`logs\LogOutput_testmd_afterload.log`、`logs\LogOutput_testmd_final.log`
- 日志提取：`logs\key-evidence-newgame.txt`、`logs\error-scan.txt`、`logs\md-warnings-newgame.txt`、`logs\startup-filtered.txt`、`logs\postload-filtered.txt`
- DevConsole 原始输出：`devout\newgame_result.txt`、`devout\static_checks.txt`、`devout\veins_103.txt`、`devout\loadplanet_*_cmd.txt`、`devout\slingshot_basic.txt`、`devout\slingshot_place_target.txt`、`devout\power_place.txt`、`devout\localization_tr.txt`、`devout\veins_testmd_old.txt`、`devout\devout_final_full.txt`（全量）
- HTTP 原始 JSON：`http\health_*.json`、`http\items_raw.json`、`http\recipes_raw.json`、`http\techs_raw.json`、`http\planet_*_veins.json`、`http\entities_1_2_3.json`、`http\exceptions.json`、`http\list_saves.json`、`http\techs_1985_1989.txt`
- 存档尾标记：`logs\save_tail_TESTMD.txt`、`logs\save_tail_TESTMD2.txt`、`logs\save_tail__lastexit_.txt`
- 辅助执行脚本：`run_devcmd.ps1`（只写 `_dev\devcmd.txt` 并归档 `devout.txt` 增量；不修改游戏/存档）
