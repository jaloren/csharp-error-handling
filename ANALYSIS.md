# Errors as values with C# 15 unions

Errors a caller can handle are union values; code throws only when nothing can handle the error.
Every claim below about compiler behavior is pinned by a probe in
[`tests/UnionSemantics.Tests/Probes`](tests/UnionSemantics.Tests/Probes) (see
[Running the probes](#running-the-probes)).

## Scope

1. The code lives in one repository with one root solution. Its assemblies are consumed only by
   each other, so a union gaining a case may break the build; that is the desired outcome.
2. The design is general-purpose and must serve REST APIs, background workers, code that launches
   subprocesses, and retries through Polly.

## What is a value and what is thrown

| Category | Examples | Handling |
|---|---|---|
| Domain or business failure | not found, conflict, validation, rule violated | Value |
| Transient infrastructure failure | timeout, 503, connection reset, lock contention | Value, so Polly can retry on it |
| Permanent infrastructure failure | 401 from a downstream service, missing binary, bad runtime config | Value at the adapter, usually escalated by the caller |
| Bug or broken invariant | null where none is possible, an impossible state | Thrown |
| Process-fatal condition | out of memory, stack overflow, missing startup config | Thrown, or fail fast |
| Cancellation | `OperationCanceledException` | Thrown |

Cancellation stays an exception because ASP.NET Core, hosted services, Polly and every awaited
BCL API signal it by throwing; converting it to a value would mean catching it at every await.

Polly v8 retries on returned values as well as exceptions
(`ShouldHandle = new PredicateBuilder<TResult>().HandleResult(r => ...)`). A subprocess reports
failure through its exit code, stderr and timeouts; only a failure to start (`Win32Exception`),
which the adapter converts, or cancellation arrives as an exception.

## How C# 15 unions behave

A declaration such as `public union Pet(Cat, Dog);` lowers to a struct marked `[Union]` that
implements `System.Runtime.CompilerServices.IUnion`, has one constructor per case type, and stores
the case in `object? Value`. Unions are enabled by default in SDK 11.0.100, with no `LangVersion`
setting.

The probes below use `union A(X, Y); union B(A, Z); union C(X, Y, Z);`.

| # | Behavior | Probe |
|---|---|---|
| 1 | A case type converts implicitly to its union, and a union nested as a case works: `B b = a;` | p01 |
| 2 | Conversions do not chain through nesting: `B b = new X();` is CS0029; write `(A)new X()`. | p02 |
| 3 | Type patterns do not look inside a nested union: `b is X` and `b switch { X => … }` are CS8121. | p03, p04 |
| 4 | `A { Value: X }` matches into a nested union, and exhaustiveness is tracked through it: leaving out `A { Value: Y }` raises CS8509. | p05, p05b |
| 5 | No union converts to another union, even when its cases are a subset: `A` to `C` is CS0029. | p06 |
| 6 | Widening is a hand-written switch, `a switch { X x => x, Y y => y }`, which raises CS8509 when `A` gains a case. | p07 |
| 7 | No narrowing cast exists: `(A)c` is CS0030. | p08 |
| 8 | A `switch` statement gets no exhaustiveness check: a missing case falls through silently. Only switch expressions raise CS8509. | p09 |
| 9 | `default(C)` holds `Value == null`. The compiler warns (CS8655) only when flow analysis sees the default; a parameter, field or array element holding one gets no warning, and the switch throws `SwitchExpressionException`. | p10 |
| 10 | `union R<T, E>(T, E)` compiles, but `R<string, string> r = "a"` is ambiguous (CS0457). Inside generic code the conversion compiles. | p11, p12 |
| 11 | `return x;` in an `async Task<U>` method converts `x` to `U`. `Task<A>` does not convert to `Task<B>`. | p13, p14 |
| 12 | A union can implement an interface and declare members. A helper constrained `where U : IUnion` can test `u.Value is ITransient` on any union. | p15 |
| 13 | A `Result<T, E>(Ok<T>, Err<E>)` union with user-defined implicit operators accepts `return order;`, and `Err<E>(OutOfStock s)` matches into the nested error union with exact exhaustiveness. | p16, p18 |
| 14 | In that `Result`, `return new OutOfStock(…)` is CS0029: case to `E` to `Result` is two hops, so every error return needs a cast to `E`. | p17 |
| 15 | A value-type case is boxed on entry, about 25 bytes per `int`. Record cases are heap objects anyway. | p20 |

### Why unions behave this way

Most of these limits follow from one design choice: unions are a compiler-only feature with no
runtime support. A union is an ordinary named struct holding a single `object? Value`, and its
conversions are modeled on user-defined conversion operators
([LDM 2026-02-04](https://github.com/dotnet/csharplang/blob/main/meetings/2026/LDM-2026-02-04.md)).
The rest are C# rules that predate unions.

Tags: **[spec]** is stated in the
[feature specification](https://learn.microsoft.com/dotnet/csharp/language-reference/proposals/csharp-15.0/unions),
the LDM notes or by a language-team member; **[C# rule]** is an existing language or runtime rule;
**[inference]** is reasoning no source states.

1. **No chaining (findings 2 and 14).**
   - [spec] "A union conversion is not itself a standard implicit conversion. It may therefore
     not participate in a user-defined implicit conversion or another union conversion." A
     `Result`'s `implicit operator` is such a user-defined conversion, hence finding 14.
   - [C# rule] C# allows at most one user-defined conversion in a conversion chain.
   - [inference] Chaining would turn conversion lookup into a graph search, ambiguous when two
     paths reach the same type.
2. **No look-through for type patterns (finding 3).**
   - [spec] A type pattern on a union means `{ Value: T }` and is an error unless `T` is
     pattern-compatible with some case type. `B.Value` holds a boxed `A`, never an `X`, and `X` is
     compatible with neither `A` nor `Z`.
   - [spec] The LDM discussed flattening nested unions without reaching a decision
     ([LDM 2025-08-13](https://github.com/dotnet/csharplang/blob/main/meetings/2025/LDM-2025-08-13.md)).
   - [inference] Flattening would conflict with matching the nested union itself (an `A a =>` arm)
     and make a pattern's meaning depend on nesting depth.
3. **No union-to-union widening (finding 5).**
   - [spec] A union conversion exists only from a case type into its own union, and `A` and `C`
     are unrelated nominal structs. The LDM chose nominal unions partly so they need "no `is-a`
     relationship that would either leak through or need runtime support"
     ([LDM 2025-06-25](https://github.com/dotnet/csharplang/blob/main/meetings/2025/LDM-2025-06-25.md)).
   - [spec] A union-to-union conversion would be language-level only, so it could not convert
     `IEnumerable<A>` to `IEnumerable<C>`: "We have not yet defined any conversion rules between
     similar union types" (Matt Warren in
     [discussion #9663](https://github.com/dotnet/csharplang/discussions/9663), October 2025). A
     community reply there adds that structural subtyping without runtime support "doesn't play
     nicely across assemblies".
   - [spec] Subset-to-superset conversion is wanted but not designed: "It is absolutely _not_ off
     the table … we haven't focused on it yet" (Cyrus Najmabadi in #9663, June 2026).
4. **No narrowing cast (finding 7).**
   - [spec] "There are no explicit union conversions beyond the implicit union conversions." No
     reason is given.
   - [inference] A narrowing cast can fail and would have to throw, while
     `c switch { X x => (A)x, … }` narrows with a compile-time check. Conversions are built from the
     target union's constructors, and nothing on a union converts out of it.
5. **No exhaustiveness check on switch statements (finding 8).**
   - [C# rule] Switch statements were never checked for exhaustiveness, over enums or anything
     else, and the union spec does not mention them. A switch expression must produce a value, so
     an unmatched input has to throw, and CS8509 warns that the throw is reachable; a switch
     statement that matches nothing does nothing.
   - [inference] Checking switch statements would break code that omits cases on purpose.
6. **`default` slips past nullable analysis (finding 9).**
   - [C# rule] Every .NET struct has a zero-initialized default that the runtime produces for
     fields, array elements and `default(T)`.
   - [spec] `Value` "always evaluates to null or to a value of a case type. That is true even for
     the default value of the union type." Its null state is "not null" when every case type is
     non-nullable, which spares every switch a `null` arm and leaves `default` invisible to flow
     analysis, the same trade-off as `ImmutableArray<T>`.
   - [spec] Unions are structs for compactness: "Union values only contain a single field."
7. **Ambiguity when type arguments coincide (finding 10).**
   - [spec] Conversions come from the union's constructors, so `R<string, string>` has two
     `R(string)` constructors and the conversion is ambiguous.
   - [C# rule] Any generic type with `M(T)` and `M(E)` has the same ambiguity. Inside generic
     code `T` and `E` are distinct, so the conversion binds to the `T` constructor.
8. **No `Task<A>` to `Task<B>` (finding 11).**
   - [C# rule] .NET supports variance only on interfaces and delegates, and only over reference
     types. `Task<T>` is a class and a union is a struct.
9. **Boxing (finding 15).**
   - [spec] A union declaration "uses a single object reference for storing its `Value`", with the
     intent "to cover the vast majority of use cases quite nicely." A hand-written `[Union]` type
     with `HasValue` and `TryGetValue` can avoid boxing.
   - [inference] A non-boxing layout needs a field per value-type case, because the CLR forbids
     overlapping a reference field with value fields, so every union would grow with its largest
     cases.

## Shape of success and failure

A `Result<T, E>` whose `E` is a per-operation error union is itself a union nested in a union.
Both a flat union and a `Result` therefore pay the same widening cost at every call boundary where
the caller's cases differ from the callee's.

| | Flat union with success as a case | `Result<T, E>` with an error union |
|---|---|---|
| Declaration | `union PlaceOrderResult(Order, OutOfStock, CustomerNotFound)` | `union PlaceOrderError(OutOfStock, CustomerNotFound)` plus a shared `Result<T, E>(Ok<T>, Err<E>)` |
| Matching | one level: `OutOfStock e => …` | two levels: `Err<PlaceOrderError>(OutOfStock e) => …` |
| Returning an error | `return new OutOfStock(…);` | `return (PlaceOrderError)new OutOfStock(…);` (finding 14) |
| Generic "is it a failure / transient?" | `where U : IUnion` and marker interfaces on case records (finding 12) | same, or `is Err<E>` |
| Generic `Bind`/`Map` | not expressible: nothing marks which case is success | expressible |
| Widening between operations | hand-written switch | hand-written switch on `E` |
| Familiarity to C# developers | ordinary pattern matching | a functional idiom that divides the C# community |

The recommended shape is the flat union. Finding 12 gives it the cross-cutting checks that Polly,
HTTP mapping and worker retry decisions need, and the `Result` wrapper's remaining advantage,
generic `Bind`/`Map`, does not outweigh a second pattern level and a cast on every error return.

## Guardrails any design needs

1. `Directory.Build.props` sets `<WarningsAsErrors>CS8509;CS8655</WarningsAsErrors>`, so a missing
   case breaks the build.
2. Switch statements over a union are banned, since finding 8 shows they are never checked.
   Enforcing the ban needs an analyzer.
3. Code that can produce a `default` union (fields, arrays, generic `default`, deserialization)
   needs a plan, since finding 9 shows the compiler misses it.

## Open questions

1. **Error granularity.** Precise per-operation unions need a widening switch at every boundary,
   which grows with callers × callees. One shared error union needs no widening but forces
   callers to handle kinds that cannot occur. The leading option is a hybrid: precise domain cases
   plus one shared `Failure` union for infrastructure and cross-cutting kinds, embedded as a single
   case, as in `union PlaceOrderResult(Order, OutOfStock, CustomerNotFound, Failure)`. A `Failure`
   then propagates in one line, `if (r is Failure f) return f;`, and only domain cases need mapping.
2. **Chaining.** Early returns or helpers for a sequence of fallible calls.
3. **Async.** Whether `Task<U>` / `ValueTask<U>` needs any helpers.
4. **Exceptions from code we don't own.** Where BCL, EF, HttpClient and process exceptions become
   values.
5. **Error payload.** What each case carries: code, message, structured context.
6. **Performance.** Whether boxing of value-type cases matters anywhere.
7. **Prototype layout.** Which projects and tests demonstrate the design.

## Running the probes

In the dev shell (direnv or `nix develop`), run `dotnet test` at the repository root. Several
probes must fail to compile, so the test project excludes them from its own build;
`UnionSemanticsTests` compiles each in memory with Roslyn 5.12.0, the compiler SDK 11.0.100 ships,
asserts its diagnostic IDs, and runs each one that compiles to assert its output and any
exception. To run one probe: `dotnet test --filter "DisplayName~p02_transitive_conv"`.

## Further reading

1. [Union types reference](https://learn.microsoft.com/dotnet/csharp/language-reference/builtin-types/union)
2. [Explore union types in C# 15](https://devblogs.microsoft.com/dotnet/csharp-15-union-types/)
3. [Unions and closed hierarchies in ASP.NET Core](https://devblogs.microsoft.com/dotnet/unions-and-closed-hierarchies-in-aspnetcore/)
