# 工厂级私有存档容器（MDSE）实现说明（2026-11-10）

> 目标：修复 0.2.0 内测档的 **P0 读档坏档**：`save t1` 后读档，`Player.log` 报
> `OverflowException at System.Object.__icall_wrapper_ves_icall_array_new_specific at GameStatData.Import`
> ← `GameData.Import` ← `GameSave.LoadCurrentGame`，游戏卡在 `GameMain.isNull=True`。
> 交付文件：`Core/FactorySaveSection.cs`（新）、`Plugin.cs`、`Features/MaterialReformer/MaterialReformerPatches.cs`、
> `Features/MaterialReformer/MaterialReformerState.cs`、`Features/MassDriver/MassDriverPatches.cs`、
> `Features/MassDriver/MassDriverSaveState.cs`、`Plugin.cs`；本文档。
> 约束：未修改其它目录、未执行 `dotnet build`；已用 Roslyn csc 做临时编译 + 纯逻辑 round-trip 测试（见 §5）。

---

## 1. 根因（为什么必须收敛成一个容器）

2705（MaterialReformer）和 2706（MassDriver）原本各自用 Postfix 在 `FactorySystem.Export(BinaryWriter)` /
`FactorySystem.Import(BinaryReader)` 的**尾部追加自己的段**：

- 2705 的补丁是 `[HarmonyPatch]` 特性类，由 `Plugin.Awake` 里的 `harmony.PatchAll(...)` 注册；
- 2706 的补丁是运行时 `harmony.Patch(...)`，由 `FeatureRegistry.InstallAll(...)` 注册。

两者默认优先级都是 400，但**注册时机不同**。Harmony 对同优先级 Postfix 的执行顺序并不保证与
「写入顺序 vs 读取顺序」一致（补丁索引/排序规则不承诺跨方法对称），于是可能出现：

```
Export 写出的顺序： MRFN 段 → MDRV 段
Import 读取的顺序： 先按 MDRV 的读取器去读 MRFN 的字节
→ 把 MRFN 的 version/count 当作 MDRV 的 payloadLength 等字段
→ 读指针偏移错乱 → 后续原版 FactorySystem 段、enemySystem 等整体错位
→ GameStatData.Import 数组长度变成天文数字 → OverflowException
```

**结论**：只要还有「两个独立 Postfix 各自追加段」的形态，就无法保证对称。必须收敛为**唯一容器**：
一个补丁写出全部特性段（固定顺序），一个补丁按 `featureMagic` 分派读取（与顺序无关）。

---

## 2. 设计

### 2.1 容器段格式（小端）

```
uint32 SectionMagic = 0x4D445345  ("MDSE" = Mechanical Dawn Save Envelope)
byte   SectionVersion = 1
byte   FeatureCount
FeatureCount × {
  uint32 FeatureMagic        // 特性魔数，如 0x4D52464E "MRFN"、0x4D445256 "MDRV"
  int32  PayloadLength       // 下面 payload 的字节数（上限 16 MB）
  byte[] Payload             // 该特性自己的序列化内容（版本号由特性写在自己 payload 内）
}
```

写入顺序 = **注册顺序**（本插件固定为 `MRFN` → `MDRV`，即 2705 在前、2706 在后）。

### 2.2 关键行为

| 场景 | 行为 |
|---|---|
| Export | 每个特性先写进独立 `MemoryStream`，成功且非空才计入 `FeatureCount`；单特性序列化异常只 warning + 跳过该段，**不会写坏存档** |
| 特性关闭/无内容 | write 回调返回 → payload 为 0 字节 → 容器跳过该段（不写） |
| Import 首个 4 字节 ≠ MDSE | 回退读指针并直接 return（没有本容器段的旧档/关闭特性保存的档都能正常加载） |
| Import 特性分派 | **按 FeatureMagic 查注册表**，不依赖读取顺序；未知 magic 只跳过并消费长度（向前兼容/向后兼容） |
| 单特性读异常 | 只 warning，跳过该段，不影响其它特性与引擎后续段（payload 已整体读出/消费） |
| 越界保护 | `FeatureCount > 64`、`PayloadLength < 0 || > 16MB`、剩余字节不足 → 明确报错并停止解析（不抛给引擎） |
| 旧内测档（裸 MRFN/MDRV） | **不支持**：首 4 字节会是 MRFN/MDRV，容器回退并打 `LogError` 明确提示「0.2.0 之前的内测档裸私有段格式已废弃」；测试档 t1 作废，用新构建重新存档即可 |

### 2.3 注册 API

```csharp
// Core/FactorySaveSection.cs
FactorySaveSection.Install(Harmony harmony);   // 唯一挂 FactorySystem.Export/Import 的地方（幂等）
FactorySaveSection.Register(
    uint magic, string name,
    Action<BinaryWriter, FactorySystem> write,
    Action<BinaryReader, FactorySystem> read);   // 顺序 = 写出顺序
FactorySaveSection.Register(uint magic, string name, Action<BinaryWriter> write, Action<BinaryReader> read); // 简便重载
FactorySaveSection.RegisterImportBegin(Action<FactorySystem> callback); // 每次工厂读档开始时回调（清理同进程残留状态）
```

接入点（`Plugin.Awake`，在 `harmony.PatchAll` 之后、`FeatureRegistry.InstallAll` 之前，独立 try/catch）：

```csharp
FactorySaveSection.Install(harmony);
MaterialReformerPatches.RegisterFactorySaveSection();   // featureMagic = MRFN
MassDriverPatches.RegisterFactorySaveSection();         // featureMagic = MDRV
```

### 2.4 特性侧改动

- **2705**：删除 `MaterialReformerPatches` 里的 `PatchFactorySystemExport` / `PatchFactorySystemImport` 两个
  `[HarmonyPatch]` 类；`MaterialReformerSave.Write(BinaryWriter, FactorySystem)` / `TryRead(BinaryReader,
  FactorySystem, out string)` 改为「**payload 内格式**」：`version(1) + count(4) + entries`（去掉自带 magic/回退）。
  读档后的 `FixupInserterCareNeeds` 移为 `MaterialReformerPatches` 的容器读回调内调用。
- **2706**：删除 `MassDriverPatches` 里 Export/Import 的 `harmony.Patch` 挂载与两个 Postfix；新增
  `RegisterFactorySaveSection()` 向容器注册（write 在特性关闭时返回空；read 保持原有「暂存待恢复表 + Scan 时按
  entityId 恢复」逻辑）。另外注册 `RegisterImportBegin`：每次工厂读档先 `MassDriverCore.ClearPlanet(planetId)`，
  清理同一进程内上一次读档残留的全局 `DriverState`（本档没有 MDRV 段时也必须清）。
- 容器是唯一 `FactorySystem.Export/Import` 补丁；本次改动后全工程 grep 确认没有第二处挂载。

---

## 3. 文件清单

| 文件 | 改动 |
|---|---|
| `Core/FactorySaveSection.cs` | **新增**：容器头/注册表/Export/Import/分派/ImportBegin 回调 |
| `Plugin.cs` | `Awake` 里新增容器安装 + 两个特性段注册（独立 try/catch，失败只降级为「私有段不落盘」） |
| `Features/MaterialReformer/MaterialReformerPatches.cs` | 删除 2 个 `[HarmonyPatch]` 存档类；新增 `RegisterFactorySaveSection()`、`FixupInserterCareNeeds` 移到外层 |
| `Features/MaterialReformer/MaterialReformerState.cs` | `Write`/`TryRead` 改为容器 payload 格式（无 magic、无读指针回退） |
| `Features/MassDriver/MassDriverPatches.cs` | 删除 Export/Import 挂载与 Postfix；新增 `RegisterFactorySaveSection()` + ImportBegin |
| `Features/MassDriver/MassDriverSaveState.cs` | `Write`/`TryRead` 改为容器 payload 格式（`version + count + entries`，无 magic/len） |
| `Core/IMPLEMENTATION-工厂存档容器.md` | 本文档 |

---

## 4. 顺序与兼容性

- 容器内特性顺序固定（注册顺序：`MRFN` → `MDRV`），且读侧按 magic 匹配 → **与补丁注册时机无关**，
  这是本次修复的核心。
- 旧档（没有 `MDSE` 段）：4 字节 magic 不匹配 → 回退 → 引擎继续按原版位置读，**完全不受影响**。
- **0.2.0 之前的内测档**（裸 `MRFN` / 裸 `MDRV` 段）：**不再读取**。首 4 字节会命中已知旧 magic，容器打
  `LogError` 明确提示后回退（该档的段字节仍留在引擎流中间，可能继续报错）。处理方式：用旧构建读档后
  重新存档，或直接作废该内测档（t1 作废）。
- 容器失败（安装/注册/写段异常）：只降级为「私有段不落盘」，不影响原版存档与其它功能；下个存档重新尝试。

---

## 5. 纯逻辑 round-trip 自测（已运行，ALL PASS）

### 5.1 方法

用 SDK 自带 Roslyn 直接编译（**不是 `dotnet build`**，输出到 `%TEMP%`，不写工程 `obj/bin`）：

1. 全部工程 `.cs` + 一个临时测试 `.cs` 编译成 `rt.exe`（`/r:` 引用游戏 `DSPGAME_Data/Managed` 全部程序集、
   `BepInEx/core/BepInEx.dll`、`0Harmony.dll`、`CommonAPI.dll`）；
2. 测试里通过 `RegisterFactorySaveSection()` **注册真实的 MRFN + MDRV 两段**；
3. 用 `FormatterServices.GetUninitializedObject(typeof(FactorySystem))` 造一个不跑构造函数的
   `FactorySystem` 作为上下文（测试只关心序列化容器，不碰工厂字段）；
4. 反射调用容器私有 Postfix `FactorySystemExportPostfix(fs, BinaryWriter)` 写入 `MemoryStream`，
   再 `FactorySystemImportPostfix(fs, BinaryReader)` 读回；
5. 断言 header、feature 顺序、读回消费长度、反序数据、无段回退、未知 magic、截断等行为。

### 5.2 测试脚本（核心片段，完整脚本见本节说明可复现）

```csharp
// 1) 给 Plugin.Log 一个真实 ManualLogSource（容器/特性会打日志）
typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    .SetValue(null, new ManualLogSource("rt"), null);

// 2) 注册真实两段（顺序 = 写出顺序：MRFN → MDRV）
MaterialReformerPatches.RegisterFactorySaveSection();
MassDriverPatches.RegisterFactorySaveSection();

// 3) 无构造 FactorySystem 作为上下文
FactorySystem fs = (FactorySystem)FormatterServices.GetUninitializedObject(typeof(FactorySystem));
MethodInfo export = typeof(FactorySaveSection).GetMethod("FactorySystemExportPostfix", BindingFlags.Static | BindingFlags.NonPublic);
MethodInfo import = typeof(FactorySaveSection).GetMethod("FactorySystemImportPostfix", BindingFlags.Static | BindingFlags.NonPublic);

// 4) 写 → 读 → 比对
MemoryStream ms = new MemoryStream(); BinaryWriter bw = new BinaryWriter(ms);
export.Invoke(null, new object[] { fs, bw }); bw.Flush();
byte[] bytes = ms.ToArray();                     // header + MRFN 段 + MDRV 段

MemoryStream rms = new MemoryStream(bytes); BinaryReader br = new BinaryReader(rms);
import.Invoke(null, new object[] { fs, br });
Debug.Assert(rms.Position == bytes.Length);      // 恰好消费整段
```

### 5.3 实测输出（2026-11-10）

```
== MDSE factory save container round-trip ==
PASS  找到容器 Export/Import 私有 Postfix
section bytes = 32
PASS  段至少包含 header + 2 个空特性段
PASS  header magic = MDSE
PASS  header version = 1
PASS  featureCount = 2
PASS  feature[0] magic = MRFN (2705 在前)
PASS  feature[1] magic = MDRV (2706 在后)
PASS  两段 payload 长度 > 0（version + count=-1）
PASS  读回不抛异常
PASS  读回恰好消费整段（不吞/不多读）
PASS  特性段顺序反过来也能按 magic 正确处理
PASS  无 MDSE 段时回退读指针（旧档兼容）
PASS  未知特性 magic 被跳过并消费
PASS  截断 payload 不抛异常（隔离）
RESULT: ALL PASS
```

同时最终全工程编译校验：48 个 `.cs`、**0 error**（仅 1 条无关的 `/noconfig` warning）。

---

## 6. 实机验证步骤（Lead）

1. 启动游戏看日志：
   - `[工厂存档容器] 已挂载 FactorySystem.Export/Import 后缀（magic MDSE，单一容器段）`
   - `[工厂存档容器] 已注册私有段 MaterialReformer(2705) magic=MRFN（第 1 个）`
   - `[工厂存档容器] 已注册私有段 MassDriver(2706) magic=MDRV（第 2 个）`
   - 若有 `[MassDriver] 已挂载 FactorySystem.Export 后缀` 之类的旧日志 → 部署的是旧 dll。
2. 建 2705 + 2706 各一台（两个特性都写段），给它们塞料；**存档**（新档，非 t1）。
3. **读档**：应正常进游戏；`Player.log` 不再出现 `OverflowException`/`GameStatData.Import` 堆栈，
   `GameMain.isNull` 不应为 True。
4. 读档后日志应有：
   - `[工厂存档容器] ...` 无 error；
   - `[MaterialReformer] 存档私有段已恢复：OK，恢复 N 台`（VerboseLog 开启时）
   - `[MassDriver] 存档私有段：OK，待恢复 N 台` + `读档恢复：帆=... 货物=...`
5. 反复「存档 → 读档」两次确认幂等；再测「只建 2706」「只建 2705」「两座都拆掉后再存」三种组合。
6. 旧档回归：随便一个 **没有本 MOD 私有段** 的旧档读入，应正常（容器 magic 不匹配回退）。
7. 若读到 0.2.0 之前的内测档（裸段），应看到
   `[工厂存档容器] 检测到 0.2.0 之前的内测档裸私有段（MRFN/MDRV）...` —— 该档按本文档作废，
   用旧构建读档后重新存档，或用新构建开新档。

---

## 7. 已知限制 / 后续

1. 容器只覆盖 **本插件** 的工厂级私有段；其它插件若也 Postfix `FactorySystem.Export/Import`，跨插件
   顺序仍取决于 BepInEx 插件加载顺序（通常稳定）。若未来成为问题，可推动统一「尾部容器」协议。
2. 单个特性 payload 上限 16 MB、最多 64 个特性段；超出视为损坏并停止解析（防坏档）。
3. 0.2.0 之前的内测档不兼容（裸 MRFN/MDRV 无法安全跳过），已在 §4 明确；t1 作废。
4. `RegisterImportBegin` 目前只用于 2706 清理全局 `DriverState`；它是「每次工厂 Import 都会调用」，
   因此同一进程内重新读档不会残留上一个档的 2706 状态。
