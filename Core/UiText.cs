namespace DSPMechDawn
{
    /// <summary>
    /// UI 文案的运行时中英选择助手（简单、零注册、零分配：只返回传入的字符串）。
    /// 判定口径与 <see cref="VanillaItemCompat"/> 一致：当前语言 LCID 为 zh-CN 时取中文，
    /// 其余语言取英文；语言表尚未加载或读取失败时回退中文。
    /// 仅用于窗口状态/提示这类运行时拼装的短文案；长文案与词条仍走 DSPCore 本地化表。
    /// </summary>
    internal static class UiText
    {
        /// <summary>当前语言是否为简体中文（失败回退 true）。</summary>
        internal static bool IsChinese()
        {
            try
            {
                int count = Localization.LanguageCount;
                if (count <= 0)
                {
                    return true;
                }
                int index = Localization.CurrentLanguageIndex;
                if (index < 0 || index >= count)
                {
                    return true;
                }
                Localization.Language lang = Localization.Languages[index];
                return lang == null || lang.lcId == Localization.LCID_ZHCN;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>按当前语言返回中文或英文文案。</summary>
        internal static string T(string cn, string en)
        {
            return IsChinese() ? cn : en;
        }
    }
}
