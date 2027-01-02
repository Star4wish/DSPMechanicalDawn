# 2713 元素熔炉 · 硬契约实现报告（2026-11-10）

> 归属：`DSPMechanicalDawn\Features\ElementFurnace\`（本轮只改本目录；未改 `Data\GeneratedRecipes.cs`、未改 csproj/manifest/README、未跑 `dotnet build`、未操作游戏）
> 设计依据：`_archive\机械黎明-历史归档-总设计-v1.11.md` §10.2/§10.3/§10.5/§10.6/§10.7/§10.9/§10.10、§20.4/§20.5；审计 `_analysis\audit-20261110\设计实现差距报告.md` §3 P0-3、§5.1
> 引擎取证：`Features\Worldgen\_scratch\GameFull.cs`（下称 GameFull，行号均为该文件行号）+ `_tooling\dump\FactorySystem.cs`

---

## 0. 结论速览

| 项 | 设计硬契约 | 本轮结果 | 关键改动 |
|---|---|---|---|
| **A** | §10.5 `slotPoses = 2`（1 进 1 出） | ✅ **已实现** | `ElementFurnaceFeature.ApplySlotPoses`：显式 `Pose[2]`，优先取克隆源中朝向最相反的两点，无可用点时按 `buildCollider` 构造前后两点；带「不与 2315/194 共享 PrefabDesc」护栏 |
| **B** | §10.6 两页 UI（页①Smelt / 页②14 条专属） | ✅ **已实现（数据已就位）** | `ElementFurnacePickerLayer` 重写：2713 用 **filter 改写成 Smelt** 打开 ⇒ 页①纯原版填充；页②按 `GridIndex 2xxx` 后置补 14 条 Type=20 | 
| **C** | §10.4 Smelt 层是「遗迹开局能开工的唯一前提」 | ✅ **已实现（不依赖私有字段名）** | ① 页①Smelt 走原版等值过滤，**零反射**；② 反射加固：`indexArray/protoArray` 按字段类型查找、页号由 `OnTypeButtonClick` 实参捕获；③ 数据层放行已由反编译证实（SetRecipe 无类型校验）+ 装机日志 |
| **D** | §10.5 输入每类 100 / 输出 200 | 🟡 **输入 100 已实现；输出 ≈100×产物种类（双产物≈200，单产物≈100）** | `UpdateNeeds` 后置改写 `needs[]`；`SetRecipe` 后置把 Type=20 的 `recipeType` 改写为 Smelt，走原版 `produced+count>100` 分支。单产物 200 仍差一半，已在 §4.3 记录偏差与备选 |

**需要 Lead 改的数据：无。** 分页数据已经落地：`Data\GeneratedRecipes.cs` 的 `Edits` 里 1/2/3/4/17/34/59/65 已分别改为 `GridIndex = 2101–2108`，`NewRecipes` 里 46163/46164/46174–46177 已分别改为 `2109–2114`；`Core\Injector.cs` 的 `if (def.GridIndex > 0) proto.GridIndex = def.GridIndex;` 会在 PostEdits 阶段写入。下面的 §2.3 表格保留作**核对清单**。

---

## 1. A 项：2 接口（`slotPoses`）

### 1.1 引擎事实（为什么这么改是对的）

| 事实 | 证据 | 结论 |
|---|---|---|
| `PrefabDesc.slotPoses` 是 `UnityEngine.Pose[]`，由预制体 `SlotConfig.insertPoses` 生成；`slotPoses` 是**分拣器挂点**，`portPoses` 才来自 `SlotConfig.slotPoses` | GameFull L223657（字段）、L224653-224671（Init 里 `slotPoses = new Pose[exists.insertPoses.Length]`） | 2713 克隆 2315 位面熔炉的预制体 ⇒ 挂点数 = 克隆源，必须显式收敛 |
| 装配器投料**按物品 ID 匹配 `recipeExecuteData.requires`，完全忽略 slot 偏移** | GameFull L216994-217063（`PlanetFactory.InsertInto` 的 assembler 分支，只有 `requires[0..5] == itemId` 判断） | 把挂点从 N 减到 2 **不会影响投料/取货/生产**，只影响「能挂几只分拣器、挂在哪」 |
| 挂点的语义：`lpos = pose.position`（分拣器自身位置）、`lrot = pose.rotation`（`pose.forward` = 朝机器外侧）、`lpos2 = pose.position + pose.forward * 长度`（传送带侧） | GameFull L140095-140105 | 保留克隆源的原 Pose（位置/朝向一定合法）是最安全的做法；合成 Pose 时「位置 = 边缘 + 0.5 格、朝向朝外」 |

### 1.2 实现（`ElementFurnaceFeature.ApplySlotPoses`）

1. 幂等：已经是 2 个 → 直接返回（`OnLoadingFinished` / UI 兜底 / prefab 重建都会走到这里）。
2. 安全护栏：若 2713 的 `PrefabDesc` 与克隆源（物品 2315 / 模型 194）**是同一引用**，放弃修改并告警（避免把原版位面熔炉也改成 2 口）。
3. 克隆源有 ≥2 个挂点：挑**朝向最相反、间距最大**的一对（打分 `-dot(forward_i, forward_j) * 100 + 水平距离`），保留原位置与朝向。
4. 克隆源 <2 个挂点：按 `buildCollider` 构造前后两点
   - 位置：`(pos.x, y, pos.z ± (ext.z + 0.5))`——3×3（`ext.z=1.5` → `±2.0`）与 4×4（`ext.z=2.0` → `±2.5`）都落在相邻格中心；
   - 朝向：+z 侧 `Quaternion.identity`，-z 侧 `Quaternion.Euler(0,180,0)`（`forward` 指向机器外侧）；
   - `y` 优先取克隆源挂点的 y，其次 `collider.pos.y - collider.ext.y`，再退 0。
5. 开关：`Features/ElementFurnaceTwoSlotInterface`（默认 true）。

### 1.3 日志（可 grep）

```
[元素熔炉] 2713 物理接口 slotPoses：N 个 → 2 个（1 进 1 出，设计 §10.5；来源：从克隆源挑朝向相反的两点）
    [0] 位置=(x,y,z) 朝向=(fx,fy,fz)
    [1] 位置=(x,y,z) 朝向=(fx,fy,fz)
[元素熔炉] 配置快照（OnLoadingFinished）：item=2713 model=708 buildIndex=819 assemblerRecipeType=20 isAssembler=True assemblerSpeed=40000 slotPoses=2
[元素熔炉] 接口快照（OnLoadingFinished）：slotPoses[0]=… 朝向…；slotPoses[1]=… 朝向…（共 2 个，设计 §10.5 要求 2 个 = 1 进 1 出）
```

### 1.4 风险 / 回滚

- 已存在的存档里若 2713 已有分拣器挂在**被裁掉的那些插槽索引**上：投料/取货逻辑不看 slot 索引，所以不会崩；但**蓝图/设置复制**与「连接线绘制」会走 `Length > slot` 的护栏分支（GameFull L146103、L185089 等都有长度检查）。最坏表现是那几只分拣器的连线上没有槽位高亮，不影响吞吐。
- 兜底合成 Pose 的布局未实机验证（日志会写「来源：按机器尺寸构造前后两点」，实机若出现「分拣器挂不上」优先看这一行；克隆源 2315 大概率有 ≥2 个挂点，走的是更安全的分支 3）。
- 回滚：`Features/ElementFurnaceTwoSlotInterface = false`（保持克隆源接口数），或删掉 `ApplySlotPoses` 的调用。

---

## 2. B 项：两页 UI（页①Smelt / 页②14 条专属）

### 2.1 分页依据（反编译事实，已确认）

`UIRecipePicker.RefreshIcons()`（GameFull L435176-435202）：

```csharp
if (dataArray[i].GridIndex < 1101 || !history.RecipeUnlocked(ID) ||
    (filter != ERecipeType.None && filter != dataArray[i].Type)) continue;
int page = GridIndex / 1000;                       // 页号，只有 1/2
int row  = (GridIndex - page*1000) / 100 - 1;      // 0..7
int col  = GridIndex % 100 - 1;                    // 0..13
if (row/col 合法) { slot = row*14+col; if (page == currentType) { indexArray[slot]=icon; protoArray[slot]=proto; } }
```

- 页号 = `GridIndex / 1000`，**不是**图标槽位数量；每页固定 8×14=112 格。
- 切页 = `OnTypeButtonClick(int type)`：先 `currentType = type`、紧接着 `RefreshIcons()`（L435204-435212）⇒ **切页会重新触发刷新**，不需要额外补刷。
- `_OnOpen()` 也走 `OnTypeButtonClick(currentType)` ⇒ 每次打开必定触发一次刷新。
- 图标：`iconSet.recipeIconIndex[dataArray[i].ID]`，而 `recipeIconIndex` 是 `uint[12000]`（L296179）。46xxx 配方 ID 直接下标会越界（环境里被其他 MOD 的 IconSet 修补/扩容绕过，见 NOTES §9 风险 4）；本层对**自己补进去的**格子做了三级图标兜底（见 2.2）。

### 2.2 实现方式（与「只补 Smelt」相反：页①原生、页②补位）

> 审计建议是「页①补 Smelt / 页②原生」，本实现**反转**了补位方向，理由是 C 项：§10.4 明确「Smelt 层是遗迹在白糖之前能开工的唯一前提」，把**关键链路放在原版原生路径上**（零反射），把 14 条后置补位放在 1976 之后才需要的页②。

`ElementFurnacePickerLayer` 的完整链路：

1. **`UIRecipePicker.Popup(pos, callback, ERecipeType _filter)` 前缀**（`ElementFurnacePatches.RecipePickerPopupPatch`）：
   - `_filter == 20`（只有 2713 的 prefab 命中）→ 标记本层接管，并把 `_filter` **改写为 `Smelt(1)`** 再交给原版打开；
   - 其它 filter（电弧熔炉 = Smelt、装配器 = Assemble）→ 清状态，本层完全不介入。
   - 于是**页①（1xxx）由原版 `filter == proto.Type` 等值过滤原生填充**：全部已解锁 Smelt 配方按各自 GridIndex 落到原版格子里，图标/悬浮/点击/返回全是原版代码。
2. **`RefreshIcons` 后置**（`ElementFurnacePickerLayer.RefreshIconsPatch`）：
   - 只在「2713 选择器」时工作；
   - 页②：把 **Type=20 且 GridIndex 在 2xxx、且 `RecipeUnlocked`** 的专属配方按各自 GridIndex 填进**空槽**（不覆盖任何已有格子）；
   - 页①：不补任何东西（原版已填好）；只做一次性计数日志 + 星球级只读观测（`ElementFurnacePlanetWide` 语义未改）；
   - 兼容兜底：若数据层还没有任何专属落在 2xxx，则在**第 1 页的空槽**补专属并在日志里明确提示（避免数据回退时专属彻底消失）。
3. **`OnTypeButtonClick(int type)` 前缀**：把页号捕获到本层静态字段 ⇒ 不读 `currentType` 私有字段名。
4. **双参 `Popup` 前缀**：把状态清干净（原版该重载 filter = None）。

### 2.3 数据核对清单（Lead 已改好，留作核对）

| 配方 ID | 名称 | 目标 GridIndex | 页/行/列 |
|---|---|---|---|
| 1 | 完美炼铁 | 2101 | 页2 / 行1 / 列1 |
| 2 | 完美磁选 | 2102 | 页2 / 行1 / 列2 |
| 3 | 完美炼铜 | 2103 | 页2 / 行1 / 列3 |
| 4 | 完美切石 | 2104 | 页2 / 行1 / 列4 |
| 17 | 完美炼碳 | 2105 | 页2 / 行1 / 列5 |
| 34 | 完美碎英 | 2106 | 页2 / 行1 / 列6 |
| 59 | 完美炼硅 | 2107 | 页2 / 行1 / 列7 |
| 65 | 完美炼钛 | 2108 | 页2 / 行1 / 列8 |
| 46163 | 完美炼硅（工业硅） | 2109 | 页2 / 行1 / 列9 |
| 46164 | 完美炼钙 | 2110 | 页2 / 行1 / 列10 |
| 46174 | 原矿直熔铁铜混合板 | 2111 | 页2 / 行1 / 列11 |
| 46175 | 原矿直熔铁钛混合板 | 2112 | 页2 / 行1 / 列12 |
| 46176 | 原矿直熔铜钛混合板 | 2113 | 页2 / 行1 / 列13 |
| 46177 | 原矿直熔奥利哈刚 | 2114 | 页2 / 行1 / 列14 |

> 现状：`Data\GeneratedRecipes.cs` 的 `Edits`（ID 1/2/3/4/17/34/59/65 → 2101–2108）与 `NewRecipes`（46163/46164/46174–46177 → 2109–2114）**已按上表写好**，无需再改。
> 副作用（供 Lead 知悉）：GridIndex 是全局字段，这 8 条原版接管配方在**机甲手搓/配方列表**这类同样按 GridIndex 分页的 UI 里也会从第 1 页挪到第 2 页（它们的 `Handcraft=false`，正常不出现；若将来改回手搓需注意）。

### 2.4 日志与降级

```
[元素熔炉] 2713 配方选择器打开：filter=20 → Smelt(1)；页①由原版原生填充 Smelt 层，页②由本层补 14 条 Type=20 专属（数据层 GridIndex 2xxx）。
[元素熔炉] 2713 配方选择器实测 filter=1（由 20 改写成 Smelt）——页①由原版按 proto.Type 等值过滤原生填充。
[元素熔炉] 2713 配方选择器第 1 页 = 原版 Smelt 层：已解锁 N 条（…不依赖本层反射；遗迹开局即可选用）。
[元素熔炉] 2713 配方选择器第 2 页补入 14 条 Type=20 专属配方（页②只剩专属层，设计 §10.6）。
[元素熔炉] 配方分页核查通过：14/14 专属配方位于第 2 页（GridIndex 2xxx）⇒ 页①Smelt / 页②专属 成立。
```

| 降级场景 | 表现 |
|---|---|
| `RefreshIcons`/`OnTypeButtonClick` 方法改名（游戏更新） | 补丁不生效 → 页②空、**页①仍由原版正常显示 Smelt**（关键链路不断）；日志会出现 `indexArray/protoArray 找不到` 或 `分页未达标` 告警 |
| 数据层回退（专属回到 1xxx） | 页①空槽补专属（兼容模式），日志 Warning 提示需要改回 2xxx |
| 46xxx 图标下标越界 | 本层退回「产物物品图标」，再不行用空图标（仍可悬停/点击/生产），**原版这里会抛 IndexOutOfRange 毁掉整个选择器** |
| `Features/ElementFurnaceShowSmeltRecipes=false` | 不改写 filter：页①空、页②（原生 filter=20）显示专属；适合只想验证专属层时 |

---

## 3. C 项：Smelt 层健壮化（不依赖 UI 私有字段名）

### 3.1 数据层事实：2713「跑」Smelt 配方本来就不需要补丁（已反编译逐条核实）

| 环节 | 证据 | 结论 |
|---|---|---|
| 装机 | `AssemblerComponent.SetRecipe(int recpId, SignData[] signPool)`（GameFull L25479-25520）：**没有任何配方类型校验**，直接 `recipeId/recipeType/recipeExecuteData` | 任何配方都能装到任何装配器 | 
| 投料 | `PlanetFactory.InsertInto`（L216994-217063）：只按 `requires[i] == itemId` 匹配 | 与机器类型/配方类型无关 |
| 生产 | `InternalUpdate`（L25546-25692）：只按 `recipeType` 决定**产物堆积上限**；`GameTick` 只在 `recipeId != 0` 时调用（L973-977） | 与机器类型无关 |
| 需求 | `UpdateNeeds`（L25528-25544）：`served < requireCounts*num2` | 与机器类型无关 |
| 返回 | `UIAssemblerWindow.OnRecipePickerReturn`（L468189-468212）：`reference.SetRecipe(recipe?.ID ?? 0, …)`，**不校验类型** | 即使用 filter=Smelt 选到 Smelt 配方也直接装机 |

⇒ **「遗迹在白糖之前能开工」的硬保证在数据层，不在 UI 层**。本轮把这一点写进了代码日志（`SetRecipe` 后置检测到「2713 + Smelt 配方」时打印一次）。

### 3.2 反射加固（审计 P0-3 第 4 条）

旧实现依赖 `UIRecipePicker` 四个私有字段名（`filter/currentType/indexArray/protoArray`），字段改名即静默失效。现在：

| 旧依赖 | 现在 | 抗改名 |
|---|---|---|
| `filter` 字段名 | 由 `Popup(..., ERecipeType)` 的**实参**捕获（`filter==20` 即 2713）；字段仅用于诊断 | ✅ |
| `currentType` 字段名 | 由 `OnTypeButtonClick(int type)` 的**实参**捕获；字段名仅作兜底 | ✅ |
| `indexArray` 字段名 | 按**字段类型 `uint[]`** 查找（该类里唯一） | ✅ |
| `protoArray` 字段名 | 按**字段类型 `RecipeProto[]`** 查找（该类里唯一） | ✅ |
| 页①Smelt 是否显示 | 完全交给原版 `filter == Type` 等值过滤 | ✅ 不依赖本层任何反射 |

另外新增两条自检/诊断：
- `VerifyRecipeInventoryOnce` 的专属清单从 10 条改为 **14 条**（修复审计 §5.1 10-b 的「假绿」），并新增**分页核查**：14/14 是否都在第 2 页，不达标直接 Warning 列出 `ID@GridIndex`。
- `SetRecipe` 后置的「Smelt 层放行验证」日志。

### 3.3 为什么**没有**做影子配方（记录备选，避免后人重复踩）

审计建议之一是「为 Smelt 建 Type=20 影子配方」。不采用的理由：
1. 影子配方 ID 必须新增（46xxx/47xxx），而 `IconSet.recipeIconIndex` 是 `uint[12000]` 且按配方 ID 直接下标（L296179/L296315/L435197）——126 条 Smelt 全部复制会成倍放大该越界风险；
2. 影子配方会进 `LDB.recipes.dataArray`，`RecipeProto.recipeExecuteData` 静态字典、存档里的 `recipeId`、蓝图、统计（`RecipeUnlocked`）都要跟着处理；
3. 收益已被「页①原生 + 数据层无校验」覆盖，边际收益 ≈0。

### 3.4 遗留风险

- 页②补位仍依赖 `RefreshIcons`/`OnTypeButtonClick` **方法名**存在（Harmony 补丁目标）。若游戏大版本改名：补丁整体不生效 → 页②空、页①原生正常（已列入 §2.4 降级表）。这是「不崩、可降级」的边界，已在 `IMPLEMENTATION` 与代码注释里写明。
- 若将来启用 CommonAPI 的 `AssemblerRecipeSystem` 子模块，它的 `SetRecipe` 前缀会要求配方与 `CommonAPI:recipeType` 绑定（NOTES §2.5 已记录），届时需要补绑定步骤。

---

## 4. D 项：输入 100 / 输出 200（本轮实现了 3/4，剩余部分记录偏差）

### 4.1 输入缓冲每类 100（✅ 已实现）

- 实现：`[HarmonyPostfix] AssemblerComponent.UpdateNeeds` → `ElementFurnaceBuffers.ApplyInputBuffer`
  ```csharp
  for (i in 0..requires.Length-1)
      needs[i] = served[i] < ElementFurnaceConfig.InputBufferPerType ? requires[i] : 0;  // 默认 100
  ```
- 为什么有效：`needs[]` 是数组引用，`FactorySystem.GameTick` 在 `UpdateNeeds()` 之后才 `entityNeeds[entityId] = reference.needs`（FactorySystem.cs L975/L990），分拣器的 `careNeeds` 读的就是这个数组（GameFull L54379-54391）⇒ 分拣器会一直喂到每类 100 件。
- 只改 `needs[]`，不动 `served/requireCounts/InternalUpdate`，且**只在 2713 上生效**（见 4.4 识别方式）。
- 配置：`Features/ElementFurnaceLargeInputBuffer`（默认 true）、`Features/ElementFurnaceInputBufferPerType`（默认 100）。

### 4.2 输出缓冲 ≈200（🟡 已实现到原版上限的极限）

- 实现：`[HarmonyPostfix] AssemblerComponent.SetRecipe` → `ElementFurnaceBuffers.ApplyOutputBuffer`：把 Type=20 专属配方的**组件级** `recipeType` 改写为 `Smelt`。
- 效果（原版分支对比，GameFull L25586-25692）：

| recipeType | 单产物上限 | 双产物上限 |
|---|---|---|
| `default`（Type=20 原状） | `produced > count*19` ⇒ 2×19 = **38** | 每产物 19×count ⇒ 合计 **≈76** |
| `Smelt`（本实现） | `produced + count > 100` ⇒ **≈100** | 每产物 **≈100** ⇒ 合计 **≈200** ✅ |

- 为什么安全（`recipeType` 在引擎里的**全部** 6 处消费者已逐一核对，GameFull `grep .recipeType`）：
  1. L99027 / L259427：`recipeType == Chemical` 的动画分支（Smelt 走普通动画，2713 是熔炉模型，正常）；
  2. L138659：建造设置复制的字段（无读取方）；
  3. L219378：手动投料格数 `requireCounts * (Smelt ? 50 : 20) - served` ⇒ 手动投料上限变成 50×原料（≈100，**恰好贴近设计的手动投料 100**）；
  4. L467785 / L467848：装配窗「投料框」容量（同上，50×原料数）；
  5. L224814/224823：`PrefabDesc.assemblerRecipeType` 的初始化（与本组件字段无关）。
  **没有任何一处校验「配方类型 == 机器类型」**，所以改写不会让机器停机或拒绝配方。
- 存读：`Export` 写 `(byte)recipeType`、`Import` 读回（L25122/L25247），Smelt(1) 可正常往返。
- 配置：`Features/ElementFurnaceLargeOutputBuffer`（默认 true）。

### 4.3 与设计的偏差（诚实记录，§10.9 允许备选）

| 项 | 设计 §10.5 | 本轮实现 | 偏差 |
|---|---|---|---|
| 输入缓冲 | 每类 100 | 每类 100（2713 全配方，含 Smelt 层） | 无 ✅ |
| 输出缓冲 | 所有产物总量 200 | 每产物 ≈100；**双产物配方合计 ≈200 ✅**、单产物配方 ≈100 🟡 | 单产物差一半 |

**单产物为什么停在 100**：原版单产物分支只有 `Smelt: produced+count>100` 与 `Assemble: produced>count*9` 两档，100 已是原版最大值；要做到严格 200 只能 transpile `InternalUpdate` 的常量或 prefix 返回 false 自己重写生产循环（含 `productRegister/consumeRegister` 计数），属 L3、且本轮无法编译/实机验证，按 §10.9「先实测再决定」不做。
**若实测认为单产物 200 必须**：优先备选 §10.9-B1（4×→3× 降速，输入峰值降到 3.0/s，不动缓冲）或接受 100；B2（改 3 接口）违背「2 接口」硬要求，仅最后退路。

### 4.4 2713 的识别方式（为什么用 speed）

`AssemblerComponent` 上没有 `protoId`，`UpdateNeeds`/`SetRecipe` 里拿不到机器物品 ID。本实现用：

```csharp
assembler.speed == 10000 * ElementFurnaceSpeedMultiplier   // 默认 40000（4×）
|| (byte)assembler.recipeType == 20                        // 兜底
```

- 原版没有 4× 装配器（制造台 Mk.I/II/III = 7500/10000/15000、重组式制造台 = 20000），所以 40000 在本 MOD 环境唯一；
- 误判后果仅为「某台别家机器输入缓冲也被放大到 100」，不影响正确性；
- 若把 `ElementFurnaceSpeedMultiplier` 改小，**旧机台会被安全跳过**（不放大、也不出错），重建或改回倍率即可恢复。
- 备选（未做）：可 patch `PlanetFactory.InsertInto`（有 `__instance` 工厂引用）做「精确 protoId 判定」，但那是每次投料都跑的热路径，收益不抵成本。

---

## 5. 本轮改动/新增文件

| 文件 | 改动 |
|---|---|
| `ElementFurnaceConsts.cs` | 新增 `SourceItemId/SourceModelId/SlotPoseCount/MaxRecipePage/ExclusiveRecipePage`；**专属清单 10→14 条**并按数据层事实重写注释（修审计 10-b 假绿） |
| `ElementFurnaceConfig.cs` | 新增 `TwoSlotInterface`、`LargeInputBuffer`、`InputBufferPerType=100`、`LargeOutputBuffer` 四个配置项 |
| `ElementFurnaceFeature.cs` | **A**：`ApplySlotPoses` + `PickOppositePair` + `BuildSyntheticPair` + 共享 PrefabDesc 护栏 + 接口快照日志；分页核查；注释同步 |
| `ElementFurnacePatches.cs` | **B/C/D**：Popup 前缀改写 filter；`SetRecipe` 后置（输出放大 + Smelt 放行日志）；新增 `UpdateNeeds` 后置（输入放大） |
| `ElementFurnacePickerLayer.cs` | **B/C**：整文件重写（页①原生 Smelt / 页②补专属 / 类型查字段 / 实参捕页号 / 图标三级兜底 / 兼容模式） |
| `ElementFurnaceBuffers.cs` | **新增**：D 项输入/输出缓冲与 2713 识别 |
| `ElementFurnacePlanetWide.cs` | **未改**（产能诊断语义保持 1×，只由新 picker 层继续调用一次/星球） |
| `IMPLEMENTATION-20261110.md` | **新增**：本文件 |

> 未改：`Data\GeneratedRecipes.cs`、`Data\GeneratedItems.cs`、csproj、manifest、README、其它 Features 目录。

---

## 6. 日志格式（Lead 实机 grep 用）

按 `[元素熔炉]` 过滤，关键行：

| 关键字 | 期望 |
|---|---|
| `特性已挂载` | `…物理接口 2 个（slotPoses，1 进 1 出）；输入缓冲每类 100；输出缓冲走 Smelt 上限分支。` |
| `物理接口 slotPoses` | `N 个 → 2 个` + 两个位置/朝向 |
| `配置快照` | `assemblerRecipeType=20 isAssembler=True assemblerSpeed=40000 slotPoses=2` |
| `接口快照` | 两个挂点位置/朝向 + `共 2 个` |
| `专属配方核查通过` | `LDB 中 Type=20 配方共 14 条 […]` |
| `配方分页核查通过` | `14/14 专属配方位于第 2 页（GridIndex 2xxx）` |
| `配方选择器打开` | `filter=20 → Smelt(1)` |
| `实测 filter` | `filter=1（由 20 改写成 Smelt）` |
| `第 1 页 = 原版 Smelt 层` | `已解锁 N 条` |
| `第 2 页补入` | `补入 14 条 Type=20 专属配方`（1976 前为 0 条，属正常：配方未解锁） |
| `装上了专属配方` | `机台 entity=… 装上了专属配方 46163「…」：Type=20 TimeSpend=120…` |
| `输出缓冲放大生效` | `配方 46163 的 recipeType 20→Smelt … 每产物 ≈100 件、合计 ≈200 件` |
| `输入缓冲放大生效` | `entity=… speed=40000（= 4×）每类上限 100 件` |
| `Smelt 层放行验证` | `2713 entity=… 装上了普通冶炼配方 57「玻璃」（原版 … 均不校验配方类型 …）` |
| `星球级观测` | `星球 X 已建 2713 共 N 座；星球级产能修正 = 1×`（语义未改） |

---

## 7. 实机验证步骤（DevConsole）

> 前置：`[Dev] EnableDevConsole = true`；每轮把一行命令写进 `<游戏>\BepInEx\plugins\DSP-MechDawn\_dev\devcmd.txt`，读 `devout.txt`。`<eid>` 用 `entities` 查。
> 若日志出现 `[元素熔炉] 专属配方尚未全部就位`，是 LDBTool PostAdd 时序，打开一次机器窗口会自动重查。

### 7.1 加载与配置（A）

1. 启动读档，grep `[元素熔炉]` 看 6 行：`特性已挂载` / `物理接口 slotPoses` / `配置快照` / `接口快照` / `专属配方核查通过` / `配方分页核查通过`。
2. 期望 `slotPoses=2`、`assemblerSpeed=40000`、`assemblerRecipeType=20`；`物理接口 slotPoses：N 个 → 2 个` 里的两个位置应分居机器两侧（±z）。
3. 若 `slotPoses` 仍是 4/6 或出现「与克隆源是同一引用，跳过」→ 把该行贴给 Lead（A 项降级）。

### 7.2 建机器 + 两页 UI（B）

1. `build 2713`（或 1976 解锁后正常建造）。
   ⚠️ 加特性**之前**已存在的 2713 没有 AssemblerComponent，需拆掉重建（旧行为不变）。
2. 点机器 →「选择配方」：
   - 日志出现 `配方选择器打开：filter=20 → Smelt(1)`、`实测 filter=1`、`第 1 页 = 原版 Smelt 层：已解锁 N 条`；
   - **页①**：应看到 玻璃/钢材/精矿熔炼 等**已解锁 Smelt** 配方（`unlockall` 后最直观）；
   - 切到**页②**：1976 前应为空（配方未解锁）；`unlocktech 1976` 或 `unlockall` 后应看到 **14 条**专属（2101–2114 一行 14 格），日志出现 `第 2 页补入 14 条`。
3. 反向验证隔离：对**普通电弧熔炉**点「选择配方」→ 不应出现任何 Type=20 专属（filter=Smelt，等值过滤天然隔离）。
4. 选配方：
   - 页②选「铁块」（配方 1）→ 日志 `装上了专属配方 1` + `输出缓冲放大生效`；
   - 页①选「玻璃」（配方 57）→ 日志 `Smelt 层放行验证：2713 entity=… 装上了普通冶炼配方 57`。
5. 投料：给机器接电，用分拣器投磁铁矿（或 `insert <eid> 1001 100`），`assembler <eid>` 看 `recipeId=1 speed=40000`；等待 2.0s/4×≈0.5s 一周期出铁块。
6. 输入缓冲：投 100 个磁铁矿，打开机器窗口看「投料框」存量是否远大于原版（≈14）；日志 `输入缓冲放大生效`。
7. 输出缓冲：别接输出，跑满后看停机阈值（双产物配方 ≈200、单产物 ≈100；`assembler <eid>` 的 `produced`/窗口存量可估）。

### 7.3 分拣器 1 进 1 出（A 的实机部分）

1. 对照 `接口快照` 的两个位置（例如 `(0,0,2.0)` 与 `(0,0,-2.0)`），在两侧各放 1 只分拣器：一侧指向机器（进料）、一侧背向机器（出料）。
2. 换到机器另外两侧再放分拣器 → 应「挂不上/无连接」（只有 2 个挂点）。
3. 进料分拣器只投当前配方所需物品：用「过滤」设铁矿石进、出料侧自动取产物。
4. 吞吐参考（§10.5 已校准）：Mk.III = 6 件/s，单只足够 4.0/s 的配方；Mk.II=3/s、Mk.I=1.5/s 会成瓶颈。

### 7.4 存档

1. 用**配方 1（铁块，ID<32767）**存盘→读盘：配方与生产状态应保持（`(byte)recipeType` 可存 20/Smelt）。
2. 用**配方 46163/46174（ID>32767）**存盘→读盘：应由 `Core\RecipeIdSerializationCompat` 的占位符编码保证
   **不崩、不坏档、配方与缓冲保留**（详见 `Core\IMPLEMENTATION-配方ID兼容.md` §5.2；旧档不可修复，见该文档 §4）。

---

### 7.5 新增补丁目标（游戏更新后先反射核对，防 PatchAll 报错）

本轮新增/沿用的 Harmony 目标（都在反编译源码里逐条确认过存在）：

| 补丁 | 目标 | 说明 |
|---|---|---|
| `RecipePickerPopupPatch` | `UIRecipePicker.Popup(Vector2, Action<RecipeProto>, ERecipeType)` | 前缀改 filter |
| `PopupWithoutFilterPatch` | `UIRecipePicker.Popup(Vector2, Action<RecipeProto>)` | 前缀清状态 |
| `TypeButtonClickPatch` | `UIRecipePicker.OnTypeButtonClick(int)` | 前缀捕获页号 |
| `RefreshIconsPatch` | `UIRecipePicker.RefreshIcons()` | 后置补页② |
| `AssemblerSetRecipePatch` | `AssemblerComponent.SetRecipe(int, SignData[])` | 后置输出放大 |
| `AssemblerUpdateNeedsPatch` | `AssemblerComponent.UpdateNeeds()` | 后置输入放大 |

快速核对（对实际安装的 `Assembly-CSharp.dll` 反射）：

```powershell
$asm = [System.Reflection.Assembly]::LoadFrom("$env:DSPGameDir\DSPGAME_Data\Managed\Assembly-CSharp.dll")
$t = $asm.GetType("UIRecipePicker")
$t.GetMethods([System.Reflection.BindingFlags]"Instance,Static,Public,NonPublic") |
  Where-Object { $_.Name -in @("Popup","OnTypeButtonClick","RefreshIcons") } |
  ForEach-Object { "$($_.Name)($(($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ', '))" }
$t.GetFields([System.Reflection.BindingFlags]"Instance,Public,NonPublic") |
  ForEach-Object { "field $($_.Name): $($_.FieldType.Name)" }
$t = $asm.GetType("AssemblerComponent")
$t.GetMethods([System.Reflection.BindingFlags]"Instance,Public,NonPublic") |
  Where-Object { $_.Name -in @("SetRecipe","UpdateNeeds") } |
  ForEach-Object { "$($_.Name)($(($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ', '))" }
```

> 若某个目标缺失：Harmony 会记录补丁异常，本层对应功能降级（页②空 / 缓冲不放大），**页①Smelt、机器建造、生产都不受影响**。

---

## 8. 已知风险 / 需要 Lead 决策

### 8.1 ✅ 已修复（2026-11-10 接手实现）：`AssemblerComponent.Export/Import` 用 `(short)` 写 `recipeId`

- 本项已由 **`Core\RecipeIdSerializationCompat.cs`** 修复：46xxx（46000–46999）在写盘时编码成正数 short 占位符
  （默认基址 20000 ⇒ 46163↔20163、46174↔20174），读盘/蓝图导入时解码回真实 ID；装配器还会补
  `recipeExecuteData` 并对齐 `served/incServed/needs/produced`。挂载点 4/4：装配器 Export/Import + 蓝图
  `BlueprintBuilding` Export/Import。详见 `Core\IMPLEMENTATION-配方ID兼容.md`。
- 本轮 ElementFurnace 侧**不需要**任何配合改动；读档后若专属配方是 Type=20（而非 D 项改写后的 Smelt），
  输出上限会暂时回到 19× 产物量，直到玩家重新选配方（`SetRecipe` 后置再改写）——已在 Core 文档 §7.2 记录。
- 旧档（本补丁安装前写坏的 46xxx 存档/蓝图）**不可自动修复**，只能回退旧档；详见 Core 文档 §4。

### 8.2 其它风险

| # | 风险 | 影响 | 处理 |
|---|---|---|---|
| 1 | 46xxx 配方图标下标（`IconSet.recipeIconIndex[12000]`） | 原版会越界；环境目前被其它 MOD 绕过 | 本层补的格子做了三级图标兜底（§2.2） |
| 2 | 旧存档里已建的 2713 无 AssemblerComponent | 不生产、窗口打不开 | 拆掉重建（旧行为，未变） |
| 3 | 2713 识别用 `speed == 40000` | 改配置倍率后旧机台不放大缓冲（不出错） | 重建或改回倍率；§4.4 |
| 4 | 单产物输出上限 100（设计 200） | 满仓停机更早 | §4.3 备选（B1 降速 / 接受） |
| 5 | 页②补位依赖 `RefreshIcons`/`OnTypeButtonClick` 方法名 | 游戏改名后页②空 | 页①仍原生；可降级（§2.4） |
| 6 | 数据层回退（专属回 1xxx） | 页②空 | 兼容模式补页①（§2.2） |

### 8.3 回滚

| 目的 | 操作 |
|---|---|
| 整体关闭 | `[Features] EnableElementFurnace = false`（2713 退回普通建筑，存档不坏） |
| 只回滚 A | `ElementFurnaceTwoSlotInterface = false` |
| 只回滚 D | `LargeInputBuffer = false` / `LargeOutputBuffer = false` |
| 只回滚 B（页②） | 删掉 `ElementFurnacePickerLayer` 里的 `RefreshIconsPatch`；页①仍正常 |
