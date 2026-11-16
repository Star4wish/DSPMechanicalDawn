using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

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

        /// <summary>删除单个标志位（旧档遗迹北迁时清位，让新逻辑重新注入）。</summary>
        internal static bool Remove(string key)
        {
            return !string.IsNullOrEmpty(key) && Flags.Remove(key);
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
        /// 从存档流里读本 MOD 的标志位段（GameData.Import Postfix 调用）。
        ///
        /// v0.3.4 起改为**尾窗扫描**：存档尾部可能同时有多个 MOD 的追加段
        /// （实测顺序例如 DSPQSQ1/品质系统 → MDWG/世界生成 → MDLR/本 MOD），
        /// 而各 MOD 的 Import Postfix 执行顺序与 Export 顺序不保证一致，
        /// 按「流当前位置」读 magic 会撞到别的 MOD 段头（实测日志：读不到标志位，但写成功能正常）。
        /// 因此在文件末尾 64KB 内倒扫 MDLR magic，找到后校验 version/count/尾部哨兵，
        /// 任何一个候选不合法就继续往前找。读完后把流位置还原，尽量不影响其它 MOD 的后置。
        /// </summary>
        internal static bool TryRead(BinaryReader r)
        {
            if (r == null || r.BaseStream == null)
            {
                return false;
            }

            long originalPosition = -1L;
            try
            {
                originalPosition = r.BaseStream.Position;
                long length = r.BaseStream.Length;
                if (length < MinSectionBytes)
                {
                    return false;
                }

                int tailLength = (int)Math.Min(length, 65536L);
                byte[] tail = new byte[tailLength];
                r.BaseStream.Position = length - tailLength;
                int read = 0;
                while (read < tailLength)
                {
                    int n = r.BaseStream.Read(tail, read, tailLength - read);
                    if (n <= 0)
                    {
                        break;
                    }
                    read += n;
                }
                if (read < MinSectionBytes)
                {
                    return false;
                }

                byte[] magicBytes = BitConverter.GetBytes(Magic);
                for (int i = read - 4; i >= 0; i--)
                {
                    if (tail[i] != magicBytes[0] || tail[i + 1] != magicBytes[1]
                        || tail[i + 2] != magicBytes[2] || tail[i + 3] != magicBytes[3])
                    {
                        continue;
                    }
                    Dictionary<string, int> loaded;
                    if (!TryParseSection(tail, i, read, out loaded))
                    {
                        continue;
                    }
                    Flags.Clear();
                    foreach (KeyValuePair<string, int> kv in loaded)
                    {
                        Flags[kv.Key] = kv.Value;
                    }
                    LoadedFromSave = true;
                    Plugin.Log.LogInfo(string.Format(
                        "[Relic] 已从存档读取遗迹标志位 {0} 条（尾窗扫描 offset={1}）：{2}",
                        Flags.Count, length - tailLength + i, Describe()));
                    return true;
                }

                Plugin.Log.LogInfo("[Relic] 存档尾段没有本 MOD 标志位（旧档或其它 MOD 段），本次按「未注入」处理。");
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Relic] 读取存档标志位失败（已隔离，按未注入处理）：" + ex.Message);
                return false;
            }
            finally
            {
                if (originalPosition >= 0L)
                {
                    TrySeek(r, originalPosition);
                }
            }
        }

        /// <summary>在字节缓冲的指定偏移处尝试解析一个完整 MDLR 段（失败返回 false）。</summary>
        private static bool TryParseSection(byte[] buffer, int offset, int length, out Dictionary<string, int> loaded)
        {
            loaded = null;
            try
            {
                using (MemoryStream ms = new MemoryStream(buffer, offset, length - offset, false))
                using (BinaryReader br = new BinaryReader(ms, Encoding.UTF8))
                {
                    if (br.ReadInt32() != Magic)
                    {
                        return false;
                    }
                    int version = br.ReadInt32();
                    if (version != Version)
                    {
                        return false;
                    }
                    int count = br.ReadInt32();
                    if (count < 0 || count > MaxEntries)
                    {
                        return false;
                    }
                    Dictionary<string, int> dict = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (int i = 0; i < count; i++)
                    {
                        string key = br.ReadString();
                        int planetId = br.ReadInt32();
                        if (!string.IsNullOrEmpty(key))
                        {
                            dict[key] = planetId;
                        }
                    }
                    if (br.ReadInt32() != Magic)
                    {
                        return false;
                    }
                    loaded = dict;
                    return true;
                }
            }
            catch
            {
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
