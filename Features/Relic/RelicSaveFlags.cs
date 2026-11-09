using System;
using System.Collections.Generic;
using System.IO;

namespace DSPMechDawn.Features.Relic
{
    /// <summary>
    /// 本 MOD 的「遗迹已注入」标志位，写进原版存档尾部的追加段（设计文档 §19.4.3 方案 A）。
    ///
    /// 机制事实（GameFull.cs 行号见 NOTES.md）：
    ///   · GameSave.Save 先 data.Export(w)，**之后**才回填 header.fileSize → 追加字节自动计入，不必改 header；
    ///   · GameSave.LoadGame 在 GameMain.data.Import(r) 之后不再读流 → 追加段不会被原版误读；
    ///   · 旧存档没有这一段 → 末尾剩余字节为 0 → 跳过，天然兼容。
    ///
    /// 段格式（小端）：
    ///   int32  Magic = 0x524C444D ("MDLR")
    ///   int32  Version = 1
    ///   int32  Count
    ///   Count × { string FlagKey, int32 PlanetId }
    ///   int32  Magic（尾部哨兵，用来识别「段被截断/被别的 MOD 段顶掉」）
    ///
    /// 与其它同样往存档尾部追加数据的 MOD（例如 DSPQualitySystem 的「.dsv 尾部品质段」）存在顺序耦合：
    /// 两个 MOD 都靠 Postfix，Export/Import 的 Postfix 顺序一致才能配对成功。
    /// 因此读取侧全程防御：Magic 不匹配就回退读指针、只警告不崩、下次存档重写本段。
    /// </summary>
    internal static class RelicSaveFlags
    {
        internal const int Magic = 0x524C444D; // 'M''D''L''R'
        internal const int Version = 1;

        private const int MaxEntries = 512;
        private const int MinSectionBytes = 12; // Magic + Version + Count（+ 尾部 Magic，实际至少 16）

        private static readonly Dictionary<string, int> Flags = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>本进程是否已从存档读到过本 MOD 的段（日志/诊断用）。</summary>
        internal static bool LoadedFromSave;

        internal static int Count
        {
            get { return Flags.Count; }
        }

        internal static bool Has(string key)
        {
            return !string.IsNullOrEmpty(key) && Flags.ContainsKey(key);
        }

        internal static int GetPlanetId(string key)
        {
            int id;
            return !string.IsNullOrEmpty(key) && Flags.TryGetValue(key, out id) ? id : -1;
        }

        internal static void Set(string key, int planetId)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }
            Flags[key] = planetId;
        }

        internal static void Clear()
        {
            Flags.Clear();
            LoadedFromSave = false;
        }

        /// <summary>把全部标志位追加到存档流末尾（GameData.Export Postfix 调用）。</summary>
        internal static void Write(BinaryWriter w)
        {
            if (w == null)
            {
                return;
            }

            w.Write(Magic);
            w.Write(Version);
            w.Write(Flags.Count);
            foreach (KeyValuePair<string, int> kv in Flags)
            {
                w.Write(kv.Key);
                w.Write(kv.Value);
            }
            w.Write(Magic);
        }

        /// <summary>
        /// 尝试从存档流当前位置读追加段（GameData.Import Postfix 调用）。
        /// 返回 false 时表示「本存档没有本 MOD 的段」，读指针会尽量回退，不影响后续。
        /// </summary>
        internal static bool TryRead(BinaryReader r)
        {
            if (r == null || r.BaseStream == null)
            {
                return false;
            }

            long start = -1L;
            try
            {
                start = r.BaseStream.Position;
                long remain = -1L;
                try
                {
                    remain = r.BaseStream.Length - start;
                }
                catch
                {
                    // 流不支持 Length（极少见）：保守起见不读。
                    return false;
                }

                if (remain < MinSectionBytes)
                {
                    return false;
                }

                int magic = r.ReadInt32();
                if (magic != Magic)
                {
                    // 不是本 MOD 的段（旧档 / 别的 MOD 的段）。回退指针后静默跳过。
                    TrySeek(r, start);
                    Plugin.Log.LogInfo("[Relic] 存档尾段没有本 MOD 标志位（旧档或其它 MOD 段），本次按「未注入」处理。");
                    return false;
                }

                int version = r.ReadInt32();
                if (version != Version)
                {
                    TrySeek(r, start);
                    Plugin.Log.LogWarning(string.Format(
                        "[Relic] 存档标志位版本 {0} 与本 MOD 支持的 {1} 不一致，本次跳过（不删档、不影响加载）。",
                        version, Version));
                    return false;
                }

                int count = r.ReadInt32();
                if (count < 0 || count > MaxEntries)
                {
                    TrySeek(r, start);
                    Plugin.Log.LogWarning("[Relic] 存档标志位条目数异常（" + count + "），本次跳过。");
                    return false;
                }

                Dictionary<string, int> loaded = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    string key = r.ReadString();
                    int planetId = r.ReadInt32();
                    if (!string.IsNullOrEmpty(key))
                    {
                        loaded[key] = planetId;
                    }
                }

                int tailMagic = r.ReadInt32();
                if (tailMagic != Magic)
                {
                    TrySeek(r, start);
                    Plugin.Log.LogWarning("[Relic] 存档标志位尾部哨兵不匹配（疑似被其它 MOD 的存档段顶掉/截断），本次跳过。");
                    return false;
                }

                Flags.Clear();
                foreach (KeyValuePair<string, int> kv in loaded)
                {
                    Flags[kv.Key] = kv.Value;
                }
                LoadedFromSave = true;
                Plugin.Log.LogInfo(string.Format("[Relic] 已从存档读取遗迹标志位 {0} 条：{1}", Flags.Count, Describe()));
                return true;
            }
            catch (Exception ex)
            {
                if (start >= 0L)
                {
                    TrySeek(r, start);
                }
                Plugin.Log.LogWarning("[Relic] 读取存档标志位失败（已隔离，按未注入处理）：" + ex.Message);
                return false;
            }
        }

        internal static string Describe()
        {
            if (Flags.Count == 0)
            {
                return "(空)";
            }
            List<string> parts = new List<string>();
            foreach (KeyValuePair<string, int> kv in Flags)
            {
                parts.Add(kv.Key + "@planet" + kv.Value);
            }
            return string.Join(", ", parts.ToArray());
        }

        private static void TrySeek(BinaryReader r, long position)
        {
            try
            {
                r.BaseStream.Position = position;
            }
            catch
            {
                // 回退失败不影响游戏：Import 之后原版不再读流。
            }
        }
    }
}
