# LoadOptimization（0.5.0 #1 加载黑屏优化）· 设计与实证笔记

> 对应需求：用户第 3 轮反馈 #1「MOD 加载黑屏太久，仿照本机 PyPort 的优化」。
> 权威口径：`_analysis/v050/目标规格-20261129.md` §F。
> 负责人：env-operator（task-14）。证据目录：`_analysis/v050/load/`。

## 1. 两条优化

### A. 跳过 LDBTool 对本 MOD proto 的配置绑定

- LDBTool 3.0.3 反编译（`_tooling/dump/idscan/LDBTool-class.cs`）：
  `PreAddProto/PostAddProto → Bind(proto) → IdBind(proto) + GridIndexBind(proto)`；
  `IdBind` → `CustomID.Bind<int>(...)`、`GridIndexBind` → `CustomGridIndex.Bind<int>(...)`，
  两个 ConfigFile 均以 `saveOnConfigSet: true` 构造：**每新增一个 key 就整文件 Save 一次**。
- 本 MOD 规模：82 物品 + 146 配方 + 41 科技 + 9 模型 → 最多 ~556 次整文件写。
- 处理：`LdbToolBindSkip` 在 `IdBind(Proto)`/`GridIndexBind(Proto)` 上加 Harmony **前缀**，
  识别本 MOD proto 直接 `return false`；其它 MOD 一律放行（`AllowedIdBinds/AllowedGridBinds` 计数可证）。
- 识别口径：名称前缀 `MechDawn_`，或运行期 ID 落在 物品 6100–6197 / 建筑 2701–2713 / 配方 8001–8999 / 模型 700–708。
  科技（1905–1981）不在 ID 号段，靠名称前缀命中。
- **时序关键**：本 MOD 的 proto 在 `Plugin.Awake → Injector.RegisterAll`（注册即绑定）阶段就被绑定了，
  而 FeatureRegistry 的 `Install` 在其后才执行。因此补丁安装点必须是 **模块初始化器**：
  `ModuleInitHook` 用自带的 `[ModuleInitializer]`（net472 无此特性，本文件自带同名 Attribute 定义），
  Roslyn 会生成 `<Module>..cctor`，**先于 Plugin.Awake 执行**。
  若此刻 LDBTool 程序集尚未加载，则挂 `AppDomain.AssemblyLoad` 等它加载后立即补丁。
- A/B 取证开关：环境变量 `MECHDAWN_DISABLE_BIND_SKIP=1`（正式运行勿设）。

### B. 图标懒加载

- 旧：`Plugin.OnLoadingFinished → CustomIcons.ApplyAll()` 一次性解码全部 PNG 并反射写 `_iconSprite`。
- 新：`LazyIconLoader` Prefix 掉 `CustomIcons.ApplyAll`（不批量解码），改为：
  1. 文件存在性探针 + 按旧口径回填 `CustomIcons.AppliedItems/Techs/Recipes/MissingFiles` 等静态计数，
     保证 `DevConsole` 的 `icons` 命令输出不变（缺图仍 0）；
  2. Harmony 后置 `ItemProto/TechProto/RecipeProto.get_iconSprite`：`__result==null && 属于本 MOD` 时
     按需读 PNG（80×80）→ 缓存 → 写回 `_iconSprite`；配方图标跟随产物（与旧 `ApplyRecipeIcons` 同口径）；
  3. 原版复用物品 1011 与矿脉 1011 只有 2 张且矿脉字段独立 → 仍在启动时立即写，规避图集/UI 路径差异；
  4. `IconSet.Create` 期间 `SuppressLazyLoad=true`：旧版在图集构建时本 MOD 图标仍是 null，
     抑制可保持图集内容与旧版**逐格一致**，避免懒加载提前占满 625 格图集。
- 开关：`[LoadOptimization] EnableLazyIcons`（默认 true；false = 旧批量加载，用于同 DLL A/B）。

## 2. 计时埋点（只读）

`PerfTrace` + 各日志标签：

- `[Perf] 本 MOD：模块初始化于进程启动后 Xms；特性安装于 Yms（注册已先完成：Zms）`
- `[Perf] 启动总览（0.5.0 加载优化）：进程启动→onLoadingFinished = Xms；本MOD 注册(Injector.RegisterAll) = Yms；图标启动探针 = Zms（跳过批量解码 N 张）；LDBTool 绑定跳过 Id=/Grid=，其它MOD放行 Id=/Grid=`
- `[LoadOpt][绑定] ...`、`[LoadOpt][图标] ...`
- `Injector.RegisterAll` 的耗时由模块初始化期的 Harmony prefix/postfix 量得（`PerfTrace`）。

## 3. 未决/风险（写到此处的都是实测过的）

- **LDBTool 写盘成本与机器强相关**：本机（SSD）冷缓存实测本 MOD 绑定只让 `Injector.RegisterAll` 多 ~数十 ms；
  用户侧若 LDBTool 配置文件很大（历史备份见过 0.7–1MB）或磁盘慢，收益会显著放大。
  → 报告里同时给「写盘事件数/字节数」与「耗时」，不只报耗时。
- **图标懒加载的图集一致性**：靠 `IconSet.Create` 期间抑制 + 旧版同为 null 保证；需在实测中确认
  `[Perf] 图标：IconSet.Create 耗时` 与 `icons` 输出同时正常。
- 任何补丁安装失败都会自动回落旧行为（批量加载/正常绑定），只损失优化不损失功能。
