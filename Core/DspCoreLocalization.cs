using System.Collections.Generic;

namespace DSPMechDawn
{
    /// <summary>把原 CommonAPI LocalizationModule 的调用统一转到 DSPCore 0.3.0 的 ModLocalization。</summary>
    internal static class DspCoreLocalization
    {
        internal static void Register(string key, string en, string cn)
        {
            if (Plugin.Mod == null || string.IsNullOrEmpty(key))
            {
                return;
            }
            if (!string.IsNullOrEmpty(en))
            {
                Plugin.Mod.Localization.SetText(key, "en-US", en);
            }
            if (!string.IsNullOrEmpty(cn))
            {
                Plugin.Mod.Localization.SetText(key, "zh-CN", cn);
            }
        }

        internal static void Register(string key, Dictionary<string, string> translations)
        {
            if (Plugin.Mod == null || string.IsNullOrEmpty(key) || translations == null)
            {
                return;
            }
            foreach (KeyValuePair<string, string> kv in translations)
            {
                if (!string.IsNullOrEmpty(kv.Value))
                {
                    Plugin.Mod.Localization.SetText(key, kv.Key, kv.Value);
                }
            }
        }
    }
}
