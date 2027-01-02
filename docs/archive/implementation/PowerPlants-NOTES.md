# 2710 黎明引擎 / 2711 黎明之光 — 实现说明与引擎事实

- 负责人：power（并行成员）
- 状态：**代码可编译（0 错误 0 警告）**，未实机验证
- 文件位置：`DSP-MechDawn/Features/PowerPlants/`（全部代码只在此目录）

## 0. 一句话结论

1. 发电出力是**建筑类型级**参数：`PrefabDesc.genEnergyPerTick`（每 tick 能量 = 功率W/60）。改模型 706/707 的 `PrefabDesc` **public 字段**即全局生效，不需要逐实例组件。
2. 原版发电机「一个建筑一个固定出力」，**燃料种类只影响一根棒能烧多久，不改出力**。设计要求的「4 种燃料 → 4 档出力」原版无对应机制，本实现用 Harmony 前缀在每次算功率前按当前燃料棒把 `genEnergyPerTick` **幂等缩放**为「基准 × 档位」。
3. 2711 的「只在南北极点、每极 1 座」在 `CheckBuildConditions` 阶段拦截（返回 false ⇒ 上层不 CreatePrebuilds ⇒ 不扣物品）；提示文案只对 2711 覆盖 `BuildPreview.conditionText`。

## 1. 已确认的引擎事实（类.方法 / 文件:行）

### PrefabDesc / 模型
- `tools/game_src/PrefabDesc.cs`
  - `:210 isPowerGen`、`:220 genEnergyPerTick(long)`、`:222 useFuelPerTick(long)`、`:224 fuelMask(int)`
  - `:226 powerCatalystId`、`:228 powerCatalystMask`、`:230 powerProductId`、`:232 powerProductHeat`
  - `:1465–1476 ReadPrefab()` 从 prefab 上的 `PowerGeneratorDesc` 组件抄上述字段；`:1492 maxExcEnergy = itemProto.HeatValue`
- `tools/game_src/ModelProto.cs`
  - `:36 public PrefabDesc prefabDesc;`
  - `:92 public void Preload()` → `:104 / :108 prefabDesc = new PrefabDesc(ID, gameObject[, gameObject2]);`
  - ⇒ **每个 model 一个独立 PrefabDesc 实例**，托管在 ModelProto 上，`ReadPrefab` 只跑这一次。

### 运行时发电链路
- `tools/game_src/PowerSystem.cs`
  - `:480 public int NewGeneratorComponent(int entityId, PrefabDesc desc)`
  - `:502 genPool[num].genEnergyPerTick = desc.genEnergyPerTick;`
  - `:503 genPool[num].useFuelPerTick = desc.useFuelPerTick;`
  - `:504 genPool[num].fuelMask = (short)desc.fuelMask;`
  - `:254 public void Import(BinaryReader r)`；`:268 if (genPool[i].fuelMask == 2)` 才从 prefabDesc 重读功率（原版聚变特例）⇒ 我们 mask=32 **不会**在读档时被覆盖
  - 主 tick：`:1819 num32 = reference2.EnergyCap_Fuel();`（Fuel 型分支）；`:2033 else if (reference3.fuelMask > 1)` 走燃料/离子流动画分支
- `_tmp/power_decomp/PowerGeneratorComponent.cs`（我方反编译）
  - struct；`:23 genEnergyPerTick`、`:25 useFuelPerTick`、`:27 fuelMask(short)`、`:31 fuelEnergy`、`:33 curFuelId(short)`、`:35 fuelId(short)`、`:49 fuelHeat`
  - `:324 public long EnergyCap_Fuel()`：容量 = `(fuelCount>0||fuelEnergy>=useFuelPerTick) ? genEnergyPerTick : fuelEnergy*genEnergyPerTick/useFuelPerTick`，再乘增产剂表；`:328 if (fuelMask == 4) { boost ×100; curFuelId==1804 ×2 }` ← **原版人造恒星特判**，我们 mask=32 不触发
  - `:342 public void GenEnergyByFuel(long energy, int[] consumeRegister)`：`:344` 耗热 `num = energy*useFuelPerTick/genEnergyPerTick` ⇒ 满负荷每 tick 耗热 = useFuelPerTick
  - `:714 public void SetNewFuel(int _itemId, short _count, short _inc)` → `fuelHeat = LDB.items.Select(itemId).HeatValue`
  - ⇒ **出力只由 genEnergyPerTick 决定**；燃料种类只改变「一根棒能烧多久（fuelHeat/useFuelPerTick tick）」。

### 燃料投料 / UI
- `tools/game_src/ItemProto.cs`
  - `:203 public static int[][] fuelNeeds = new int[64][];`
  - `:841–859 InitFuelNeeds()` 按 `(mask & itemProto.FuelType) != 0` 填表（`:851`）
  - `:1316–1329` 建筑 `prefabDesc.isPowerGen` 时把 `fuelNeeds[prefabDesc.fuelMask]` 里的物品 `consumptionMask |= 64`
  - `:1590 fuelTypeString`；`:1616` 发电方式文案（`fuelMask<=1` → 火力，否则离子流；wind/PV/gamma/geothermal 另判）；`:1629` 功率显示 `genEnergyPerTick*60 + "W"`；`:1632` 转化率 `genEnergyPerTick/useFuelPerTick`
- 投料实际读表处：`tools/game_src/PlanetFactory.cs:9615`、`:9944`、`:12049` 等 `ItemProto.fuelNeeds[genPool[..].fuelMask]`
  - ⇒ 只吃哪几种燃料**完全由 `fuelNeeds[mask]` 决定**，不需要改燃料的 FuelType。

### 建造链路
- `_tmp/power_decomp/BuildPreview.cs`：`:6 ItemProto item`、`:8 PrefabDesc desc`、`:10 Vector3 lpos`、`:78 EBuildCondition condition`、`:82 string conditionText => GetConditionText(condition)`、`:86 static GetConditionText`（`:128` BuildInEquator 文案、`:138` ExceededMaximum 文案）
- `_tmp/power_decomp/EBuildCondition.cs`：`BuildInEquator=38`、`ExceededMaximum=41`
- `_tmp/power_decomp/BuildTool.cs`：`:11 public PlanetData planet`、`:13 public PlanetFactory factory`、`:53 public List<BuildPreview> buildPreviews { get; private set; }`
- `_tmp/power_decomp/BuildTool_Click.cs`：`:1059 public bool CheckBuildConditions()`（`:1086` 跳过非 Ok、`:2307 return flag13`）；`:104 _OnTick → ConfirmOperation(condition) → CreatePrebuilds()`（`:2310`/`:2329`）
- `_tmp/power_decomp/BuildTool_BlueprintPaste.cs`：`:74 public BuildPreview[] bpPool`、`:92 public int bpCursor`、`:1796 public bool CheckBuildConditions()`；`:530 flag5 = CheckBuildConditions()` → `:535` 才 `CreatePrebuilds()`；`:1129 CheckBuildConditionsPrestage`（只查科技/气体/蓝图框，与极点无关）
- `tools/game_src/EntityData.cs`：`:7 id`、`:9 protoId(short)`、`:11 modelIndex(short)`、`:13 pos`；`PlanetFactory.cs:29 public EntityData[] entityPool`、`:41 public int entityCursor = 1`
- CommonAPI `ProtoRegistry.OnPostAdd` 顺序（`tools/commonapi_src/CommonAPI_Systems_ProtoRegistry.cs:108–187`）：每个 model `Preload()`（建 PrefabDesc）→ 扩 LDB → ItemProto 各 Init（含 InitFuelNeeds）→ `SpaceSector.InitPrefabDescArray()` → `PlanetFactory.InitPrefabDescArray()` → `onLoadingFinished?.Invoke()`。⇒ 我方 `FeatureRegistry.OnLoadingFinished` 运行时，PrefabDesc 数组已建好，且数组元素就是 ModelProto 上的那些实例引用。

## 2. prefabDesc 可改性结论

**可改，且是唯一正路。**
- 依据：① `ModelProto.prefabDesc` 是 public 字段、每 model 独立实例（`ModelProto.cs:36/:104/:108`）；② `PlanetFactory/SpaceSector.PrefabDescByModelIndex` 只是这些实例的引用数组（CommonAPI 重建数组时从 `LDB.models` 读）；③ 我方注入点 `OnLoadingFinished` 在数组重建之后。
- 做法：`LDB.models.Select(modelId).prefabDesc` 直接写 public 字段；之后任何 `InitPrefabDescArray` 都从 LDB.models 重读，改动持久。
- **不要用**：运行时给 prefab `AddComponent<StorageDesc/PowerGeneratorDesc>`（`ReadPrefab` 只跑一次）；CommonAPI 的 `CustomDesc`（要求 prefab 上本来就有该 MonoBehaviour，克隆 prefab 没有）。
- 影响面：模型级参数，706/707 各自只被 2710/2711 使用，无冲突；但**存档里已存在的实体保留创建时拷进组件的值**（见 §6/§7）。

## 3. 数值映射（本实现）

热耗统一 `useFuelPerTick = 1,200,000`（= 72MW/60tick，契约「同耗料」），燃料棒 HeatValue 取自 `开发文档/DSP-MPD-runtime-debug/tools/items_full.json`。

| 建筑 | 模型 | 基准 genEnergyPerTick | 1801 氢棒 k=1 | 1802 氘核 k=2 | 1803 反物质 k=4 | 1804 金色/奇异 k=6 |
|---|---|---|---|---|---|---|
| 2710 黎明引擎 | 706 | 30,000,000 | 30M → **1.8 GW** | 60M → **3.6 GW** | 120M → **7.2 GW** | 180M → **10.8 GW** |
| 2711 黎明之光 | 707 | 300,000,000 | 300M → **18 GW** | 600M → **36 GW** | 1.2G → **72 GW** | 1.8G → **108 GW** |

- 效率（= 出力/热耗）：2710 为 25×/50×/100×/150×；2711 为 250×/500×/1000×/1500×。
- 一根棒持续 tick = HeatValue / 1,200,000：1801 → 45 tick(0.75s)、1802 → 500(8.3s)、1803 → 6000(100s)、1804 → 60000(1000s)。
- 物品 tooltip（读 prefabDesc 静态值）：2710 显示「1.8 GW / 25×」，2711 显示「18 GW / 250×」（= 基准档）。实际出力随燃料变化，UI 不体现档位。

### 待裁决（不瞎编，需 Lead/设计定）
1. **§11.5.6 与 §11.5.2 内部矛盾**：文档一处说「一座黎明之光 ≈ 100 座人造恒星的耗料速度」，另一处要求「同耗料下出力是黎明引擎 10 倍」。本实现按后者（2710/2711 热耗同为 72MW，每根棒持续时间相同）。若按前者，则 2711 的 `useFuelPerTick` 要改成 120,000,000（1803 一根棒只烧 60 tick = 1s）。
2. **燃料棒 HeatValue 数值可信度**：54,000,000 / 600,000,000 / 7,200,000,000 / 72,000,000,000 取自 items_full.json（该 dump 曾被 MOD 改动过，比例 1:96:800:4000 与这份绝对值不一致，本实现采信绝对值）。实机若耗料速度异常，先核这张表。
3. tooltip 是否应显示最高档（10.8GW / 108GW）而非基准档。

## 4. 补丁点清单（全部在 `Features/PowerPlants/`）

| 文件 | 内容 |
|---|---|
| `PowerPlantsFeature.cs` | 常量/配置开关；`OnLoadingFinished` 写 706/707 的 prefabDesc（isPowerGen、genEnergyPerTick、useFuelPerTick、fuelMask=32、catalyst/product 清零）；设 `ItemProto.fuelNeeds[32] = {1801,1802,1803,1804}`；`FuelNeedsRestorePatch`（`[HarmonyPatch(typeof(ItemProto),"InitFuelNeeds")]` Postfix，防其它模块重建表） |
| `EngineFuelTierPatch.cs` | Harmony **Prefix** 于 `PowerGeneratorComponent.EnergyCap_Fuel` 与 `PowerGeneratorComponent.GenEnergyByFuel`，参数 `ref PowerGeneratorComponent __instance`；守卫 `useFuelPerTick == 1,200,000` 且 genE 落在 2710 族 {30M,60M,120M,180M} 或 2711 族 {300M,600M,1.2G,1.8G}（两族不相交），按 `curFuelId`（为 0 时用 `fuelId`）取档位系数并幂等写回 |
| `PoleBuildGuardPatch.cs` | Postfix 于 **6 个**建造条件点：`BuildTool_Click/_Path/_Inserter/_Addon.CheckBuildConditions`、`BuildTool_BlueprintPaste.CheckBuildConditions` + `CheckBuildConditionsPrestage`（`__result=false`）；文案 2 条通路：`BuildPreview.get_conditionText` 与静态 `BuildPreview.GetConditionText`（仅 2711 覆盖 38/41）；判定/统计在 `PoleRules`（2026-11-10 按 §11.5.3 补齐，详见 `IMPLEMENTATION-20261110.md`） |
| `NOTES.md` | 本文 |

- 配置项（`BepInEx/config/DSP-MechDawn.cfg`）：`[Features] EnablePowerPlants`（总开关）、`PowerPlants.DynamicFuelTier`、`PowerPlants.PoleBuildGuard`、`PowerPlants.PoleMaxLatitudeDeg`（默认 2.0°）。
- **已覆盖设计 §11.5.3 的全部拦截点**（2026-11-10 补齐）：`BuildTool_Click / _Path / _Inserter / _Addon .CheckBuildConditions`、`BuildTool_BlueprintPaste.CheckBuildConditions` 与 `CheckBuildConditionsPrestage`；文案走 `BuildPreview.conditionText`（逐预览精确）+ 静态 `BuildPreview.GetConditionText`（蓝图粘贴提示面板按枚举取文案）。每个挂载点单独 try/catch，方法找不到只 warning 跳过。详见 `IMPLEMENTATION-20261110.md`。
- 极点判定：`lpos.normalized.y >= cos(PoleMaxLatitudeDeg)` → 北极，`<= -cos(...)` → 南极（默认 2° ⇒ |y| >= 0.9993908）。同极已有 2711 实体（`entityPool` 与 `prebuildPool` 都扫，防止「第一座还在预建造池时连点第二座」）或同一批预览出现第二座同极 → `ExceededMaximum`（41）。
- 拦截点在「条件检查」层：返回 false 后不进入 `CreatePrebuilds`，**不扣物品、不需要回滚逻辑**。
- 性能：两个 CheckBuildConditions postfix 先扫一遍预览找 2711，没有就立刻返回（每帧零成本）；命中才扫一次 entityPool（~1e4）。

## 5. 未验证项（实机必须核对）

1. **Harmony 对 struct 实例方法的 `ref __instance` 写回**：`EnergyCap_Fuel/GenEnergyByFuel` 的 `ref PowerGeneratorComponent __instance` 是否真能改写 `genPool` 数组元素。若写不回，前缀仍能保证本次调用的计算正确（两个方法都会被前缀重设一遍），但组件里常驻值留在基准档——功率读数仍对，高燃料棒时耗料可能偏大（见测试步骤第 3 步）。
2. **克隆源 prefab 原值**：日志会打印改动前 `genEnergyPerTick / useFuelPerTick / fuelMask`，用于核对 706 是否真继承 2210（人造恒星）、707 是否真继承 2211（微型聚变）。
3. **私有 fuelMask=32 是否被原版其它逻辑误用**：已确认 `PowerSystemRenderer` 只看 `fuelMask==0`、`PowerSystem.Import` 只看 `==2`、`EnergyCap_Fuel` 只看 `==4`；`PowerSystem.cs:2033 fuelMask>1` 只影响动画分支（离子流样式），无功能影响。
4. **蓝图粘贴提示时机**：已补 `CheckBuildConditionsPrestage`（stage 0 拦 + 把条件写进粘贴提示面板 + `[PowerPlants]` 日志，不再静默）；仍需实机确认面板文案（静态 `GetConditionText` 的帧级覆盖）与红框提示同时出现。
5. **极点判定阈值**：2° 是设计文档建议值（`Mathf.Abs(dir.y) >= 0.9995f`），实际极点格点尺寸若不同，改 `PowerPlants.PoleMaxLatitudeDeg`。
6. **旧存档/已在场实体不追溯**：组件参数在实体创建时从 prefabDesc 拷贝，改配置前已放的 2710/2711 仍是旧值，需拆除重建。
7. 2711 只拦「2711 自身」，极点上的其它建筑（如黑洞/护盾）不冲突（未做占用检查）。
8. 2711 的模型克隆自 2211 微型聚变发电站（不是 2210 人造恒星），视觉与「替代人造恒星」的定位不一致——这属于 Lead 的注册数据范围（`GeneratedItems.cs` 的 SrcModelId=118），不在本特性内改动。

## 6. Lead 实机验证步骤（配合 `_analysis/devcmd.txt`）

0. **改 DLL 前必须先关游戏**（当前游戏进程由 Lead 持有）。
1. 重启后看 `BepInEx/LogOutput.log`，关键字（按顺序应全部出现）：
   - `[PowerPlants] 安装中：DynamicFuelTier=True PoleBuildGuard=True`
   - `[PowerPlants] 2710 黎明引擎 (item 2710 / model 706) prefabDesc 已改：genEnergyPerTick ... useFuelPerTick ... fuelMask ...→32`
   - `[PowerPlants] 2711 黎明之光 (item 2711 / model 707) prefabDesc 已改：...`
   - `[PowerPlants] fuelNeeds[32] 已设为 {1801, 1802, 1803, 1804}`
   - `[PowerPlants] 已挂载 PowerGeneratorComponent.EnergyCap_Fuel / GenEnergyByFuel 前缀补丁`
   - `[PowerPlants] 已挂载 2711 极点建造拦截（Click / BlueprintPaste / conditionText）`
   - 若出现 `[PowerPlants] ... 失败` 说明补丁没装上，按该行信息回查。
2. **2710 出力**：放一座在任意位置（`devcmd.txt` 的 place 命令，或手动），塞 1801 氢燃料棒 → 读电网（`power`/`entities` 命令）该建筑应贡献 **1.8 GW**；换成 1803 → **7.2 GW**，1804 → **10.8 GW**。日志应新增 `[PowerPlants] 燃料档位生效：fuel=1803 基准 30,000,000 → genEnergyPerTick 120,000,000（7,200 MW）`（每种燃料只打一次）。
3. **读值要点**：`entities` 应能看到 entityPool 里 `protoId=2711`、`pos.normalized.y≈±1`；`power` 的容量增量 = 该建筑 `genEnergyPerTick*60` W（无增产剂、无专精时）。若 1803 档只显示 1.8 GW，说明前缀没生效（回看 §5.1）。
4. **2711 极点**：赤道点建造 → 预览禁止图标 + 文案「黎明之光只能建造在南北极点格点上」，松手不落地、物品不扣；到北极格点放一座 → 成功；再放第二座 → 「该极点已建有黎明之光（每个极点限 1 座）」；南极同理各 1 座。
5. **蓝图**：把 2711 存入蓝图后在地面（非极点）粘贴 → 预览报错、不落地；在极点粘贴且该极已有 2711 → 不落地。
6. **数量无限制（2710 硬契约）**：连续放 3 座 2710 均成功，无数量上限提示。

## 7. 风险与回滚

- **一键回滚**：`BepInEx/config/DSP-MechDawn.cfg` 把 `[Features] EnablePowerPlants = false`（或单独关 `PowerPlants.DynamicFuelTier` / `PowerPlants.PoleBuildGuard`），重启即恢复「克隆原版参数 + 无极点限制」。
- 所有补丁体 try/catch，异常只写日志，不会让建造流程/发电 tick 崩掉。
- prefabDesc 与 fuelNeeds 的改动**只在内存**，不落盘、不改 LDB 资源；重启即恢复。已放置实体的参数会存进存档（组件值），回滚后仍按存档值发电——要彻底干净就拆掉该建筑。
- 兼容性：只碰 706/707 两个模型、只碰 `useFuelPerTick==1,200,000` 且 genE 落在两族集合内的组件；不碰原版任何发电机（原版人造恒星 genE≈1.25M 不在集合内 → 前缀直接跳过）。

## 8. 文件清单与构建

```
DSP-MechDawn/Features/PowerPlants/
├── PowerPlantsFeature.cs      // 常量/配置开关/prefabDesc+fuelNeeds 注入/InitFuelNeeds 兜底
├── EngineFuelTierPatch.cs     // 按燃料档位动态 genEnergyPerTick（EnergyCap_Fuel / GenEnergyByFuel 前缀）
├── PoleBuildGuardPatch.cs     // 2711 极点+每极 1 座拦截（Click / BlueprintPaste / conditionText）
└── NOTES.md                   // 本文
```

构建命令（隔离中间目录/输出，避免与并行成员冲突）：

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' build 'C:\XCM\DSP MOD\DSP-MechDawn\DSP-MechDawn.csproj' -c Release -v m `
  -p:BaseIntermediateOutputPath=obj\power\ -p:OutputPath=bin\power\ -p:DefaultItemExcludes="obj\**"
```

- 结果：**0 错误 0 警告**，输出 `DSP-MechDawn/bin/power/DSP-MechDawn.dll`（175,616 字节）。
- ⚠️ 构建坑：只加 `-p:BaseIntermediateOutputPath=obj\power\` 会触发 `CS0579 特性重复 / CS0101 PluginInfo 重复`——因为默认排除规则变成 `obj\power\**`，之前普通构建留在 `obj\Release\` 的生成文件（AssemblyInfo.cs 等）会被当成源码再编译一遍。必须额外加 `-p:DefaultItemExcludes="obj\**"`（`;` 在 `-p:` 里是属性分隔符，不能写两条）。
- 反编译参考源码放在 `_tmp/power_decomp/`（不在 Features 下），不参与编译。

