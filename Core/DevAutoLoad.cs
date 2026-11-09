using BepInEx.Configuration;
using UnityEngine;

namespace DSPMechDawn
{
    /// <summary>
    /// 开发期自动化：主菜单就绪后自动载入指定存档，避免必须人工点鼠标。
    /// 由 BepInEx 配置项 [Dev] AutoLoadSave 控制，默认留空 = 关闭（发布态不会触发）。
    /// </summary>
    internal static class DevAutoLoad
    {
        private static ConfigEntry<string> saveName;
        private static bool armed;
        private static float timer;
        private static bool fired;
        private static bool failed;

        internal static void Init(ConfigFile config)
        {
            saveName = config.Bind(
                "Dev", "AutoLoadSave", string.Empty,
                "启动后自动载入的存档名（不含 .dsv）。留空 = 不自动载入。仅用于开发自测。");
        }

        /// <summary>LDB 注入完成后调用：进入主菜单后开始计时。</summary>
        internal static void Arm()
        {
            armed = !string.IsNullOrEmpty(saveName.Value);
            timer = 0f;
            if (armed)
            {
                Plugin.Log.LogWarning("[Dev] 已启用自动载入，目标存档：" + saveName.Value);
            }
        }

        internal static void Tick()
        {
            if (!armed || fired || failed)
            {
                return;
            }
            timer += Time.unscaledDeltaTime;
            if (timer < 8f)
            {
                return;
            }
            fired = true;
            string name = saveName.Value.Trim();
            try
            {
                GameDesc desc = GameSave.LoadGameDesc(name);
                if (desc == null)
                {
                    failed = true;
                    Plugin.Log.LogError("[Dev] 自动载入失败：找不到存档 " + name);
                    return;
                }
                DSPGame.WillEnableSandboxTools = desc.isSandboxMode;
                DSPGame.LoadWithGoalLevel = desc.goalLevel;
                Plugin.Log.LogWarning("[Dev] 自动载入存档：" + name);
                DSPGame.StartGame(name);
            }
            catch (System.Exception ex)
            {
                failed = true;
                Plugin.Log.LogError("[Dev] 自动载入异常：" + ex);
            }
        }
    }
}
