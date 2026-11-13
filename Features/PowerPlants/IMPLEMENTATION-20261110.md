# 2711 黎明之光 — 极点建造限制实现说明（2026-11-10）

- 范围：`DSPMechanicalDawn/Features/PowerPlants/`（仅本目录源码）
- 依据：总设计 v1.11 §11.5.3 / §11.5.1 / §11.5.2、E.1 M4；审计报告 §2.6、§5.2 11-c
- 本轮解决审计项：**11-c「只挂 2/5 个拦截点」**（补齐 `Path/_Inserter/_Addon.CheckBuildConditions`、`BlueprintPaste.CheckBuildConditionsPrestage`；文案补静态 `GetConditionText`）
- 构建状态：**当前工作区已由 Lead 统一 `dotnet build` 通过（0 error），本文件描述的代码已并入主干。** 本轮未改 `csproj` / `manifest.json` / `README.md`，未改 2710/2711 的功率与燃料逻辑。
- 改动文件：
  - `PoleBuildGuardPatch.cs`（扩展，原有 3 个挂点语义不变）
  - `NOTES.md`（更新「未 patch Path/_Inserter/_Addon」等过时描述）
  - 本文件（新增）

---

## 1. 补丁点清单（目标类.方法）

全部在 `PoleBuildGuardPatch.Apply(Harmony)` 里**逐个 try/catch 挂载**：`AccessTools.Method` 找不到或 `harmony.Patch` 抛异常时只 `LogWarning` 跳过，不阻断其它特性。基类 `BuildTool` 没有 `CheckBuildConditions` 虚方法，所以必须逐子类 patch（设计 §11.5.3 原文要求）。

| # | 目标（类.方法） | 类型 | 行为 | 状态 |
|---|---|---|---|---|
| 1 | `BuildTool_Click.CheckBuildConditions` | Postfix `__result=false` | 手持建筑放置 / 系列放置 | 原有，语义未变 |
| 2 | `BuildTool_Path.CheckBuildConditions` | Postfix `__result=false` | 传送带 | **本轮新增** |
| 3 | `BuildTool_Inserter.CheckBuildConditions` | Postfix `__result=false` | 分拣器 | **本轮新增** |
| 4 | `BuildTool_Addon.CheckBuildConditions` | Postfix `__result=false` | 附加件 | **本轮新增** |
| 5 | `BuildTool_BlueprintPaste.CheckBuildConditions` | Postfix `__result=false` | 蓝图粘贴（返回值 gate `CreatePrebuilds`） | 原有，语义未变；命中时补写提示面板 |
| 6 | `BuildTool_BlueprintPaste.CheckBuildConditionsPrestage` | Postfix `__result=false` | 蓝图预检（stage 0 就拦，给文案+日志） | **本轮新增** |
| 7 | `BuildPreview.get_conditionText` | Postfix `__result` | 逐预览文案（手持放置的 `cursorText`、预览提示） | 原有，语义未变 |
| 8 | `BuildPreview.GetConditionText(EBuildCondition)` | **Prefix** 返回自定义文案 | 蓝图粘贴提示面板 / 蓝图检查器按枚举取文案处 | **本轮新增** |

- 补丁宿主都是**嵌套私有静态类**（`BatchGuardPostfix` / `BlueprintPasteGuardPostfix` / `BlueprintPrestageGuardPostfix` / `ConditionTextPostfix` / `StaticConditionTextPrefix`），不加 `[HarmonyPatch]` 特性，避免被 `Plugin.cs` 的 `PatchAll(Assembly)` 重复打一次。
- 启动日志会列出实际挂上的点；缺哪个点会单独 warning，例如：
  - `[PowerPlants] 2711 极点建造拦截已挂载 8 个补丁点：BuildTool_Click.CheckBuildConditions / …`
  - `[PowerPlants] 极点补丁目标缺失，跳过：<label>（target=False host=True）。游戏版本可能变了。`
  - `[PowerPlants] 2711 极点建造拦截有 N 个点跳过：…（其余点仍生效，最坏结果只是该路径不做极点限制）。`

### 每个挂点的判定实现

- 1–4（`Click/_Path/_Inserter/_Addon`）：都取基类 `BuildTool.buildPreviews`（`List<BuildPreview>`），调 `PoleRules.EvaluateBatch(...)`。
- 5（`BlueprintPaste.CheckBuildConditions`）：取 `bpPool[0..bpCursor)`；命中后除 `__result=false` 外还调 `tool.AddErrorMessage(条件)`，否则原版只在它自己的循环里报错、我们的后置拦截会「静默」（审计 NOTES:104 的抱怨点）。
- 6（`Prestage`）：先尝试用 `bpPool` 逐座精确判定（stage 0 的 `DeterminePreviewsPrestage` 已把预览位置算好，`lpos` 精确；同一帧里 `CheckBuildConditionsPrestage` 会在生成预览之后再次被调用）；`bpPool` 还没生成时退回「不需要坐标」的确定判定（见 §3）。
- 命中判定：目标建筑是 2711（`preview.item.ID == 2711` **或** `preview.desc.modelIndex == 707`），且建造点 `|lpos.normalized.y| < cos(PoleMaxLatitudeDeg)`（默认 2° ⇒ `0.9993908`）或该极点已建有 2711。

---

## 2. 极点唯一性判定方式

**极点归属**：`PoleRules.PoleOf(lpos)` 用 `dir = lpos.normalized`，`dir.y >= cos(阈值)` → 北极（+1），`dir.y <= -cos(阈值)` → 南极（-1），否则 0（不在极区）。与总设计 §11.5.3「y = sin(纬度)、北极 = (0,+1,0)」一致。

**已建数量**：`PoleRules.CountExisting(factory, out north, out south)` 扫两个池，任一命中即视为「该极已有 2711」：

1. `factory.entityPool`（已建成实体）：`pool[i].id == i` 且 `protoId == 2711 || modelIndex == 707`，按 `pos` 的 `dir.y` 符号分南北。
2. `factory.prebuildPool`（已下单 / 正在建造的预建造体）：同样的 `id == i` + `protoId/modelIndex` 过滤，按 `pos` 分南北。
   - **为什么必须扫 prebuildPool**：2711 放下后先进入预建造池、由建造机建成后才进 `entityPool`。只扫 `entityPool` 时，同一极点连点两次（第一座还没建完）会被放过，最终建出两座 → 破坏「每极 1 座」硬契约。

**同一批预览内的重复**：`EvaluateBatch` 在遍历中把「本批已占用的极点」就地标记（`northTaken/southTaken = true`），因此一次系列放置 / 一次蓝图粘贴里出现第二座同极 2711 也会被拦（`ExceededMaximum`）。

**配置复用**（未新增配置项）：`[Features] PowerPlants.PoleBuildGuard`（总开关，默认 true）、`PowerPlants.PoleMaxLatitudeDeg`（默认 2.0°，代码里 clamp 到 0.1–30°），沿用原 `ConfigEntry`。

---

## 3. 文案与实际日志格式

### 文案（中文，与现有实现措辞一致）

| 拒绝原因 | `EBuildCondition` | 文案（`BuildPreview.conditionText` 与静态 `GetConditionText` 相同） |
|---|---|---|
| 不在极点 | `BuildInEquator`（38） | `黎明之光只能建造在南北极点格点上` |
| 该极点已建有 2711 | `ExceededMaximum`（41） | `该极点已建有黎明之光（每个极点限 1 座）` |

- 逐预览路径（`conditionText` 属性 Postfix）：只在 `bp` 是 2711 时覆盖，原版采集器的「采集器只能在赤道上搭建」不受影响。
- 静态路径（`GetConditionText` Prefix）：蓝图粘贴提示面板逐条用 `BuildPreview.GetConditionText(枚举)` 渲染（`UIBpPasteTipController`），只拿到枚举、拿不到预览对象。因此用**帧级窗口**覆盖：只在「本帧或上一帧刚刚真的拦下一座 2711」时把 38/41 换成上表文案，其余时候原样返回。
  - 已知小瑕疵：若同一帧内既有一条原版「采集器不在赤道」错误、又刚拦了 2711，提示面板里采集器那条可能短暂（1 帧）显示成 2711 文案；不影响拦截与建造结果。见 §4。

### 日志（`[PowerPlants]` 前缀，按 key 限频 3 秒，不逐帧刷屏）

建造条件命中（`Click/_Path/_Inserter/_Addon/BlueprintPaste.CheckBuildConditions`，`context` 为 `手持放置/传送带/分拣器/附加件/蓝图粘贴/蓝图预检`）：

```
[PowerPlants] 2711 建造拦截（手持放置）：建造点不在极点，|dir.y|=0.31234 < 阈值 0.999391（2.00° 极区）。
[PowerPlants] 2711 建造拦截（蓝图粘贴）：该极点已建有黎明之光（每个极点限 1 座）。
```

蓝图预检（`CheckBuildConditionsPrestage` 兜底路径）：

```
[PowerPlants] 2711 蓝图预检拦截：蓝图含 2 座黎明之光，一次粘贴只能落在一个极区（每个极点限 1 座）。
[PowerPlants] 2711 蓝图预检拦截：南北极都已建有黎明之光，蓝图中的 2711 无处可放。
[PowerPlants] 蓝图预检逐座判定异常（退回蓝图级判定）：<异常>          ← 仅异常时，warning
```

挂载期日志见 §1；`PoleBuildGuard=false` 时：`[PowerPlants] PoleBuildGuard=false，跳过极点建造补丁。`

---

## 4. 仍无法拦截的路径（诚实清单）

1. **`[Dev] place` / `build` 等 DevConsole 命令**：直接 `factory.AddEntityDataWithComponents` / `AddPrebuildDataWithComponents` + `BuildFinally`，不经过任何 `BuildTool_*.CheckBuildConditions`，**本补丁不拦**（Lead 已确认这是预期行为）。→ 极点限制的实机验证不能用 devcmd 建造，必须走 UI 建造 / 蓝图粘贴（见 §5）。
2. **其它 MOD / 脚本直接调 `PlanetFactory`**（`AddEntity`/`AddEntityDataWithComponents`/`BuildFinally` 等）：我们只拦建造工具的「条件检查层」，不拦工厂层 API（设计 §11.4 明确不推荐在 `AddEntity` 层做，避免影响存档/其它系统）。
3. **旧存档 / 已有实体不追溯**：读档或在关闭补丁时放下的非法 2711 不会被拆除、也不会被本补丁迁移；限制只对「本次新建」生效。若需清理，需人工拆除。
4. **蓝图预检的兜底路径只在「无需坐标即可确定」时拦截**：`bpPool` 尚未生成（光标未落定）时，只有「蓝图含 ≥2 座 2711」或「南北极都已被占」会立即拦；「单座但位置不在极点」要等预览生成后（同帧后续 Prestage 调用 / stage 1 的 `CheckBuildConditions`）才拦。正常操作下玩家看不到差别。
5. **文案的帧级窗口**：静态 `GetConditionText` 只在拦截发生后的 1 帧内覆盖；极端情况下同一帧内原版采集器的赤道文案可能被短暂显示为 2711 文案（仅提示文字，不改变任何判定/扣料）。
6. **多人（Nebula）**：判定在本地客户端做，服务端不保证同步；设计 v1 未承诺多人。
7. **极区内的其它占用**：只判 2711 自身是否重复，不检查极点格点是否被其它建筑/矿脉占用（原版 `Collide` 等条件仍会独立拒绝）。

---

## 5. Lead 实机验证步骤

> 前置：**先关游戏**再替换 DLL（Lead 统一构建）；重启后先看 `BepInEx/LogOutput.log` 的启动段。

### 5.0 启动自检（日志）

按顺序应出现：

```
[PowerPlants] 安装中：DynamicFuelTier=True PoleBuildGuard=True
[PowerPlants] 极点判定阈值 |dir.y| >= 0.999391（2.00°）
[PowerPlants] 2711 极点建造拦截已挂载 8 个补丁点：BuildTool_Click.CheckBuildConditions / BuildTool_Path.CheckBuildConditions / BuildTool_Inserter.CheckBuildConditions / BuildTool_Addon.CheckBuildConditions / BuildTool_BlueprintPaste.CheckBuildConditions / BuildTool_BlueprintPaste.CheckBuildConditionsPrestage / BuildPreview.conditionText / BuildPreview.GetConditionText(EBuildCondition)
```

- 若只有 7 个或出现 `极点补丁目标缺失，跳过：…` / `极点补丁挂载失败，跳过：…`：按该行 label 回查游戏版本是否改了方法名；其余点仍生效。

### 5.1 手持建造（**必须 UI 建造，`[Dev] place` 不经过条件检查，验不出**）

1. 赤道（或任意非极区）手持 2711：预览应显示禁止光标 + 文案「黎明之光只能建造在南北极点格点上」；松手**不落地、物品不扣**；日志出现 `2711 建造拦截（手持放置）：建造点不在极点，|dir.y|=…`。
2. 到北极格点放一座：成功。
3. 同北极再放第二座：预览禁止 + 「该极点已建有黎明之光（每个极点限 1 座）」；不落地、不扣物品。
4. **同一极点连点两次**（第一座还在预建造池、建造机没飞完）：第二座也必须被拦（验证 `prebuildPool` 计数生效）。
5. 南极同理各 1 座；南北极各一座共存时，全星球共 2 座。

### 5.2 蓝图粘贴（设计要求的旁路，必验）

1. 把 2711 存进蓝图；在**非极点**地面粘贴：stage 0 预检就应报错——提示面板出现「黎明之光只能建造在南北极点格点上」类文案 + 日志 `2711 建造拦截（蓝图预检）`；红框/禁止光标；确认不落地、不扣物品、不扣蓝图材料。
2. 在极点粘贴且该极**已有** 2711：提示「该极点已建有黎明之光（每个极点限 1 座）」。
3. 在空着的极点粘贴：应成功落地（不要误拦合法蓝图）。
4. 蓝图里含 **2 座** 2711：预检日志 `2711 蓝图预检拦截：蓝图含 2 座黎明之光…`，不落地。
5. 拖拽/多点粘贴（dotsCursor > 1）且蓝图含 1 座 2711、极点已有 1 座：不得一次贴出第二座。

### 5.3 回归（确认没误伤原版）

1. **原版矿机**在赤道建造：提示仍是原版「采集器只能在赤道上搭建」（验证静态文案帧级窗口没改错）。
2. 传送带 / 分拣器 / 附加件正常放置无障碍；2710 黎明引擎数量无限制，功率/燃料档位不受影响（连续放 3 座均成功）。
3. 关开关回归：`BepInEx/config/DSP-MechDawn.cfg` 里 `[Features] PowerPlants.PoleBuildGuard = false` → 重启后日志 `PoleBuildGuard=false，跳过极点建造补丁。`，赤道可放、每极可多座。

### 5.4 日志限频

连续在赤道移动/连点，`[PowerPlants] 2711 建造拦截（手持放置）…` 最多约每 3 秒一条（不是每帧刷屏）；不同拒绝原因各自独立限频。
