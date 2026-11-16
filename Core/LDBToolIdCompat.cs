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

        /// <summary>LDBTool.IdBind 后置：把本 MOD 配方的 ID 从旧配置值纠正为映射值。</summary>
        private static void IdBindPostfix(Proto __0)
        {
            try
            {
                if (__0 == null)
                {
                    return;
                }
                if (!(__0 is RecipeProto))
                {
                    return;
                }
                string name = __0.Name;
                if (string.IsNullOrEmpty(name) || !name.StartsWith(RecipeNamePrefix, StringComparison.Ordinal))
                {
                    return;
                }
                int mapped = MechDawnConst.MapRecipeId(__0.ID);
                if (mapped != __0.ID)
                {
                    Plugin.Log.LogWarning(string.Format(
                        "[LDBToolID兼容] 配方 {0} 的 ID 被 LDBTool 配置改回 {1}，已纠正为运行期映射值 {2}（旧 CustomID.cfg 残留；建议删除对应行）",
                        name, __0.ID, mapped));
                    __0.ID = mapped;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[LDBToolID兼容] 纠正配方 ID 异常（已隔离）：" + ex);
            }
        }
    }
}
