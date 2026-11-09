using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>前置 MOD 探测结果（§22.1 / §22.7 降级矩阵的输入）。</summary>
    internal sealed class PrereqState
    {
        internal bool MolecularHub;
        internal string MolecularHubVersion = "";

        internal bool QualitySystem;
        internal string QualitySystemVersion = "";

        internal bool StockExchange;
        internal string StockExchangeVersion = "";

        internal bool Nebula;

        /// <summary>运行时 LDB 复核结果：6007 物品 / 1993 科技是否真的存在（晚于 Register 阶段才可信）。</summary>
        internal bool LdbItem6007;
        internal bool LdbTech1993;

        internal readonly List<string> Missing = new List<string>();

        /// <summary>遗迹 + 1993 改造是否允许生效：以「插件探测」或「LDB 实测」任一为准。</summary>
        internal bool HubUsable
        {
            get { return MolecularHub || (LdbItem6007 && LdbTech1993); }
        }

        internal string Describe()
        {
            return string.Format(
                "MolecularHub={0}{1} QualitySystem={2}{3} StockExchange={4}{5} Nebula={6} | LDB:6007={7} 1993={8}",
                MolecularHub ? "有" : "无",
                string.IsNullOrEmpty(MolecularHubVersion) ? "" : "(" + MolecularHubVersion + ")",
                QualitySystem ? "有" : "无",
                string.IsNullOrEmpty(QualitySystemVersion) ? "" : "(" + QualitySystemVersion + ")",
                StockExchange ? "有" : "无",
                string.IsNullOrEmpty(StockExchangeVersion) ? "" : "(" + StockExchangeVersion + ")",
                Nebula ? "有" : "无",
                LdbItem6007 ? "有" : "无",
                LdbTech1993 ? "有" : "无");
        }
    }

    /// <summary>
    /// 前置 MOD 探测（§22.7）。
    /// 已装的三件前置里，MolecularHub / QualitySystem / StockExchange 的插件目录**只有 dll 没有 manifest.json**，
    /// 所以不能靠 manifest 判断；这里读 BepInEx 的 Chainloader.PluginInfos（GUID + 名称 + 版本），
    /// 并在 OnLoadingFinished 用 LDB 实测（6007 物品、1993 科技）做二次确认。
    /// 探测失败一律「当作缺失」→ 只降级对应子功能，绝不阻断加载。
    /// </summary>
    internal static class RelicPrereq
    {
        internal static PrereqState Detect()
        {
            PrereqState state = new PrereqState();
            try
            {
                var infos = Chainloader.PluginInfos;
                if (infos == null)
                {
                    Plugin.Log.LogWarning("[MolecularHub] 读不到 BepInEx 插件表（PluginInfos 为 null），本次按「未探测」处理。");
                    return state;
                }

                // 必须写全 BepInEx.PluginInfo：本项目根命名空间 DSPMechDawn 下也有一个 PluginInfo 类型，
                // 用短名会解析成 DSPMechDawn.PluginInfo，导致 KeyValuePair 类型不匹配（CS0030/CS0718/CS0723）。
                foreach (KeyValuePair<string, BepInEx.PluginInfo> kv in infos)
                {
                    BepInEx.PluginInfo info = kv.Value;
                    if (info == null || info.Metadata == null)
                    {
                        continue;
                    }

                    string guid = info.Metadata.GUID ?? "";
                    string name = info.Metadata.Name ?? "";
                    string version = info.Metadata.Version == null ? "" : info.Metadata.Version.ToString();
                    string hay = (guid + " " + name).ToLowerInvariant();

                    if (!state.MolecularHub && hay.Contains("molecularhub"))
                    {
                        state.MolecularHub = true;
                        state.MolecularHubVersion = version;
                    }
                    else if (!state.QualitySystem && hay.Contains("qualitysystem"))
                    {
                        state.QualitySystem = true;
                        state.QualitySystemVersion = version;
                    }
                    else if (!state.StockExchange && (hay.Contains("stockexchange") || hay.Contains("photon") || hay.Contains("exchange")))
                    {
                        state.StockExchange = true;
                        state.StockExchangeVersion = version;
                    }
                    else if (!state.Nebula && hay.Contains("nebula"))
                    {
                        state.Nebula = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MolecularHub] 前置探测失败（已隔离，按未探测处理）：" + ex.Message);
            }

            return state;
        }

        /// <summary>OnLoadingFinished 时用 LDB 复核（此时所有 MOD 的 proto 都已注册完）。</summary>
        internal static void ConfirmWithLdb(PrereqState state)
        {
            if (state == null)
            {
                return;
            }

            try
            {
                state.LdbItem6007 = LDB.items != null && LDB.items.Select(RuinRegistry.ItemMolecularHub) != null;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MolecularHub] 复核物品 6007 失败：" + ex.Message);
            }

            try
            {
                state.LdbTech1993 = LDB.techs != null && LDB.techs.Select(RelicTech1993.TechId) != null;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MolecularHub] 复核科技 1993 失败：" + ex.Message);
            }
        }

        /// <summary>拼一份给人看的缺失清单（§22.7「缺任一前置 → 打印缺失清单」）。</summary>
        internal static void FillMissing(PrereqState state)
        {
            if (state == null)
            {
                return;
            }

            state.Missing.Clear();
            if (!state.MolecularHub)
            {
                state.Missing.Add("DSP-MolecularHub 0.2.0（物品 6007 / 科技 1993）—— 将关闭「1993 消耗式解锁」与「6007 极寒冻土遗迹」");
            }
            if (!state.QualitySystem)
            {
                state.Missing.Add("DSPQualitySystem 0.19.2 —— 仅兼容项缺失，仅警告不阻断");
            }
            if (!state.StockExchange)
            {
                state.Missing.Add("PhotonStockExchange 0.1.1 —— 仅兼容项缺失，仅警告不阻断");
            }
        }
    }
}
