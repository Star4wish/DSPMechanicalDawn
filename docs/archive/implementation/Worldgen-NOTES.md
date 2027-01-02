# 世界生成（Worldgen）调查笔记与实现方案

> 负责范围：§6 开局星系 + §2 生成相关的矿脉/珍奇分布改造。
> 本文所有行号，`GameFull.cs` 指 `Features/Worldgen/_scratch/GameFull.cs`（`Assembly-CSharp.dll` 全量反编译，600,974 行，19.5 MB，可随时重新生成或删除）；
> `PlanetAlgorithm.cs` / `PlanetGen.cs` / `UniverseGen.cs` 等单类型反编译在 `Features/Worldgen/_ref/`（已改名 `.txt`，与 MassDriver 的 `_ref/*.txt` 约定一致）。
> `_scratch/` 与 `_ref/` 都被 csproj `<Compile Remove>` 排除，只作参考，不参与编译。

## 0.1 隔离构建（重要：并行分支共存时必须加 `DefaultItemExcludes`）

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' build 'C:\XCM\DSP MOD\DSP-MechDawn\DSP-MechDawn.csproj' -c Release -v m `
  -p:BaseIntermediateOutputPath=obj\worldgen\ -p:OutputPath=bin\worldgen\ '-p:DefaultItemExcludes=**/obj/**'
```
**为什么必须多最后一个参数**：`-p:BaseIntermediateOutputPath=obj\worldgen\` 会让 SDK 的默认编译通配 `**/*.cs` 只排除 `obj\worldgen\**`，
于是其他并行分支的 `obj\Release\**`、`obj\power\Release\**` 里的生成文件（`PluginInfo.cs`、`*.AssemblyInfo.cs`）也被编译进来，
报 `CS0101 命名空间已包含 PluginInfo 的定义` / `CS0579 特性重复` 一类的假错误（我第一次构建就是 30 个这种错误）。
`-p:DefaultItemExcludes=**/obj/**` 是命令行全局属性，SDK 后续的 `$(DefaultItemExcludes);...` 追加对它无效，因此能彻底盖住。
注意 PowerShell 里含 `;` 的属性值要写 `%3B`（`MSB1006`），或者干脆只写一个 `**/obj/**`（bin 下没有 `.cs`）。


## 0. 结论先行

| 项 | 结论 | 风险 |
|---|---|---|
| 矿脉从哪来 | `PlanetAlgorithm.GenerateVeins()` 往 `PlanetRawData.veinPool` 里逐「细胞」写 `VeinData`；随后 `PlanetData.SummarizeVeinGroups()` 按 `groupIndex` 聚合成 `VeinGroup[]`；最后 `PlanetFactory.Init` 把 `PlanetRawData.veinPool` 整体拷进工厂 | 低（已实证）|
| 最安全的注入点 | **Prefix `PlanetData.SummarizeVeinGroups`**：此时 `planet.data.veinPool` 已生成完、工厂还没创建 | **低** |
| 不要碰的点 | `PlanetAlgorithm.GenerateVeins` —— 被 5 个子类 override（`PlanetAlgorithm0/7/11/12/13`），patch 基类 virtual **抓不到**，必须逐个 patch 且各子类字段是私有的 | 高 |
| 新宇宙判定 | Postfix `UniverseGen.CreateGalaxy`（只有「新宇宙」走这条；读旧存档不走）→ 拿到 `galaxy.seed` + `galaxy.birthPlanetId` | 低 |
| 存档安全 | 只处理 `ReferenceEquals(planet.galaxy, 新宇宙实例) && planet.id == birthPlanetId` 的星球；读旧存档不触发 `CreateGalaxy` → **完全不碰玩家存档**；幂等标记为天然铜 6180 | 低 |
| per-vein 改产物 | `veinPool[i].productId` 就是矿机产出（`GameFull.cs:208919`、`208658`）→ 天然铜可以借「铜矿」外观 + `productId=6180` | 低 |
| 固定开局 6 轨 | 母星系 `star.planetCount = 4` 是**硬编码**（`GameFull.cs:553407-553413`），且 `planet.id = star.astroId+index+1` 与后续恒星 astroId 强耦合 → 必须 Prefix 拦截 `StarGen.CreateStarPlanets` 自建清单，**不在 MVP 范围** | 高（L3）|
| 其他星球「0 珍奇」 | 同一 prefix 可做，但要重排 groupIndex，blast radius 大 → 留 Phase 2 | 中 |
| 天然铜矿脉名 | 矿脉名字来自 `LDB.veins`（按 `type`），不按 `productId` → 天然铜脉在 HUD 上会显示成「黄铜矿脉」，产物是天然铜 | 展示层瑕疵 |

## 1. 生成链路（新宇宙）

```
UniverseGen.CreateGalaxy(gameDesc)                         // _ref/UniverseGen.txt:30-138
  ├ StarGen.CreateBirthStar(...)                           // GameFull.cs:553118-553241（只造恒星，不造星球）
  ├ StarGen.CreateStar(...)          × starCount-1
  ├ StarGen.CreateStarPlanets(galaxy, star, gameDesc) × starCount   // GameFull.cs:553249
  │    └ PlanetGen.CreatePlanet(...)                       // _ref/PlanetGen.txt:23
  │         ├ planetData.id = star.astroId + index + 1     // :35
  │         └ PlanetGen.SetPlanetTheme(...)                // :295-446（主题/类型/algoId/mod_x/mod_y 唯一收口）
  ├ birthPlanetId = 母星系里 Distribute==EThemeDistribute.Birth 的星球  // UniverseGen.cs:118-134
  └ galaxyData.UpdatePoses(0)

（此后，星球地形/矿脉是「按需/后台线程」延迟生成的，不在 CreateGalaxy 里）
PlanetData.RegenerateRawDataImmediately()                  // GameFull.cs:207371-207392
  ├ data = new PlanetRawData(precision); data.CalcVerts()
  ├ planetAlgorithm.GenerateTerrain(...); CalcWaterPercent()
  ├ data.vegeCursor = 1; GenerateVegetables()
  ├ data.veinCursor = 1; planetAlgorithm.GenerateVeins()   // ★ 矿脉在这里写入 data.veinPool
  ├ SummarizeVeinGroups()                                  // ★ 这里聚合出 planet.veinGroups
  └ GenBirthPoints()                                       // birthPoint / birthResourcePoint0/1
```

`GenerateVeins` 的 **3 个调用点**（都在写完立刻 `SummarizeVeinGroups`）：

| 位置 | 行号 |
|---|---|
| `PlanetData.RegenerateRawDataImmediately()` | `GameFull.cs:207388`（随后 207390 汇总）|
| `PlanetModelingManager.PlanetComputeThreadMain()` | `GameFull.cs:551612`（随后 551614 汇总）|
| `PlanetModelingManager.PlanetScanThreadMain()` | `GameFull.cs:551729`（随后 551731 汇总）|

`GenerateVeins` 是 `PlanetAlgorithm` 的 **public virtual**（`GameFull.cs:544852` / `PlanetAlgorithm.cs:40-444`），但被 5 个子类 override：
`PlanetAlgorithm0`(545319，空实现)、`PlanetAlgorithm11`(546075)、`PlanetAlgorithm12`(546700)、`PlanetAlgorithm13`(547265)、`PlanetAlgorithm7`(549668)。
算法选择器：`PlanetModelingManager.Algorithm(planet)`（`GameFull.cs:551463-551486`），`planet.algoId` 1..14。

## 2. 数据结构（引擎真值）

### VeinData（单「细胞」，`_ref/VeinData.txt`）
`int id; EVeinType type; short modelIndex; short groupIndex; int amount; int productId; Vector3 pos; int combatStatId; int minerCount; int minerId0..3; int hashAddress;`
（另有非序列化的 `modelId/colliderId/minerBaseModelId/minerCircleModelId0..3`）

### VeinGroup（聚合体，`_ref/VeinGroup.txt`）
`EVeinType type; Vector3 pos; int count; long amount;` —— **不含 productId**，所以「矿种」由 `EVeinType` 决定（珍奇矿类型见 §3）。

### PlanetRawData（`GameFull.cs` 222475 起）
- `222511 public VeinData[] veinPool;`
- `222513 public int veinCursor = 1;`（索引 0 不用；有效区 `[1, veinCursor)`）
- `222919 private void SetVeinCapacity(int)`（扩容两倍 + `Array.Copy`）
- `222930 public int AddVeinData(VeinData vein)`：`vein.id = veinCursor++; if (id == capacity) SetVeinCapacity(capacity*2); veinPool[id] = vein;`
- `222831 public float QueryHeight(Vector3 vpos)`：输入会被归一化，返回地形半径（与 `planet.radius` 同量纲）
- `222811 public void EraseVegetableAtPoint(Vector3 vpos)`

### PlanetData（`GameFull.cs`）
`205741 radius=200f`、`205765 waterItemId`、`205771 type(EPlanetType)`、`205775 theme`、`205811 data`、
`205813 veinGroupsLock(Mutex)`、`205815 veinGroups`、`205885 birthPoint`、`205887 birthResourcePoint0`、`205889 birthResourcePoint1`、`205939 realRadius => radius*scale`。

### SummarizeVeinGroups（`GameFull.cs:206577-206619`，public void）
```
veinGroups = new VeinGroup[maxGroupIndex+1];                 // maxGroupIndex 来自 veinPool[1..veinCursor) 的 groupIndex
for j in [1, veinCursor): if (veinPool[j].id == j) {
    veinGroups[groupIndex].type   = veinPool[j].type;
    veinGroups[groupIndex].pos   += veinPool[j].pos;
    veinGroups[groupIndex].count++;
    veinGroups[groupIndex].amount += veinPool[j].amount;
}
veinGroups[0].type = None; 所有 pos.Normalize();
```
→ **只要在它执行前把 `veinPool` 写好并给每组分配连续 `groupIndex`，分组表就自动正确**，不需要手工维护 `VeinGroup[]`。

### PlanetFactory 拿矿脉（`GameFull.cs:207852-207912 Init`）
```
if (planet.id == galaxy.birthPlanetId) landed = true;
SetVeinCapacity(data.veinCursor + 2);
veinCursor = data.veinCursor;
Array.Copy(data.veinPool, veinPool, veinCursor);
InitVeinHashAddress();  InitVeinGroups(planetData2);
```
→ 工厂矿脉**全部来自 `PlanetRawData.veinPool`**：在 `SummarizeVeinGroups` 之前注入的矿脉，工厂、哈希、矿机、模型都会自动带过去，无需事后补。
矿机产出：`stationComponent.storage[0].itemId = veinPool[...].productId`（`GameFull.cs:208919`）；矿机筛选也读 `productId`（`208658`）。

### EVeinType 与产物（实测，非推测）
`public enum EVeinType : byte { None, Iron, Copper, Silicium, Titanium, Stone, Coal, Oil, Fireice, Diamond, Fractal, Crysrub, Grat, Bamboo, Mag, Max }`
（None=0, Fireice=8, Diamond=9, Fractal=10, Crysrub=11, Grat=12, Bamboo=13, **Mag=14**, Max=15）

`PlanetModelingManager` 里 `veinProducts / veinModelIndexs / veinModelCounts / veinProtos` 都是按 `VeinProto.ID`（== EVeinType 数值）索引的数组
（`GameFull.cs:550880-550886` 声明，`551361-551376` 填充：`veinProducts[dataArray[l].ID] = dataArray[l].MiningItem;`）。
**所以 `PlanetModelingManager.veinProducts[(int)type]` 就是该类型矿脉的产物 item id**，可用来「按产物反查矿脉类型」，不必硬编码枚举。

物品 ID 实测（`tools/items_full.json`，按 IconPath/MiningFrom 校对）：

| item | 原版 | 本 MOD |
|---|---|---|
| 1011 | 可燃冰矿（珍奇）| **陨铁**（`GeneratedVanilla.cs:23` 改名）|
| 1012 | 金伯利矿（珍奇）| 金伯利 |
| 1013 | 分形硅矿（珍奇）| 分形硅石 |
| 1014 | 光栅石矿（珍奇）| 光栅石 |
| 1015 | 刺笋矿脉（珍奇）| 刺笋（本 MOD 不用）|
| 1016 | 单极磁矿（珍奇）| **单极磁石**（`GeneratedVanilla.cs:24`）|
| 6180 | 新增：天然铜（`GeneratedItems.cs:80`，DocId 45081）| 天然铜 |

> 注意：任务书里写的「45081 天然铜→6181」是旧号，**运行时 id 是 6180**。

## 3. 原版「初始星小矿」是怎么来的（§6.4 的地基）

`PlanetAlgorithm.GenerateVeins()` 里（`_ref/PlanetAlgorithm.txt:250-257`、`:347-351`）：
```csharp
bool flag = planet.galaxy.birthPlanetId == planet.id;
if (flag) {
    veinVectorTypes[0] = EVeinType.Iron;   veinVectors[0] = planet.birthResourcePoint0;
    veinVectorTypes[1] = EVeinType.Copper; veinVectors[1] = planet.birthResourcePoint1;
    veinVectorCount = 2;                    // ★ 原版出生点旁必有铁矿脉 + 铜矿脉各 1 组
}
...
if (flag && num18 < 2) { num20 = 6; num21 = 0.2f; }   // 前 2 组固定 6 细胞、opacity 0.2
num27 = round(0.2 * 100000 * num8)；出生星 num8 = star.resourceCoef(0.6) * 2/3 = 0.4 → 每细胞约 8000
```
即原版出生点旁是「铁 1 组 + 铜 1 组，各约 48,000」。§6.4 要的是「陨铁 2 脉×165k、天然铜 2 脉×110k、单极 2 脉×25k」——正好可以用同一套坐标（`birthResourcePoint0/1`、`birthPoint`）替换。

## 4. MVP 方案（本次实现）

### 4.1 补丁
```csharp
// 1) 新宇宙标记：只在 CreateGalaxy（新建宇宙）时触发，读档不触发
[HarmonyPatch] UniverseGen.CreateGalaxy        Postfix(GalaxyData __result)
    → 记住 GalaxyData 实例引用 + seed + birthPlanetId，置 _pendingUniverse = true

// 2) 注入：在聚合前改写 veinPool（3 个生成路径全覆盖；此时工厂尚未创建）
[HarmonyPatch] PlanetData.SummarizeVeinGroups  Prefix(PlanetData __instance)
    → 仅当 (Enabled && _pendingUniverse && ReferenceEquals(planet.galaxy, 记录实例) && planet.id == 记录 birthPlanetId) 才注入
    → 幂等：以「天然铜 6180 出现在 veinPool 里」作为已注入标记；标记缺失才注入（最多 3 次）
```
**为什么用 GalaxyData 实例引用而不是 seed**：读旧存档会反序列化出**另一个** `GalaxyData` 实例，`ReferenceEquals` 直接判否 → 即使玩家旧存档的 seed 恰好等于刚开的新档 seed，也绝不会被改写。这是「不碰玩家存档」的硬保证。
**为什么要幂等而不是「只注入一次」**：如果扫描线程先对出生星球做了一次 `SummarizeVeinGroups`（注入生效），随后工厂初始化又 `RegenerateRawDataImmediately`（`GameFull.cs:207881-207889`）重新生成原版矿脉，单次标记会导致我们的矿脉被覆盖后再也不补。标记判定能在这种情况下自动补注入（确定性随机 → 结果一致）。
为什么不是 `PlanetFactory.Init`：那时 `veinGroups` 已从 raw data 汇总完，改 `veinPool` 还得手工重算 group/hash；在 `SummarizeVeinGroups` 之前改，**零额外同步成本**。

### 4.2 注入实现要点
1. **两阶段提交**：先在内存里把 `List<VeinData>` 全部算好（含类型解析、落点、储量拆分），全部成功后才 `raw.veinCursor = 1` 并逐个 `raw.AddVeinData(...)`。任何一步异常 → 什么都不改（防「清空了但没注入」把存档变成死档）。
2. 落点：`dir → h = raw.QueryHeight(dir)`；`planet.waterItemId != 0 && h < planet.radius` 视为水下 → 重试（与原版同判据）；`pos = dir.normalized * h`。近出生点的 3 组用 `birthResourcePoint0/1`、`birthPoint` 作为锚方向，远处 3 组随机方向并做陆地重试。
3. `groupIndex = 1..N` 连续分配；`modelIndex = rng.Next(veinModelIndexs[t], veinModelIndexs[t]+veinModelCounts[t])`；`productId = 规则表产物`。
4. 「天然铜」没有对应 EVeinType：**借 Copper(2) 的外观 + productId=6180**。矿机产出按 `productId`，所以产物正确；HUD 矿脉名会显示「黄铜矿脉」。
5. 储量：`amountPerGroup` 精确拆分到 N 个细胞（余数给第 0 个细胞），保证 `veinGroups[].amount` 严格等于 §6.5 表值。
6. 随机源：`new Random(planet.seed ^ 0x4D44)` → 同一 seed 的宇宙每次生成一致（便于 Lead 复现比对）。

### 4.3 规则表（§6.5 v1.11 地中海珍奇 14 脉）
| 矿种 | 产物 item | 组数 | 每组储量 | 合计 | 落位 |
|---|---|---|---|---|---|
| 陨铁 | 1011 | 2 | 165,000 | 330,000 | 近出生点（v0.3.5 起 4 片矿场均布） |
| 天然铜 | 6180 | 2 | 110,000 | 220,000 | 近出生点 |
| 单极磁石 | 1016 | 2 | 25,000 | 50,000 | 近出生点 |
| 光栅石 | 1014 | 2 | 4,400 | 8,800 | **近出生点（v0.3.5 用户第 2 轮反馈第 10 项改）** |
| 金伯利 | 1012 | 3 | 44,000 | 132,000 | 远处（离出生点 ≥110 米） |
| 分形硅石 | 1013 | 3 | 22,000 | 66,000 | 远处 |
| **合计** | | **14** | | **806,800** | |

三种开局小矿（§3/§6.4 的 Handcraft 三片）= 上表前 3 行 = 6 组；配置 `Worldgen.Table=SmallMines` 只装这 6 组（供分步验证）。

## 5. 配置项

| 键 | 默认 | 含义 |
|---|---|---|
| `Features/EnableWorldgen` | true | 总开关（false → 一个补丁都不装）|
| `Features/Worldgen.Table` | `Full` | `Full`=14 脉；`SmallMines`=只装三片小矿 6 脉 |
| `Features/Worldgen.Mode` | `Replace` | `Replace`=先丢弃出生星原版全部矿脉再装表（v1.11 地中海口径）；`AddOnly`=保留原版矿脉、只追加（调试用）|
| `Features/Worldgen.Verbose` | true | 逐组打印注入日志 + 汇总结果 |
| `Features/Worldgen.FixedBirthSystem` | true | §6.3 固定开局星系（新宇宙母星系重建为 6 轨）。只影响新档；false → 保留原版 4 颗行星 |
| `Features/Worldgen.ThemeOverrides` | `""` | 强制指定 6 轨主题 id，例 `Lava=7,GasGiant=13,Mediterranean=1,Moon=9,IceWorld=5,Hurricane=8`；留空 = 按名称关键词/星球类型自动解析 |
| `Features/Worldgen.MoveAsterBelt` | true | 重建 6 轨后把原版按旧布局算的小行星带外移到空闲轨道（内带关闭），避免与行星轨道重叠 |

## 6. 明确「运行时做不到 / 未做」的条目

1. **固定开局 6 轨**：已在第二阶段实现（`BirthGalaxy.cs` + `StarGen.CreateStarPlanets` Postfix），证据、映射表与剩余风险见 §11。**注意**：行星 id 由 `star.astroId + index + 1` 决定（`StarData.astroId => id * 100`），母星系替换行星表**不会**平移其他恒星/行星的 id，所以不需要重建整个 galaxy。
2. **「其他星球 0 珍奇 / 只生成 5 普通矿」**：同一 prefix 里就能筛 `type >= EVeinType.Fireice` 的细胞并重排 groupIndex，但会重新编号所有星球的矿脉组，blast radius 大 → Phase 2，单独开开关。
   - **2026-11-10 已实现「非地中海 = 0 稀有矿」**：`RareVeinPolicy.cs`（判定 + 两阶段过滤）挂在同一 `SummarizeVeinGroups` Prefix 上，只筛稀有矿、普通矿全保留；工厂加载后挂 `NotifyFactoryLoaded` 只读诊断。判定依据/日志/验证步骤见 `IMPLEMENTATION-20261110.md`。「其他地中海星球复制 §6.5 矿表」仍未做。
3. **地中海「珍奇-only」的完整达标**只在出生星实现；母星系其余 3 颗行星仍是原版随机（其珍奇矿仍在）。
4. **极寒冻土预置分子装配枢纽（6007）**：生成阶段无 `PlanetFactory`，加实体必须等 `planet.onFactoryLoaded` 之后（见 `_analysis/spec-world.md` §6.1 行 327-329 的旧实验结论）→ 不是矿脉改造，归建筑/遗迹线。
5. **珍奇矿「按星球类型判定」**需要改主题判定（`SetPlanetTheme`），MVP 只改出生星。
6. **天然铜矿脉的 HUD 名称**：名称来自 `LDB.veins[type]`，运行时类型只能是原版 14 种之一 → 显示为「黄铜矿脉」，产物 6180 正确。若要正确名称需新增 `VeinProto`（`LDB.veins` 扩容），风险另评。

## 7. 风险与回滚

| 风险 | 说明 | 回滚 |
|---|---|---|
| 背景线程改 raw data | `PlanetComputeThreadMain`/`PlanetScanThreadMain` 是后台线程；`SummarizeVeinGroups` 自身对 `veinGroupsLock` 上锁，但我们的 prefix 在锁外改 `veinPool`。若同星球被并发汇总（实际不会：同一星球只由一个线程处理）才有问题 | 关闭 `EnableWorldgen` |
| 出生星死档 | `Replace` 清掉原版矿脉后若注入失败 → 无矿可采。**已用两阶段提交防住**（注入异常 = 不改动） | 删档重开（世界生成只影响新档）|
| 存档影响 | 读旧存档不触发 `CreateGalaxy` → 不注入；已注入的矿脉随存档持久化（`VenData.Export` 会写进存档），属于预期 | 只影响新档 |
| 水下/陆地判定 | 出生星是 Ocean 类型（有水），落点必须过 `h >= radius` 检查，否则矿脉被丢弃或落水 | `Verbose` 日志会打印重试次数 |
| 视觉密度 | 每组默认 8 个细胞，原版小矿 6 个、普通矿 20~70 个 → 视觉上比普通矿脉小，属可接受；`cellsPerGroup` 可调 | — |
| 并发/重复注入 | 以 GalaxyData 实例身份 + 天然铜标记做幂等，最多 3 次；被 `RegenerateRawData` 覆盖后会自动补注入 | 关闭 `EnableWorldgen` |

## 8. Lead 实机验证清单（新档，别用 TEST 存档）

1. 装 `bin/worldgen/DSP-MechDawn.dll` → 启动游戏 → 开**新宇宙**（任意 seed，建议固定 seed 方便复现）。
2. 日志过滤 `[Worldgen]`，应出现：
   - `[Worldgen] 检测到新宇宙：seed=..., birthPlanetId=...`
   - `[Worldgen] 出生星球 id=... seed=... 注入完成：14 组 / 112 细胞，总储量 806,800；模式=Replace；丢弃原版 N 细胞 / M 储量；保留原版 0 储量。`
   - `[Worldgen] 出生星球矿脉汇总：veinGroups 14 组 / 806,800；veinPool 112 细胞 → 产物1011 = 330,000（16 细胞 / 2 组） | 产物6180 = 220,000（16 细胞 / 2 组） | 产物1016 = 50,000（16 细胞 / 2 组） | 产物1012 = 132,000（24 细胞 / 3 组） | 产物1013 = 66,000（24 细胞 / 3 组） | 产物1014 = 8,800（16 细胞 / 2 组） | 产物品类合计 806,800`
     （`SmallMines` 表是 6 组 / 36 细胞 / 510,000；`AddOnly` 模式合计里会多出原版矿脉）
3. 落地后打开矿物面板/用小地图确认：出生点附近有 3 种矿（陨铁/天然铜/单极石），远处 3 种珍奇；无磁铁矿/黄铜矿等普通矿（Replace 模式）。
4. 放矿机试采：陨铁脉产出 1011、天然铜脉产出 6180、单极磁石脉产出 1016、金伯利 1012、分形硅石 1013、光栅石 1014。
5. 读**旧存档**验证零影响：`[Worldgen]` 不应出现注入日志，矿脉不变。
6. 分步验证：把 `Worldgen.Table` 改 `SmallMines`、`Worldgen.Mode` 改 `AddOnly` 重开新档 → 原版矿脉保留 + 多出 6 组小矿。

## 9. 待实测 / 待确认（下次真机）

- [ ] `SummarizeVeinGroups` 的 Prefix 是否在所有 3 条路径都先于工厂创建（静态分析通过，待真机确认无 NRE）。
- [ ] `QueryHeight` 在 `CalcVerts` 之后是否仍能安全调用（生成阶段是，待确认没有水下异常）。
- [ ] 天然铜（type=Copper + productId=6180）在矿机 UI、物流塔筛选里的表现。
- [ ] `Replace` 模式下出生星是否真的没有普通矿（`veinGroups` 只有 6 种珍奇）——同时验证「其他行星提供普通矿」的原版链路。
- [ ] 14 组细胞数（8/组 = 112 细胞）是否触发 `SetVeinCapacity` 扩容路径（预期会，扩容逻辑公有可信）。
- [ ] `PlanetFactory.Init` 的 `landed` 分支是否影响注入矿脉（预期无影响）。
- [ ] 幂等标记是否按预期工作：`[Worldgen] 注入完成` 日志在同一个新档里应只出现 1 次（若出现 2 次说明被 `RegenerateRawData` 覆盖过一次，属预期兜底）。
- [ ] 注入是否发生在「扫描线程先 Summarize」之前（真机上若矿脉被覆盖又补注入，日志会体现 2 次，功能仍正确）。
- [ ] `Worldgen.Mode=AddOnly` + `Table=SmallMines` 组合下，原版矿脉 + 6 组小矿共存是否引发 UI/矿机异常。
- [ ] 游戏内「矿脉总量」统计（`PlanetData.SummarizeVeinAmountsByFilter`）是否把天然铜矿脉算到铜下（按 type 聚合，预期会显示在铜项下）。

## 10. 构建/验证记录

- 2026-11-08：`dotnet build`（带 §0.1 的隔离参数）→ **0 错误 0 警告**，产物 `DSP-MechDawn/bin/worldgen/DSP-MechDawn.dll`（188,416 字节）。
- 静态核对：DLL 元数据里确认包含 `WorldgenFeature` / `WorldgenRules` / `WorldgenPatches` / `InjectBirthPlanetVeins` / `FindLandPosition` / `CreateGalaxyPostfix` / `SummarizeVeinGroupsPrefix`。
- 未做：真机运行（按纪律不启动游戏；由 Lead 在 dev-loop 里验证，步骤见 §8）。
- 2026-11-08（第二阶段）：`BirthGalaxy.cs` + `StarGen.CreateStarPlanets` Postfix 落地后 `dotnet build`（同一隔离参数）→ **0 错误 0 警告**，产物 `DSP-MechDawn/bin/worldgen/DSP-MechDawn.dll`（当前 251,904 字节，2026-11-08 01:09:58，含 §11.4 的两级失败回滚）。
  ⚠ 并行开发注意：本次构建曾一度失败于 `Features/MaterialReformer/MaterialReformerPatches.cs`（CS0182 特性实参非 const），**不是 Worldgen 的问题**；等该文件改好后重跑即 0/0。共享树构建失败时先看错误是否落在自己的目录。

## 11. §6.3 固定开局星系（第二阶段实现）

### 11.1 文档表（`_archive\机械黎明-历史归档-总设计-v1.11.md` L629-638，逐行）

| 轨 | 星球类型 | 稀有矿 | 普通矿 | 其他 |
|---|---|---|---|---|
| 轨1 | 熔岩 | 无 | 5 种（母星系普通矿主产地，v1.9 起富集）| |
| 轨2 | 气态巨星 | 无 | — | 可燃冰矿脉 → 陨铁（MOD 把 1011 可燃冰改名为陨铁，故原版可燃冰脉天然产 1011）|
| 轨3 | 地中海 | 仅 6 珍奇（三片小矿 + 金伯利/分形硅/光栅石各 2 片）| **v1.11 无任何普通矿** | 出生星球（主脑精选）|
| 轨4 | 地中海卫星（月球）| 无 | 5 种 | 早期就近补给 |
| 轨5 | 极寒冻土 | 无 | 5 种 | v1.8 预置 1 座分子装配枢纽（实体，另线）|
| 轨6 | 飓风石林（遗迹星）| 无 | 5 种 | v1.3 起固定承载 §19 遗迹 2713 元素熔炉 ×1（实体，另线）|

文档**没有给轨道距离**，只给「轨道次序 + 星球类型 + 稀有分布」；本实现据此把 6 轨放在 orbitIndex 1..5（月球为地中海的 orbit 1 卫星）。

### 11.2 文档表 ↔ 引擎参数（`BirthGalaxy.Tracks` 的当前取值）

| 轨 | 类型 | 引擎参数（`PlanetGen.CreatePlanet` 的 `index / orbitAround / orbitIndex / number / gasGiant`）| 预期行星 id | 主题角色 |
|---|---|---|---|---|
| 1 | 熔岩 | `0 / 0 / 1 / 1 / false` | 101 | Lava |
| 2 | 气态巨星 | `1 / 0 / 2 / 2 / true` | 102 | GasGiant |
| 3 | 地中海 | `2 / 0 / 3 / 3 / false` | **103（出生星）** | Mediterranean |
| 4 | 月球 | `3 / 3 / 1 / 4 / false` | 104 | Moon |
| 5 | 极寒冻土 | `4 / 0 / 4 / 5 / false` | 105 | IceWorld |
| 6 | 飓风石林 | `5 / 0 / 5 / 6 / false` | 106 | Hurricane |

要点：
- **出生星 id 仍为 103**（= `star.astroId(100) + index 2 + 1`），与原版实测 id=103 一致 → §6.5 注入逻辑、存档兼容、日志口径都不用改。
- `orbitAround` 传的是**父行星的 `number`**（不是 id、不是 index），且父必须 `orbitAround == 0`（`_ref/PlanetGen.txt:43-58`）。月球因此传 `orbitAround = 3`（地中海 number=3）。父行星 index 2 先建、`star.planetCount` 逐步放开为 3，父查找才找得到。
- 行星 id 公式：`StarData.astroId => id * 100`（`_scratch/GameFull.cs:231227` 属性）＋ `planetData.id = star.astroId + index + 1`（`_ref/PlanetGen.txt:35`）→ **替换母星系行星表不影响其他恒星/行星 id**（这是本阶段可行的关键前提）。
- 气态巨星（`gasGiant=true`）在 `RegenerateRawDataImmediately` 里被 `if (type != EPlanetType.Gas) GenerateVeins()` 跳过 → 轨道 2 本身没有矿脉，符合文档「无稀有矿」。

### 11.3 文档表 ↔ ThemeProto 解析规则（`BirthGalaxy.ScoreTheme`）

主题 id 不能在源码里硬编码（原版数据在 `LDB.themes`，而且 MOD 生态/版本会变），所以运行时打分。名称关键词命中 DisplayName / Name / SID 任意一个 +1000。

| 角色 | 名称关键词 | 硬性类型要求 | 分布加分 | 其它加分 |
|---|---|---|---|---|
| Lava | 熔岩/火山/lava/volcan | `PlanetType == Vocano` | Default +60 / Interstellar +20 | `Temperature*10`（越热越好）、5 普通矿 +80 |
| GasGiant | 气态巨星/气态/gas giant/gasgiant | `PlanetType == Gas` | 同上 | `GasItems` 含 1011 +400 |
| Mediterranean | 地中海/mediterranean | **`Distribute == Birth`（5000，全库唯一，直接决定出生星）** | — | — |
| Moon | 月球/卫星/moon/lunar | `PlanetType == Desert` | 同上 | 5 普通矿 +120、无稀有矿 +60 |
| IceWorld | 极寒/冻土/冰原/寒/ice field/gelisol/frozen/ice | `PlanetType == Ice` | 同上 | `-Temperature*10`（越冷越好）、5 普通矿 +80 |
| Hurricane | 飓风/石林/hurricane/stone forest | `PlanetType == Desert` | 同上 | `Distribute == Rare` +400、5 普通矿 +120、无稀有矿 +60 |

- 「5 普通矿」= `VeinSpot[1..7]` 中非零的普通矿类型数（`Oil` 含在内），对应文档「只生成 5 种普通矿」。
- 解析不到（分 ≤ 0）时不强行套用，保留引擎自选主题并打 `LogError`；此时星球类型可能与文档不符，用 `ThemeOverrides` 显式指定。
- 强制指定示例：`Lava=7,GasGiant=13,Mediterranean=1,Moon=9,IceWorld=5,Hurricane=8`（id 见日志里的「主题表」行）。
- 主题应用是**复刻** `PlanetGen.SetPlanetTheme` 的赋值段（`_ref/PlanetGen.txt:295-447`），因为原方法只从「允许池」里随机挑，无法指定具体 id；复刻字段：`theme/algoId/style/type/ionHeight/windStrength/waterHeight/waterItemId/levelized/iceFlag`，Gas 另填 `gasItems/gasSpeeds/gasHeatValues/gasTotalHeat`。

### 11.4 为什么是 Postfix 而不是 Prefix

- `StarGen.CreateStarPlanets`（`_scratch/GameFull.cs:553249`）内部：建行星 → 算小行星带 → 算 DF 轨道（`SetHiveOrbitConditionFalse`）→ 返回。`UniverseGen.CreateGalaxy` 在其后统一 `UpdatePoses(0)`、再扫 `birthPlanetId`。
- 用 **Postfix** 替换 `star.planets` 的最小好处：`PlanetGen.CreatePlanet` 会自己写 `galaxy.astrosData[id]`（`_ref/PlanetGen.txt:287-291`），不用手工补；且发生在 `UpdatePoses`/`birthPlanetId` 扫描之前，后续流程无需感知。
- 用 Prefix 自建清单反而要自己复刻 `UpdatePoses` 之前的全部副作用（气巨/小行星带/DF 轨道），风险更大。
- 只在新宇宙生效：`CreateGalaxy` Prefix 置 `_generatingNewUniverse`（读旧档不经过 `CreateGalaxy`）+ Postfix 清掉；再加 `star.index == 0` 过滤，非母星系不受影响。
- **失败即回滚（两级）**：
  1. 主题解析不全（任一轨 `themeId <= 0`）→ **不做任何改动**、保持原版 4 颗行星。原因是出生星必须落在 `Distribute == Birth` 主题上，否则 `CreateGalaxy` 末尾的 `birthPlanetId` 扫描取不到值，`Assert.Positive` 会让**新档直接崩**（这是本阶段最危险的失败模式）。
  2. 创建行星 / 应用主题过程中抛异常 → 恢复旧 `star.planets`、`star.planetCount`、`galaxy.habitableCount`、小行星带两个轨道与半径、`galaxy.astrosData[101..106]`，再把异常抛给 `WorldgenFeature` 记录。
  两条路径都只影响母星系布局，不影响 §6.5 矿脉注入（注入走出生星 id，回滚后仍是 103）。

### 11.5 预期日志（新档）

```
[Worldgen] 补丁已应用：UniverseGen.CreateGalaxy + PlanetData.SummarizeVeinGroups + StarGen.CreateStarPlanets。
[Worldgen] 固定开局星系布局：1:熔岩(orbit 1) | 2:气态巨星(orbit 2)[Gas] | 3:地中海(orbit 3) | 4:月球(地中海卫星,orbit 1) | 5:极寒冻土(orbit 4) | 6:飓风石林(orbit 5)
[Worldgen] 主题表（LDB.themes，N 条，星数 M）：1:地中海(Ocean,Birth,T=…,常见矿=…,稀有矿=6) | …
[Worldgen] 固定开局星系重建完成：6 轨（原版 4 颗 → 6 颗）；小行星带 旧 a/b → 新 0/6。
[Worldgen] 轨道明细：1:熔岩 id=101 type=Vocano orbit=1 theme=7(熔岩/Vocano) | 2:气态巨星 id=102 type=Gas orbit=2 theme=13(气态巨星/Gas) | 3:地中海 id=103 type=Ocean orbit=3 theme=1(地中海/Ocean) | 4:月球 id=104 type=Desert orbit=1(卫星) theme=9(…) | …
[Worldgen] 出生星球（地中海）id=103；galaxy.birthPlanetId 会在 CreateGalaxy 末尾按「Birth 分布主题」重新扫描确定。
[Worldgen] 检测到新宇宙：seed=..., birthPlanetId=103
[Worldgen] 出生星球 id=103 ... 注入完成：14 组 / 112 细胞，总储量 806,800 ...
```

### 11.6 本阶段**未覆盖**的缺口（明确记录，避免被当成已完成）

1. **§6.2「稀有矿只看星球类型」目前只对出生星生效**：轨 1/2/4/5/6 仍走原版 `GenerateVeins`，其主题自带的 `RareVeins` 概率仍会生成珍奇矿（原版机制）。要彻底达标需在 `SummarizeVeinGroups` 阶段对这些星球按 `type >= EVeinType.Fireice` 过滤 + 重排 `groupIndex`，属独立一步（blast radius 大，需单独开关与实测）。
   - 例外是轨 2 气巨的卫星：文档本就要求「可燃冰矿脉 → 陨铁」，而 MOD 把 1011（可燃冰）改名为陨铁，原版 Fireice 脉天然产 1011 → 该行已自动满足。
2. **DF（黑雾）轨道与小行星带**：原版在 Postfix 之前已用旧布局算过 `hiveAstroOrbits`/`asterBelt*`。小行星带已做迁移（`MoveAsterBelt`）；DF 轨道保留原值（可能落在新行星轨道附近）。游戏未开启黑雾或低难度时影响可忽略，高难度需另测。
3. **轨5 分子装配枢纽 / 轨6 遗迹 2713**：都是实体注入，生成阶段无 `PlanetFactory`，须等 `onFactoryLoaded`（见 §6 第 4 条），归建筑/遗迹线。
4. **`habitableCount`**：`CreatePlanet` 对「母星系 orbitIndex==1 卫星」强制 Ocean 并 `habitableCount++`（`_ref/PlanetGen.txt:234`）；我们把该卫星改造成月球（Desert）后已把 `galaxy.habitableCount` 还原。
5. **主题名可能在正式版被本地化/改名**，关键词解析失败时保留引擎主题 → 用 `ThemeOverrides` 兜底；日志「主题表」行会打印全部 `ID:名称(类型,分布)`，便于直接抄 id。
6. **`Moon` 要求 Desert 类型**：原版没有「月球」主题，只能挑一个沙漠系主题（5 普通矿、无稀有矿优先）；视觉上不一定是灰白色球。

### 11.7 回滚

- `Features/Worldgen.FixedBirthSystem = false` → 只保留矿脉改造（§6.5），母星系回到原版 4 颗行星。
- `EnableWorldgen = false` → 全部补丁不装（世界生成完全回到原版）。
- 世界生成改动只影响**新开的宇宙**；读旧档不经过 `CreateGalaxy`/`CreateStarPlanets`，不会动已有存档。

### 11.8 待实测（第二阶段）

- [ ] 开新档后母星系确实是 6 颗行星、类型/顺序符合 §6.3（看 `轨道明细` 日志 + 星图）。
- [ ] 出生星仍是 103，且落地后是地中海（Ocean/Birth 主题、无普通矿、14 脉珍奇）。
- [ ] 气态巨星轨道 2 上没有矿脉；其卫星（若原版算法保留）有可燃冰→陨铁。
- [ ] 月球（104）可落地、有 5 种普通矿、无珍奇矿（若主题选到 Desert 系）。
- [ ] 星图/星系视图不报错（`astrosData` 105/106 是否正常显示、`UpdatePoses` 无异常）。
- [ ] 造戴森球/发射太阳帆时 6 轨轨道半径不重叠（新 planet 的 `orbitRadius` 由 `StarGen.orbitRadius[orbitIndex]*orbitScaler` 给出，1..5 递增，预期正常）。
- [ ] 同一进程内开第二个新宇宙，`固定开局星系重建完成` 日志应再次出现（`OnNewUniverseStarting` 会清 `_done`）。
- [ ] 读旧存档：不应出现任何布局重建日志。

## 12. P0 读档重建（2026-11-10）

- **症状**：本 MOD 新档（固定 6 轨）存盘后重启读档，在 `GameStatData.Import` 抛 `OverflowException`/`OutOfMemoryException`，卡 `GameMain.isNull=True`。
- **根因**：`GameData.Import` 用 `gameDesc` 重新 `UniverseGen.CreateGalaxy`（`GameFull.cs:193519`），原「读档跳过 6 轨重建」只建原版 4 颗母星行星；随后 `galaxy.ImportRuntimeData`（193547）按 astroId 找不到 105/106 而跳过读该条 → 字节流错位 → `statistics.Import`（193563）读出天文数字。
- **修复**：新增 `WorldgenSaveFlag.cs`——`GameData.Export` Postfix 在存档尾部写 18 字节 `MDWG` 标记（fixedLayout/rareFilter/starCount/homePlanetCount/checksum）；`GameData.Import` Prefix 在尾窗 64KB 扫描（记录并还原流位置）；`UniverseGen.CreateGalaxy` Prefix 遇「读档 + fixedLayout=1」时强制走 `BirthGalaxy.RebuildForSavedLayout`（即使当前 `FixedBirthSystem=false` 也重建，保证与存档形状一致）。
- **旧档**：无标记 → 行为与修改前完全一致（§16.1）。**修复前生成的 6 轨档无标记，无法自动修复，只能重开新档。**
- 细节（标记格式、判定矩阵、日志、实机验证）见 `IMPLEMENTATION-读档重建.md`。

## 13. v0.3.5 矿脉「按原版聚簇」+ 蓝糖矿物集中出生点（用户第 2 轮反馈第 10 项）

- **现象**：地中海（出生星）矿脉「散乱」——不是原版那种一簇矿柱，而是满地孤立小矿；蓝糖阶段矿物（1011/1014/1016）没有集中在出生点附近。
- **根因**（旧 `InjectBirthPlanetVeins`）：给每个**细胞**独立随机落点 ——
  * 远处矿种 `FarSpread = 0` → `FindLandPosition` 走全星球随机方向，8 个细胞散落整颗星球；
  * 近处矿种 `NearLandingSpread = 0.10` → 每细胞在锚点 ±0.1 弧度（≈±20 米）随机撒，远大于原版簇半径；
  * 没有组中心最小间距约束。
- **原版口径**（`PlanetAlgorithm.GenerateVeins`，GameFull.cs:544852-545256）：
  * 组中心：单位方向，组中心间最小间距 `num*num*196`（`num = 2.1/planet.radius`，≈29 米）；出生星铁/铜组固定在 `birthResourcePoint0/1`（离出生点 0.1 弧度）；
  * 簇：切平面二维「随机游走 + 最小间距」生长（半径 ≤6 的节点继续长、步长 1、回拉 0.2、新点间距² < 0.85 丢弃）；
  * 贴地：`(center + (x*right + y*forward)*num).normalized` → `QueryHeight` → 水下丢弃。典型 6~25 细胞、簇半径 2~8 米。
- **修复**：新增 `VeinClusterPlanner.cs` 逐条复刻（`BuildClusterLayout` / `TangentToDir` / 组中心最小间距 / 三个原版常量），
  改成「矿场 → 矿组中心 → 细胞」三层：同一矿种的多个矿组摆在同一片区域（组中心切向偏移 0.05 弧度 ≈10 米）；
  近出生点矿种在出生点 0.125 弧度（≈25 米）圆上按 90° 均布四片矿场（方位 0 对齐 `birthResourcePoint0`），
  远处矿种随机 + 陆地校验 + 与出生点/其它矿场 ≥0.55 弧度（≈110 米）；`AddOnly` 模式额外避让原版矿组中心。
  `WorldgenRules` 把 **1014 光栅石改为 `NearLanding = true`**；储量仍精确拆分到实际落地细胞（余数给第 0 个），
  `veinGroups[].amount` 严格等于设计 §4.2 表值（14 组 / 112 细胞 / 806,800）。
- **离线数值核对**（同算法 20 个种子）：8 细胞簇最大半径 ≈3.16 格 = **6.6 米**（6 细胞 6.1 m / 14 细胞 9.2 m / 24 细胞 11.9 m）——
  旧实现近处可达 40 米量级、远处整颗星球。
- **诊断**：`VeinDiag.Dump()`（DevConsole `veins`）输出每组 产物/细胞数/储量/中心经纬度/**簇半径(米)**/离出生点距离(米) + 最大簇半径汇总。
- **不改**：规则表储量/组数口径（设计 §4.2）、稀有矿过滤（`RareVeinPolicy`）、存档兼容（仍只在 `SummarizeVeinGroups` 之前改 raw 池，两阶段提交）。
- 分析与实机证据：`_analysis/worldgen-fix/分析-遗迹可见性与矿脉聚簇-20261126.md`。

## 14. v3.0 §1.2 固定出生星系删矿表 + 母星系钛兜底（2026-12-28）

> 方案：《机械黎明-统一开发方案-v3.0-20261227.md》§1.2 / §1.6 / §4.2(M1) / §4.3(玩法路径) / §5.2。
> 本文是当前口径；旧的 §6 第 2/3 条、§11.6 第 1 条中「母星系其它行星仍是原版随机/珍奇矿仍在」等表述已被 2026-11-10 稀有矿过滤与本轮删矿表覆盖。

### 14.1 固定出生星系布局核对（与 §1.2 一致，BirthGalaxy 无需改动）

核对 `BirthGalaxy.cs` 的 `Tracks` 与 `PlanetGen.CreatePlanet` 的赋值（`_ref/PlanetGen.txt:23-35,81-91`）：

| 环位/角色 | 行星 id | 主题 | 轨道参数 | 实际轨道半径 |
|---|---:|---|---|---:|
| 1 环 熔岩 | 101 | Lava | `index=0, orbitAround=0, orbitIndex=1, number=1` | `StarGen.orbitRadius[1]=0.4 AU` |
| 2 环 气态巨星 | 102 | GasGiant | `index=1, orbitAround=0, orbitIndex=2, number=2, gasGiant=true` | `orbitRadius[2]=0.7 AU` |
| 3 环 地中海（出生星）| 103 | Mediterranean | `index=2, orbitAround=0, orbitIndex=3, number=3` | `orbitRadius[3]=1.0 AU` |
| 卫星 月球（绕地中海）| 104 | Moon | `index=3, orbitAround=3, orbitIndex=1, number=4` | 卫星公式 `(1600*1+200)*scaler^0.3*Lerp(...)+parent.realRadius / 40000 ≈ 0.05 AU` |
| 4 环 极寒冻土 | 105 | IceWorld | `index=4, orbitAround=0, orbitIndex=4, number=5` | `orbitRadius[4]=1.4 AU` |
| 5 环 飓风石林 | 106 | Hurricane | `index=5, orbitAround=0, orbitIndex=5, number=6` | `orbitRadius[5]=1.9 AU` |

- id 公式：`StarData.astroId => id * 100`，`PlanetData.id = star.astroId + index + 1`（`_scratch/GameFull.cs:231227`、`_ref/PlanetGen.txt:35`）→ 固定布局下即 `100+序号=101..106`。
- `StarGen.orbitRadius = [0, 0.4, 0.7, 1, 1.4, 1.9, ...]`（`_scratch/GameFull.cs:552797-552801`）；与 §1.2 表一致。
- 月球 `orbitAround` 传的是父行星的 `number`（`MediterraneanNumber=3`，不是 id/index），父行星必须 `orbitAround==0`；引擎按上表公式得到约 0.05 AU。
- 102 气态巨星 `RegenerateRawDataImmediately` / 扫描线程均跳过 `GenerateVeins`，无矿脉；103 出生星继续走既有 `Replace` 注入规则表（`WorldgenRules.Full`：6 种珍奇 14 组：1011/1002/1016/1014/1012/1013），`OnlyMediterraneanRareVeins` 与 §6.5 注入逻辑未动。
- 结论：固定出生星系布局已与 §1.2 对齐，本轮未改 `BirthGalaxy.cs` 的轨道/主题/id 逻辑。

### 14.2 删矿规则（硬编码在 `RareVeinPolicy.cs`）

| 公式/范围 | 行星 id | 禁产产物 item | 说明 |
|---|---|---|---|
| id 表 | 101 / 106 | `{1004}`（钛石） | 保留 `1003` 硅石、`1006` 煤及其它普通矿 |
| id 表 | 104（月球） | `{1003, 1004, 1006}`（硅石/钛石/煤） | 保留铁、铜、石油等 |
| id 表 | 105（极寒冻土）| `{1003, 1004}`（硅石/钛石） | 保留煤、铁、铜、石油、冰/水；黄糖配方不依赖硅/钛 |
| 兜底 | 出生恒星系内**所有**行星（含卫星/气态巨星/非常规行星）| `{1004}`（钛石） | 以出生星所属恒星系判断；外星系普通矿脉不动（仅保留既有稀有矿过滤） |

- **母星系判定**：`RareVeinPolicy.IsInBirthStarSystem(planet)`：
  1. `galaxy.birthStarId > 0 && planet.star != null` → `planet.star.id == galaxy.birthStarId`（`UniverseGen.CreateGalaxy` 末尾按 Birth 主题扫描后写入，`:118-133`）；
  2. 兜底 `galaxy.birthPlanetId > 0` → `planet.id / 100 == galaxy.birthPlanetId / 100`；
  3. 再兜底 `planet.star.index == 0`。
  卫星 `planet.star` 指向同一颗母星，因此自然包含在兜底内；外星系 id ≥ 201，不会命中 101/104/105/106 表。
- **id 表与兜底叠加**：`FilterRaw(raw, removeRare, planetBans, removeHomeTitanium)` 一次遍历同时处理
  §6.2 稀有矿过滤（`removeRare`）、§1.2 id 表禁产（`planetBans`）、母星系钛兜底（`removeHomeTitanium`）。
  统计分开记录：`Removed*`（稀有矿，沿用旧口径）与 `Banned*`（禁产；其中 `TableBanned*` / `FallbackTitanium*` 分段），`RemovedByProduct` / `BannedByProduct` 按产物聚合储量。
- **出生星特殊处理**：`BeforeSummarizeVeinGroups` 在 §6.5 注入（`_pendingUniverse`）之后调用 `TryFilterBirthPlanetBans`，
  只做禁产过滤（`removeRare=false`，保留珍奇矿）；Replace 注入表本身无 1004，正常为 no-op；AddOnly / 注入失败 / 读档 raw 重生时仍保证出生星无 1004
  （仅 `BanTableActive` 的新宇宙与带 `FlagBanTable` 位的 v0.16 存档；0.15.0 旧 MOD 档不追溯、整段跳过）。
- **外星系**：`removeHomeTitanium=false`、`planetBans=null`，`FilterRaw` 只做既有 §6.2 稀有矿过滤，普通矿（含 1004 钛矿）**不删**。
- **存档门控（2026-12-28 修订）**：上述 §1.2 id 表与母星系钛兜底只在 `WorldgenFeature.BanTableActive=true` 时生效
  （新宇宙生成，或读带 `FlagBanTable=0x04` 位的 v0.16 存档）。0.15.0 旧 MOD 存档只有 `rareFilter` 位、没有 `banTable` 位：
  读档只沿用既有 §6.2 稀有矿过滤，`FilterRaw` 传 `planetBans=null`、`removeHomeTitanium=false`，不追溯新表。

### 14.3 时序、幂等与旧档

- **唯一注入点不变**：仍只在 `PlanetData.SummarizeVeinGroups` 的 Harmony Prefix 里改 `PlanetRawData.veinPool`；随后
  `SummarizeVeinGroups` 聚合 → `PlanetFactory.Init` 整体拷贝 → 哈希/矿机/存档自动继承。
- **生成阶段顺序**：`BeforeSummarizeVeinGroups`：
  - 非出生星：`TryFilterRareVeins`（若星系/实例匹配）→ 计算地中海判定 + id 禁产 + 母星系兜底 → `FilterRaw`；
  - 出生星：先按 `_pendingUniverse` 走既有 §6.5 注入（幂等标记 1002 / 重试上限 3 次），再 `TryFilterBirthPlanetBans`。
- **两阶段提交**：`FilterRaw` 先在内存中生成 `kept` 列表与 `groupIndex` 1..N 重排，仅在 `RemovedCells>0 || BannedCells>0` 时清空 `raw.veinCursor=1` 并逐个 `AddVeinData`；任何异常 raw 保持原样。
- **幂等**：同一份 raw 再跑一次 `RemovedCells==0 && BannedCells==0` → 直接返回、不改 raw。被 `RegenerateRawDataImmediately` / `PlanetFactory.Init` / 扫描线程重新生成 raw 后，下一次 `SummarizeVeinGroups` 前缀会再次自动应用（结果确定一致，无需标记）。
- **存档标记（v0.16，18 字节格式不变）**：
  - `WorldgenSaveFlag` flags 新增 bit2 `FlagBanTable = 0x04`（`KnownFlags = 0x07`）；`MarkerVersion` 仍为 1，`MarkerTotalBytes` 仍为 18；
    旧标记（flags 只有 bit0/bit1）仍通过校验；`TryParseMarker` 允许 0x04，其它未知位仍拒绝。
  - 读档解析 `SavedBanTable`（旧标记无 bit2 → false）；`ResetParsedState` / `ResetForNewGame` / `ClearAfterUse` 均清零。
  - 写标记：`banTable = RareVeinPolicy.Enabled && WorldgenFeature.ModWorldgenBanOrigin`；`ModWorldgenBanOrigin` 新宇宙=true、
    读带位存档=true、读 0.15 旧档=false。读旧档再存盘保持 `banTable=0`，不把旧档升级成 v0.16 档；`rareFilter` 位仍按
    `ModWorldgenSaveOrigin` 原意保留；日志增加 `banTable=0/1`。
- **新档/旧档（`BanTableActive` 控制 §1.2）**：
  - 新宇宙：`BanTableActive=true` → 稀有矿过滤 + §1.2 id 表 + 母星系钛兜底（与改前一致）；
  - 本 MOD v0.16 档（尾部 `MDWG`，`rareFilter=1 banTable=1`）读档：`BanTableActive=true`，`_pendingGalaxy` 仍指向重建星系，
    落地/扫描/工厂 Init 重生成 raw 时全套继续应用（保证新档重载/raw 重生不反弹）；
  - 本 MOD 0.15.0 旧档（`MDWG`，`rareFilter=1 banTable=0`，如 `TESTMD`）：`_pendingGalaxy` 仍设置（既有稀有矿过滤继续），
    但 `BanTableActive=false` → `FilterRaw` 传 `planetBans=null`、`removeHomeTitanium=false`；**跳过 §1.2 删矿表与母星系钛兜底**
    （旧档不追溯）；
  - 原版旧档（无 `MDWG` 标记）：`_pendingGalaxy=null`，不判定、不改任何矿脉（§16.1 旧档不追溯）；
  - 日志明示：`旧 MOD 存档标记不含删矿表位（v0.16 新增）→ 跳过 §1.2 删矿表与母星系钛兜底，仅沿用稀有矿过滤`。
- **开关**：仍由 `Features/EnableWorldgen` 总控；`Features/Worldgen.OnlyMediterraneanRareVeins` 同时是 §6.2 稀有矿过滤与 §1.2 删矿表的总开关（设为 false 后两者都回到原版）。本轮未新增配置项。

### 14.4 预期日志（新档）

安装：
```
[Worldgen] 稀有矿过滤（§6.2）：启用=是；稀有矿判定=…；地中海判定=…
[Worldgen] 固定出生星系删矿表（§1.2）：行星101 禁{1004}；行星104 禁{1003,1004,1006}；行星105 禁{1003,1004}；行星106 禁{1004}；出生恒星系（galaxy.birthStarId 所属星系，含卫星/非常规行星）全部行星兜底禁{1004}（外星系普通矿脉不动）
```
生成阶段（以 104 为例）：
```
[Worldgen] 生成阶段过滤：星球 id=104 theme=9(…/Desert) 是否地中海=否（…）；母星系=是；生效禁产=id表{1003,1004,1006}+母星系钛兜底{1004} → 移除稀有矿 0 组 / 0 细胞 / 0；移除禁产矿 3 组 / N 细胞 / M（id表 N 细胞 / 母星系钛兜底 0 细胞）；保留矿 K 组 / L 细胞。
[Worldgen] 禁产矿明细（已移除，按产物）：产物1003 = … | 产物1004 = … | 产物1006 = …
```
工厂加载（同一颗星）：
```
[Worldgen] 工厂加载：星球 id=104 … 是否地中海=否（…）；母星系=是；生效禁产=id表{1003,1004,1006}+母星系钛兜底{1004} → 生成阶段已过滤 N 次：稀有矿 0 组 / 0 细胞 / 0；禁产矿 3 组 / N 细胞 / M；factory 稀有矿 0 组 / 0 细胞 / 0；禁产矿 0 组 / 0 细胞 / 0；普通矿 K 组 / L 细胞。
```
出生星 103（正常 Replace）只出现既有注入日志与汇总（6 珍奇 14 组 112 细胞 806,800），`factory 禁产矿 0 组 / 0 细胞`；若出现禁产残留会额外打 `禁产矿残留明细` 与 `⚠ 星球 id=103 仍有禁产矿 …` 告警。

存档标记 / 旧档（v0.16 修订）：
```
[Worldgen] 已写入存档标记：fixedLayout=1 rareFilter=1 banTable=1 starCount=64 homePlanetCount=6（尾部 18 字节）。
[Worldgen] 读档：检测到本 MOD 世界生成标记（fixedLayout=1 rareFilter=1 banTable=1 starCount=64 homePlanetCount=6）。
[Worldgen] 读档：本 MOD 存档标记含删矿表位（banTable=1）→ 继续做稀有矿过滤 + §1.2 删矿表与母星系钛兜底（…）。
```
读取 0.15.0 旧 MOD 档（只有 `rareFilter=1`）：
```
[Worldgen] 读档：检测到本 MOD 世界生成标记（fixedLayout=1 rareFilter=1 banTable=0 starCount=64 homePlanetCount=6）。
[Worldgen] 读档：旧 MOD 存档标记不含删矿表位（v0.16 新增）→ 跳过 §1.2 删矿表与母星系钛兜底，仅沿用稀有矿过滤（…）。
```
旧档 `veins` 诊断：
```
[禁产规则] 母星系=是 生效禁产=无（§1.2 删矿表未启用：旧 MOD 存档标记不含删矿表位，v0.16 新增，旧档不追溯） 过滤=稀有矿过滤生效；§1.2 删矿表未启用（旧档不追溯）
[禁产自检] §1.2 删矿表未启用（旧 MOD 存档标记不含删矿表位，v0.16 新增，旧档不追溯）：不判 PASS/FAIL；稀有矿过滤=生效。
```

### 14.5 实机验证（DevConsole，新档；不要用旧档验收）

1. 构建/部署后启动，DevConsole `newgame 777`；日志确认安装行、`固定开局星系重建完成：6 轨…`、`轨道明细：1:熔岩 id=101 … 6:飓风石林 id=106`。
2. 依次 `loadplanet 101`、`loadplanet 104`、`loadplanet 105`、`loadplanet 106`、`loadplanet 103`、`loadplanet 102`，每次等 facting 完成（5–20 秒），查看日志：
   - 101：`生成阶段过滤` 应出现 `母星系=是`、`生效禁产=id表{1004}+母星系钛兜底{1004}`、`移除禁产矿 …（id表 N 细胞 / 母星系钛兜底 0 细胞）`、`禁产矿明细…产物1004 = …`；`工厂加载` 行 `factory 禁产矿 0 组 / 0 细胞`；
   - 104：`生效禁产=id表{1003,1004,1006}+母星系钛兜底{1004}`，明细应只有 1003/1004/1006，`factory 禁产矿 0`；
   - 105：`生效禁产=id表{1003,1004}+母星系钛兜底{1004}`，明细只有 1003/1004；
   - 106：`生效禁产=id表{1004}+母星系钛兜底{1004}`，明细只有 1004，**应有 1003 硅矿组**；
   - 103：仍只有 6 珍奇产物（1011/1002/1016/1014/1012/1013），无普通矿、无 1004；
   - 102：无矿脉（`factory 稀有矿 0 / 普通矿 0`）。
3. 每颗星落地后输入 `veins`（`VeinDiag.Dump`），看新增两行：
   ```
   [禁产规则] 母星系=是 生效禁产=id表{…}+母星系钛兜底{1004} 过滤=生效
   [禁产自检] 生效禁产=…：残留 无（PASS）
   ```
   任何 `FAIL` / `产物1004` 出现在 101/104/105/106/103 都表示删矿未生效（先看是否有 `工厂加载 … 禁产矿 0` 与是否有告警）。
4. 外星系抽检：从星图去任意其它恒星系的普通矿星（`loadplanet <id>`），`veins` 应显示 `母星系=否 生效禁产=无`，普通矿（含 1004 钛矿，若该星原版有）保持；非地中海星球的稀有矿仍按 §6.2 被删（既有行为）。
5. 原版旧档回归（无 `MDWG` 标记）：日志只有 `读取存档…跳过…`，不应出现 `母星系=是` 的删矿日志，矿脉与存档一致（`veins` 显示 `过滤=未生效（旧档/未启用）`，`[禁产自检]` 只提示状态、不判 PASS/FAIL）。
6. 0.15.0 旧 MOD 档回归（有 `MDWG`、`rareFilter=1`、`banTable=0`，如实机 `TESTMD`）：日志应出现 `banTable=0` 与
   `旧 MOD 存档标记不含删矿表位（v0.16 新增）→ 跳过 §1.2 删矿表与母星系钛兜底，仅沿用稀有矿过滤`；不应再出现
   `禁产矿明细（已移除，按产物）…产物1004` 或把 103 的钛兜底删掉；`veins` 显示“稀有矿过滤生效；§1.2 删矿表未启用（旧档不追溯）”，
   自检不判 PASS/FAIL。若随后 `save`，尾标记应仍为 `rareFilter=1 banTable=0`（不升级旧档）。
7. 新档存盘后重启读档（或同进程读档）：应看到 `banTable=1` 与 `读档：本 MOD 存档标记含删矿表位（banTable=1）→ …`；再 `loadplanet 101/105`，`veins` 仍 PASS；再次 `save` 尾标记保持 `banTable=1`。

### 14.6 风险/边界

1. 0.15.0 及更早的 MOD 旧档（`rareFilter=1`、无 `banTable` 位）读档只沿用既有稀有矿过滤，不再套用 §1.2 删矿表/母星系钛兜底；`BanTableActive=false` 持续到本局结束，读档再存盘保持 `banTable=0`。若希望旧档也应用新删矿表，需新开宇宙（不提供旧档迁移，避免追溯）。
2. `Worldgen.OnlyMediterraneanRareVeins=false` 会同时关闭 §6.2 稀有矿过滤与 §1.2 删矿表；若只想关闭其中一个，需要后续拆配置项。
3. 兜底只按产物 item `1004` 判定（与 `VeinData.productId`/`PlanetModelingManager.veinProducts` 一致）；若其它 MOD 把钛矿脉的 MiningItem 改成别的 id，不会命中。
4. 删矿发生在 `SummarizeVeinGroups` 之前，改的是 raw 池；如果外部 MOD 在工厂加载后再往 `factory.veinPool` 添加矿脉，本过滤不负责（会触发工厂加载告警）。
5. 日志较旧版变长：新增 `母星系=`、`生效禁产=`、`禁产矿` 计数与明细；旧注释中「保留普通矿」字样改为「保留矿」。
