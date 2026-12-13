using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace ErrorHandling.Patterns.Errors;

/// <summary>Questions any union can answer, for code that must not know each union's cases.</summary>
public static class UnionExtensions
{
    extension<TUnion>(TUnion union) where TUnion : IUnion
    {
        /// <summary>The error the union holds, looking through nested unions such as <see cref="Failure"/>.</summary>
        public IError? Error => Innermost(union.Value) as IError;

        public bool IsError => union.Error is not null;

        public bool IsTransient => Innermost(union.Value) is ITransient;

        public TimeSpan? RetryAfter => (Innermost(union.Value) as ITransient)?.RetryAfter;

        /// <summary>True for <c>default(TUnion)</c>, which the compiler does not flag.</summary>
        public bool IsDefault => union.Value is null;

        /// <summary>Rejects a default union where one can enter: fields, arrays, deserialization.</summary>
        public TUnion EnsureInitialized() =>
            union.Value is null
                ? throw new InvalidOperationException($"default({typeof(TUnion).Name}) reached code that needs a value")
                : union;
    }

    // Expect lives in a non-generic block because a generic block's type parameter must be spelled
    // out whenever a method's own type argument is: union.Expect<GetUserResult, User>(). Taking
    // IUnion boxes the union, which is acceptable on an escalation path.
    extension(IUnion union)
    {
        /// <summary>
        /// Returns the case of type <typeparamref name="T"/>, or throws when the union holds an
        /// error: the escalation for code where nothing can handle the error.
        /// </summary>
        public T Expect<T>()
        {
            if (union.Value is T direct)
            {
                return direct;
            }

            return Innermost(union.Value) switch
            {
                T nested => nested,
                IError error => throw new UnhandledErrorException(error),
                null => throw new InvalidOperationException($"default({union.GetType().Name}) has no value"),
                var other => throw new UnreachableException($"{union.GetType().Name} held {other.GetType().Name}, not {typeof(T).Name}"),
            };
        }
    }

    // A nested union is stored boxed in its parent's Value, so a type test on the parent never
    // sees the nested case (docs/unions.md, finding 3).
    private static object? Innermost(object? value) =>
        value is IUnion nested ? Innermost(nested.Value) : value;
}
