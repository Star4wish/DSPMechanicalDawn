using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace DSPMechDawn
{
    /// <summary>
    /// 工厂级私有存档段的**唯一容器**（本插件内唯一挂 `FactorySystem.Export/Import` 的地方）。
    ///
    /// 为什么需要它：2705（MaterialReformer）与 2706（MassDriver）各自往 `FactorySystem.Export/Import`
    /// 尾部追加私有段时，两个补丁的注册时机不同（`PatchAll` vs `FeatureRegistry` 里的运行时 `harmony.Patch`），
    /// 即使同为默认优先级 400，也无法保证 Export 的追加顺序与 Import 的读取顺序一致；
    /// 一旦顺序错位，一个段会被另一个段当成自己的数据读（payload 长度读错），后续引擎数据整体错位 → 读档坏档
    /// （实测 0.2.0：`OverflowException at GameStatData.Import`）。本容器把顺序收敛为「固定注册顺序」，
    /// 并且读侧**按 featureMagic 匹配**，从根上消除对补丁注册顺序的依赖。
    ///
    /// 段格式（小端）：
    ///   uint32 SectionMagic = 0x4D445345 ("MDSE")
    ///   byte   SectionVersion = 1
    ///   byte   FeatureCount
    ///   FeatureCount × {
    ///     uint32 FeatureMagic          // 特性魔数，如 MRFN / MDRV
    ///     int32  PayloadLength         // 下面 payload 的字节数
    ///     byte[] Payload               // 该特性自己的序列化内容（版本号由特性自己在 payload 里写）
    ///   }
    ///
    /// 约定：
    ///   · Export 先把整段构造进 MemoryStream 再一次性写出去，序列化异常只导致该特性被跳过，不会写坏存档；
    ///   · 某特性本次没有内容（关闭/空）→ 不写该 feature（FeatureCount 只计实际写出的）；
    ///   · Import 先读 4 字节判 Magic，不匹配则回退读指针并直接返回（兼容没有本容器段的旧档/关闭特性）；
    ///     匹配后按 featureMagic 查注册表分派，**与读取顺序无关**；未知 magic 只跳过（消耗长度）；
    ///   · 单个特性 Read 异常只 warning 并跳过该段，不影响其它特性与引擎后续段；
    ///   · payloadLen 上限 16MB、featureCount 上限 64，越界视为损坏并停止解析（防坏档把内存/流拖爆）。
    /// </summary>
    internal static class FactorySaveSection
    {
        /// <summary>"MDSE"（Mechanical Dawn Save Envelope）。</summary>
        internal const uint SectionMagic = 0x4D445345u;

        internal const byte SectionVersion = 1;

        /// <summary>单个特性 payload 上限（16 MB）。</summary>
        internal const int MaxPayloadBytes = 16 * 1024 * 1024;

        /// <summary>本容器段内最多允许的特性段数（防坏档）。</summary>
        internal const int MaxFeatures = 64;

        private sealed class Feature
        {
            internal uint Magic;
            internal string Name;
            internal Action<BinaryWriter, FactorySystem> Write;
            internal Action<BinaryReader, FactorySystem> Read;
        }

        private static readonly List<Feature> Features = new List<Feature>();
        private static readonly List<Action<FactorySystem>> ImportBeginCallbacks = new List<Action<FactorySystem>>();
        private static bool _installed;

        // ------------------------------------------------------------------
        // 安装 / 注册
        // ------------------------------------------------------------------

        /// <summary>
        /// 挂载唯一的 FactorySystem.Export/Import 补丁。必须在任何存档/读档之前调用（Plugin.Awake 里最先）。
        /// 重复调用安全（幂等）。
        /// </summary>
        internal static void Install(Harmony harmony)
        {
            if (_installed)
            {
                return;
            }
            if (harmony == null)
            {
                Plugin.Log.LogError("[工厂存档容器] Harmony 为空，容器补丁未安装");
                return;
            }
            try
            {
                MethodInfo export = AccessTools.Method(typeof(FactorySystem), "Export", new Type[] { typeof(BinaryWriter) });
                MethodInfo import = AccessTools.Method(typeof(FactorySystem), "Import", new Type[] { typeof(BinaryReader) });
                if (export == null || import == null)
                {
                    Plugin.Log.LogError("[工厂存档容器] 找不到 FactorySystem.Export/Import 目标，私有段将不落盘（不影响其它功能）");
                    return;
                }
                MethodInfo exportPostfix = typeof(FactorySaveSection).GetMethod(
                    nameof(FactorySystemExportPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo importPostfix = typeof(FactorySaveSection).GetMethod(
                    nameof(FactorySystemImportPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                if (exportPostfix == null || importPostfix == null)
                {
                    Plugin.Log.LogError("[工厂存档容器] 找不到补丁方法（反射失败），私有段将不落盘");
                    return;
                }
                harmony.Patch(export, postfix: new HarmonyMethod(exportPostfix));
                harmony.Patch(import, postfix: new HarmonyMethod(importPostfix));
                _installed = true;
                Plugin.Log.LogInfo("[工厂存档容器] 已挂载 FactorySystem.Export/Import 后缀（magic MDSE，单一容器段）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[工厂存档容器] 安装失败（已隔离，私有段不落盘，其它功能不受影响）: " + ex);
            }
        }

        /// <summary>
        /// 注册一个工厂级私有段。注册顺序 = 容器内写出的顺序（固定）；
        /// 读侧按 <paramref name="magic"/> 匹配，因此与补丁注册顺序无关。
        /// </summary>
        internal static void Register(uint magic, string name,
            Action<BinaryWriter, FactorySystem> write, Action<BinaryReader, FactorySystem> read)
        {
            try
            {
                if (write == null || read == null)
                {
                    Plugin.Log.LogWarning("[工厂存档容器] 注册 " + name + " 失败：回调为空");
                    return;
                }
                if (Features.Count >= MaxFeatures)
                {
                    Plugin.Log.LogError("[工厂存档容器] 特性段数超过上限 " + MaxFeatures + "，拒绝注册 " + name);
                    return;
                }
                for (int i = 0; i < Features.Count; i++)
                {
                    if (Features[i].Magic == magic)
                    {
                        Plugin.Log.LogWarning("[工厂存档容器] 魔数 " + MagicToTag(magic) + " 已被 " + Features[i].Name + " 占用，拒绝重复注册 " + name);
                        return;
                    }
                }
                Feature f = new Feature();
                f.Magic = magic;
                f.Name = name;
                f.Write = write;
                f.Read = read;
                Features.Add(f);
                Plugin.Log.LogInfo("[工厂存档容器] 已注册私有段 " + name + " magic=" + MagicToTag(magic) + "（第 " + Features.Count + " 个）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[工厂存档容器] 注册 " + name + " 异常（已隔离）: " + ex);
            }
        }

        /// <summary>简便重载：特性不需要 FactorySystem 上下文时用。</summary>
        internal static void Register(uint magic, string name, Action<BinaryWriter> write, Action<BinaryReader> read)
        {
            if (write == null || read == null)
            {
                Register(magic, name, (Action<BinaryWriter, FactorySystem>)null, (Action<BinaryReader, FactorySystem>)null);
                return;
            }
            Register(magic, name, (w, fs) => write(w), (r, fs) => read(r));
        }

        /// <summary>
        /// 注册「某个工厂开始读档」的回调（在读容器段之前、且无论本档是否有容器段都会调用）。
        /// 用于清理同一进程内上一次读档残留的静态状态（例如 2706 的全局 DriverState 字典）。
        /// </summary>
        internal static void RegisterImportBegin(Action<FactorySystem> callback)
        {
            if (callback == null)
            {
                return;
            }
            ImportBeginCallbacks.Add(callback);
        }

        // ------------------------------------------------------------------
        // Export
        // ------------------------------------------------------------------

        private static void FactorySystemExportPostfix(FactorySystem __instance, BinaryWriter w)
        {
            if (__instance == null || w == null)
            {
                return;
            }
            byte[] section;
            try
            {
                section = BuildSection(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[工厂存档容器] 构造段失败（写空段保持字节流对称）: " + ex.Message);
                section = BuildEmptySection();
            }
            try
            {
                w.Write(section);
            }
            catch (Exception ex)
            {
                // 存档流本身写失败无法在这里补救，抛给原版会中断存档；只记录，让外层保存逻辑处理。
                Plugin.Log.LogError("[工厂存档容器] 写段失败（本工厂私有段未落盘）: " + ex);
            }
        }

        private static byte[] BuildEmptySection()
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(SectionMagic);
                bw.Write(SectionVersion);
                bw.Write((byte)0);
                bw.Flush();
                return ms.ToArray();
            }
        }

        private static byte[] BuildSection(FactorySystem fs)
        {
            List<Feature> written = new List<Feature>(Features.Count);
            List<byte[]> payloads = new List<byte[]>(Features.Count);
            for (int i = 0; i < Features.Count; i++)
            {
                Feature f = Features[i];
                byte[] payload = null;
                try
                {
                    payload = BuildFeaturePayload(f, fs);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[工厂存档容器] 特性 " + f.Name + " 序列化异常（跳过该段，不污染存档）: " + ex.Message);
                    payload = null;
                }
                if (payload == null || payload.Length == 0)
                {
                    // 关闭 / 无内容：不写该 feature（读侧找不到该 magic 时按空状态处理）
                    continue;
                }
                written.Add(f);
                payloads.Add(payload);
            }

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(SectionMagic);
                bw.Write(SectionVersion);
                bw.Write((byte)written.Count);
                for (int i = 0; i < written.Count; i++)
                {
                    bw.Write(written[i].Magic);
                    bw.Write(payloads[i].Length);
                    bw.Write(payloads[i]);
                }
                bw.Flush();
                return ms.ToArray();
            }
        }

        private static byte[] BuildFeaturePayload(Feature f, FactorySystem fs)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                f.Write(bw, fs);
                bw.Flush();
                return ms.ToArray();
            }
        }

        // ------------------------------------------------------------------
        // Import
        // ------------------------------------------------------------------

        private static void FactorySystemImportPostfix(FactorySystem __instance, BinaryReader r)
        {
            if (__instance == null || r == null)
            {
                return;
            }
            // 先通知特性「本工厂开始读档」（无论本档有没有容器段都要清残留状态）
            for (int i = 0; i < ImportBeginCallbacks.Count; i++)
            {
                try
                {
                    ImportBeginCallbacks[i](__instance);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[工厂存档容器] ImportBegin 回调异常（已隔离）: " + ex.Message);
                }
            }

            long start = -1L;
            bool consumed = false;
            try
            {
                start = r.BaseStream.Position;
                long remain;
                try
                {
                    remain = r.BaseStream.Length - start;
                }
                catch
                {
                    // 流不支持 Length（极少见）：保守不读。
                    return;
                }
                if (remain < 6)
                {
                    return;
                }
                uint magic = r.ReadUInt32();
                if (magic != SectionMagic)
                {
                    r.BaseStream.Position = start;
                    // 0.2.0 之前的内测档是「裸 MRFN / 裸 MDRV」段，格式已废弃，无法安全跳过；
                    // 这里只做明确报错，便于定位（不再尝试兼容，见 IMPLEMENTATION-工厂存档容器.md）。
                    if (magic == 0x4D52464Eu || magic == 0x4D445256u)
                    {
                        Plugin.Log.LogError(
                            "[工厂存档容器] 检测到 0.2.0 之前的内测档裸私有段（" + MagicToTag(magic)
                            + "）：该格式已废弃且无法安全跳过。请用旧构建读档后重新存档，或作废该内测档。");
                    }
                    return;
                }
                consumed = true;
                byte version = r.ReadByte();
                if (version != SectionVersion)
                {
                    Plugin.Log.LogWarning("[工厂存档容器] 段版本 " + version + " 与支持的 " + SectionVersion + " 不一致，本次跳过私有段");
                    return;
                }
                byte featureCount = r.ReadByte();
                if (featureCount > MaxFeatures)
                {
                    Plugin.Log.LogError("[工厂存档容器] 段内特性数异常（" + featureCount + " > " + MaxFeatures + "），本次跳过私有段");
                    return;
                }
                for (int i = 0; i < featureCount; i++)
                {
                    long left = r.BaseStream.Length - r.BaseStream.Position;
                    if (left < 8)
                    {
                        Plugin.Log.LogError("[工厂存档容器] 段数据被截断（读第 " + (i + 1) + "/" + featureCount + " 个特性时剩余不足 8 字节），停止解析");
                        return;
                    }
                    uint featureMagic = r.ReadUInt32();
                    int payloadLength = r.ReadInt32();
                    if (payloadLength < 0 || payloadLength > MaxPayloadBytes)
                    {
                        Plugin.Log.LogError("[工厂存档容器] 特性段 " + MagicToTag(featureMagic) + " 长度异常（" + payloadLength + "），停止解析");
                        return;
                    }
                    long left2 = r.BaseStream.Length - r.BaseStream.Position;
                    if (left2 < payloadLength)
                    {
                        Plugin.Log.LogError("[工厂存档容器] 特性段 " + MagicToTag(featureMagic) + " 数据被截断（剩余 " + left2 + " < " + payloadLength + "），停止解析");
                        return;
                    }
                    byte[] payload = r.ReadBytes(payloadLength);
                    if (payload == null || payload.Length != payloadLength)
                    {
                        Plugin.Log.LogError("[工厂存档容器] 特性段 " + MagicToTag(featureMagic) + " 读取不完整，停止解析");
                        return;
                    }
                    Feature f = FindFeature(featureMagic);
                    if (f == null)
                    {
                        Plugin.Log.LogInfo("[工厂存档容器] 段内特性 " + MagicToTag(featureMagic) + " 未在本版本注册（可能是关闭/已移除的特性），跳过");
                        continue;
                    }
                    try
                    {
                        using (MemoryStream ms = new MemoryStream(payload, false))
                        using (BinaryReader br = new BinaryReader(ms))
                        {
                            f.Read(br, __instance);
                        }
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning("[工厂存档容器] 特性 " + f.Name + " 读取异常（已跳过该段，不影响其它段与引擎数据）: " + ex);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[工厂存档容器] 读段异常（已隔离）: " + ex);
                if (!consumed)
                {
                    try
                    {
                        if (start >= 0L)
                        {
                            r.BaseStream.Position = start;
                        }
                    }
                    catch
                    {
                        // 回退失败也不影响：Import 之后原版不再读流
                    }
                }
            }
        }

        private static Feature FindFeature(uint magic)
        {
            for (int i = 0; i < Features.Count; i++)
            {
                if (Features[i].Magic == magic)
                {
                    return Features[i];
                }
            }
            return null;
        }

        /// <summary>把魔数转成可读的 4 字符标签（如 0x4D52464E → "MRFN"），仅用于日志。</summary>
        internal static string MagicToTag(uint magic)
        {
            char[] c = new char[4];
            c[0] = (char)((magic >> 24) & 0xFFu);
            c[1] = (char)((magic >> 16) & 0xFFu);
            c[2] = (char)((magic >> 8) & 0xFFu);
            c[3] = (char)(magic & 0xFFu);
            for (int i = 0; i < c.Length; i++)
            {
                if (c[i] < 32 || c[i] > 126)
                {
                    c[i] = '?';
                }
            }
            return new string(c);
        }
    }
}
