# P0 修复：本 MOD 新档「存盘后读不回来」——读档按存档标记重建固定 6 轨

> 实现日期：2026-11-10
> 负责范围：`Features/Worldgen/`（新增 `WorldgenSaveFlag.cs` 与本文件；改 `WorldgenFeature.cs` / `WorldgenPatches.cs` / `BirthGalaxy.cs` / `NOTES.md`）
> 未运行 `dotnet build`（Lead 统一构建）；未启动游戏（Lead 按 §10 实机验证）。

---

## 1. 结论摘要

| 项 | 内容 |
|---|---|
| 根因 | 存档里的 galaxy runtime 数据按「6 轨（母星 6 颗行星）」保存；读档时 `GameData.Import` 用 `gameDesc` 重新 `UniverseGen.CreateGalaxy`，旧逻辑「读档跳过 6 轨重建」只生成原版 4 颗母星行星 → `galaxy.ImportRuntimeData` 找不到 105/106 的 astroId → 跳过读该条数据 → 字节流错位 → `statistics.Import` 读出天文数字 → `OverflowException`/`OutOfMemoryException`，卡在 `GameMain.isNull=True` |
| 修复 | 在存档尾部写一个 18 字节的「世界生成标记」（magic=`MDWG`）；`GameData.Import` 前缀在尾窗扫描识别它；`UniverseGen.CreateGalaxy` 前缀遇到「读档 + fixedLayout=1」时**强制执行与新建档完全相同的 6 轨重建**（`BirthGalaxy.RebuildForSavedLayout`，即使当前 `FixedBirthSystem=false` 也重建） |
| 旧档 | 无标记 → 维持原逻辑（跳过重建、不动矿脉），§16.1 零影响 |
| 新的已坏档 | 本次修复前生成的 `t2` 这类档**没有标记**，无法自动修复（标记不存在就无法判断它本来是 6 轨）；需重开新档（Lead 已明确不要求修环境遗留档） |
| 附带 | 本 MOD 档读档后，落地/扫描重新生成 raw 时继续做「稀有矿只在地中海」过滤（不重跑 §6.5 规则表注入，矿脉以存档工厂数据为准） |

## 2. 坏档机理（证据链，行号见 `_scratch/GameFull.cs`）

```
GameSave.LoadCurrentGame(200917)
  └ GameMain.data.Import(binaryReader)(200982)
      GameData.Import(193488)
        ├ gameDesc = new GameDesc(); gameDesc.Import(r)          // 193507-193508
        ├ galaxy = UniverseGen.CreateGalaxy(gameDesc)            // 193519 ★ 重新生成星系
        ├ galaxy.UpdatePoses(...) / RegeneratePlanetNames(...)
        ├ galaxy.ImportRuntimeData(r)                            // 193547 ★ 按 astroId 匹配星球
        │   ├ 读 astroId → PlanetByAstroId(astroId)              // 192661
        │   └ 找不到 → planetData == null → **跳过 ImportScannedData**（不消费该星球的字节）→ 错位
        ├ statistics.Import(r)                                   // 193563 ★ 读到垃圾 → 天文数字/OOM
        ├ mainPlayer.Import / galacticTransport.Import
        └ for factories: PlanetFactory.Import(...)               // 193596-193599
              planet = gameData.galaxy.PlanetById(id)            // 216049；缺失时 planet=null → NRE
```

`GalaxyData.ExportRuntimeData`(192601-192642) 与 `PlanetFactory.Export`(2159xx) 都是「按保存时存在的行星」逐条写 astroId。
新档固定 6 轨时母星有 101–106；读档若只重建 4 颗（101–104），105/106 的整条数据被跳过 → 后续全部错位。
因此**修复的唯一正确方向**：读档时把母星系重建回与存档一致的 6 轨（同 id、同数量）。

## 3. 存档标记格式（越小越好）

`GameData.Export` Postfix 追加，共 **18 字节**，小端：

| 偏移 | 长度 | 字段 | 说明 |
|---|---|---|---|
| 0 | 4 | `uint magic = 0x4757444D` | 小端写出即 ASCII `M D W G` |
| 4 | 1 | `byte version = 1` | 版本；未知版本视为无标记 |
| 5 | 1 | `byte flags` | bit0 = fixedBirthLayout（母星固定 6 轨）；bit1 = rareVeinFilter（保存时开启了稀有矿过滤）；bit2 = banTable（v0.16 §1.2 删矿表/母星系钛兜底已生效） |
| 6 | 4 | `int starCount` | 星数（上限保护 1..4096） |
| 10 | 4 | `int homePlanetCount` | 母星行星数（上限保护 0..64；固定布局时 = 6） |
| 14 | 4 | `uint checksum` | FNV-1a32（覆盖前 14 字节） |

**为什么追加到末尾是安全的**（`GameSave.SaveCurrentGame`，200721-200842）：
1. 文件格式 = 6 字节签名 + `long 总长`(offset 6) + 头部字段 + `GameData.Export` 数据，**没有任何尾部校验/哈希**；
2. `long position = fileStream.Position` 是在 `data.Export(binaryWriter)` **返回之后**才取，再把 position 回填到 offset 6 —— 所以 Postfix 追加的 18 字节会被计入总长；
3. 读档校验 `fileStream.Length != ReadInt64()` 因此仍然通过；`GameData.Import` 读它自己的数据段，不读尾部多出的字节。
4. 其它 MOD 若也在数据后追加尾部段：我们的标记可能不在文件最末，所以识别用**尾窗 64KB 扫描 magic**，而不是固定偏移。

## 4. Import 前缀：seek / 尾窗扫描 / 还原

`WorldgenSaveFlag.OnImportPrefix(BinaryReader __0)`（`GameData.Import` Prefix）：

```
1. 重置本次读档结果（SavedFixedLayout / SavedRareFilter / SavedBanTable / MarkerFound = 0）
2. stream = __0.BaseStream
   - stream 非 null、CanSeek；否则 warning + 按「无标记」返回
3. savedPosition = stream.Position;  positionSaved = true      // 原版 Import 从这里继续
4. length = stream.Length
   scanStart = max(0, length - 64KB);  scanSize = length - scanStart
   （scanSize < 18 → 直接返回）
5. buffer 读满 [scanStart, length)；从 buffer 末尾向前找字节 'M','D','W','G'
   对每个候选做校验（防误命中二进制数据）：
     version == 1
     flags 只允许 bit0/bit1/bit2（未知位 → 否；旧标记无 bit2 仍合法）
     starCount ∈ [1,4096]，homePlanetCount ∈ [0,64]
     checksum == FNV-1a32(前 14 字节)
    全部通过才认；命中后填充 SavedFixedLayout / SavedRareFilter / SavedBanTable / SavedStarCount / SavedHomePlanetCount
6. 找不到（原版旧档）→ 全部保持 false，Verbose 时打一行提示
7. finally：把 stream.Position 还原为 savedPosition（**无论成功/失败/异常都还原**；异常时 warning）
```

边界处理：
- **不可 seek** → warning + 按无标记处理（不会去动流）；
- **任何异常** → 重置结果 + warning，仍执行 finally 还原位置；
- 只读连续 64KB，不做任何写操作；`BinaryReader` 对 FileStream 无内部预读缓冲，seek 后还原位置是安全的；
- 每次 `GameData.Import` 都会重置结果，避免进程内多次读档串档。

## 5. Export 后置：写标记的判据

`WorldgenSaveFlag.OnExportPostfix(BinaryWriter __0)`（`GameData.Export` Postfix）：

- `fixedLayout` 判据（比只看行星数更严）：
  `BirthGalaxy.LastRebuildSucceeded`（本会话重建成功） && 母星 `planetCount == BirthGalaxy.TrackCount(6)` && 第 3 颗行星存在 && `galaxy.birthPlanetId == 母星第 3 颗行星.id`
  → 即「第 3 轨就是出生星球」，这是本 MOD 固定布局的签名；
- `rareFilter` 判据：`RareVeinPolicy.Enabled && WorldgenFeature.ModWorldgenSaveOrigin`
  - `ModWorldgenSaveOrigin`：新宇宙=true；读本 MOD 档=沿用存档标记；读**原版旧档**=false。
  - 这样把原版旧档读进来再存盘时，不会给它打上 rareFilter 位（避免下次读档在旧档上开启过滤，违背 §16.1）；
- `banTable` 判据：`RareVeinPolicy.Enabled && WorldgenFeature.ModWorldgenBanOrigin`
  - `ModWorldgenBanOrigin`：新宇宙=true；读带 `FlagBanTable` 位的 v0.16 存档=true；读 0.15.0 旧 MOD 档 / 原版旧档=false。
  - 读 0.15.0 旧档再存盘保持 `banTable=0`（不把旧档升级成 v0.16 档）；`SavedBanTable` 由读档解析 flags bit2，旧档为 false；
  - 旧档 `rareFilter` 位仍按 `ModWorldgenSaveOrigin` 保留原意（旧 MOD 档继续带 `rareFilter=1`）。
- 星数/行星数越界、`GameMain.data/galaxy/stars/planets` 不可用 → **不写**并 `LogWarning`（不影响存档本身，但下次读档按无标记处理）；
- 写完后 `LogInfo`：`[Worldgen] 已写入存档标记：fixedLayout=… rareFilter=… banTable=… starCount=… homePlanetCount=…（尾部 18 字节）。`

## 6. 判定矩阵（新档 / 本 MOD 档 / 原版档）

| 场景 | 存档标记 | 读档行为 | 日志 |
|---|---|---|---|
| 新宇宙（`GameData.NewGame → CreateGalaxy`） | — | 正常 6 轨重建 + §6.5 注入 | `检测到新宇宙` / `固定开局星系重建完成` |
| 本 MOD 档（fixedLayout=1） | 有 | **强制重建同布局**（即便当前 `Worldgen.FixedBirthSystem=false`） | `读档：检测到本 MOD 世界生成标记…` + `读档：按存档标记重建固定 6 轨完成` |
| 本 MOD 档（fixedLayout=0，例如当时关了固定开局） | 有 | 不重建（存档本来就是原版 4 轨形状，重建反而会错位） | 同上「检测到标记」，无重建日志 |
| 本 MOD 档（fixedLayout=1，但当前主题解析失败） | 有 | 重建失败 → 打 `LogError` 明示「存档形状不匹配，读档可能失败」，可用 `Worldgen.ThemeOverrides` 兜底 |  |
| 原版旧档 / 无标记 | 无 | 保持旧行为：跳过重建、不动矿脉（§16.1） | `尾窗未找到世界生成标记` + `读取存档…保持存档原样` |
| 修复前生成的已坏 6 轨档（如 `t2`） | 无 | **无法自动修复**（无法区分它原本是 6 轨）；需重开新档 | 按原版旧档处理 |
| `EnableWorldgen=false` | 不装补丁 | 不写标记、不重建（与修改前一致） | `已禁用…不安装任何补丁` |
| 存档标记补丁安装失败 | — | **自动关闭固定开局星系**（避免生成存盘后读不回来的宇宙） | `存档标记补丁未就绪 → 自动关闭固定开局星系` |

读档后过滤的继续生效条件：
- 稀有矿过滤：存档标记 `rareFilter=1` 且 `Worldgen.OnlyMediterraneanRareVeins=true` → 读档后落地/扫描重新生成 raw 时继续过滤（只删非地中海星球稀有矿；**不重跑 §6.5 规则表注入**，出生星矿脉以存档工厂数据为准）；0.15.0 旧 MOD 档同样适用于此条（既有行为）；
- §1.2 删矿表/母星系钛兜底：仅当存档带 `FlagBanTable` 位（v0.16 新档）且配置开启（`BanTableActive=true`）；0.15.0 旧 MOD 档（只有 rareFilter）跳过，原版旧档不干预（§16.1）。

## 7. 读档重建的执行顺序

```
GameData.Import
  ├ [WorldgenSaveFlag.OnImportPrefix]      读尾窗标记 → SavedFixedLayout / SavedRareFilter / SavedBanTable
  ├ [WorldgenPatches.ImportPrefix]         _isSaveLoad = true（已有逻辑）
  ├ gameDesc.Import
  ├ UniverseGen.CreateGalaxy
  │   ├ [WorldgenFeature.OnGalaxyCreationStarting]   _rebuildSavedLayout = Enabled && SavedFixedLayout
  │   │                                            _generatingNewUniverse = Enabled && (!_isSaveLoad || _rebuildSavedLayout)
  │   ├ StarGen.CreateStarPlanets × starCount
  │   │   └ [WorldgenPatches.CreateStarPlanetsPostfix]  star.index==0 时：
  │   │        _rebuildSavedLayout ? BirthGalaxy.RebuildForSavedLayout : BirthGalaxy.Rebuild
  │   │        （RenderInternal(force=true) 绕过 BirthGalaxy.Enabled，必须匹配存档）
  │   └ [WorldgenFeature.OnGalaxyCreated]
  │        _rebuildSavedLayout 置回 false；_pendingUniverse=false（不重跑注入）
  │        rareFilter 位 → 设置 _pendingGalaxy 以继续稀有矿过滤（0.15.0 旧 MOD 档也设置）
  │        banTable 位 → BanTableActive=true 执行 §1.2；旧档无位 → 只做稀有矿过滤
  │        WorldgenSaveFlag.ClearAfterUse()
  ├ galaxy.ImportRuntimeData(r)    ← 此时母星已是 6 颗、astroId 一致 → 不再错位
  ├ statistics.Import / factory Import / …
  └ （结束）
```

## 8. 配置变化说明（C）

- 读档重建**按当前配置**执行（`Worldgen.ThemeOverrides`、`Worldgen.Table/Mode`、`Worldgen.MoveAsterBelt` 等）；
- `ThemeOverrides` 改变时：母星行星**数量与 astroId 不变**（读档字节流安全），但星球主题/类型可能不同；矿脉以存档工厂数据为准，因此不会被这个重建重置；
- `Table/Mode` 只影响新建档时的出生星注入；读档时**不会重跑注入**，所以改这两个配置不影响读档结果；
- 日志会打印「当前配置 Table=… Mode=… ThemeOverrides=…」并提示「若改过配置，矿脉/主题可能与存档时不同」；
- 若 `ThemeOverrides` 把地中海轨指到非 Birth 分布主题，`CreateGalaxy` 末尾的 `birthPlanetId` 扫描会失败（原版 `Assert`）→ **读档可能直接失败**；这种情况日志会先打 `固定 6 轨布局重建失败`。建议不要改地中海主题（保持留空或 `Mediterranean=1`）。

## 9. 预期日志（关键行）

新档 + 存盘：
```
[Worldgen] 存档标记补丁已应用：GameData.Export Postfix + GameData.Import Prefix（尾部 MDWG 标记，18 字节）。
[Worldgen] 检测到新宇宙：seed=777 birthPlanetId=103（规则表 Full，Replace）
[Worldgen] 固定开局星系重建完成：6 轨（原版 4 颗 → 6 颗）；…
[Worldgen] 已写入存档标记：fixedLayout=1 rareFilter=1 starCount=64 homePlanetCount=6（尾部 18 字节）。
```

重启读档：
```
[Worldgen] 读档：检测到本 MOD 世界生成标记（fixedLayout=1 rareFilter=1 starCount=64 homePlanetCount=6）。
[Worldgen] 读档：检测到本 MOD 存档标记（homePlanetCount=6）→ 按存档标记重建固定 6 轨（与新建档同一套 BirthGalaxy/主题解析）。当前配置 Table=Full Mode=Replace ThemeOverrides=""…
[Worldgen] 固定开局星系重建完成：6 轨（原版 4 颗 → 6 颗）；…
[Worldgen] 读档：按存档标记重建固定 6 轨完成（当前 ThemeOverrides="…）
[Worldgen] 读档：固定 6 轨布局已重建，等待存档 runtime/工厂数据导入。
[Worldgen] 读档：本 MOD 存档标记允许继续做稀有矿过滤（只删非地中海星球的稀有矿；不重新注入 §6.5 矿表，矿脉以存档为准）。
```
原版旧档：
```
[Worldgen] 读档：尾窗未找到世界生成标记（按原版旧档处理，不重建固定布局、不动矿脉）。
[Worldgen] 读取存档（GameMain.Import）：未检测到本 MOD 世界生成标记（原版旧档）→ 跳过…保持存档原样。
```

## 10. Lead 实机验证步骤

> 前置：Lead 统一构建；日志过滤 `[Worldgen]`。顺序必须是「新档 → 存盘 → **重启进程** → 读档」，同进程内读档也走同一 Import 路径，但重启才能验证真实链路。

1. 启动游戏进主菜单/任意场景，DevConsole 执行 `newgame 777`，等进入游戏。
2. 日志确认：
   - `[Worldgen] 存档标记补丁已应用：GameData.Export Postfix + GameData.Import Prefix…`；
   - `[Worldgen] 检测到新宇宙：seed=777 birthPlanetId=103`；
   - `[Worldgen] 固定开局星系重建完成：6 轨（原版 4 颗 → 6 颗）`。
3. 在游戏里等落地说完（避免存档时 planet data 半初始化），DevConsole 执行 `save t4`。
4. 日志确认：`已写入存档标记：fixedLayout=1 rareFilter=1 starCount=64 homePlanetCount=6（尾部 18 字节）`，且 `SaveCurrentGame(t4) -> True`。
5. **重启游戏进程**（或在主菜单回退后由 `AutoLoadSave` 生效的路径）。
6. 用 BepInEx 配置 `[Dev] AutoLoadSave=t4` 启动（或 DevConsole `load` 读档，若已实现）。
7. 期望：
   - 能正常进入游戏、不再卡 `GameMain.isNull=True`，无 `OverflowException`/`OutOfMemoryException`；
   - 日志依次出现：`读档：检测到本 MOD 世界生成标记（fixedLayout=1…）` → `读档：…按存档标记重建固定 6 轨` → `固定开局星系重建完成：6 轨` → `读档：按存档标记重建固定 6 轨完成` → `读档：固定 6 轨布局已重建`；
   - 进游戏后星图母星系仍是 6 颗行星，出生星 103 仍在地中海；
   - 再 `loadplanet 105/106` 应能载入工厂，日志 `工厂加载：星球 id=105/106 …`（矿脉数符合存档）。
8. 旧档回归（§16.1）：用改造前/不带标记的旧档读档 → 日志只有 `尾窗未找到世界生成标记` + `未检测到本 MOD 世界生成标记（原版旧档）`，不重建、不动矿脉、能正常进游戏（旧档本身若曾因其它 MOD 损坏则属环境遗留）。
9. 回滚验证（可选）：`Worldgen.FixedBirthSystem=false` 新开档 → 标记 `fixedLayout=0`；存盘后再读档 → 不重建（存档本来就是 4 轨形状），能正常进游戏。

## 11. 安全设计（防坏档兜底）

1. **写标记失败**（`GameData.Export` Postfix 异常/方法缺失）：只 `LogWarning`，不阻断存档；但读档会按无标记处理（固定布局档会读不回来）→ 这是为什么第 2 条兜底存在。
2. **补丁安装失败**：`WorldgenFeature.Install` 自动 `BirthGalaxy.Configure(false, …)` —— 宁可不做固定 6 轨，也不生成存盘后读不回来的宇宙。
3. **Import 前缀异常**：一律按「无标记 → 原版旧档」处理，并 `finally` 还原流位置；不会因为标记读取失败而额外破坏读档。
4. **读档重建失败**：`LogError` 明示「存档形状不匹配，读档可能失败」，并提示用 `ThemeOverrides` 兜底；不静默继续。
5. **只影响世界生成自己的档**：原版旧档无标记 → 行为与修改前完全一致（§16.1）。
6. **标记自校验**：version + flags 白名单 + 数值上限 + FNV-1a 校验和，避免尾窗误命中其它 MOD/截图/二进制数据。

## 12. 已知边界

1. **已坏档无法自动修复**：修复前生成的 `t2` 之类 6 轨档没有标记，无法判断原本布局 → 仍需重开新档（Lead 已确认不要求修环境遗留档）。
2. **读档不重跑 §6.5 规则表注入**：出生星矿脉以存档工厂数据为准，避免与存档不一致；读档日志会明确说明。
3. **读档后继续稀有矿过滤**仅当存档标记 `rareFilter=1` 且当前配置开启；读原版旧档不启用；0.15.0 旧 MOD 档同样只沿用稀有矿过滤。
4. **其它 MOD 已经在尾部追加段的顺序未知**：用尾窗 64KB 扫描 magic；若某 MOD 追加超过 64KB 的尾部段，可能找不到标记（概率极低，日志会提示「尾窗未找到」）。
5. **`GameData.Export` 被游戏其它流程复用时**（当前版本只有 `GameSave.SaveCurrentGame` 调用）：只读 `GameMain.data` 状态，不改变游戏数据。
6. **性能**：每次存档多写 18 字节；每次读档扫描 ≤64KB（一次 `Read` + 倒序 4 字节匹配），可忽略。
7. **§1.2 删矿表/母星系钛兜底**仅当新宇宙或存档带 `FlagBanTable` 位（v0.16）；0.15.0 旧 MOD 档（只有 `rareFilter`）跳过，读档再存盘保持 `banTable=0`（不升级旧档）。

## 13. 变更文件清单

| 文件 | 变更 |
|---|---|
| `Features/Worldgen/WorldgenSaveFlag.cs` | **新增**：标记格式/写标记（`GameData.Export` Postfix）/尾窗扫描与流位置还原（`GameData.Import` Prefix）/校验/状态管理；2026-12-28 修订新增 `FlagBanTable=0x04`、`SavedBanTable` 与 `banTable=0/1` 日志（仍 18 字节/version=1） |
| `Features/Worldgen/WorldgenFeature.cs` | 安装存档标记补丁（失败则自动关闭固定开局）；`OnGalaxyCreationStarting` 判定矩阵（读档+标记→重建）；`OnStarPlanetsCreated` 走 `RebuildForSavedLayout`；`OnGalaxyCreated` 消费标记/继续稀有矿过滤/打印重建结果；`MarkNewGame` 清理标记与状态；`ModWorldgenSaveOrigin` 存档来源标志；2026-12-28 修订增加 `BanTableActive`（读档分流旧档/新档）与 `ModWorldgenBanOrigin`（写标记来源） |
| `Features/Worldgen/VeinDiag.cs` | 2026-12-28 修订：`veins` 区分「稀有矿过滤生效」与「§1.2 删矿表未启用（旧档不追溯）」，旧档不误报 PASS |
| `Features/Worldgen/BirthGalaxy.cs` | `RebuildInternal(force)` + `RebuildForSavedLayout`（读档强制重建，绕过 `Enabled`）；`LastRebuildSucceeded` / `LastRebuiltPlanetCount` / `LastRebuildWasForced`；`OnNewUniverseStarting` 重置重建结果 |
| `Features/Worldgen/NOTES.md` | 追加 §12「P0 读档重建」指针与要点 |
| `Features/Worldgen/IMPLEMENTATION-读档重建.md` | 本文件 |

未修改 `Plugin.cs`（`FeatureRegistry` 会自动调用 `WorldgenFeature.Install`，无需改 Core）；未改 csproj / manifest / README / 其它目录。

## 14. 静态自检（本轮已做 / 未做）

- ✅ 括号/圆括号/方括号平衡扫描（跳过字符串与注释）通过：`RareVeinPolicy.cs` / `WorldgenFeature.cs` / `WorldgenPatches.cs` / `WorldgenSaveFlag.cs` / `BirthGalaxy.cs`。
- ✅ 引擎顺序核对：`GameSave.SaveCurrentGame` 头部总长回填时机（200826-200828）、`GameData.Import` 的 `CreateGalaxy(193519) → ImportRuntimeData(193547) → statistics.Import(193563)`、`PlanetFactory.Import` 的 `PlanetById(216049)`、`GetUnloadedCopy` 共享 `GalaxyData` 引用、`Rebuild` 依赖的 `DotNet35Random(star.seed ^ 0x4D44_0007)` 确定性。
- ✅ 新符号引用交叉核对（`WorldgenSaveFlag.*` / `RebuildForSavedLayout` / `LastRebuildSucceeded` / `ModWorldgenSaveOrigin` / `_rebuildSavedLayout`）。
- ✅ 2026-12-28 修订后构建/校验：`mechdawn-build.ps1 -Tag worldgen-flag` 0 警告 0 错误；`mechdawn-v3-validate.ps1` exit 0（失败 0 / 既有警告 2 条）。
- ❌ 未启动游戏（按纪律，验证见 §10）。
