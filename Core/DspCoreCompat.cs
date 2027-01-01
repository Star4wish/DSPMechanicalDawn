using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using DSPCore;

namespace DSPMechDawn
{
    /// <summary>
    /// DSPCore 双版本兼容层（编译期只绑定两个版本都存在的类型，运行期按程序集实际重载分派）。
    ///
    /// 同时支持：
    ///   * R2 DSPCore 0.3.0（AssemblyVersion 0.0.0.0）：
    ///       RegisterTab(ModContext, string, string, string, int order)
    ///       CreateRecipe(ProtoStableId, ItemAmount[], ItemAmount[], ERecipeType)
    ///   * 本地 DSPCore 0.3.0+27ea419（AssemblyVersion 0.3.0.0）：
    ///       RegisterTab(ModContext, string, string, string)
    ///       CreateRecipe(ProtoStableId, RecipeType, double seconds, ItemAmount[], ItemAmount[])
    ///
    /// 反射查找按方法懒缓存（Lazy + 线程安全），每次游戏进程只解析一次；
    /// 调用方不需要区分版本，也不使用任一版本专属的静态/实例 API。
    /// </summary>
    internal static class DspCoreCompat
    {
        private sealed class RegisterTabBinding
        {
            internal MethodInfo Method;
            internal bool HasOrder;
        }

        private sealed class CreateRecipeBinding
        {
            internal MethodInfo Method;
            internal bool Newer;
            internal MethodInfo ToRecipeType;
        }

        private sealed class GridIndexBinding
        {
            internal MethodInfo Method;
            internal bool Instance;
        }

        private static readonly Lazy<RegisterTabBinding> RegisterTabBindingLazy =
            new Lazy<RegisterTabBinding>(ResolveRegisterTab, LazyThreadSafetyMode.ExecutionAndPublication);

        private static readonly Lazy<CreateRecipeBinding> CreateRecipeBindingLazy =
            new Lazy<CreateRecipeBinding>(ResolveCreateRecipe, LazyThreadSafetyMode.ExecutionAndPublication);

        private static readonly Lazy<GridIndexBinding> GridIndexBindingLazy =
            new Lazy<GridIndexBinding>(ResolveGridIndex, LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>
        /// 注册一个自定义页签并返回 <see cref="TabSlot"/>。
        /// 优先新版 4 参 RegisterTab；找不到时回退 R2 的 5 参 RegisterTab（order = 0）。
        /// </summary>
        internal static TabSlot RegisterTab(ModContext mod, string id, string titleKey, string iconPath)
        {
            RegisterTabBinding binding = RegisterTabBindingLazy.Value;
            object[] args = binding.HasOrder
                ? new object[] { mod, id, titleKey, iconPath, 0 }
                : new object[] { mod, id, titleKey, iconPath };
            try
            {
                return (TabSlot)binding.Method.Invoke(null, args);
            }
            catch (TargetInvocationException ex)
            {
                RethrowUnwrapped(ex);
                throw;
            }
        }

        /// <summary>
        /// 用当前 DSPCore 的对应重载创建配方并返回构建器，时长以秒传入。
        ///
        /// 注意：MethodInfo.Invoke 不会做 C# 隐式转换。新版 5 参重载的第二个参数是
        /// DSPCore.RecipeType，这里必须显式调用它的 op_Implicit(ERecipeType)。
        /// R2 的 4 参重载参数顺序为 (id, inputs, outputs, recipeType)，且不带时长参数，
        /// 因此调用后补写 TimeSpend（tick = round(秒 × 60)）。
        /// </summary>
        internal static RecipeProtoBuilder CreateRecipe(
            ProtoPhaseContext ctx,
            ProtoStableId id,
            ERecipeType type,
            double seconds,
            ItemAmount[] inputs,
            ItemAmount[] outputs)
        {
            CreateRecipeBinding binding = CreateRecipeBindingLazy.Value;
            RecipeProtoBuilder builder;
            if (binding.Newer)
            {
                object recipeType = InvokeUnwrapped(binding.ToRecipeType, null, new object[] { type });
                builder = (RecipeProtoBuilder)InvokeUnwrapped(
                    binding.Method, ctx, new object[] { id, recipeType, seconds, inputs, outputs });
            }
            else
            {
                builder = (RecipeProtoBuilder)InvokeUnwrapped(
                    binding.Method, ctx, new object[] { id, inputs, outputs, type });
                // R2 的 4 参 CreateRecipe 不带时长参数，补写 TimeSpend（最小 1 tick）。
                builder.TimeSpend(Math.Max(1, (int)Math.Round(seconds * 60.0)));
            }
            return builder;
        }

        /// <summary>
        /// 计算 <see cref="TabSlot"/> 上 (row, index) 对应的格子原始索引。
        /// 优先新版公开实例方法 tab.GridIndex(row, index)；
        /// 找不到时回退 R2 的公开静态方法 TabSlot.GridIndex(tab, row, index)。
        /// </summary>
        internal static int GridIndex(TabSlot tab, int row, int index)
        {
            GridIndexBinding binding = GridIndexBindingLazy.Value;
            object target = binding.Instance ? (object)tab : null;
            object[] args = binding.Instance
                ? new object[] { row, index }
                : new object[] { tab, row, index };
            return (int)InvokeUnwrapped(binding.Method, target, args);
        }

        private static RegisterTabBinding ResolveRegisterTab()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            MethodInfo newer = null;
            MethodInfo r2 = null;
            foreach (MethodInfo method in typeof(ModExtensions).GetMethods(flags))
            {
                if (method.Name != "RegisterTab")
                {
                    continue;
                }
                ParameterInfo[] ps = method.GetParameters();
                if (ps.Length == 4
                    && ps[0].ParameterType == typeof(ModContext)
                    && ps[1].ParameterType == typeof(string)
                    && ps[2].ParameterType == typeof(string)
                    && ps[3].ParameterType == typeof(string))
                {
                    newer = method;
                }
                else if (ps.Length == 5
                    && ps[0].ParameterType == typeof(ModContext)
                    && ps[1].ParameterType == typeof(string)
                    && ps[2].ParameterType == typeof(string)
                    && ps[3].ParameterType == typeof(string)
                    && ps[4].ParameterType == typeof(int))
                {
                    r2 = method;
                }
            }
            if (newer != null)
            {
                return new RegisterTabBinding { Method = newer, HasOrder = false };
            }
            if (r2 != null)
            {
                return new RegisterTabBinding { Method = r2, HasOrder = true };
            }
            throw new InvalidOperationException(
                "当前 DSPCore (" + typeof(ModExtensions).Assembly.FullName + ") 中找不到 "
                + "ModExtensions.RegisterTab(ModContext, string, string, string[, int])，无法注册自定义页签。");
        }

        private static CreateRecipeBinding ResolveCreateRecipe()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo newer = null;
            MethodInfo r2 = null;
            foreach (MethodInfo method in typeof(ProtoPhaseContext).GetMethods(flags))
            {
                if (method.Name != "CreateRecipe")
                {
                    continue;
                }
                ParameterInfo[] ps = method.GetParameters();
                if (ps.Length == 5
                    && ps[0].ParameterType == typeof(ProtoStableId)
                    && ps[2].ParameterType == typeof(double)
                    && ps[3].ParameterType == typeof(ItemAmount[])
                    && ps[4].ParameterType == typeof(ItemAmount[]))
                {
                    newer = method;
                }
                else if (ps.Length == 4
                    && ps[0].ParameterType == typeof(ProtoStableId)
                    && ps[1].ParameterType == typeof(ItemAmount[])
                    && ps[2].ParameterType == typeof(ItemAmount[])
                    && ps[3].ParameterType == typeof(ERecipeType))
                {
                    r2 = method;
                }
            }
            if (newer != null)
            {
                ParameterInfo[] ps = newer.GetParameters();
                MethodInfo toRecipeType = FindImplicitConversion(ps[1].ParameterType);
                if (toRecipeType == null)
                {
                    throw new InvalidOperationException(
                        "当前 DSPCore (" + typeof(ProtoPhaseContext).Assembly.FullName + ") 的 CreateRecipe 第二参数类型 "
                        + ps[1].ParameterType.FullName + " 缺少 ERecipeType → " + ps[1].ParameterType.FullName
                        + " 的 op_Implicit 转换，无法调用新版 CreateRecipe。");
                }
                return new CreateRecipeBinding { Method = newer, Newer = true, ToRecipeType = toRecipeType };
            }
            if (r2 != null)
            {
                return new CreateRecipeBinding { Method = r2, Newer = false };
            }
            throw new InvalidOperationException(
                "当前 DSPCore (" + typeof(ProtoPhaseContext).Assembly.FullName + ") 中找不到 CreateRecipe 的任一重载："
                + "新版 (ProtoStableId, RecipeType, double, ItemAmount[], ItemAmount[]) 或 "
                + "R2 (ProtoStableId, ItemAmount[], ItemAmount[], ERecipeType)。");
        }

        private static GridIndexBinding ResolveGridIndex()
        {
            MethodInfo instance = typeof(TabSlot).GetMethod(
                "GridIndex",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[] { typeof(int), typeof(int) },
                null);
            if (instance != null)
            {
                return new GridIndexBinding { Method = instance, Instance = true };
            }
            MethodInfo staticMethod = typeof(TabSlot).GetMethod(
                "GridIndex",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(TabSlot), typeof(int), typeof(int) },
                null);
            if (staticMethod != null)
            {
                return new GridIndexBinding { Method = staticMethod, Instance = false };
            }
            throw new InvalidOperationException(
                "当前 DSPCore (" + typeof(TabSlot).Assembly.FullName + ") 中找不到 TabSlot.GridIndex 的任一重载："
                + "新版实例方法 GridIndex(int, int) 或 R2 公开静态方法 GridIndex(TabSlot, int, int)。");
        }

        private static MethodInfo FindImplicitConversion(Type targetType)
        {
            foreach (MethodInfo method in targetType.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != "op_Implicit")
                {
                    continue;
                }
                ParameterInfo[] ps = method.GetParameters();
                if (ps.Length == 1
                    && ps[0].ParameterType == typeof(ERecipeType)
                    && method.ReturnType == targetType)
                {
                    return method;
                }
            }
            return null;
        }

        private static object InvokeUnwrapped(MethodInfo method, object target, object[] args)
        {
            try
            {
                return method.Invoke(target, args);
            }
            catch (TargetInvocationException ex)
            {
                RethrowUnwrapped(ex);
                throw;
            }
        }

        /// <summary>把反射调用包裹的 TargetInvocationException 拆开，让 DSPCore 的真实异常直接暴露。</summary>
        private static void RethrowUnwrapped(TargetInvocationException ex)
        {
            if (ex.InnerException == null)
            {
                ExceptionDispatchInfo.Capture(ex).Throw();
            }
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }
}
