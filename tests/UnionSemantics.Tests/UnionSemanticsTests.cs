namespace UnionSemantics.Tests;

/// <summary>
/// Pins how C# 15 unions behave. Each row names a probe in Probes/, the compiler diagnostics it
/// must raise, and, for a probe that compiles, what it prints and the exception it throws.
/// Probes p01–p10 use <c>union A(X, Y); union B(A, Z); union C(X, Y, Z);</c>.
/// </summary>
public class UnionSemanticsTests
{
    private static readonly string[] None = [];

    public static TheoryData<string, string[], string?, string?> Probes => new()
    {
        // A union nested as a case converts implicitly and matches with a nested switch.
        { "p01_nested_ok", None, "Z\nA.X\nA.Y", null },
        // Conversions don't chain: X -> A -> B is not implicit.
        { "p02_transitive_conv", ["CS0029"], null, null },
        // Type patterns don't look inside a nested union.
        { "p03_lookthrough_pattern", ["CS8121"], null, null },
        { "p04_lookthrough_is", ["CS8121"], null, null },
        // `A { Value: X }` matches into a nested union and exhaustiveness is tracked through it.
        { "p05_nested_property_pattern", None, "A.X", null },
        { "p05b_nested_property_missing", ["CS8509"], "", "SwitchExpressionException" },
        // No union-to-union conversion even when the target's cases are a superset.
        { "p06_widen_A_to_C", ["CS0029"], null, null },
        { "p07_widen_manual", None, "Y { }", null },
        // No narrowing cast.
        { "p08_narrow_cast", ["CS0030"], null, null },
        // A switch statement is never checked for exhaustiveness; only the switch expression warns.
        { "p09_switch_statement_missing", ["CS8509"], "statement fell through silently", "SwitchExpressionException" },
        // default(union) holds a null Value and a switch over it throws at run time.
        { "p10_default", ["CS8655"], "True\nSwitchExpressionException\nTrue", null },
        // A generic union over two identical type arguments has ambiguous conversions.
        { "p11_generic_same_type", ["CS0457"], null, null },
        { "p12_generic_open_conversion", None, "5", null },
        // `return x;` converts inside async methods; Task<A> does not convert to Task<B>.
        { "p13_async", None, "Z { }\nA\nA", null },
        { "p14_task_variance", ["CS0029"], null, null },
        // Unions implement interfaces, and IUnion supports helpers generic over any union.
        { "p15_interfaces_iunion", None,
          "True True\nFalse False\nnot_found\nretry 00:00:01\nTimeout { RetryAfter = 00:00:01, Code = timeout }", null },
        // A Result<T, E> of Ok<T>/Err<E> wrappers with user-defined implicit operators.
        { "p16_result_wrapper", None, "ok Order { Id = 1 }\noos sku\ncnf 7", null },
        { "p17_result_wrapper_direct_case", ["CS0029"], null, null },
        { "p18_result_wrapper_missing_case", ["CS8509"], "ok", null },
        // A flat union with success as a case, chained with an early return.
        { "p19_flat_with_success", None, "Order { Id = 1 }", null },
        // Caller-info attributes on case records record where the error was created; the values
        // survive union conversion, nesting and widening, and break record equality unless
        // Equals is written by hand.
        { "p21_caller_info", None, "404 missing GetUser:24\n504 SELECT users GetUser p21_caller_info.cs:25\nTrue\nFalse", null },
        // A user-defined implicit operator on the target union widens another union at `return`,
        // in async methods and at assignment, and its switch stays exhaustiveness-checked.
        { "p22_implicit_widen", None, "UserNotFound { Id = x }\nTrue\nUserNotFound { Id = x }\nUserNotFound { Id = x }", null },
        { "p22b_implicit_widen_missing_case", ["CS8509"], "UserNotFound { Id = x }\nTrue\nUserNotFound { Id = x }\nUserNotFound { Id = x }", null },
        // An explicit operator widens only where the call site writes the cast; leaving the cast
        // off does not compile.
        { "p23_explicit_widen", None, "UserNotFound { Id = x }\nTrue\nUserNotFound { Id = x }\nUserNotFound { Id = x }", null },
        { "p23b_explicit_widen_no_cast", ["CS0266"], null, null },
    };

    [Theory]
    [MemberData(nameof(Probes))]
    public void Probe_behaves_as_documented(string probe, string[] diagnostics, string? output, string? exception)
    {
        var result = ProbeCompiler.CompileAndRun(probe);

        Assert.Equal(diagnostics.Order(), result.DiagnosticIds);
        Assert.Equal(output is not null, result.Compiled);
        if (output is not null)
        {
            Assert.Equal(output, result.Output.ReplaceLineEndings("\n"));
            Assert.Equal(exception, result.ExceptionType);
        }
    }

    [Fact]
    public void Value_type_case_is_boxed()
    {
        var result = ProbeCompiler.CompileAndRun("p20_value_type_case");

        Assert.True(result.Compiled);
        var bytesPerIteration = int.Parse(result.Output.Split('~')[1]);
        Assert.InRange(bytesPerIteration, 16, 64);
    }
}
