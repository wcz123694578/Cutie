using System;
using System.Linq;
using System.Reflection;

namespace Cutie.Shared
{
    /// <summary>按宿主公开方法的实际签名选择实现，不依赖版本号。</summary>
    public static class ApiCompatibility
    {
        /// <summary>
        /// 绑定开放实例委托：首个参数是宿主对象，其余参数和返回值必须与 API 一致。
        /// API 存在时直接绑定；仅在 API 缺失时选择 fallback。
        /// 执行失败不会重试 fallback，避免重复产生副作用。
        /// </summary>
        public static TDelegate Resolve<TDelegate>(string methodName, TDelegate fallback) where TDelegate : Delegate
        {
            if (string.IsNullOrWhiteSpace(methodName)) throw new ArgumentException("Method name is required.", nameof(methodName));
            if (fallback == null) throw new ArgumentNullException(nameof(fallback));
            var signature = typeof(TDelegate).GetMethod("Invoke");
            var parameters = signature.GetParameters();
            if (parameters.Length == 0) throw new ArgumentException("An open instance delegate must include its receiver.", nameof(TDelegate));
            var method = parameters[0].ParameterType.GetMethod(methodName,
                BindingFlags.Public | BindingFlags.Instance, null,
                parameters.Skip(1).Select(p => p.ParameterType).ToArray(), null);
            if (method == null || method.ContainsGenericParameters || method.ReturnType != signature.ReturnType) return fallback;
            return (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), method);
        }
    }
}
