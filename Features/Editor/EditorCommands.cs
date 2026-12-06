using System;
using System.IO;
using System.Text;

namespace DSPMechDawn.Features.Editor
{
    /// <summary>DevConsole 命令：edump / estatus / eapply。</summary>
    internal static class EditorCommands
    {
        internal static void Dump(string rest, StringBuilder output)
        {
            try
            {
                string path = string.IsNullOrWhiteSpace(rest) ? EditorConfig.ResolveSnapshotPath() : rest.Trim().Trim('"');
                string written = EditorSnapshot.Export(path);
                output.AppendLine("  已导出快照：" + written);
                output.AppendLine("  指纹：" + EditorSnapshot.ComputeFingerprint());
            }
            catch (Exception ex)
            {
                output.AppendLine("  [异常] 导出快照失败：" + ex.GetType().Name + ": " + ex.Message);
            }
        }

        internal static void Status(StringBuilder output)
        {
            try
            {
                EditorFeature.Status(output);
            }
            catch (Exception ex)
            {
                output.AppendLine("  [异常] estatus 失败：" + ex.GetType().Name + ": " + ex.Message);
            }
        }

        internal static void Reapply(StringBuilder output)
        {
            try
            {
                EditorFeature.Reapply();
                output.AppendLine("  已请求重放 editor-config.json（LDB 立即生效；已建机器/UI 需重启完全生效）。");
            }
            catch (Exception ex)
            {
                output.AppendLine("  [异常] eapply 失败：" + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
