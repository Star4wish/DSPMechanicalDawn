# 《机械黎明》DSP MOD v0.16.0 聚焦实机复验报告（旧档不追溯 + 弹弓 4 AU/s + 删矿表位）

- 复验时间：2026-12-28 08:50–09:22（+08:00）
- 工作根：`C:\WorkWork\DSP MOD`
- 游戏目录：`C:\Games\Steam\steamapps\common\Dyson Sphere Program`
- 复验代理：live-retest
- 独占锁 tag：`mechdawn-v3-retest-20261228`（已删除锁文件）
- 目标 DLL：`DSP-MechDawn.dll` 1,209,344 B，SHA256 `10B4EF7232AF6B4D2B9003C113E0E7CCCC23C144BEC61C96E712E6D0FF9D7E29`（发布=部署一致）
- 结论摘要：**旧档不追溯、新档删矿表、弹弓 4 AU/s 计价均实机 PASS；真实新档保存被外部 DSPCore 0.3.0 保存异常阻塞，未能端到端验证“真实新档保存+重载”；按 lead 批准的方案 B 用合成标记副本验证了读档 `banTable=1` 代码路径（PASS，仅补证）。**

## 0. 结果速查

| 项 | 结果 | 摘要 |
|---|---|---|
| 安全独占与启停 | PASS | 启动前无 DSPGAME；锁回读一致；仅用 `dev-loop.ps1`；每次 `-Mode down` 后无 DSPGAME/sidecar、runtime.json 已删 |
| 备份 / 配置 / 部署 | PASS | 两份 cfg 已备份；`SlingshotPowerGW=0.8`、Dev 键符合要求、`AllowWrites=false`；部署 DLL 哈希一致；Resources 128/128 无差异 |
| 会话 A：TESTMD 旧档不追溯 | **PASS** | 标记 `banTable=0`；日志明确跳过 §1.2 删矿表与钛兜底；101/104/105/106 仍保留 1004/1003/1006；103 的 `veins` 显示旧档不追溯、自检不判 PASS/FAIL；无删矿日志；TESTMD 未变 |
| 会话 A：未 save | PASS | 未执行任何 save 命令；`TESTMD.dsv` 大小/时间/哈希未变 |
| 会话 B：启动 / 新档 | PASS | 首次主菜单过早就绪时 `newgame` 触发**原版** `GPUInstancingManager.Init` NRE（见 §3.1）；等待主菜单稳定 60 s 后重试成功，seed=20261228、103、64 星 |
| 会话 B：103 删矿表 + 自检 | PASS | `veins` 显示“稀有矿过滤+§1.2删矿表生效”，`[禁产自检] 生效禁产=母星系钛兜底{1004}：残留 无（PASS）` |
| 会话 B：101/104/105/106 运行时矿种 | PASS | 101 无 1004 有 1003；104 无 1003/1004/1006；105 无 1003/1004 有 1006；106 无 1004 有 1003 |
| 会话 B：弹弓报价（4 AU/s 计价） | PASS | `SlingshotPowerGW=0.8`；目标 105：距离 2.35 AU、能耗 469.19 MJ、功率 156.4 MW，原文“按 4 AU/s 计价”；目标列表含本星系 Sartan |
| 会话 B：保存 `test_mech_v3` | **未通过（外部阻塞）** | `SaveCurrentGame(test_mech_v3) -> False`，无文件落盘；导出日志已显示 `已写入存档标记：fixedLayout=1 rareFilter=1 banTable=1`；失败原因是 DSPCore 0.3.0 sidecar 保存异常 |
| 会话 B：存档尾 MDWG flags 解析 | **未验证（文件未生成）** | 无 `test_mech_v3.dsv` 可解析；只有日志层证据（flags=1/1/1） |
| 会话 C：真实新档重载 | **未验证（依赖真实保存）** | 因上一步阻塞未执行 |
| 会话 C（替代）：合成标记副本重载 | **PASS（仅代码路径补证，非端到端）** | 复制 TESTMD 为 `test_synth_ban1.dsv`，flags 0x03→0x07 + FNV 重算；读档日志 `banTable=1` 且进入“继续做稀有矿过滤 + §1.2 删矿表与母星系钛兜底”；103 自检 PASS；105/106/101/104 禁产矿均被移除 |
| 收尾 | PASS | 合成档已删除；TESTMD 哈希未变；两份 cfg 已还原且哈希=备份；锁已删除；无 DSPGAME/sidecar/runtime.json |

## 1. 安全独占、备份、配置与部署

- 开工前 `Get-Process DSPGAME,icarus-ii-sidecar` 均为空，`_tooling\game-lock.txt` 不存在。
- 写锁 `mechdawn-v3-retest-20261228`，sleep 2 s 回读一致，再确认无 DSPGAME 后继续。
- 备份（`retest\backup\`）：
  - `org.xcm.dsp.mechdawn.cfg.bak` 20,961 B，SHA256 `9922C89EEE2BFD41F51C0BCDF452C808248CE22BBEDB01A3A3F2303DA75286DB`
  - `org.yourname.dspbridge.cfg.bak` 2,273 B，SHA256 `07E434F3AF57AD00EAF3768971FA2AA46FCF054FCC832EBA3DFB09ED1C742A7C`
- 测试 cfg（UTF-8 无 BOM，首字节 `35 35 32`）：
  - `SlingshotPowerGW = 0.8`；`AutoLoadSave = ` 空；`AutoTestScript = ` 空；`EnableDevConsole = true`；`DevDir = ` 空；7 个 section 无重复。
  - DspBridge：`AllowWrites = false`；启动参数按会话写 `AutoLoadSave`。
  - 测试开始时的 cfg 快照：`retest\config_used_during_test\`。
- 部署：
  - 复制 `DSPMechanicalDawn\bin\Release\DSP-MechDawn.dll`、`manifest.json`、`Resources\*` 到 `BepInEx\plugins\DSP-MechDawn\`，保留 `_dev`。
  - 发布/部署哈希均为 `10B4EF72…D7E29`（1,209,344 B，match=True）；`manifest.version_number=0.16.0`；Resources 128/128，长度差异 0。
  - 证据：`retest\deploy-verify.txt`。

## 2. 会话 A：旧档 TESTMD（bit2 缺失 → 不追溯）

启动：`dev-loop.ps1 -Mode up -LoadSave TESTMD -Background -RequireSave -TimeoutSec 300` → pid 13168，`gameLoaded=True`（69 s）；Game 加载 `Mechanical Dawn 0.16.0` + `DSPCore 0.3.0`；**MD `[Error]` 计数 0**。

关键日志（`logs\A_key_evidence.txt`，全文 `logs\LogOutput_sessionA_TESTMD_afterplanets.log`）：
```
[Worldgen] 读档：检测到本 MOD 世界生成标记（fixedLayout=1 rareFilter=1 banTable=0 starCount=64 homePlanetCount=6）。
[Worldgen] 读档：旧 MOD 存档标记不含删矿表位（v0.16 新增）→ 跳过 §1.2 删矿表与母星系钛兜底，仅沿用稀有矿过滤（只删非地中海星球的稀有矿；不重新注入 §6.5 矿表，矿脉以存档为准）。
[Worldgen] 生成阶段过滤：星球 id=101 ... 生效禁产=无（§1.2 删矿表未启用：旧 MOD 存档标记不含删矿表位，v0.16 新增，旧档不追溯） → 移除稀有矿 0 组 / 0 细胞 / 0；移除禁产矿 0 组 / 0 细胞 / 0（id表 0 细胞 / 母星系钛兜底 0 细胞）；保留矿 46 组 / 897 细胞。
...（104/105/106 同为“生效禁产=无 / 移除禁产矿 0”）
[Worldgen] 工厂加载：星球 id=101 ... 生效禁产=无（...旧档不追溯） → ... factory 稀有矿 0 组 / 0 细胞 / 0；禁产矿 0 组 / 0 细胞 / 0；普通矿 46 组 / 897 细胞。
...（104：30 组 / 544；105：27 组 / 472；106：24 组 / 528；均禁产矿 0）
[Worldgen] 工厂加载：星球 id=103 ... 出生星球（读档）：矿脉以存档为准，未重新注入 §6.5 矿表；factory 稀有矿 13 组 / 104 细胞 / 679,728；禁产矿 0 组 / 0 细胞 / 0；普通矿 0 组 / 0 细胞。
```
- 日志中 `禁产矿明细` 行数 = 0；“移除禁产矿”非零行数 = 0。启动先导还有一个无标记 Import 的“原版旧档→跳过”日志（属主菜单启动阶段，非 TESTMD 实际读档）。
- `veins`（当前 103，`devout\A_veins_103.txt`）：
```
[禁产规则] 母星系=是 生效禁产=无（§1.2 删矿表未启用：旧 MOD 存档标记不含删矿表位，v0.16 新增，旧档不追溯） 过滤=稀有矿过滤生效；§1.2 删矿表未启用（旧档不追溯）
[禁产自检] §1.2 删矿表未启用（旧 MOD 存档标记不含删矿表位，v0.16 新增，旧档不追溯）：不判 PASS/FAIL；稀有矿过滤=生效。
```
- 母星系行星运行时矿种（`loadplanet` 后 `game_get_planet veins=all`，`http\A_planet_*_veins.json`）：

| 行星 | factoryLoaded | 矿种（productId） | 1004 钛 | 结论 |
|---:|---|---|---|---|
| 101 | true | 1001、6180、**1004**、1005、**1003**、**1006** | 有（12,038,476） | 未被新表删除 |
| 104 | true | **1003**、**1004**、1001、1005、6180、**1006** | 有（5,794,203） | 未被新表删除 |
| 105 | true | **1004**、1001、**1003**、1005、6180、**1006** | 有（9,978,806） | 未被新表删除 |
| 106 | true | **1004**、6180、1005、**1003**、1001、**1006** | 有（8,517,441） | 未被新表删除（与上一轮被删的数值一致） |

- 未执行任何 save 命令；`TESTMD.dsv` 大小 10,751,219、修改时间 2026/12/13 13:01:42、SHA256 `C432ADD8…` 全程未变。
- 会话结束 `-Mode down` → `OK game stopped`，无进程与 runtime.json。

**会话 A 结论：旧档不追溯成立，PASS。**

## 3. 会话 B：新档（删矿表生效 + 弹弓 4 AU/s + 保存）

### 3.1 第一次 newgame 失败（启动时序，非 MOD 逻辑）

- 第一次 `-Mode up -LoadSave none` 后 9 s 即执行 `newgame 20261228`；此时主菜单演示尚未初始化（`DSPGame.Game == null`，devout 输出没有“当前已在一局游戏中”那一行）。
- 游戏弹出原版错误框：“游戏运行错误！存档文件版本不兼容或者已经损坏。”堆栈：
```
NullReferenceException: Object reference not set to an instance of an object
GPUInstancingManager.Init () (at <...>)
GameMain.Awake ()
UnityEngine.Object:Instantiate(GameMain, Vector3, Quaternion, Transform)
DSPGame:CreateGameMainObject()
GameLoader:FixedUpdate()
```
- 画面停在“载入中 等待宇宙重启”；`/health` 一直 `gameLoaded=false`、`snapshotTick=0`。
- 截图：`logs\shot_mainmenu_newgame_NRE_20261228_090447.png`。
- 处理：`-Mode down` 关闭（pid 43620）→ 重启主菜单，等待 60 s（`/health snapshotTick=515704`，主菜单截图 `logs\shot_mainmenu_ready_20261228_090819.png`）→ 用 `newgame 20261228 64 1` 重试，输出“当前已在一局游戏中；newgame 会 EndGame 后重开…”与“开新档：seed=20261228 starCount=64 …”，**3 s 后 `gameLoaded=true`**（pid 13900）。
- 结论：这是引擎主菜单初始化的竞态，**不是 Mechanical Dawn 逻辑失败**；后续所有新档断言在重试成功后取得。

### 3.2 新宇宙与世界生成删矿

- 日志（`logs\B_key_evidence.txt`，全文 `logs\LogOutput_sessionB_final_after_savefail.log`）：
```
[Worldgen] CreateGalaxy 调用栈：... <- GameData.DMD<GameData::NewGame> <- GameMain.Start；判定=新宇宙
[Worldgen] 检测到新宇宙：seed=20261228 birthPlanetId=103（规则表 Full，Replace）
[Worldgen] 生成阶段过滤：星球 id=101 ... 生效禁产=id表{1004}+母星系钛兜底{1004} → 移除禁产矿 8 组 / 161 细胞 / 10,788,349；保留矿 40 组 / 721 细胞。
[Worldgen] 生成阶段过滤：星球 id=104 ... 生效禁产=id表{1003,1004,1006}+母星系钛兜底{1004} → 移除禁产矿 9 组 / 178 细胞 / 11,336,142；保留矿 15 组 / 262 细胞。
[Worldgen] 生成阶段过滤：星球 id=105 ... 生效禁产=id表{1003,1004}+母星系钛兜底{1004} → 移除禁产矿 6 组 / 133 细胞 / 8,947,078；保留矿 15 组 / 229 细胞。
[Worldgen] 生成阶段过滤：星球 id=106 ... 生效禁产=id表{1004}+母星系钛兜底{1004} → 移除禁产矿 8 组 / 178 细胞 / 9,224,978；保留矿 18 组 / 390 细胞。
[Worldgen] 出生星球 id=103 seed=185774361 注入完成：14 组 / 112 细胞，总储量 806,800；模式=Replace；...
[Worldgen] 工厂加载：星球 id=103 ... factory 稀有矿 14 组 / 112 细胞 / 806,800；禁产矿 0 组 / 0 细胞 / 0；普通矿 0 组 / 0 细胞。
```
- `veins`（103，`devout\B_veins_103.txt`）：
```
[禁产规则] 母星系=是 生效禁产=母星系钛兜底{1004} 过滤=稀有矿过滤+§1.2删矿表生效
矿组 14 组 / 细胞 112 个
[禁产自检] 生效禁产=母星系钛兜底{1004}：残留 无（PASS）
```
- 行星实际矿种（`loadplanet` + `game_get_planet veins=all`，`http\B_planet_*_veins.json`）：

| 行星 | 矿种 | 1003 | 1004 | 1006 | 结论 |
|---:|---|---|---|---|---|
| 105 | 1001、1005、6180、1006 | 无 | 无 | 有 | PASS |
| 106 | 6180、1005、1001、1003、1006 | 有（2,765,444） | 无 | 有 | PASS |
| 101 | 6180、1001、1005、1003、1006 | 有（1,356,039） | 无 | 有 | PASS |
| 104 | 1001、1005、6180 | 无 | 无 | 无 | PASS |

- MD `[Error]` 计数 0。

### 3.3 引力弹弓（能量/门槛按 4 AU/s 计价）

- `place 2715` → `AddEntityDataWithComponents -> entityId=1 protoId=2715 modelIndex=72`。
- `slingtarget 105` → `[Slingshot] 已设置目标 entity=1 → Sartan - V号星`。
- `slingtargets`（`devout\B_sling_targets_energy.txt`）：
```
[Slingshot] 候选目标（当前星系=Sartan，含本星系；已排除当前星球 #103）
  星系 #0 Sartan id=1（本星系） 距=0.00 ly
      行星 104 ... 距=0.1 AU
      行星 101 ... 距=1.3 AU
      行星 102 ... 距=1.5 AU
      行星 106 ... 距=1.5 AU
      行星 105 ... 距=2.4 AU
```
- `slingenergy` 原文：
```
[Slingshot] 能耗 / 电网状态（v3.0：PowerGW 默认 0.8，固定蓄能 3 s，计费速度固定 4 AU/s 不叠加机甲曲速）
  配置: SlingshotPowerGW=0.8（默认 0.8） 启用=True 蓄能时长=3 s（固定，不随距离延长） 1 GW=16,666,667 J/tick（当前系数基准 13,333,334 J/tick）
  当前无航行能耗计划
  下次发射估算: 距离=2.35 AU（0.039 ly） 能耗=469.19 MJ（固定蓄能 3 s，所需功率 156.4 MW；0.8 GW × 计费时长 0.59 s，按 4 AU/s 计价）
  电网校验（门槛：发电≥所需功率 或 储能≥总能耗，二者其一）: 不通过 → 电网能量不足：引力弹弓未接入任何电网节点（孤立建筑）
```
- 核算：`E(GJ) = 0.8 × d(AU) / 4 = 0.2 × d`。显示距离 2.35 AU（四舍五入），按 469.19 MJ 反推 d=4×469.19e6/0.8e9=2.3459 AU；`P = E/3 s = 156.4 MW`。与“按 4 AU/s 计价”一致；旧口径（上一轮 2.36 AU → 117.98 MJ/39.3 MW）已被取代。
- `slingbuildings`：`planet=103 entity=1 ejector=1 target=105 status=Idle`。仅验证报价/目标合法性；未接电网（孤立建筑），实际蓄能/发射/扣电仍未验证。

### 3.4 保存 `test_mech_v3`：未通过（外部 DSPCore 阻塞）

- DevConsole `save test_mech_v3`：
```
SaveCurrentGame(test_mech_v3) -> False
```
- 存档目录 `C:\Users\徐春明\Documents\Dyson Sphere Program\Save\` 未出现 `test_mech_v3.dsv` 或任何新的临时/暂存文件。
- 日志顺序（`logs\B_save_failure.txt`）：
```
[Worldgen] 已写入存档标记：fixedLayout=1 rareFilter=1 banTable=1 starCount=64 homePlanetCount=6（尾部 18 字节）。
[Error  :   DSPCore] DSPCore sidecar save test_mech_v3 failed: System.TypeInitializationException: The type initializer for 'DSPCore.BirthResourcePointFields' threw an exception. ---> System.Reflection.AmbiguousMatchException: Ambiguous match found.
[Warning:Mechanical Dawn] [Dev] 已存盘：test_mech_v3 ok=False
```
- 说明：
  - 导出阶段 MOD 已按新存档标记计算出 `fixedLayout=1 rareFilter=1 banTable=1` 并写入 18 字节标记；随后外部 DSPCore 的 sidecar 保存抛异常，`GameSave.SaveCurrentGame` 整体返回 False，最终未落盘。
  - DSPCore 的 `.dspcore` sidecar 失败在本次环境中是**既有问题**：上一轮 `_lastexit_` 保存即报同一异常；本次新档运行期间自动存档也反复出现 `DSPCore sidecar save _autosave_errored failed: ... BirthResourcePointFields ... AmbiguousMatchException`（见 `logs\LogOutput_sessionB_final_after_savefail.log` 尾部）。
  - 已核对：MechDawn 自身不引用 `BirthResourcePoint*`；DSPCore 0.3.0 的 Preloader 已按 README 安装并成功 patch（日志 `DSPCore preloader patched Assembly-CSharp.`）。此故障不属本次两个修复，也不在 MOD 源码范围，未修改 DSPCore。
  - 因引擎保存事务先写暂存后提交，DSPCore 失败会阻止最终 `.dsv` 生成；DspBridge `save_game` 也走同一 `GameSave.SaveCurrentGame`，预计同样失败（本次 `AllowWrites=false`，未尝试）。
- 因此：**真实新档保存未完成；`test_mech_v3.dsv` 不存在；尾部 MDWG flags=0x07 的文件级解析未验证。**

## 4. 会话 C（合成标记副本，仅代码路径补证）

> 本会话按 lead 批准的方案 B 执行，**不是**真实新档保存后的重载。

- 创建（`logs\synth-save.txt`、`make_synth_save.ps1`）：
  - 源：`TESTMD.dsv`（SHA256 `C432ADD877D4EC55B3B91E46806ABEB0D94C88B957C4A39A4C41F5273FC836EE`）
  - 目标：`Save\test_synth_ban1.dsv`（同目录 `test_synth_ban1.moddsv` 复制自 `TESTMD.moddsv`，内容无存档名引用）
  - 标记位置：文件偏移 10751160，18 字节（magic `MDWG`，version=1，starCount=64，homePlanetCount=6）
  - `flags 0x03 → 0x07`（bit0 固定布局 + bit1 稀有矿 + **bit2 删矿表**）
  - FNV-1a 校验和 `0xC1E5F000 → 0x791A7CD4`（对前 14 字节重算）
  - 与 TESTMD 仅 5 个字节不同（flags 1 字节 + checksum 4 字节）；TESTMD 哈希保持不变。
- 加载：`dev-loop.ps1 -Mode up -LoadSave test_synth_ban1 -Background -RequireSave -TimeoutSec 300` → pid 27140，`gameLoaded=True`（65 s）。
- 日志（`logs\C_key_evidence.txt`，全文 `logs\LogOutput_sessionC_synth_final.log`）：
```
[Worldgen] 读档：检测到本 MOD 世界生成标记（fixedLayout=1 rareFilter=1 banTable=1 starCount=64 homePlanetCount=6）。
[Worldgen] 读档：本 MOD 存档标记含删矿表位（banTable=1）→ 继续做稀有矿过滤 + §1.2 删矿表与母星系钛兜底（只删非地中海星球的稀有矿；母星系按 id 表删 1003/1004/1006 并兜底删钛 1004；不重新注入 §6.5 矿表，矿脉以存档为准）。
[Worldgen] 生成阶段过滤：星球 id=101 ... 移除禁产矿 8 组 / 180 细胞 / 12,038,476；保留矿 38 组 / 717 细胞。
[Worldgen] 生成阶段过滤：星球 id=104 ... 移除禁产矿 13 组 / 265 细胞 / 17,176,896；保留矿 17 组 / 279 细胞。
[Worldgen] 生成阶段过滤：星球 id=105 ... 移除禁产矿 10 组 / 206 细胞 / 14,248,585；保留矿 17 组 / 266 细胞。
[Worldgen] 生成阶段过滤：星球 id=106 ... 移除禁产矿 7 组 / 160 细胞 / 8,517,441；保留矿 17 组 / 368 细胞。
```
  并出现按产物明细：`产物1004 = 12,038,476`（101）、`产物1003 = 11,249,829 | 产物1004 = 5,794,203 | 产物1006 = 132,864`（104）、`产物1003 = 4,269,779 | 产物1004 = 9,978,806`（105）、`产物1004 = 8,517,441`（106）。
- `veins`（103，`devout\C_veins_103.txt`）：
```
[禁产规则] 母星系=是 生效禁产=母星系钛兜底{1004} 过滤=稀有矿过滤+§1.2删矿表生效
[禁产自检] 生效禁产=母星系钛兜底{1004}：残留 无（PASS）
```
- 行星实际矿种（`loadplanet` + `game_get_planet`，`http\C_planet_*_veins.json`）：

| 行星 | 矿种 | 1003 | 1004 | 1006 | 结论（对比删矿表） |
|---:|---|---|---|---|---|
| 106 | 6180、1005、1003、1001、1006 | 有（2,765,444） | 无 | 有 | 1004 已删，1003 保留 |
| 105 | 1001、1005、6180、1006 | 无 | 无 | 有 | 1003/1004 已删，1006 保留 |
| 101 | 1001、6180、1005、1003、1006 | 有（462,100） | 无 | 有 | 1004 已删，1003 保留 |
| 104 | 1001、1005、6180 | 无 | 无 | 无 | 1003/1004/1006 全删 |

- MD `[Error]` 计数 0。
- 说明：该合成档源是 TESTMD（旧档），103 的 factory 仍来自存档（13 组稀有矿、无 1004）；105/106/101/104 的 factory 在本次读档中由重建后的 raw 生成，因此删矿表在 galaxy 重建/工厂加载阶段生效。该结果验证的是 **MOD 读档识别 `banTable=1` 并继续执行删矿表的代码路径**；**不等同**于真实新档 file-level 标记 + 重载的端到端验证。
- 清理：`-Mode down` 后删除 `test_synth_ban1.dsv` 与 `test_synth_ban1.moddsv`；TESTMD SHA256 复核仍为 `C432ADD8…`。

## 5. 异常与外部错误

1. **DSPCore 0.3.0 `BirthResourcePointFields` AmbiguousMatchException**：新档保存、自动存档、`_lastexit_` 保存均失败；非 Mechanical Dawn。日志含 `DSPCore.BirthResourcePoints IntoOtherSave failed`、`DSPCore sidecar save ... failed`、`Scanning Thread Error` 等。
2. **主菜单抢跑 newgame 的原版 NRE**（§3.1）：`GPUInstancingManager.Init` ← `GameMain.Awake`；等待主菜单稳定后不再出现。非 MOD 逻辑。
3. **外部组件既有错误**（各会话一致，非本 MOD）：`BuildBarTool_RebindBuildBarCompat` 缺依赖；Icarus II sidecar EPERM/exit=1；DSPCore BirthResourcePoints 系列。
4. Mechanical Dawn 自身 `[Error]` 在所有会话均为 **0**；本 MOD 的非阻塞 Warning 与上一轮一致（如 `[PlanetResourceUi] Transpiler 未命中`、`[MaterialReformer] PrefabDesc 自愈`、`[MolecularHub] 缺失前置清单降级` 等），不影响本次断言。

## 6. 收尾与环境恢复

- 合成档：已删除 `test_synth_ban1.dsv`、`test_synth_ban1.moddsv`。
- 正式/既有存档：未覆盖任何正式档；`TESTMD.dsv` 哈希 `C432ADD8…` 未变；`_lastexit_.dsv` 未被本次成功修改（仍为 2026/12/28 01:31:11 的大小 10,660,624）。
- 配置恢复（从 `retest\backup\` 原样覆盖）：
  - `org.xcm.dsp.mechdawn.cfg` SHA256 `9922C89E…D75286DB`（=`SlingshotPowerGW = 1` 等原始内容），与备份一致。
  - `org.yourname.dspbridge.cfg` SHA256 `07E434F3…C742A7C`（`AutoLoadSave = test_disp_v21`、`AllowWrites = false`），与备份一致。
- 删除 `_tooling\game-lock.txt`（原内容 `mechdawn-v3-retest-20261228`）。
- 最终检查：无 DSPGAME / icarus-ii-sidecar 进程；`%LOCALAPPDATA%\DSPBridge\runtime.json` 不存在；游戏已关闭。

## 7. 证据文件索引（相对 `_analysis\mechdawn-v3-live\retest\`）

- 报告：`retest-report.md`
- 部署：`deploy-verify.txt`；`config_used_during_test\`；`backup\`
- 日志：`logs\LogOutput_sessionA_TESTMD.log`、`logs\LogOutput_sessionA_TESTMD_afterplanets.log`、`logs\LogOutput_sessionB_newgame.log`、`logs\LogOutput_sessionB_savefail.log`、`logs\LogOutput_sessionB_final_after_savefail.log`、`logs\LogOutput_sessionC_synth_load.log`、`logs\LogOutput_sessionC_synth_final.log`
- 提取：`logs\A_key_evidence.txt`、`logs\B_key_evidence.txt`、`logs\B_save_failure.txt`、`logs\C_key_evidence.txt`、`logs\synth-save.txt`
- 截图：`logs\shot_mainmenu_newgame_NRE_20261228_090447.png`、`logs\shot_mainmenu_ready_20261228_090819.png`
- DevConsole 原文：`devout\A_veins_103.txt`、`devout\B_veins_103.txt`、`devout\B_newgame_attempt2.txt`、`devout\B_planet_*_load.txt`、`devout\B_place_2715.txt`、`devout\B_slingtarget_105.txt`、`devout\B_sling_targets_energy.txt`、`devout\B_save_test_mech_v3.txt`、`devout\C_veins_103.txt`、`devout\C_planet_*_load.txt`、各 `devout_*_full.txt`
- HTTP 响应：`http\A_health.json`、`http\A_list_planets.json`、`http\A_planet_*_veins.json`、`http\B_health_after_newgame.json`、`http\B_planet_*_veins.json`、`http\C_planet_*_veins.json`
- dev-loop 输出：`logs\sessionA-devloop-up.txt`、`logs\sessionA-devloop-down.txt`、`logs\sessionB-devloop-up.txt`、`logs\sessionB-attempt1-devloop-down.txt`、`logs\sessionB-attempt2-devloop-up.txt`、`logs\sessionB-devloop-down.txt`、`logs\sessionC-synth-devloop-up.txt`、`logs\sessionC-synth-devloop-down.txt`
- 辅助脚本：`run_devcmd.ps1`、`make_synth_save.ps1`

## 8. 未验证 / 限制

1. **真实新档保存**：`SaveCurrentGame(test_mech_v3) -> False`（外部 DSPCore 0.3.0 sidecar 异常），`test_mech_v3.dsv` 未生成。
2. **真实新档尾部 MDWG 文件解析（flags=0x07）**：无文件可解析；仅有导出日志 `fixedLayout=1 rareFilter=1 banTable=1` 作为标记计算证据。
3. **真实新档重载（会话 C 原计划）**：因保存阻塞未执行；仅以合成标记副本验证了 `banTable=1` 读档分支与删矿结果。
4. 弹弓实际蓄能/发射/扣电/巡航未验证（新建 2715 孤立无电网，报价与目标合法性已验证）。
5. 合成 C 使用的 105/106/101/104 factory 来自重建 raw（源 TESTMD 未保存这些 factory），与“真实新档保存的 factory 重载”路径不完全相同；仅用于代码路径补证。
