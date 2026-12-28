using System;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn.Features.Worldgen
{
    /// <summary>
    /// 世界生成存档标记（P0 修复）：让「本 MOD 新档 → 存盘 → 重启读档」能识别出这个档是用固定 6 轨布局生成的，
    /// 从而在读档时按存档标记重建同样的布局，避免字节流错位坏档。
    ///
    /// 坏档机理（引擎事实，行号见 _scratch/GameFull.cs）：
    ///   GameData.Import 的顺序是 gameDesc(193508) → UniverseGen.CreateGalaxy(gameDesc)(193519) → …
    ///   → galaxy.ImportRuntimeData(r)(193547) → … → statistics.Import(r)(193563)。
    ///   存档里的 runtime 数据（ExportRuntimeData，192601-192642）按「保存时那颗星有几个行星」逐个写 astroId；
    ///   读档时 CreateGalaxy 若只生成原版 4 颗母星行星，ImportRuntimeData 里 105/106 的 astroId 查不到
    ///   （PlanetByAstroId 返回 null → 跳过该条 ImportScannedData）→ 字节流错位 → statistics.Import 读出天文数字
    ///   → OverflowException / OutOfMemoryException，游戏卡在 GameMain.isNull。
    ///
    /// 标记写入位置：GameSave.SaveCurrentGame（200721-200842）在 `data.Export(binaryWriter)` 之后才把文件总长回填到
    /// 头部 offset 6，且文件**没有尾部校验**。因此给 GameData.Export 加 Postfix、在数据末尾追加 18 字节标记，
    /// 总长会被正确计入，不会破坏 `fileStream.Length != ReadInt64()` 的完整性检查。
    ///
    /// 标记格式（小端，共 18 字节）：
    ///   uint magic = 0x4757444D  （字节序 'M','D','W','G'）
    ///   byte version = 1
    ///   byte flags   （bit0 = 固定 6 轨布局；bit1 = 保存时开启了稀有矿过滤；bit2 = v0.16 删矿表/母星系钛兜底）
    ///   int  starCount
    ///   int  homePlanetCount（母星行星数，固定布局时为 6）
    ///   uint checksum = FNV-1a(前 14 字节)
    ///
    /// v0.16 旧档兼容（2026-12-28）：bit2=FlagBanTable 表示存档生成时已启用 §1.2 删矿表与母星系钛兜底。
    /// 旧标记（version=1、flags 只有 bit0/bit1）仍然合法 → SavedBanTable=false，读档只沿用既有稀有矿过滤，
    /// 不追溯新表；读旧档再存盘也不会补上 bit2（不把旧档升级成 v0.16 档）。
    ///
    /// 读档识别：GameData.Import 的 Prefix 里，先记下 BaseStream.Position，再 seek 到文件末尾前 64KB 内
    /// 从后向前扫描 magic；校验版本/标志范围/星数上限/checksum 全部通过才认；最后在 finally 里把 Position 还原。
    /// 用「尾窗扫描 magic」而不是固定偏移，是因为其它 MOD 也可能在 GameData 数据之后追加自己的尾部段。
    /// </summary>
    internal static class WorldgenSaveFlag
    {
        /// <summary>标记 magic：小端写出为 'M','D','W','G'。</summary>
        internal const uint Magic = 0x4757444D;

        internal const byte MarkerVersion = 1;

        /// <summary>bit0：存档母星系是固定 6 轨布局（读档必须重建同样的布局）。</summary>
        internal const byte FlagFixedBirthLayout = 0x01;

        /// <summary>bit1：存档保存时开启了「稀有矿只在地中海」过滤（读档后落地/扫描重新生成的星球继续过滤）。</summary>
        internal const byte FlagRareVeinFilter = 0x02;

        /// <summary>bit2（v0.16）：存档生成时已启用 v3.0 §1.2 删矿表与母星系钛兜底；旧档没有该位，读档不追溯。</summary>
        internal const byte FlagBanTable = 0x04;

        /// <summary>除 magic 外的负载字节：version1 + flags1 + starCount4 + homePlanetCount4 = 10。</summary>
        private const int MarkerPayloadBytes = 14; // magic4 + 上面 10 字节

        /// <summary>标记总长：14 + checksum4 = 18。</summary>
        internal const int MarkerTotalBytes = 18;

        /// <summary>尾窗扫描范围：其它 MOD 的尾部段之后仍能找到标记。</summary>
        private const int TailScanBytes = 64 * 1024;

        private const int MaxStarCount = 4096;
        private const int MaxHomePlanetCount = 64;
        private const byte KnownFlags = FlagFixedBirthLayout | FlagRareVeinFilter | FlagBanTable;

        // ---- 读档结果（由 GameData.Import Prefix 填充，UniverseGen.CreateGalaxy Prefix 消费）----
        /// <summary>本次读档的存档是否是「固定 6 轨」布局。</summary>
        internal static bool SavedFixedLayout;

        /// <summary>本次读档的存档保存时是否开启了稀有矿过滤。</summary>
        internal static bool SavedRareFilter;

        /// <summary>本次读档的存档是否带 v0.16 删矿表/母星系钛兜底位（旧标记 / 0.15.0 档为 false）。</summary>
        internal static bool SavedBanTable;

        internal static int SavedStarCount;
        internal static int SavedHomePlanetCount;

        /// <summary>本次读档是否真的在尾窗里找到了合法的世界生成标记。</summary>
        internal static bool MarkerFound;

        // ================= 安装 =================

        /// <summary>
        /// 安装 GameData.Export Postfix + GameData.Import Prefix。
        /// 返回 false 表示补丁方法/目标方法缺失（调用方应据此关闭固定开局星系，避免生成「存盘后读不回来」的宇宙）。
        /// </summary>
        internal static bool InstallPatches(Harmony harmony)
        {
            bool ok = true;
            try
            {
                MethodInfo export = AccessTools.Method(typeof(GameData), "Export", new Type[] { typeof(BinaryWriter) });
                MethodInfo import = AccessTools.Method(typeof(GameData), "Import", new Type[] { typeof(BinaryReader) });
                MethodInfo exportPostfix = AccessTools.Method(typeof(WorldgenSaveFlag), "OnExportPostfix");
                MethodInfo importPrefix = AccessTools.Method(typeof(WorldgenSaveFlag), "OnImportPrefix");

                if (export == null || exportPostfix == null)
                {
                    Plugin.Log.LogError("[Worldgen] 找不到 GameData.Export(BinaryWriter)，存档标记无法写入。");
                    ok = false;
                }
                else
                {
                    harmony.Patch(export, postfix: new HarmonyMethod(exportPostfix));
                }

                if (import == null || importPrefix == null)
                {
                    Plugin.Log.LogError("[Worldgen] 找不到 GameData.Import(BinaryReader)，存档标记无法识别。");
                    ok = false;
                }
                else
                {
                    harmony.Patch(import, prefix: new HarmonyMethod(importPrefix));
                }

                if (ok)
                {
                    Plugin.Log.LogInfo("[Worldgen] 存档标记补丁已应用：GameData.Export Postfix + GameData.Import Prefix（尾部 MDWG 标记，18 字节）。");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Worldgen] 安装存档标记补丁失败：" + ex);
                ok = false;
            }
            return ok;
        }

        // ================= 写标记（GameData.Export Postfix）=================

        /// <summary>Postfix GameData.Export(BinaryWriter)：在存档数据末尾追加世界生成标记。</summary>
        private static void OnExportPostfix(BinaryWriter __0)
        {
            try
            {
                BinaryWriter writer = __0;
                if (writer == null || writer.BaseStream == null)
                {
                    return;
                }
                GameData data = GameMain.data;
                if (data == null || data.galaxy == null)
                {
                    return;
                }
                GalaxyData galaxy = data.galaxy;
                if (galaxy.stars == null || galaxy.stars.Length == 0)
                {
                    return;
                }
                StarData home = galaxy.stars[0];
                if (home == null || home.planets == null || home.planets.Length < 3)
                {
                    return;
                }

                // 固定 6 轨的判据（比只看 planetCount 更严）：本会话重建成功 + 母星 6 颗 + 第 3 轨就是出生星球。
                bool fixedLayout = BirthGalaxy.LastRebuildSucceeded
                    && home.planetCount == BirthGalaxy.TrackCount
                    && home.planets[2] != null
                    && galaxy.birthPlanetId == home.planets[2].id;
                // 只给「本 MOD 世界生成的档」打 rareFilter 位：读原版旧档再存盘时不能把它洗成本 MOD 档，
                // 否则下次读档会在旧档上开启稀有矿过滤（违背 §16.1 旧档不回溯）。
                bool rareFilter = RareVeinPolicy.Enabled && WorldgenFeature.ModWorldgenSaveOrigin;
                // 只给「v0.16 新宇宙生成的档」或「已确认含删矿表位的档」打 banTable 位：
                // 读 0.15.0 旧 MOD 档（只有 rareFilter）再存盘必须保持 bit2=0，不能把旧档升级成新档。
                bool banTable = RareVeinPolicy.Enabled && WorldgenFeature.ModWorldgenBanOrigin;

                byte flags = 0;
                if (fixedLayout)
                {
                    flags |= FlagFixedBirthLayout;
                }
                if (rareFilter)
                {
                    flags |= FlagRareVeinFilter;
                }
                if (banTable)
                {
                    flags |= FlagBanTable;
                }

                int starCount = galaxy.starCount;
                int homePlanetCount = home.planetCount;
                if (starCount < 1 || starCount > MaxStarCount || homePlanetCount < 0 || homePlanetCount > MaxHomePlanetCount)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[Worldgen] 世界生成标记未写入：星数/行星数超限（starCount={0}, homePlanetCount={1}）。", starCount, homePlanetCount));
                    return;
                }

                byte[] payload = BuildPayload(flags, starCount, homePlanetCount);
                writer.Write(payload);
                writer.Write(Fnv1a(payload, 0, payload.Length));

                Plugin.Log.LogInfo(string.Format(
                    "[Worldgen] 已写入存档标记：fixedLayout={0} rareFilter={1} banTable={2} starCount={3} homePlanetCount={4}（尾部 {5} 字节）。",
                    fixedLayout ? 1 : 0, rareFilter ? 1 : 0, banTable ? 1 : 0, starCount, homePlanetCount, MarkerTotalBytes));
            }
            catch (Exception ex)
            {
                // 写标记失败不影响存档本身；但下次读档会按「无标记」处理（固定布局档会读不回来）。
                Plugin.Log.LogWarning("[Worldgen] 写入存档标记失败（存档可写，但读档将按无标记处理）：" + ex.Message);
            }
        }

        private static byte[] BuildPayload(byte flags, int starCount, int homePlanetCount)
        {
            byte[] payload = new byte[MarkerPayloadBytes];
            payload[0] = (byte)(Magic & 0xFF);
            payload[1] = (byte)((Magic >> 8) & 0xFF);
            payload[2] = (byte)((Magic >> 16) & 0xFF);
            payload[3] = (byte)((Magic >> 24) & 0xFF);
            payload[4] = MarkerVersion;
            payload[5] = flags;
            payload[6] = (byte)(starCount & 0xFF);
            payload[7] = (byte)((starCount >> 8) & 0xFF);
            payload[8] = (byte)((starCount >> 16) & 0xFF);
            payload[9] = (byte)((starCount >> 24) & 0xFF);
            payload[10] = (byte)(homePlanetCount & 0xFF);
            payload[11] = (byte)((homePlanetCount >> 8) & 0xFF);
            payload[12] = (byte)((homePlanetCount >> 16) & 0xFF);
            payload[13] = (byte)((homePlanetCount >> 24) & 0xFF);
            return payload;
        }

        // ================= 读标记（GameData.Import Prefix）=================

        /// <summary>
        /// Prefix GameData.Import(BinaryReader)：在文件尾部 64KB 内扫描世界生成标记，记录本档是否固定 6 轨布局，
        /// 然后把流位置还原（后续原版 Import 必须从原来的位置继续读）。
        /// 每次调用先重置结果，避免串档。任何异常都按「无标记」处理并 warning。
        /// </summary>
        private static void OnImportPrefix(BinaryReader __0)
        {
            ResetParsedState();
            Stream stream = null;
            long savedPosition = 0L;
            bool positionSaved = false;
            try
            {
                BinaryReader reader = __0;
                if (reader == null)
                {
                    return;
                }
                stream = reader.BaseStream;
                if (stream == null)
                {
                    return;
                }
                if (!stream.CanSeek)
                {
                    Plugin.Log.LogWarning("[Worldgen] 读档流不可 seek，无法读取世界生成标记（按原版旧档处理）。");
                    return;
                }

                long length = stream.Length;
                savedPosition = stream.Position;
                positionSaved = true;
                long scanStart = length > TailScanBytes ? length - TailScanBytes : 0L;
                int scanSize = (int)(length - scanStart);
                if (scanSize < MarkerTotalBytes)
                {
                    return;
                }

                byte[] buffer = new byte[scanSize];
                stream.Seek(scanStart, SeekOrigin.Begin);
                int read = 0;
                while (read < scanSize)
                {
                    int n = stream.Read(buffer, read, scanSize - read);
                    if (n <= 0)
                    {
                        break;
                    }
                    read += n;
                }

                // 从尾向前找 magic（'M','D','W','G'），并做版本/上限/checksum 校验，防止误命中二进制数据。
                byte flags;
                int starCount;
                int homePlanetCount;
                for (int offset = read - MarkerTotalBytes; offset >= 0; offset--)
                {
                    if (buffer[offset] != 0x4D || buffer[offset + 1] != 0x44
                        || buffer[offset + 2] != 0x57 || buffer[offset + 3] != 0x47)
                    {
                        continue;
                    }
                    if (!TryParseMarker(buffer, offset, out flags, out starCount, out homePlanetCount))
                    {
                        continue;
                    }
                    MarkerFound = true;
                    SavedFixedLayout = (flags & FlagFixedBirthLayout) != 0;
                    SavedRareFilter = (flags & FlagRareVeinFilter) != 0;
                    SavedBanTable = (flags & FlagBanTable) != 0;
                    SavedStarCount = starCount;
                    SavedHomePlanetCount = homePlanetCount;
                    Plugin.Log.LogInfo(string.Format(
                        "[Worldgen] 读档：检测到本 MOD 世界生成标记（fixedLayout={0} rareFilter={1} banTable={2} starCount={3} homePlanetCount={4}）。",
                        SavedFixedLayout ? 1 : 0, SavedRareFilter ? 1 : 0, SavedBanTable ? 1 : 0, starCount, homePlanetCount));
                    break;
                }

                if (!MarkerFound && WorldgenFeature.Verbose)
                {
                    Plugin.Log.LogInfo("[Worldgen] 读档：尾窗未找到世界生成标记（按原版旧档处理，不重建固定布局、不动矿脉）。");
                }
            }
            catch (Exception ex)
            {
                ResetParsedState();
                Plugin.Log.LogWarning("[Worldgen] 读取世界生成标记失败（按原版旧档处理）：" + ex.Message);
            }
            finally
            {
                // 关键：无论扫描结果如何，都必须把流位置还原到原版 Import 期望的位置。
                try
                {
                    if (positionSaved && stream != null && stream.CanSeek)
                    {
                        stream.Position = savedPosition;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[Worldgen] 还原读档流位置失败（可能导致读档异常）：" + ex.Message);
                }
            }
        }

        private static bool TryParseMarker(byte[] buffer, int offset, out byte flags, out int starCount, out int homePlanetCount)
        {
            flags = 0;
            starCount = 0;
            homePlanetCount = 0;

            if (buffer[offset + 4] != MarkerVersion)
            {
                return false;
            }
            byte rawFlags = buffer[offset + 5];
            if ((rawFlags & ~KnownFlags) != 0)
            {
                return false;
            }
            int sc = ReadInt32LittleEndian(buffer, offset + 6);
            int hc = ReadInt32LittleEndian(buffer, offset + 10);
            if (sc < 1 || sc > MaxStarCount || hc < 0 || hc > MaxHomePlanetCount)
            {
                return false;
            }
            uint expected = ReadUInt32LittleEndian(buffer, offset + 14);
            uint actual = Fnv1a(buffer, offset, MarkerPayloadBytes);
            if (expected != actual)
            {
                return false;
            }

            flags = rawFlags;
            starCount = sc;
            homePlanetCount = hc;
            return true;
        }

        private static int ReadInt32LittleEndian(byte[] buffer, int offset)
        {
            return buffer[offset]
                | (buffer[offset + 1] << 8)
                | (buffer[offset + 2] << 16)
                | (buffer[offset + 3] << 24);
        }

        private static uint ReadUInt32LittleEndian(byte[] buffer, int offset)
        {
            return (uint)(buffer[offset]
                | (buffer[offset + 1] << 8)
                | (buffer[offset + 2] << 16)
                | (buffer[offset + 3] << 24));
        }

        /// <summary>FNV-1a（32 位）校验和。</summary>
        private static uint Fnv1a(byte[] buffer, int offset, int count)
        {
            uint hash = 2166136261u;
            for (int i = 0; i < count; i++)
            {
                hash ^= buffer[offset + i];
                hash *= 16777619u;
            }
            return hash;
        }

        // ================= 状态管理 =================

        internal static void ResetParsedState()
        {
            SavedFixedLayout = false;
            SavedRareFilter = false;
            SavedBanTable = false;
            SavedStarCount = 0;
            SavedHomePlanetCount = 0;
            MarkerFound = false;
        }

        /// <summary>开新档时清掉上一次读档残留的标记状态（避免串档）。</summary>
        internal static void ResetForNewGame()
        {
            ResetParsedState();
        }

        /// <summary>CreateGalaxy 消费完标记后清掉「读档结果」，避免同一次会话里被后续逻辑误用。</summary>
        internal static void ClearAfterUse()
        {
            ResetParsedState();
        }
    }
}
