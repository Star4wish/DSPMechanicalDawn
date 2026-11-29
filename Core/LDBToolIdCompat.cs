using System;
using HarmonyLib;

namespace DSPMechDawn
{
    /// <summary>
    /// LDBTool 的 ID 持久化兼容层（0.2.1 新增）。
    ///
    /// 背景：LDBTool 的 `IdBind(Proto)` 会把每个原型的 ID 写进
    ///   `BepInEx/config/LDBTool/LDBTool.CustomID.cfg`（节=原型种类，键=原型名），
    /// 之后每次注册都会用配置里的值**覆盖**调用方传入的 ID：
    ///     var entry = CustomID.Bind(section, proto.Name, proto.ID, null);
    ///     proto.ID = entry.Value;      // ← 旧版本已把 46xxx 写入配置，新映射会被它改回去
    /// 本 MOD 0.2.1 起把配方运行期 ID 映射为 8001–8999（当前用到 8213）。原因：`IconSet.recipeIconIndex` 是 uint[12000]，
    /// 46xxx 会越界崩溃。但旧配置里残留 `MechDawn_Recipe_46001_Name = 46001`，会让映射失效，
    /// 因此这里在 `IdBind` 之后把本 MOD 配方的 ID 强行改回映射值（幂等；配置被改回 46xxx 也能自愈）。
    ///
    /// 只处理 `MechDawn_Recipe_*`（配方）；物品（MechDawn_Item_*，运行期 6100–6197）与
    /// 科技（MechDawn_Tech_*，19xx）从一开始就是运行期 ID，配置里也是正确值，不需要干预。
    /// </summary>
    internal static class LDBToolIdCompat
    {
        private const string RecipeNamePrefix = "MechDawn_Recipe_";

        internal static void Install(Harmony harmony)
        {
            try
            {
                Type ldbToolType = AccessTools.TypeByName("xiaoye97.LDBTool");
                if (ldbToolType == null)
                {
                    Plugin.Log.LogWarning("[LDBToolID兼容] 找不到 xiaoye97.LDBTool（LDBTool 未加载？），跳过 ID 自愈补丁");
                    return;
                }
                System.Reflection.MethodInfo idBind = AccessTools.Method(ldbToolType, "IdBind", new Type[] { typeof(Proto) });
                if (idBind == null)
                {
                    Plugin.Log.LogWarning("[LDBToolID兼容] 找不到 LDBTool.IdBind(Proto)，跳过 ID 自愈补丁（若旧配置残留 46xxx 配方 ID，会继续越界）");
                    return;
                }
                HarmonyMethod postfix = new HarmonyMethod(AccessTools.Method(typeof(LDBToolIdCompat), "IdBindPostfix"));
                harmony.Patch(idBind, null, postfix);
                Plugin.Log.LogInfo("[LDBToolID兼容] 已挂载 LDBTool.IdBind 后置：本 MOD 配方 ID 强制使用运行期映射值（自愈旧 CustomID.cfg）");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[LDBToolID兼容] 挂载失败（已隔离）：" + ex);
            }
        }

        /// <summary>
        /// 〔0.4.1〕LDBTool.IdBind 后置：只做一件事 —— 把本 MOD 配方被旧配置钉住的 **46xxx** 归一成 8xxx。
        ///
        /// 为什么还需要它：LDBTool 在**本插件 Awake 之前**就把 `CustomID.cfg` 读进内存了，
        /// 所以“先删配置文件再注册”对本次会话无效，IdBind 仍会把 ID 改回 46001 之类（>12000，IconSet 越界）。
        /// 这里只在「名字以 MechDawn_Recipe_ 开头且 ID 落在 46000–46999」时减 38000，
        /// 不参与任何通用映射；LDBTool 会把这个 8xxx 写回配置，下次启动即自愈。
        /// </summary>
        private static void IdBindPostfix(Proto __0)
        {
            try
            {
                if (__0 == null || !(__0 is RecipeProto))
                {
                    return;
                }
                string name = __0.Name;
                if (string.IsNullOrEmpty(name) || !name.StartsWith(RecipeNamePrefix, StringComparison.Ordinal))
                {
                    return;
                }
                if (__0.ID >= 46000 && __0.ID <= 46999)
                {
                    int fixedId = __0.ID - 38000;
                    Plugin.Log.LogWarning(string.Format(
                        "[配方ID] 旧配置把 {0} 钉在 {1}，已归一为 {2}（LDBTool 配置将在本次退出时自愈）",
                        name, __0.ID, fixedId));
                    __0.ID = fixedId;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[配方ID] 归一旧配方 ID 异常（已隔离）：" + ex);
            }
        }
        // ------------------------------------------------------------------
        // 〔0.4.1〕清理旧版残留：数据 ID 已直接改为 8xxx，映射层取消。
        // 旧版 LDBTool.CustomID.cfg 里仍有 `MechDawn_Recipe_46xxx_Name = 46xxx`，
        // 若不清理，LDBTool 的 IdBind 会把配方 ID 钉回 46xxx（>12000，IconSet 越界）。
        // 只删除「键名以 MechDawn_Recipe_ 开头」的行，其余 MOD/原版配置原样保留，并先备份。
        // ------------------------------------------------------------------
        internal static void PurgeStaleRecipeConfig(BepInEx.Logging.ManualLogSource log)
        {
            try
            {
                string path = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "LDBTool", "LDBTool.CustomID.cfg");
                if (!System.IO.File.Exists(path))
                {
                    return;
                }
                string[] lines = System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8);
                System.Collections.Generic.List<string> kept = new System.Collections.Generic.List<string>(lines.Length);
                int removed = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = (lines[i] ?? string.Empty).Trim();
                    if (trimmed.StartsWith("MechDawn_Recipe_", StringComparison.Ordinal))
                    {
                        removed++;
                        continue;
                    }
                    kept.Add(lines[i]);
                }
                if (removed == 0)
                {
                    return;
                }
                string backup = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                System.IO.File.Copy(path, backup, true);
                System.IO.File.WriteAllLines(path, kept.ToArray(), new System.Text.UTF8Encoding(false));
                log.LogWarning(string.Format(
                    "[配方ID] 已清理 LDBTool.CustomID.cfg 中 {0} 条旧 46xxx 配方残留（备份：{1}）；配方 ID 现在直接使用 8xxx",
                    removed, System.IO.Path.GetFileName(backup)));
            }
            catch (Exception ex)
            {
                log.LogWarning("[配方ID] 清理 LDBTool 配置失败（不影响本次注册）：" + ex.Message);
            }
        }    }
}
