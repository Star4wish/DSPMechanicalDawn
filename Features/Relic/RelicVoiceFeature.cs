using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// 遗迹星球首次降落顾问语音引导（原版顾问男声克隆音色）。
    ///
    /// - 1901：首次降落 2713 元素熔炉遗迹星球（飓风石林 / 第 6 轨）
    /// - 1902：首次降落 6007 分子装配枢纽遗迹星球（极寒冻土 / 第 5 轨；仅在 HubAllowed 时触发）
    ///
    /// 音频来源：Resources/audio/relic_2713_zh.wav、relic_6007_zh.wav（单声道 16-bit PCM WAV）。
    /// 复用原版 LDB.advisorTips + UIAdvisorTip（语音 / 字幕 / 声波环 / 头像发光全同步）。
    /// 防重复：通过 RelicSaveFlags 持久化（voice_ruin_2713 / voice_ruin_6007）+ 原版 featureKey 2000000+ID。
    /// </summary>
    internal static class RelicVoiceFeature
    {
        private const string Tag = "[RelicVoice]";
        internal const int TipId2713 = 1901;
        internal const int TipId6007 = 1902;

        private const string Key2713 = "MechDawn_Advisor_Relic2713";
        private const string Key6007 = "MechDawn_Advisor_Relic6007";

        private const string Script2713Cn = "伊卡洛斯，地表扫描在这颗行星的岩石荒原中捕捉到了异常的高能热源信号。初步解析显示，那是一座前文明遗留的古代熔炼遗迹。建议前往定位并回收分析，它或许能彻底改写我们的基础冶炼体系。";
        private const string Script2713En = "Icarus, surface scans have detected an anomalous high-energy thermal signature across this rocky wasteland. Preliminary analysis indicates an ancient precursor smelting relic. Locate and analyze it—it may fundamentally reshape our baseline metallurgy.";

        private const string Script6007Cn = "伊卡洛斯，轨道探测器在这片极寒冻土下锁定了一处完整的前文明高精度工业遗迹。其多槽位分子重构架构远超现有制造工艺。请尽快抵达遗迹坐标并带回解析，它将为星际工业化带来质的飞跃。";
        private const string Script6007En = "Icarus, orbital probes have locked onto an intact precursor precision-manufacturing relic beneath this frozen tundra. Its multi-slot molecular assembly architecture far surpasses our current fabrication tech. Reach the coordinates and analyze it to achieve a leap in interstellar industry.";

        private const int LandingDelayTicks = 90; // ~1.5s @ 60 UPS
        private const int PollIntervalTicks = 30; // ~0.5s

        internal static bool Enabled = true;
        private static bool _protosRegistered;
        private static int _pendingTipId;
        private static int _pendingPlanetId;
        private static string _pendingFlagKey;
        private static long _pendingAtTick;
        private static long _lastPollTick = -1;

        [ThreadStatic]
        private static bool _savedShowTips;
        [ThreadStatic]
        private static bool _didOverrideShowTips;

        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            try
            {
                Enabled = Plugin.Instance.Config.Bind("Features", "EnableRelicVoice", true,
                    "首次降落每种遗迹星球时播放原版顾问男声风格的遗迹引导语音与字幕。").Value;

                if (Plugin.Mod != null)
                {
                    Plugin.Mod.Localization.SetText(Key2713, "zh-CN", Script2713Cn);
                    Plugin.Mod.Localization.SetText(Key2713, "en-US", Script2713En);
                    Plugin.Mod.Localization.SetText(Key6007, "zh-CN", Script6007Cn);
                    Plugin.Mod.Localization.SetText(Key6007, "en-US", Script6007En);
                }

                if (!Enabled)
                {
                    Plugin.Log.LogInfo(Tag + " 已禁用（EnableRelicVoice=false）。");
                    return;
                }

                // 允许自定义遗迹语音 ID (1901/1902) 在玩家关闭原版新手提示时仍可播报。
                MethodInfo runTip = AccessTools.Method(typeof(UIAdvisorTip), "RunAdvisorTip", new[] { typeof(int) });
                if (runTip != null)
                {
                    harmony.Patch(runTip,
                        prefix: new HarmonyMethod(typeof(RelicVoiceFeature).GetMethod(nameof(AllowCustomTipPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                        finalizer: new HarmonyMethod(typeof(RelicVoiceFeature).GetMethod(nameof(AllowCustomTipFinalizer), BindingFlags.Static | BindingFlags.NonPublic)));
                }
                MethodInfo playTip = AccessTools.Method(typeof(UIAdvisorTip), "PlayAdvisorTip", new Type[0]);
                if (playTip != null)
                {
                    harmony.Patch(playTip,
                        prefix: new HarmonyMethod(typeof(RelicVoiceFeature).GetMethod(nameof(AllowCustomPlayPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                        finalizer: new HarmonyMethod(typeof(RelicVoiceFeature).GetMethod(nameof(AllowCustomTipFinalizer), BindingFlags.Static | BindingFlags.NonPublic)));
                }

                // 逻辑帧低频轮询检测首次降落
                MethodInfo logicFrame = AccessTools.Method(typeof(GameLogic), "LogicFrame", new Type[0]);
                if (logicFrame != null)
                {
                    harmony.Patch(logicFrame,
                        postfix: new HarmonyMethod(typeof(RelicVoiceFeature).GetMethod(nameof(LogicFramePostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                }

                // 切档/新档/返回主菜单复位挂起状态
                MethodInfo resetPostfix = typeof(RelicVoiceFeature).GetMethod(nameof(ResetPendingPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo setNew = AccessTools.Method(typeof(GameData), "SetForNewGame", new Type[0]);
                if (setNew != null)
                {
                    harmony.Patch(setNew, postfix: new HarmonyMethod(resetPostfix));
                }
                MethodInfo importMethod = AccessTools.Method(typeof(GameData), "Import", new[] { typeof(BinaryReader) });
                if (importMethod != null)
                {
                    harmony.Patch(importMethod, postfix: new HarmonyMethod(resetPostfix));
                }
                MethodInfo destroyMethod = AccessTools.Method(typeof(GameData), "Destroy", new Type[0]);
                if (destroyMethod != null)
                {
                    harmony.Patch(destroyMethod, postfix: new HarmonyMethod(resetPostfix));
                }

                Plugin.Log.LogInfo(Tag + " 补丁已装：UIAdvisorTip 放行 1901/1902 + 首次降落遗迹星球轮询。");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " Install 失败（已隔离）：" + ex);
            }
        }

        internal static void OnLoadingFinished()
        {
            if (!Enabled || _protosRegistered)
            {
                return;
            }
            try
            {
                if (LDB.advisorTips == null || LDB.advisorTips.dataArray == null)
                {
                    Plugin.Log.LogWarning(Tag + " LDB.advisorTips 尚未就绪，跳过注册。");
                    return;
                }
                string audioDir = Path.Combine(Plugin.ResourcesRoot, "Resources", "audio");
                AdvisorTipProto tip2713 = CreateTip(TipId2713, "MechDawnRelic2713", Key2713, Script2713Cn, Script2713En,
                    Path.Combine(audioDir, "relic_2713_zh.wav"), 12f, 22f);
                AdvisorTipProto tip6007 = CreateTip(TipId6007, "MechDawnRelic6007", Key6007, Script6007Cn, Script6007En,
                    Path.Combine(audioDir, "relic_6007_zh.wav"), 12f, 22f);

                RegisterAdvisorTips(tip2713, tip6007);
                _protosRegistered = true;

                Plugin.Log.LogInfo(string.Format(
                    "{0} 已注册顾问语音：1901(clip={1}, len={2:0.00}s, samples={3}) / 1902(clip={4}, len={5:0.00}s, samples={6})",
                    Tag,
                    tip2713.auclip != null, tip2713.auclip != null ? tip2713.auclip.length : 0f, tip2713.samples != null ? tip2713.samples.Length : 0,
                    tip6007.auclip != null, tip6007.auclip != null ? tip6007.auclip.length : 0f, tip6007.samples != null ? tip6007.samples.Length : 0));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(Tag + " OnLoadingFinished 注册顾问语音失败（已隔离）：" + ex);
            }
        }

        private static AdvisorTipProto CreateTip(int id, string name, string scriptKey, string cnFallback, string enFallback,
            string wavPath, float defaultMin, float defaultMax)
        {
            AdvisorTipProto tip = new AdvisorTipProto
            {
                ID = id,
                Name = name,
                SID = "",
                Priority = 10,
                Script = scriptKey,
                Voice = "",
                MinLength = defaultMin,
                MaxLength = defaultMax,
                DeterminatorName = "",
                DeterminatorParams = new long[0],
            };

            string resolvedScript = scriptKey.Translate();
            if (string.IsNullOrEmpty(resolvedScript) || resolvedScript == scriptKey)
            {
                resolvedScript = UiText.T(cnFallback, enFallback);
            }
            SetPrivateAutoProperty(tip, "script", resolvedScript);

            AudioClip clip = null;
            float[] samples = new float[0];
            if (File.Exists(wavPath))
            {
                if (TryLoadWav(wavPath, name, out clip, out samples))
                {
                    float len = clip.length;
                    tip.MinLength = Mathf.Max(2f, len + 0.5f);
                    tip.MaxLength = Mathf.Max(tip.MinLength + 2f, len + 3.5f);
                }
            }
            else
            {
                Plugin.Log.LogWarning(Tag + " 未找到语音文件：" + wavPath + "（仅显示字幕）");
            }
            SetPrivateAutoProperty(tip, "auclip", clip);
            SetPrivateAutoProperty(tip, "samples", samples);
            return tip;
        }

        private static void RegisterAdvisorTips(AdvisorTipProto t1, AdvisorTipProto t2)
        {
            AdvisorTipProto[] oldArr = LDB.advisorTips.dataArray;
            int kept = 0;
            for (int i = 0; i < oldArr.Length; i++)
            {
                if (oldArr[i] != null && oldArr[i].ID != TipId2713 && oldArr[i].ID != TipId6007)
                {
                    kept++;
                }
            }
            AdvisorTipProto[] newArr = new AdvisorTipProto[kept + 2];
            int idx = 0;
            for (int i = 0; i < oldArr.Length; i++)
            {
                if (oldArr[i] != null && oldArr[i].ID != TipId2713 && oldArr[i].ID != TipId6007)
                {
                    newArr[idx++] = oldArr[i];
                }
            }
            newArr[idx++] = t1;
            newArr[idx++] = t2;
            LDB.advisorTips.dataArray = newArr;
            LDB.advisorTips.OnAfterDeserialize();
        }

        private static void SetPrivateAutoProperty<T>(object target, string propName, T value)
        {
            if (target == null) return;
            FieldInfo f = target.GetType().GetField("<" + propName + ">k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (f != null)
            {
                f.SetValue(target, value);
            }
        }

        private static bool IsCustomTip(int id)
        {
            return id == TipId2713 || id == TipId6007;
        }

        private static void AllowCustomTipPrefix(int id)
        {
            _didOverrideShowTips = false;
            if (IsCustomTip(id) && !UIAdvisorTip.showAdvisorTips)
            {
                _savedShowTips = UIAdvisorTip.showAdvisorTips;
                UIAdvisorTip.showAdvisorTips = true;
                _didOverrideShowTips = true;
            }
        }

        private static void AllowCustomPlayPrefix(UIAdvisorTip __instance)
        {
            _didOverrideShowTips = false;
            if (__instance != null && __instance.playingTip != null
                && IsCustomTip(__instance.playingTip.ID) && !UIAdvisorTip.showAdvisorTips)
            {
                _savedShowTips = UIAdvisorTip.showAdvisorTips;
                UIAdvisorTip.showAdvisorTips = true;
                _didOverrideShowTips = true;
            }
        }

        private static Exception AllowCustomTipFinalizer(Exception __exception)
        {
            if (_didOverrideShowTips)
            {
                UIAdvisorTip.showAdvisorTips = _savedShowTips;
                _didOverrideShowTips = false;
            }
            return __exception;
        }

        private static void ResetPendingPostfix()
        {
            _pendingTipId = 0;
            _pendingPlanetId = 0;
            _pendingFlagKey = null;
            _pendingAtTick = 0;
            _lastPollTick = -1;
        }

        private static void LogicFramePostfix()
        {
            if (!Enabled || !_protosRegistered || DSPGame.IsMenuDemo)
            {
                return;
            }
            try
            {
                long tick = GameMain.gameTick;
                if (_lastPollTick >= 0 && tick >= _lastPollTick && tick - _lastPollTick < PollIntervalTicks)
                {
                    return;
                }
                _lastPollTick = tick;

                if (GameMain.isPaused || GameMain.data == null || GameMain.localPlanet == null || GameMain.mainPlayer == null)
                {
                    return;
                }
                Player player = GameMain.mainPlayer;
                PlanetData planet = GameMain.localPlanet;
                if (player.sailing || player.movementState == EMovementState.Sail)
                {
                    return;
                }
                if (UIRoot.instance == null || UIRoot.instance.uiGame == null || UIRoot.instance.uiGame.advisorTip == null)
                {
                    return;
                }

                // 执行已排队的延迟播报
                if (_pendingTipId > 0)
                {
                    if (_pendingPlanetId != planet.id)
                    {
                        _pendingTipId = 0;
                        _pendingPlanetId = 0;
                        _pendingFlagKey = null;
                        return;
                    }
                    if (tick >= _pendingAtTick)
                    {
                        int tipId = _pendingTipId;
                        string voiceKey = _pendingFlagKey;
                        int pid = _pendingPlanetId;
                        _pendingTipId = 0;
                        _pendingPlanetId = 0;
                        _pendingFlagKey = null;

                        PlayNow(tipId, voiceKey, pid);
                    }
                    return;
                }

                // 检查当前降落星球是否匹配未播报的遗迹模板
                int birthStarId = GameMain.data.galaxy != null ? GameMain.data.galaxy.birthStarId : -1;
                for (int i = 0; i < RuinRegistry.All.Count; i++)
                {
                    RuinTemplate tpl = RuinRegistry.All[i];
                    if (tpl == null) continue;
                    if (tpl.ProtoId != RuinRegistry.ItemElementFurnace && tpl.ProtoId != RuinRegistry.ItemMolecularHub)
                    {
                        continue;
                    }
                    if (tpl.RequiresMolecularHub && !RelicFeature.HubAllowed)
                    {
                        continue;
                    }
                    if (tpl.BirthGalaxyOnly && RelicFeature.BirthGalaxyOnly && planet.star != null && planet.star.id != birthStarId)
                    {
                        continue;
                    }
                    if (!RuinRegistry.MatchesTheme(planet, tpl))
                    {
                        continue;
                    }
                    int tipId = tpl.ProtoId == RuinRegistry.ItemElementFurnace ? TipId2713 : TipId6007;
                    string voiceFlag = "voice_" + tpl.GetFlagKey();
                    if (RelicSaveFlags.Has(voiceFlag))
                    {
                        continue;
                    }
                    if (GameMain.history != null && GameMain.history.HasFeatureKey(2000000 + tipId))
                    {
                        continue;
                    }
                    // 确认该遗迹确实已在该星球注入或存在实体，避免误报
                    bool relicExists = RelicSaveFlags.GetPlanetId(tpl.GetFlagKey()) == planet.id
                        || HasEntityOnPlanet(planet.factory, tpl.ProtoId);
                    if (!relicExists)
                    {
                        continue;
                    }

                    _pendingTipId = tipId;
                    _pendingPlanetId = planet.id;
                    _pendingFlagKey = voiceFlag;
                    _pendingAtTick = tick + LandingDelayTicks;
                    Plugin.Log.LogInfo(string.Format("{0} 检测到首次降落遗迹星球 {1}(id={2})，将于 ~{3:0.0}s 后播报顾问语音 {4}。",
                        Tag, planet.displayName, planet.id, LandingDelayTicks / 60.0, tipId));
                    break;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " LogicFrame 检测异常（已隔离）：" + ex.Message);
            }
        }

        private static bool HasEntityOnPlanet(PlanetFactory factory, int protoId)
        {
            if (factory == null || factory.entityPool == null) return false;
            int cursor = Mathf.Min(factory.entityCursor, factory.entityPool.Length);
            for (int i = 1; i < cursor; i++)
            {
                if (factory.entityPool[i].id == i && factory.entityPool[i].protoId == (short)protoId)
                {
                    return true;
                }
            }
            return false;
        }

        private static void PlayNow(int tipId, string voiceFlag, int planetId)
        {
            try
            {
                // 确保字幕跟随当前语言
                AdvisorTipProto tip = LDB.advisorTips != null ? LDB.advisorTips.Select(tipId) : null;
                if (tip != null)
                {
                    string scriptText = tipId == TipId2713
                        ? UiText.T(Script2713Cn, Script2713En)
                        : UiText.T(Script6007Cn, Script6007En);
                    SetPrivateAutoProperty(tip, "script", scriptText);
                }

                UIRoot.instance.uiGame.advisorTip.RunAdvisorTip(tipId);
                if (!string.IsNullOrEmpty(voiceFlag))
                {
                    RelicSaveFlags.Set(voiceFlag, planetId);
                }
                if (GameMain.history != null)
                {
                    GameMain.history.RegFeatureKey(2000000 + tipId);
                }
                Plugin.Log.LogInfo(string.Format("{0} 已触发顾问语音 {1}（planet={2}, flag={3}）。", Tag, tipId, planetId, voiceFlag));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 播放顾问语音失败（已隔离）：" + ex.Message);
            }
        }

        /// <summary>供实机调试验证调用：直接播放指定遗迹提示语音（1901 或 1902）。</summary>
        internal static bool ForcePlay(int tipId)
        {
            if (!_protosRegistered || !IsCustomTip(tipId)) return false;
            if (UIRoot.instance == null || UIRoot.instance.uiGame == null || UIRoot.instance.uiGame.advisorTip == null)
            {
                return false;
            }
            AdvisorTipProto tip = LDB.advisorTips != null ? LDB.advisorTips.Select(tipId) : null;
            if (tip != null)
            {
                string scriptText = tipId == TipId2713
                    ? UiText.T(Script2713Cn, Script2713En)
                    : UiText.T(Script6007Cn, Script6007En);
                SetPrivateAutoProperty(tip, "script", scriptText);
            }
            UIRoot.instance.uiGame.advisorTip.RunAdvisorTip(tipId);
            Plugin.Log.LogInfo(Tag + " ForcePlay 已触发顾问语音 " + tipId);
            return true;
        }

        /// <summary>零依赖 RIFF PCM 16-bit WAV 解析器（兼容含 LIST/INFO/fact 附加块的 ffmpeg 输出）。</summary>
        internal static bool TryLoadWav(string path, string clipName, out AudioClip clip, out float[] samples)
        {
            clip = null;
            samples = new float[0];
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length < 44) return false;
                if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F') return false;
                if (bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E') return false;

                int channels = 0;
                int sampleRate = 0;
                int bitsPerSample = 0;
                int audioFormat = 0;
                int dataOffset = -1;
                int dataSize = 0;

                int pos = 12;
                while (pos + 8 <= bytes.Length)
                {
                    string chunkId = System.Text.Encoding.ASCII.GetString(bytes, pos, 4);
                    int chunkSize = BitConverter.ToInt32(bytes, pos + 4);
                    int chunkData = pos + 8;
                    if (chunkSize < 0 || chunkData + chunkSize > bytes.Length) break;

                    if (chunkId == "fmt " && chunkSize >= 16)
                    {
                        audioFormat = BitConverter.ToUInt16(bytes, chunkData);
                        channels = BitConverter.ToUInt16(bytes, chunkData + 2);
                        sampleRate = BitConverter.ToInt32(bytes, chunkData + 4);
                        bitsPerSample = BitConverter.ToUInt16(bytes, chunkData + 14);
                    }
                    else if (chunkId == "data")
                    {
                        dataOffset = chunkData;
                        dataSize = chunkSize;
                        break;
                    }
                    pos = chunkData + chunkSize + (chunkSize & 1);
                }

                if (audioFormat != 1 || bitsPerSample != 16 || channels <= 0 || sampleRate <= 0 || dataOffset < 0 || dataSize <= 0)
                {
                    Plugin.Log.LogWarning(string.Format("{0} 不支持的 WAV 格式：{1} (fmt={2}, bits={3}, ch={4}, sr={5})",
                        Tag, path, audioFormat, bitsPerSample, channels, sampleRate));
                    return false;
                }

                int totalSamples = dataSize / 2;
                int frameCount = totalSamples / channels;
                samples = new float[frameCount * channels];
                const float inv = 1f / 32768f;
                for (int i = 0; i < samples.Length; i++)
                {
                    short s = BitConverter.ToInt16(bytes, dataOffset + i * 2);
                    samples[i] = s * inv;
                }

                clip = AudioClip.Create(clipName, frameCount, channels, sampleRate, false);
                clip.SetData(samples, 0);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(Tag + " 加载 WAV 失败：" + path + " -> " + ex.Message);
                clip = null;
                samples = new float[0];
                return false;
            }
        }
    }
}
