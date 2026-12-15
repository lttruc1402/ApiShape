#if NETSTANDARD2_0
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace ApiShape.Internal
{
    /// <summary>The .NET 8+ members this library uses, for netstandard2.0. Call sites stay the same on every target.</summary>
    internal static class Polyfills
    {
        extension(ArgumentNullException)
        {
            public static void ThrowIfNull([NotNull] object? argument, [CallerArgumentExpression(nameof(argument))] string? paramName = null)
            {
                if (argument is null)
                    throw new ArgumentNullException(paramName);
            }
        }

        extension(ArgumentOutOfRangeException)
        {
            public static void ThrowIfNegative(int value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
            {
                if (value < 0)
                    throw new ArgumentOutOfRangeException(paramName, value, $"'{paramName}' must be a non-negative value.");
            }

            public static void ThrowIfNegativeOrZero(int value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
            {
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(paramName, value, $"'{paramName}' must be a non-negative and non-zero value.");
            }
        }

        extension(RuntimeHelpers)
        {
            // Only decides whether pooled arrays are cleared: answering true for every non-primitive type is safe.
            public static bool IsReferenceOrContainsReferences<T>() => !typeof(T).IsPrimitive && !typeof(T).IsEnum;
        }

        extension(Type type)
        {
            public bool IsSZArray => type.IsArray && type == type.GetElementType()!.MakeArrayType();

            public bool IsByRefLike => type.IsValueType
                && type.GetCustomAttributes(false).Any(attribute => attribute.GetType().FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute");

            public bool IsFunctionPointer => false;
        }

        extension(MethodInfo method)
        {
            public TDelegate CreateDelegate<TDelegate>() where TDelegate : Delegate => (TDelegate)method.CreateDelegate(typeof(TDelegate));
        }

        extension<TKey, TValue>(Dictionary<TKey, TValue> dictionary) where TKey : notnull
        {
            public bool TryAdd(TKey key, TValue value)
            {
                if (dictionary.ContainsKey(key))
                    return false;
                dictionary.Add(key, value);
                return true;
            }
        }

        extension<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
        {
            public void Deconstruct(out TKey key, out TValue value)
            {
                key = pair.Key;
                value = pair.Value;
            }
        }

        extension<TKey, TValue>(ConcurrentDictionary<TKey, TValue> dictionary) where TKey : notnull
        {
            public TValue GetOrAdd<TArg>(TKey key, Func<TKey, TArg, TValue> valueFactory, TArg factoryArgument)
                => dictionary.TryGetValue(key, out var value) ? value : dictionary.GetOrAdd(key, key => valueFactory(key, factoryArgument));
        }
    }
}

namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Whether compiled expression trees run as compiled code. True on .NET Framework and Mono JIT; false where compiling
    /// throws (ahead-of-time platforms such as IL2CPP), which keeps the reflection paths.
    /// </summary>
    internal static class RuntimeFeature
    {
        private static readonly Lazy<bool> CanCompile = new(static () =>
        {
            try
            {
                return Expression.Lambda<Func<int>>(Expression.Constant(1)).Compile()() == 1;
            }
            catch (Exception exception) when (exception is PlatformNotSupportedException or NotSupportedException or InvalidOperationException)
            {
                return false;
            }
        });

        public static bool IsDynamicCodeCompiled => CanCompile.Value;
    }
}

namespace ApiShape
{
    internal sealed class ReferenceEqualityComparer : IEqualityComparer<object?>
    {
        public static ReferenceEqualityComparer Instance { get; } = new();

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

        public int GetHashCode(object? obj) => RuntimeHelpers.GetHashCode(obj!);
    }
}
#endif
