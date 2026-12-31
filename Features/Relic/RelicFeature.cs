using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// §19 前文明遗迹（2713 元素熔炉 / 6007 分子装配枢纽）+ §22 前置 MOD 集成（1993 消耗式解锁）。
    ///
    /// 由 Core/FeatureRegistry.cs 反射发现：`static Install(Harmony)` + `static OnLoadingFinished()`。
    ///
    /// 注入判定（§19.3.2 / §19.4.2，三者同时成立才注入）：
    ///   ① 主题匹配（RuinRegistry.MatchesTheme）
    ///   ② 本 MOD 存档标志位里没有该遗迹（RelicSaveFlags）
    ///   ③ 星球工厂已加载（本方法只由 NotifyFactoryLoaded 的 Postfix 调用）
    /// 注入顺序：主题 → 标志位 → 选点 → 注入 → 写标志位 → 日志。
    ///
    /// 降级矩阵（§22.7）：
    ///   · 缺 DSP-MolecularHub  → 关闭「6007 遗迹」与「1993 改造」，2713 遗迹照常；只警告，不阻断加载；
    ///   · 缺 DSPQualitySystem / PhotonStockExchange → 仅打印警告（它们与本 MOD 无数据接缝）；
    ///   · 检测到 Nebula 多人 → 默认跳过注入（主客机会各自注入导致重复），可在配置里打开。
    /// </summary>
    internal static class RelicFeature
    {
        // ---- 配置（Features 段） ----
        internal static bool Enabled = true;                       // Features.EnableRelic
        internal static bool HubIntegration = true;                // Features.EnableMolecularHubIntegration
        internal static bool Verbose;                              // Features.Relic.Verbose
        internal static bool SkipInMultiplayer = true;             // Features.Relic.SkipInMultiplayer
        internal static bool BirthGalaxyOnly = true;               // Features.Relic.BirthGalaxyOnly
        internal static bool AssumeInjectedIfEntityPresent = true; // Features.Relic.AssumeInjectedIfEntityPresent
        internal static bool Enable1993MechaCost = true;           // Features.MolecularHub.Enable1993MechaCost
        internal static bool Enable1993PropertyOverride = true;    // Features.MolecularHub.Enable1993PropertyOverride
        internal static int Tech1993HashNeeded = 36;               // Features.MolecularHub.Tech1993HashNeeded
        internal static int Tech1993ItemPoints = 100;              // Features.MolecularHub.Tech1993ItemPoints

        // ---- 运行时状态 ----
        internal static PrereqState Prereq = new PrereqState();
        private static bool _multiplayerSkippedLogged;
        private static int _injectedThisSession;
        private static bool _sessionProbeWarned;

        /// <summary>遗迹注入是否在用（2713 那一档）。</summary>
        internal static bool RelicActive
        {
            get { return Enabled; }
        }

        /// <summary>6007 遗迹 + 1993 改造是否在用（需要前置 MOD）。</summary>
        internal static bool HubAllowed
        {
            get { return HubIntegration && Prereq != null && Prereq.HubUsable; }
        }

        /// <summary>存档标志位是否需要读写（任一子功能开着就要）。</summary>
        internal static bool SaveFlagsActive
        {
            get { return Enabled || HubIntegration; }
        }

        internal static void Install(Harmony harmony)
        {
            try
            {
                var cfg = Plugin.Instance.Config;
                Enabled = cfg.Bind("Features", "EnableRelic", true,
                    "§19 前文明遗迹总开关：在飓风石林预置 1 台 2713 元素熔炉（每存档 1 次）。").Value;
                HubIntegration = cfg.Bind("Features", "EnableMolecularHubIntegration", true,
                    "§22 前置 MOD 集成开关：6007 极寒冻土遗迹 + 科技 1993 消耗式解锁。").Value;
                Verbose = cfg.Bind("Features", "Relic.Verbose", false,
                    "遗迹日志详细模式（每次选点/标志位读写都打日志）。").Value;
                SkipInMultiplayer = cfg.Bind("Features", "Relic.SkipInMultiplayer", true,
                    "检测到 Nebula 多人 MOD 时跳过遗迹注入（避免主客机各自注入重复遗迹；实机验证后可关）。").Value;
                BirthGalaxyOnly = cfg.Bind("Features", "Relic.BirthGalaxyOnly", true,
                    "只在母星系（家园星系）刷遗迹；关掉则任何匹配主题的星球都可能刷（仍受 OncePerSave 限制）。").Value;
                AssumeInjectedIfEntityPresent = cfg.Bind("Features", "Relic.AssumeInjectedIfEntityPresent", true,
                    "标志位缺失但星球上已有同 ID 建筑时，认为已注入过并补写标志位（防止存档标志位丢失后重复刷）。").Value;
                Enable1993MechaCost = cfg.Bind("Features", "MolecularHub.Enable1993MechaCost", true,
                    "把科技 1993 改成机甲手搓消耗 1×6007 解锁（0.10.35 唯一能真正扣 6007 的链路）。").Value;
                Enable1993PropertyOverride = cfg.Bind("Features", "MolecularHub.Enable1993PropertyOverride", true,
                    "生成 1993 的 PropertyOverrideItemArray（替代矩阵材料清单，POR 方案）。").Value;
                Tech1993HashNeeded = cfg.Bind("Features", "MolecularHub.Tech1993HashNeeded", 36,
                    "1993 的 HashNeeded；与 ItemPoints 的乘积应等于 3600（= 1 件物品的研究点数）。").Value;
                Tech1993ItemPoints = cfg.Bind("Features", "MolecularHub.Tech1993ItemPoints", 100,
                    "1993 每个研究材料物品的点数；36 × 100 = 3600 = 1 件即满。").Value;

                // §19.1/§19.11 遗迹位置：固定开局星系（§6.3）第 5 轨=极寒冻土、第 6 轨=飓风石林。
                // 实测 planet.orbitIndex 就是 1 起算（106 号=5、105 号=4），不要再减 1。-1 = 不限轨位，退回按主题关键词匹配。
                int furnaceOrbit = cfg.Bind("Features", "Relic.FurnaceOrbit", 5,
                    "2713 元素熔炉遗迹所在轨位（与 planet.orbitIndex 同口径，固定开局星系的第 6 轨=5；-1 = 只按主题关键词匹配）。").Value;
                int hubOrbit = cfg.Bind("Features", "Relic.HubOrbit", 4,
                    "6007 分子装配枢纽遗迹所在轨位（与 planet.orbitIndex 同口径，固定开局星系的第 5 轨=4；-1 = 只按主题关键词匹配）。").Value;
                RuinRegistry.ApplyConfig(furnaceOrbit, hubOrbit);
                Plugin.Log.LogInfo(string.Format(
                    "[Relic] 轨位配置：2713→orbitIndex={0}，6007→orbitIndex={1}（与 planet.orbitIndex 同口径，-1=不限）。",
                    furnaceOrbit, hubOrbit));

                Prereq = RelicPrereq.Detect();
                RelicPrereq.FillMissing(Prereq);

                if (!Enabled && !HubIntegration)
                {
                    Plugin.Log.LogInfo("[Relic] 已禁用（EnableRelic=false 且 EnableMolecularHubIntegration=false），不安装任何补丁。");
                    return;
                }

                Plugin.Log.LogInfo(string.Format(
                    "[Relic] 安装中：EnableRelic={0} HubIntegration={1} Verbose={2} | 前置：{3}",
                    Enabled, HubIntegration, Verbose, Prereq.Describe()));

                if (Prereq.Nebula && SkipInMultiplayer)
                {
                    Plugin.Log.LogWarning(
                        "[Relic] 检测到 Nebula 多人 MOD：默认跳过遗迹注入（配置 Features/Relic.SkipInMultiplayer 可打开；"
                        + "加载期注入在多人下的 host/client 行为尚未实机验证，见 NOTES.md §风险）。");
                }

                RelicPatches.Apply(harmony);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Relic] Install 失败（已隔离，游戏继续）：" + ex);
            }
        }

        internal static void OnLoadingFinished()
        {
            if (!Enabled && !HubIntegration)
            {
                return;
            }

            try
            {
                // 二次确认：此时所有 MOD 的 proto 都已注册完，LDB 才是可信的。
                RelicPrereq.ConfirmWithLdb(Prereq);
                RelicPrereq.FillMissing(Prereq);

                Plugin.Log.LogInfo("[MolecularHub] 前置状态：" + Prereq.Describe());
                if (Prereq.Missing.Count > 0)
                {
                    Plugin.Log.LogWarning("[MolecularHub] 缺失前置清单（按 §22.7 降级，不阻断加载）：\n  - "
                        + string.Join("\n  - ", Prereq.Missing.ToArray()));
                }

                bool furnaceOk = CheckItem(RuinRegistry.ItemElementFurnace, "2713 元素熔炉");
                bool hubOk = CheckItem(RuinRegistry.ItemMolecularHub, "6007 分子装配枢纽");

                // 1993 兜底：万一 Preload Prefix 没赶上（科技注册晚于 Preload），这里再改一次（幂等）。
                if (HubAllowed && Prereq.LdbTech1993)
                {
                    TechProto tech = null;
                    try
                    {
                        tech = LDB.techs.Select(RelicTech1993.TechId);
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning("[MolecularHub] 取 1993 失败：" + ex.Message);
                    }

                    if (tech != null)
                    {
                        RelicTech1993.ApplyMechaCost(tech);
                        RelicTech1993.ApplyPropertyOverride(tech);
                        Plugin.Log.LogInfo("[MolecularHub] 1993 现状：" + RelicTech1993.Describe(tech));
                    }
                    else
                    {
                        Plugin.Log.LogWarning("[MolecularHub] LDB 里找不到科技 1993（前置 MOD 未注册？），1993 改造跳过。");
                    }
                }
                else if (HubIntegration && !HubAllowed)
                {
                    Plugin.Log.LogWarning(
                        "[MolecularHub] 前置未就绪：关闭「6007 极寒冻土遗迹」与「1993 消耗式解锁」，2713 遗迹不受影响。");
                }

                Plugin.Log.LogInfo(string.Format(
                    "[Relic] 就绪：2713 遗迹={0}（2713 物品{1}） 6007 遗迹={2}（6007 物品{3}） 1993 改造={4}",
                    Enabled ? "开" : "关", furnaceOk ? "有" : "缺失",
                    HubAllowed ? "开" : "关", hubOk ? "有" : "缺失",
                    HubAllowed ? "开" : "关"));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Relic] OnLoadingFinished 失败（已隔离）：" + ex);
            }
        }

        private static bool CheckItem(int itemId, string label)
        {
            try
            {
                return LDB.items != null && LDB.items.Select(itemId) != null;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(string.Format("[Relic] 检查 {0}({1}) 失败：{2}", label, itemId, ex.Message));
                return false;
            }
        }

        /// <summary>工厂首次加载完成（每次加载都会触发，所以必须靠存档标志位保证幂等）。</summary>
        internal static void OnFactoryLoaded(PlanetData planet)
        {
            if (planet == null || !planet.factoryLoaded || planet.factory == null || planet.data == null)
            {
                return;
            }
            if (!Enabled && !HubIntegration)
            {
                return;
            }
            if (planet.type == EPlanetType.Gas)
            {
                return;
            }

            if (SkipInMultiplayer && MultiplayerSessionActive())
            {
                if (!_multiplayerSkippedLogged)
                {
                    _multiplayerSkippedLogged = true;
                    Plugin.Log.LogWarning("[Relic] 检测到正在联机（Nebula 会话激活）：本次进程不注入遗迹（Relic.SkipInMultiplayer=true）。");
                }
                return;
            }

            for (int i = 0; i < RuinRegistry.All.Count; i++)
            {
                RuinTemplate template = RuinRegistry.All[i];
                try
                {
                    TryInjectOne(planet, template);
                }
                catch (Exception ex)
                {
                    // 单个模板失败不影响另一个模板。
                    Plugin.Log.LogError(string.Format(
                        "[Relic] 模板 {0} 注入失败（已隔离，游戏继续）：{1}", template.Label, ex));
                }
            }

            // v0.3.5（用户第 2 轮反馈第 8 项）：旧档自愈。
            // 0.3.4 注入的遗迹实体在、但 modelId=0（注入发生在 stage 8 建模循环之后），
            // 这里在工厂加载结束时统一补建显示端；新建档走上面的注入路径已自带补建。
            try
            {
                RelicDisplay.RepairAll(planet);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 旧档模型自愈失败（已隔离，游戏继续）：" + ex.Message);
            }
        }

        private static void TryInjectOne(PlanetData planet, RuinTemplate template)
        {
            if (template == null)
            {
                return;
            }

            string flagKey = template.GetFlagKey();

            // 子功能开关 + 前置降级
            if (template.RequiresMolecularHub)
            {
                if (!HubIntegration)
                {
                    return;
                }
                if (!HubAllowed)
                {
                    if (Verbose)
                    {
                        Plugin.Log.LogInfo("[Relic] 跳过 " + template.Label + "：前置 MolecularHub 未就绪。");
                    }
                    return;
                }
            }
            else if (!Enabled)
            {
                return;
            }

            // 母星系限定 + 主题匹配先判（纯条件，无副作用），这样北迁逻辑不会误伤其它星球上玩家自建的同类建筑。
            if (template.BirthGalaxyOnly && BirthGalaxyOnly && !InBirthGalaxy(planet))
            {
                return;
            }
            if (!RuinRegistry.MatchesTheme(planet, template))
            {
                return;
            }

            // ① v0.7.1：旧档错误模型自愈（6007 曾被写成雕像模型 666，运行时正确模型应为 ItemProto.ModelIndex=1451）。
            //    唯一一座且 modelIndex 与物品不一致 → 安全删除并清标志位，走下面正常注入重建。
            TryRepairWrongRelicModel(planet, template, flagKey);

            // ② v0.3.4：旧档遗迹北迁（0.3.3 及更早把遗迹刷在出生点附近；新口径要落在北极点）。
            //    条件：同 ID 实体存在、纬度 < 80°、且该星球上只有 1 座（多座无法安全判定哪座是遗迹）。
            //    处理：删旧实体（不返还物品）→ 清标志位 → 落到下面按极点重新注入。
            if (TryMigrateRelicToPole(planet, template, flagKey))
            {
                return;
            }

            // ③ 存档标志位（判断「本存档是否已经注入过」）
            if (RelicSaveFlags.Has(flagKey))
            {
                return;
            }

            // 防重复兜底：标志位丢了但星球上已有同 ID 建筑 → 认为注入过，补写标志位（不重复刷）。
            if (AssumeInjectedIfEntityPresent && EntityAlreadyPresent(planet, template.ProtoId))
            {
                RelicSaveFlags.Set(flagKey, planet.id);
                Plugin.Log.LogInfo(string.Format(
                    "[Relic] 星球 {0} 上已存在 {1}，补写标志位 {2}（不重复注入）。",
                    planet.displayName, template.ProtoId, flagKey));
                return;
            }

            string reason;
            int injected = RelicPlacement.Inject(planet, template, out reason);
            if (injected > 0)
            {
                RelicSaveFlags.Set(flagKey, planet.id);
                _injectedThisSession++;
                Plugin.Log.LogInfo(string.Format(
                    "[Relic] 遗迹注入成功：{0} ×{1} 于星球 {2}（star={3} orbit={4} theme={5}），标志位 {6} 已写入存档段。",
                    template.Label, injected, planet.displayName, planet.star == null ? -1 : planet.star.id,
                    planet.orbitIndex, planet.theme, flagKey));
            }
            else
            {
                Plugin.Log.LogWarning(string.Format(
                    "[Relic] 遗迹注入失败：{0} 于星球 {1}（theme={2}）：{3}",
                    template.Label, planet.displayName, planet.theme, reason));
            }
        }

        /// <summary>
        /// 是不是「正在联机会话」——不能看「装没装 Nebula」（装了但单人游玩也必须照常注入，
        /// 否则 0.3.1 的遗迹永不生成）。做法：反射扫已加载程序集里 Nebula 的会话载体类型，
        /// 找布尔型会话标志（IsInMultiplayerSession / IsInSession / ...）当前是否为 true。
        /// 探测异常按单人处理（宁可注入也不静默丢遗迹）。
        /// </summary>
        private static bool MultiplayerSessionActive()
        {
            string hit = null;
            try
            {
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string asmName;
                    try
                    {
                        asmName = asm.GetName().Name ?? string.Empty;
                    }
                    catch
                    {
                        continue;
                    }
                    if (asmName.IndexOf("Nebula", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                    Type[] types;
                    try
                    {
                        types = asm.GetTypes();
                    }
                    catch
                    {
                        continue;
                    }
                    foreach (Type type in types)
                    {
                        if (type == null || !IsSessionCarrier(type.Name))
                        {
                            continue;
                        }
                        foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Static | BindingFlags.Public))
                        {
                            if (prop.PropertyType != typeof(bool) || !IsSessionFlagName(prop.Name))
                            {
                                continue;
                            }
                            try
                            {
                                if ((bool)prop.GetValue(null, null))
                                {
                                    hit = type.FullName + "." + prop.Name;
                                    break;
                                }
                            }
                            catch
                            {
                            }
                        }
                        if (hit == null)
                        {
                            foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public))
                            {
                                if (field.FieldType != typeof(bool) || !IsSessionFlagName(field.Name))
                                {
                                    continue;
                                }
                                try
                                {
                                    if ((bool)field.GetValue(null))
                                    {
                                        hit = type.FullName + "." + field.Name;
                                        break;
                                    }
                                }
                                catch
                                {
                                }
                            }
                        }
                        if (hit != null)
                        {
                            break;
                        }
                    }
                    if (hit != null)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!_sessionProbeWarned)
                {
                    _sessionProbeWarned = true;
                    Plugin.Log.LogWarning("[Relic] 联机会话探测异常（按单人处理，照常注入）：" + ex.Message);
                }
            }
            if (hit != null)
            {
                Plugin.Log.LogInfo("[Relic] 联机会话标志命中：" + hit + " → 跳过遗迹注入。");
                return true;
            }
            if (Verbose)
            {
                Plugin.Log.LogInfo("[Relic] 未探测到联机会话（Nebula 仅安装未联机）→ 照常注入遗迹。");
            }
            return false;
        }

        private static bool IsSessionCarrier(string typeName)
        {
            if (string.IsNullOrEmpty(typeName))
            {
                return false;
            }
            if (typeName.IndexOf("Multiplayer", StringComparison.OrdinalIgnoreCase) < 0
                && typeName.IndexOf("Session", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return typeName.IndexOf("Lobby", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return true;
        }

        private static bool IsSessionFlagName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            string[] names = new string[]
            {
                "IsInMultiplayerSession", "IsInSession", "IsMultiplayerActive", "IsConnected", "IsActive",
                "InLobby", "IsHost", "IsClient", "IsPlayingMultiplayer",
            };
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(name, names[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool InBirthGalaxy(PlanetData planet)
        {
            try
            {
                if (GameMain.data == null || GameMain.data.galaxy == null || planet.star == null)
                {
                    return false;
                }
                return planet.star.id == GameMain.data.galaxy.birthStarId;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 判断母星系失败（按「不在母星系」处理）：" + ex.Message);
                return false;
            }
        }

        /// <summary>星球上是否已有同 protoId 的实体（只用于「标志位丢失」时的防重复兜底）。</summary>
        private static bool EntityAlreadyPresent(PlanetData planet, int protoId)
        {
            try
            {
                PlanetFactory factory = planet.factory;
                if (factory == null || factory.entityPool == null)
                {
                    return false;
                }

                int n = Math.Min(factory.entityCursor, factory.entityPool.Length);
                for (int i = 1; i < n; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id != 0 && e.protoId == (short)protoId)
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 扫描已有实体失败（按「不存在」处理）：" + ex.Message);
            }
            return false;
        }

        /// <summary>
        /// v0.7.1 旧档错误模型自愈：6007 分子装配枢纽曾以雕像模型 666 注入，运行时正确 ModelIndex 为 1451。
        /// 唯一一座且 modelIndex 与 ItemProto.ModelIndex 不一致时：安全删除实体、清标志位、返回 false，
        /// 由后续正常注入流程立即按正确模型重建（不返还物品，不重复注入）。
        /// </summary>
        private static bool TryRepairWrongRelicModel(PlanetData planet, RuinTemplate template, string flagKey)
        {
            try
            {
                ItemProto proto = LDB.items.Select(template.ProtoId);
                if (proto == null || proto.ModelIndex <= 0)
                {
                    return false;
                }
                PlanetFactory factory = planet.factory;
                if (factory == null || factory.entityPool == null)
                {
                    return false;
                }

                int count = 0;
                int firstEid = 0;
                int firstModelIndex = 0;
                int n = Math.Min(factory.entityCursor, factory.entityPool.Length);
                for (int i = 1; i < n; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id == 0 || e.protoId != (short)template.ProtoId)
                    {
                        continue;
                    }
                    count++;
                    if (firstEid == 0)
                    {
                        firstEid = e.id;
                        firstModelIndex = e.modelIndex;
                    }
                }

                // 只有唯一一座且模型索引确实错误时才自愈；多座无法区分遗迹与玩家自建，保持不动。
                if (count != 1 || firstModelIndex == proto.ModelIndex)
                {
                    return false;
                }

                bool wasFactoryLoaded = planet.factoryLoaded;
                try
                {
                    planet.factoryLoaded = false;
                    try
                    {
                        factory.RemoveEntityWithComponents(firstEid, false);
                    }
                    finally
                    {
                        planet.factoryLoaded = wasFactoryLoaded;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Relic] 错误模型自愈删除 entityId={0} 失败（保持原位，不重复注入）：{1}", firstEid, ex.Message));
                    return false;
                }

                RelicSaveFlags.Remove(flagKey);
                Plugin.Log.LogInfo(string.Format(
                    "[Relic] 错误模型自愈：{0} 于星球 {1} 的实体 entityId={2} 使用模型 {3}（应为 {4}），已删除并清标志位，稍后按正确模型重建。",
                    template.Label, planet.displayName, firstEid, firstModelIndex, proto.ModelIndex));
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 错误模型自愈检查异常（按「不需修复」处理）：" + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// v0.3.4 旧档遗迹北迁。
        /// 背景：0.3.3 及更早把遗迹刷在「出生点附近」（实测 lat ≈ -8°~-14°），玩家在赤道侧看不到；
        /// 新口径要求落在北极点。旧档不会自动移动，所以首次工厂加载时做一次迁移：
        ///   · 同 ID 实体存在、且纬度 &lt; 80°、且该星球上只有 1 座 → 删掉旧实体（不返还物品）、清标志位；
        ///   · 返回 false 让调用方继续走正常注入流程（此时会按北极点重新注入并重写标志位）；
        ///   · 返回 true 表示「已经处理完，不要继续」（已在极点 / 多座不安全 / 删除失败）。
        /// 多座同 ID 时不迁移：无法区分哪座是遗迹、哪座是玩家自建，宁可不动也不毁玩家建筑。
        /// </summary>
        private static bool TryMigrateRelicToPole(PlanetData planet, RuinTemplate template, string flagKey)
        {
            try
            {
                PlanetFactory factory = planet.factory;
                if (factory == null || factory.entityPool == null)
                {
                    return false;
                }

                int count = 0;
                int firstEid = 0;
                float firstLat = 0f;
                int n = Math.Min(factory.entityCursor, factory.entityPool.Length);
                for (int i = 1; i < n; i++)
                {
                    EntityData e = factory.entityPool[i];
                    if (e.id == 0 || e.protoId != (short)template.ProtoId)
                    {
                        continue;
                    }
                    count++;
                    if (firstEid == 0)
                    {
                        firstEid = e.id;
                        Vector3 dir = e.pos.normalized;
                        firstLat = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * 57.29578f;
                    }
                }

                if (count == 0)
                {
                    return false; // 本星球还没有遗迹，走正常注入
                }

                if (firstLat >= 80f)
                {
                    if (!RelicSaveFlags.Has(flagKey))
                    {
                        RelicSaveFlags.Set(flagKey, planet.id);
                        Plugin.Log.LogInfo(string.Format(
                            "[Relic] 星球 {0} 的 {1} 已在极点（lat={2:F1}°），补写标志位 {3}。",
                            planet.displayName, template.Label, firstLat, flagKey));
                    }
                    return true;
                }

                if (count > 1)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Relic] 星球 {0} 上有 {1} 座同 ID({2}) 建筑，无法安全判定哪座是遗迹，跳过北迁（请手动拆除后重载）。",
                        planet.displayName, count, template.ProtoId));
                    if (!RelicSaveFlags.Has(flagKey))
                    {
                        RelicSaveFlags.Set(flagKey, planet.id);
                    }
                    return true;
                }

                // 唯一一座且不在极点 → 视为旧档遗迹，删除后重建。
                bool wasFactoryLoaded = planet.factoryLoaded;
                try
                {
                    planet.factoryLoaded = false; // 与注入同口径：跳过显示端刷新，避免非活跃星球 NRE
                    try
                    {
                        factory.RemoveEntityWithComponents(firstEid, false);
                    }
                    finally
                    {
                        planet.factoryLoaded = wasFactoryLoaded;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Relic] 删除旧遗迹 entityId={0} 失败（保持原位，不再重复注入）：{1}", firstEid, ex.Message));
                    RelicSaveFlags.Set(flagKey, planet.id);
                    return true;
                }

                RelicSaveFlags.Remove(flagKey);
                Plugin.Log.LogInfo(string.Format(
                    "[Relic] 旧档遗迹北迁：已删除 {0} 于星球 {1} 的旧实体 entityId={2}（lat={3:F1}°，不返还物品），稍后在北极点重新注入。",
                    template.Label, planet.displayName, firstEid, firstLat));
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 遗迹北迁检查异常（按「不需迁移」处理）：" + ex.Message);
                return false;
            }
        }

        /// <summary>诊断用：本进程注入了几座遗迹。</summary>
        internal static int InjectedThisSession
        {
            get { return _injectedThisSession; }
        }
    }
}
