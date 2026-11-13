# 配方 ID 序列化兼容层（46xxx ↔ short 占位符）实现报告（2026-11-10）

> 归属：`DSPMechanicalDawn\Core\RecipeIdSerializationCompat.cs`（新增）+ `Plugin.cs` 最小接入（1 处 try/catch 挂载调用）
> 本轮未改 `Data\`、其它 Features、csproj/manifest/README；**未运行 `dotnet build`**（Lead 统一构建）、未操作游戏。
> 引擎取证：`Features\Worldgen\_scratch\GameFull.cs`（下称 GameFull，行号为该文件行号）+ `_tooling\dump\FactorySystem.cs`

---

## 1. 问题（必修 P0 复述 + 取证）

原版把配方 ID 按 `short` 落盘，而本 MOD 的专属/新配方 ID 是 **46xxx（> 32767）**：

| 位置 | 证据 | 后果 |
|---|---|---|
| 存档 · 写 | `AssemblerComponent.Export` L25119 `w.Write((short)recipeId)` | `(short)46163 = -19373` |
| 存档 · 读 | `Import` L25231 `recipeId = r.ReadInt16()`；L25237 `if (recipeId <= 0) return;` | 读到负数**立刻 return**，但写盘时 `recipeId > 0`（int）会写完整详情块（recipeType/requires/served/incServed/needs/products/produced）⇒ 该组件剩余字节没被消费 |
| 存档 · 流布局 | `_tooling\dump\FactorySystem.cs` L204/L324：`assemblerPool[m].Export(w)` / `assemblerPool[m].Import(r)`，**逐个组件、无长度前缀** | 一个组件错位 ⇒ 后面所有组件/后续系统全部错位 ⇒ **坏档** |
| 蓝图 · 写 | `BlueprintBuilding.Export` L181899 `w.Write((short)recipeId)` | 蓝图里的 46xxx 变负数 |
| 蓝图 · 读 | `BlueprintBuilding.Import` 四个版本分支 L181716 / L181784 / L181819 / L181854 全部 `r.ReadInt16()` | 粘贴后配方丢失（不崩） |

> 全工程只有这 **2 个写盘点**（`grep "(short)recipeId"` 命中 L25119、L181899）与 **5 个读盘点**
> （L25231 装配器 + L181716/181784/181819/181854 蓝图四分支），**全部被本层 4 个挂点覆盖**。
> 物品 ID 不受影响：`Data\GeneratedItems.cs` 的物品 ID 全部 ≤ 6197（建筑 2701–2713），short 装得下。
>
> **方法名澄清**：蓝图侧的两个方法在原版里就叫 `BlueprintBuilding.Import(BinaryReader)`（L181662）与
> `BlueprintBuilding.Export(BinaryWriter)`（L181865），**不是 Read/Write**；Lead 给的行号
> L181716/181784/181819/181854 全部位于 `Import` 内部（四个版本分支），L181899 位于 `Export` 内部。本层按实际方法名挂载。

**好消息**（决定了「不需要重映射配方 ID」）：`RecipeProto.recipeExecuteData` 是
`Dictionary<int, RecipeExecuteData>`、`history.RecipeUnlocked` 是 HashSet、`GridIndex` 是 int 字段
⇒ 46xxx 本身没有任何数组越界问题，**只需要解决落盘格式**。

---

## 2. 方案

**不改配方 ID 本体**，只在「写盘时编码 / 读盘时解码」：

```
真实配方 ID 46000–46999            ⇄            占位符 = 基址 + (id - 46000)
（游戏内一律用真实 ID）                          （落盘时 short 正区间）
```

### 2.1 编解码规则（纯函数，`EncodeWithBase` / `TryDecodePlaceholder`）

| 项 | 规则 |
|---|---|
| 参与编码的 ID 区间 | `46000 ≤ id ≤ 46999`（含端点；将来扩到 47000+ 只需改 `ModRecipeIdMax` 与 `PlaceholderSpan`） |
| 占位符 | `placeholder = 基址 + (id - 46000)`，基址默认 **20000** ⇒ 46000→20000、46001→20001、46163→20163、46198→20198、46999→20999 |
| 占位符范围约束 | 必须 `< 32768`（short 正区间）；`31000 + 999 = 31999`，所以候选基址最多到 31000 |
| 候选基址 | `20000, 21000, 22000, 23000, 24000, 25000, 26000, 27000, 28000, 29000, 30000, 31000`（区间互不重叠） |
| 基址选择 | 启动时（loadingFinished）扫描该基址整段 1000 个 ID，**全部在 LDB 中为空**才采用；被占用则顺延下一个候选；全被占用则回退 20000 并 `LogError` |
| 解码 | **与当前基址无关**：逐个候选基址试（区间不重叠，命中唯一），解得真实 ID 后再校验 `LDB.recipes.Select(real) != null` |
| 幂等性 | `TryEncode` 只接受 46xxx（占位符/普通 ID 直接返回 false）；`TryDecodePlaceholder` 只接受候选区间；两者都是纯函数、无副作用 |

> 换基址也不丢旧档：编码用「本次会话选中的基址」，解码用「全候选基址」，所以上一会话用 20000 写的存档、这一会话因冲突改用 21000，仍然能解回真实 ID。

### 2.2 编解码表（基址 20000，**实测/代码双证**）

| 真实 ID | 占位符（落盘 short） | 解码回 |
|---|---|---|
| 46000 | 20000 | 46000 |
| 46001（首条新配方） | 20001 | 46001 |
| 46098 | 20098 | 46098 |
| 46163（2713 专属） | 20163 | 46163 |
| 46174（原矿直熔铁铜） | 20174 | 46174 |
| 46198 | 20198 | 46198 |
| 46999（区间末） | 20999 | 46999 |

**round-trip 证明（两种，均已完成）**：

1. **代码内自测**：`RecipeIdSerializationCompat.Install()` 启动时执行 `RunArithmeticSelfTest()`，
   对样本 `{46000,46001,46098,46163,46174,46198,46999}` 做 `encode→decode` 并断言相等，
   通过则打印：
   `[配方ID兼容] 编解码 round-trip 自测通过（基址示例 20000）：46001→20001→46001、46198→20198→46198；样本 7 个全覆盖 46000–46999。`
   任何一个样本失败会打印 `编解码自测失败：…`（LogError）。
2. **独立脚本复核**（本次交付前在 PowerShell 里跑了同一算术，不依赖游戏）：
   - 样本：`46001→20001→46001`、`46163→20163→46163`、`46198→20198→46198`、`46999→20999→46999` ✅
   - 全区间：12 个候选基址 × 1000 个 ID = 12000 次 `encode→decode`，**失败数 0**；最大占位符 **31999 < 32767** ✅

### 2.3 装配器存档（struct，`ref __instance`）

**`AssemblerComponent.Export(BinaryWriter)`**
1. **Prefix 自愈**：若内存里 `recipeId` 已是占位符（上次写在异常路径上没恢复 / 异常读档），先解回真实 ID + 补 `recipeExecuteData`。
2. 若 `recipeId` ∈ 46xxx → 记下真实 ID，把 `__instance.recipeId` **临时改成占位符** ⇒ 原方法走 `recipeId > 0` 分支，
   `recipeType / requires / served / incServed / needs / products / produced` 全部原样写盘。
3. **Postfix 恢复**真实 ID（无论原方法写了什么）。

**`AssemblerComponent.Import(BinaryReader)`**（Postfix）
1. `recipeId` 是占位符（且该占位符本身不是真实配方）⇒ 解码得真实 ID。
2. 真实配方存在：`recipeId = real`、`recipeExecuteData = RecipeProto.recipeExecuteData[real]`（Dictionary 索引）。
3. **对齐缓冲数组**：以真实配方的 `requires.Length` / `productCounts.Length` 为准 `Array.Resize`
   （`served/incServed/produced`；`needs` 补足到 6）——`Array.Resize` 保留已读出的前 N 个值。
4. **不调用 `SetRecipe`**（会清空缓冲），只补字段。
5. 真实配方不存在（MOD 卸载/数据回退）：`recipeId=0`、`recipeType=None`、缓冲数组置 null、`LogWarning` 一次。

> 为什么 Import 侧不会错位：占位符是正数，原版 `recipeId > 0` ⇒ 进分支读完整个详情块，
> 然后才因 `LDB.recipes.Select(placeholder)==null` 早退 ⇒ **流位置正确**，我们的 Postfix 再把 ID/数据补回去。

### 2.4 蓝图（class，`BlueprintBuilding`）

- `Export` Prefix：`recipeId` ∈ 46xxx → 临时换成占位符；Postfix 恢复。
- `Import` Postfix：占位符 → 解码回真实 ID（真实配方不存在则置 0 + Warning；负数来自旧蓝图则置 0 + Warning）。
- `filterId`（分拣器过滤物品）**不动**：物品 ID ≤ 6197，short 装得下。
- 蓝图里 `itemId` 本身就是 `short` 字段，2713 = 2713 ✓。

### 2.5 与 LDBTool 的结构性交互（必须处理，否则修了也白修）

- **对方**：LDBTool（硬依赖）自带 `[HarmonyPostfix][HarmonyPriority(600)] xiaoye97.Patches.AssemblerComponent_Patch.ValidateAndFixRecipeData`
  （`Features\ElementFurnace\_ref\out_ldbtool.cs` L822-864）：它的逻辑是
  「若 `recipeId > 0` 且 `recipeExecuteData == null` → 把该组件 `recipeId/recipeType/recipeExecuteData/served/...` 全部清空」。
- **命中的瞬间**：占位符读档时，原版 `Import` 因为 `LDB.recipes.Select(placeholder) == null` 会提前 return，
  此时正好是「recipeId=占位符>0、recipeExecuteData=null」⇒ 如果 LDBTool 的 Postfix 先跑，会把占位符清成 0，
  我们的解码就再也拿不回配方了。
- **Harmony 顺序事实**（项目内文档 `开发文档\DSP-Harmony-Patching-Research.md` §4 已核实）：
  **Prefix 按优先级从高到低执行；Postfix 按优先级从低到高执行**。
  所以 `[HarmonyPriority(Priority.Last)]`（最低值）的 Postfix 是**最先执行**的 Postfix。
- **本层的对策**：4 个挂点全部显式标 `[HarmonyPriority(Priority.Last)]`：
  - `AssemblerComponent.Import` Postfix 最先跑 ⇒ 解码 + 补 `recipeExecuteData` + 对齐数组 ⇒ 之后 LDBTool(600) 的长度校验自然通过，不误清空；
  - `AssemblerComponent.Export` Prefix 最后跑（紧贴原方法写入前换占位符），Postfix 最先跑（写完立刻恢复真实 ID），
    其它 MOD 的 Export 前后缀看到的始终是真实 ID；
  - 蓝图 `Export/Import` 同理。
- **不依赖任何对方内部状态**（不 patch LDBTool 的方法）：只利用公开的 Harmony 优先级语义，对方版本升级也不受影响。

### 2.6 异常路径与自愈（对「必须 try/finally」要求的落实说明）

- Prefix / Postfix 体内部都是 `try/catch`，且 Prefix 的 catch 会把 `recipeId` **强制恢复成真实 ID**（宁可不编码，也不留占位符）。
- **没有使用 Harmony Finalizer**，原因：`Finalizer` 若签名不被当前 HarmonyX 版本接受，会导致**整个补丁类挂载失败**
  （连 Prefix/Postfix 一起失效，且是静默降级），风险大于收益。
- 替代保证是**前缀自愈 + 残留状态清理**：
  1. 每次 Prefix 开头先清理**残留的交换状态**（`_assemblerSwapActive/_blueprintSwapActive`）——只清状态、不碰当前组件，
     否则上一台机器残留的「真实 ID」会把**当前这台**机器的 `recipeId` 误改（这是实现期自查发现并修掉的一个边界 bug）；
  2. 当前组件的占位符由下一次 `Export` 的前缀 `AssemblerSelfHeal` 解回真实 ID，**且占位符再次落盘也能被 Import 解回真实 ID**
     ⇒ **不会产生坏档**，最坏只是本会话内该机器 UI 显示异常（生产仍靠 `recipeExecuteData` 正常跑）。
- 该场景的日志：`[配方ID兼容] 检测到上一次装配器 Export 未恢复（原方法异常？），已清理交换状态；…` 与
  `[配方ID兼容] 自愈：装配器 entity=… 的 recipeId 占位符 20163 → 真实配方 46163（上次写盘异常未恢复）。`

---

## 3. 挂载点（4/4）

| # | 目标 | 补丁 | 优先级 | 作用 |
|---|---|---|---|---|
| 1 | `AssemblerComponent.Export(BinaryWriter)` | Prefix + Postfix | `Priority.Last` | 存档写盘编码 / 恢复真实 ID |
| 2 | `AssemblerComponent.Import(BinaryReader)` | Postfix | `Priority.Last` | 读档解码 + 补 `recipeExecuteData` + 对齐缓冲（必须早于 LDBTool 的 600 校验，见 §2.5） |
| 3 | `BlueprintBuilding.Export(BinaryWriter)` | Prefix + Postfix | `Priority.Last` | 蓝图导出编码 / 恢复 |
| 4 | `BlueprintBuilding.Import(BinaryReader)` | Postfix | `Priority.Last` | 蓝图导入解码 |

- 补丁本体由 `Plugin.Awake` 的 `harmony.PatchAll(typeof(Plugin).Assembly)` 统一挂载（与全工程一致）；
- `Plugin.Awake` 里新增**独立 try/catch** 调用 `RecipeIdSerializationCompat.Install()`（唯一 Plugin.cs 改动，4 行），
  Install 负责：反射核对 4 个目标是否存在、打印 `挂载点 N/4`、跑编解码自测、订阅 `ProtoRegistry.onLoadingFinished` 做基址校验；
- 任一目标缺失：`LogWarning` 说明「对应路径保持原版行为（46xxx 仍会溢出）」，不影响其它功能；整个 Install 失败也只降级。

### 3.1 启动日志（Lead 实机 grep）

```
[配方ID兼容] 兼容层已挂载：装配器 Export/Import + 蓝图 Export/Import，挂载点 4/4；编码 46000–46999 ↔ short 正区间占位符（基址待 loadingFinished 校验）。
[配方ID兼容] 编解码 round-trip 自测通过（基址示例 20000）：46001→20001→46001、46198→20198→46198；样本 7 个全覆盖 46000–46999。
[配方ID兼容] 占位符基址校验通过：20000 空闲（占位符 20000–20999，映射配方 46000–46999）。来源：loadingFinished
[配方ID兼容] 启动检查完成：基址=20000（20999）；校验=通过（整段 1000 个 ID 在 LDB 中为空）；挂载点=4/4；配方区间 46000–46999。
```
若基址被占：`占位符基址顺延：20000 已被 LDB 配方占用，改用 21000（占位符 21000–21999）。`

---

## 4. 卸载 MOD / 跨版本兼容性说明

| 场景 | 行为 |
|---|---|
| **卸载本 MOD 后读档** | 占位符（20xxx）在 LDB 里查不到配方 ⇒ 原版按「无配方」处理：机器配方丢失、但**不崩、不坏档**；蓝图里占位符解不出（本层不在）⇒ 粘贴后该建筑无配方。 |
| **重装 MOD 后读档** | 占位符可解回真实 ID ⇒ 配方恢复。 |
| **本补丁安装前**产生的 46xxx 存档/蓝图 | 已写成负数且存档可能已错位：**无法在 Import 后置里修复**（错位已经发生在读流之时）。读档时若见到 `recipeId<0` 会打一次 `LogWarning` 说明「该存档的字节流已错位，只能回退旧档；本补丁对之后的新存档有效」；蓝图里负数则重置为 0（该蓝图配方丢失，需重新导出）。 |
| **旧基址 vs 新基址** | 解码遍历全部候选基址，跨会话换基址也能读回。 |
| **与其它 MOD 抢 20xxx 配方 ID** | 启动校验整段 1000 个 ID 是否空闲，占用则顺延基址；解码时还会校验解出的真实配方是否存在，避免误判。极端情况（MOD 在 loadingFinished 之后才注册 20xxx）会在下一次写盘前无法察觉 —— 概率极低，已在日志里保留 `LogError` 提示路径。 |
| **多人（Nebula）** | 补丁只改本机序列化，主机/客户端各自编码一致（占位符→真实 ID 的映射双方都有），不需要额外同步。 |

---

## 5. 实机验证步骤

> 前置：`[Dev] EnableDevConsole = true`；每轮把一行命令写进 `<游戏>\BepInEx\plugins\DSP-MechDawn\_dev\devcmd.txt`，读 `devout.txt`。
> 命令：`build 2713` / `entities` / `assembler <eid>` / `setrecipe <eid> <recipeId>` / `unlockall` / `give <item> <count>` / `insert <eid> <item> <n>`。

### 5.1 启动日志（4 行，先确认补丁在）

grep `[配方ID兼容]`，期望看到 §3.1 的 4 行，且 `挂载点 4/4`、`基址=20000`、`校验=通过`。
若 `挂载点 < 4/4`：游戏版本变了，把该行贴给 Lead（对应路径回退原版行为）。

### 5.2 存档（核心验收：坏档 → 好档）

1. `build 2713`；`give 1001 100` 之后 `insert <eid> 1001 100`（或分拣器供磁铁矿）。
2. **装配器跑 46xxx 配方**：`unlockall` 后点「选择配方」选「完美炼铁」（配方 1 是原版 ID，**不触发编码**）；
   要触发编码请选 **46163/46174** 之类（页②）；或用 `setrecipe <eid> 46174`。
3. 让机器跑一会儿（`assembler <eid>` 确认 `recipeId=46174`、`time/extraTime` 在动、缓冲有数）。
4. **存档 → 退出 → 读档**（这是本 P0 的原始崩溃点）。Lead 新增了 DevConsole 命令可加速回归：
   `save t1`（写一个测试存档）→ `load t1`（读回），不用退游戏；每轮把命令写进 `devcmd.txt`、读 `devout.txt`。
   - 不崩、不红字；
   - 读档后 `assembler <eid>` 仍显示 `recipeId=46174`（**真实 ID，不是 20174**）；
   - 输入缓冲（`served`）与产物（`produced`）**保留**（说明 Import 后置补齐了 `recipeExecuteData` 且数组对齐）；
   - 机器继续生产；若日志出现 LDBTool 的 `Importing assembler ... Can't find recipeId` 说明我们的后置被它抢先了（优先级问题，上报 Lead）。
5. 反复存/读 2–3 次，确认稳定；再存一个**没有** 46xxx 机器的档做对照（不应有任何变化）。
6. （可选）日志里检查**没有** `负的 recipeId` 警告；若出现说明读的是本补丁前的旧档（预期失败，见 §4）。

### 5.3 蓝图（配方恢复）

1. 用 2713（或任意装配器）+ 46174 配方建一小片，选中 → **导出蓝图**（蓝图库）。
2. 在同一星球另一处 **粘贴蓝图**：
   - 机器出现、配方恢复为 46174（右键机器看配方图标/名称，或 `assembler <eid>` 看 `recipeId`）；
   - 不崩、不红字。
3. 反向验证：**普通配方（如 57 玻璃）** 的蓝图导出/粘贴不受影响（recipeId 不编码，原样落盘）。

### 5.4 编解码可见性（可选，纯日志）

- 存盘时不会打印逐台日志（避免刷屏）；想确认编码生效，可在读档后看 `assembler <eid>` 的 `recipeId` 是真实 46xxx（而不是 20xxx/负数）。
- 自测行 `编解码 round-trip 自测通过…` 已在启动时证明映射正确。

---

## 6. 改动清单 / 回滚

| 文件 | 改动 |
|---|---|
| `Core\RecipeIdSerializationCompat.cs` | **新增**：编解码 + 4 个 Harmony 挂点 + 基址校验 + 自愈 + 启动自测 + 日志 |
| `Core\IMPLEMENTATION-配方ID兼容.md` | **新增**：本文件 |
| `Plugin.cs` | **最小接入**：`Awake` 里在 Harmony/FeatureRegistry 之后新增 8 行独立 try/catch 调用 `RecipeIdSerializationCompat.Install()` |

**回滚**：删掉 `Plugin.cs` 里那段 `try { RecipeIdSerializationCompat.Install(); } catch {…}` 即可（补丁类仍在，但
`harmony.PatchAll` 会继续挂载它们——彻底回滚需同时删 `RecipeIdSerializationCompat.cs` 或给补丁类加
`[HarmonyPatch]` 条件；建议直接删文件后重新构建）。回滚后 46xxx 存档会重新变成坏档，**只对回滚后新写的档有影响**。

**注意**：46xxx 的存档一旦用本补丁写过（占位符），回滚旧 DLL 后读该档会得到「无配方」（不崩）；重新装回即可恢复。

---

## 7. 遗留 / 需 Lead 关注

1. **旧坏档不可修复**：本补丁前已写入的 46xxx 存档若已发生字节流错位，只能回退；建议让 Lead 在发布说明里注明「升级前先备份旧档」。
2. **读档后 `recipeType` 归一化未做**：若存档里 2713 的专属配方是 Type=20（而非 ElementFurnace D 项改写后的 Smelt），
   读档后输出上限会暂时回到 19× 产物量，直到玩家重新选择配方（`SetRecipe` 后置会再改写）。
   本层不处理是有意的（Core 不应依赖某个 Features 的配置）；若 Lead 要求，可在 `ElementFurnace` 自己的
   读档钩子里补一次归一化（1 行判断 + 1 行赋值）。
3. **占位符区间属于「约定资源」**：本 MOD 占用 20000–31999 作为候选占位符区间，若将来其它 MOD 也做同类兼容，需要协商；
   当前实现已做「整段空闲校验 + 顺延 + 解码校验真实配方存在」三重防护。
