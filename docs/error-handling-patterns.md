# Error-handling patterns

Errors a caller can handle are union values; code throws only when nothing can handle the error.
This page lists the patterns for doing that, each with a verdict and working code in
[`src/ErrorHandling.Patterns`](../src/ErrorHandling.Patterns), exercised by
[`tests/ErrorHandling.Patterns.Tests`](../tests/ErrorHandling.Patterns.Tests). How unions themselves
behave, and the findings cited below, are in the [unions reference](unions.md).

Verdicts: **adopt** is the default for new code, **avoid** has a better alternative here, and
**open** needs a decision.

## 1. Scope

1. The code lives in one repository with one root solution. Its assemblies are consumed only by
   each other, so a union gaining a case may break the build; that is the desired outcome.
2. The patterns are general-purpose and serve REST APIs, background workers, code that launches
   subprocesses, and retries through Polly. The examples use a small user store only to have
   something concrete to fail.

## 2. What is a value and what is thrown

| Category | Examples | Handling |
|---|---|---|
| Domain or business failure | not found, conflict, validation, rule violated | Value |
| Transient infrastructure failure | timeout, 503, connection reset, lock contention | Value, so Polly can retry on it |
| Permanent infrastructure failure | 401 from a downstream service, missing binary, bad runtime config | Value at the adapter, usually escalated by the caller |
| Bug or broken invariant | null where none is possible, an impossible state, an unexpected response | Thrown |
| Process-fatal condition | out of memory, stack overflow, missing startup config | Thrown, or fail fast |
| Cancellation | `OperationCanceledException` | Thrown |

Cancellation stays an exception because ASP.NET Core, hosted services, Polly and every awaited BCL
API signal it by throwing; converting it to a value would mean catching it at every await.

## 3. Shaping results

### 3.1 Flat result union per operation: adopt

Each operation returns one union whose cases are its success type, its domain errors and a shared
`Failure` ([`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs)):

```csharp
public union GetUserResult(User, UserNotFound, Failure);
public union ChangeEmailResult(User, UserNotFound, EmailTaken, Failure);
```

The signature lists every outcome, a caller matches one level deep, and a new case breaks every
switch that misses it.

### 3.2 `Result<T, E>` wrapper: avoid as a general type

A generic `Result<T, E>(Ok<T>, Err<E>)` over a per-operation error union
([`Result.cs`](../src/ErrorHandling.Patterns/ResultWrapper/Result.cs)) works, with user-defined
implicit operators so `return user;` compiles. Against the flat union:

| | Flat union | `Result<T, E>` |
|---|---|---|
| Matching | `UserNotFound e => …` | `Err<GetUserError>(UserNotFound e) => …` |
| Returning an error | `return new UserNotFound(id);` | `return (GetUserError)new UserNotFound(id);` (unions finding 14) |
| Declaring | one union per operation | wrapper records `Ok<T>`/`Err<E>`, since `union R<T, E>(T, E)` is ambiguous when `T` and `E` coincide (unions finding 10), plus an error union per operation |
| Cross-cutting checks | `IUnion` extensions below | same, or `is Err<E>` |
| `Bind` / `Map` | not expressible | expressible, but `Bind` needs one error type, so each step's errors go through `MapError` first |
| Widening between operations | a switch | a switch inside `MapError` |
| Readability for C# developers | ordinary pattern matching | a functional idiom that divides C# developers |

As the general return type, a `Result` costs more than it gives:

1. Its selling point, chaining with `Bind`, saves nothing once steps have different errors, which
   is the usual case: `MapError` is the same widening switch the flat union needs, so
   `ResultExample.ChangeEmail` is no shorter than `UserService.ChangeEmail`.
2. A `Result` is itself a union nested in a union, so every error return needs a cast and every
   match goes two levels deep.
3. Everything generic it would enable already works on flat unions: Polly, HTTP mapping, worker
   dispositions and escalation read errors through the `IUnion` extensions, because error cases
   implement `IError` and success cases do not. Only a generic `Bind`/`Map` over "the success case"
   needs it, and no pattern here does.

A `Result` earns its place in one situation: a long pipeline of fallible steps that share one error
type, such as a parser or a validation chain, where `Bind` replaces a run of early returns. Write it
as a helper local to that pipeline rather than a repository-wide type.

### 3.3 Error granularity: open

The same lookup at three granularities is in
[`Granularity.cs`](../src/ErrorHandling.Patterns/Granularity/Granularity.cs):

| | Precise | Hybrid | Shared |
|---|---|---|---|
| Shape | every error kind is a case | domain cases plus one `Failure` case | `union GetUser(User, AppError)` |
| Widening | one arm per case, at every boundary | one arm per domain case plus `Failure f => f` | none |
| Caller precision | exact | exact for domain errors, `Failure` as a whole otherwise | must handle every application error, including impossible ones |
| Adding an infrastructure error | edits every union and widening switch | edits `Failure` and its few consumers | edits `AppError` and every exhaustive match on it |

The hybrid is the leading option: domain errors are what callers branch on, so mapping them is real
work, while infrastructure failures mostly pass upward. The rest of this page uses it.

### 3.4 Error contracts: adopt

Every error case is a record implementing `IError` (`Code`, `Message`); a retryable one implements
`ITransient`, which adds `RetryAfter`. `Failure` is a union of the shared infrastructure cases
([`Errors.cs`](../src/ErrorHandling.Patterns/Errors/Errors.cs)). The interfaces are what code generic
over every union reads.

## 4. Working with results

### 4.1 Union extension members: adopt

C# 14 extension members on any `IUnion` answer cross-cutting questions without knowing a union's
cases: `IsError`, `Error`, `IsTransient`, `RetryAfter`, `IsDefault`, `EnsureInitialized()` and
`Expect<T>()` ([`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs)).

Two traps the file handles:

1. A nested union is stored boxed in its parent's `Value`, so `result.Value is ITransient` is false
   for a `GetUserResult` holding `Failure(TimedOut)`. The extensions unwrap nested unions first.
2. A generic method inside a generic extension block needs the block's type parameter spelled out
   whenever its own is: `result.Expect<GetUserResult, User>()`. `Expect<T>` therefore lives in a
   non-generic `extension(IUnion)` block, which boxes the union.

### 4.2 Propagation by early return: adopt

```csharp
var got = await store.GetUser(id, ct);
if (got is not User user)
{
    return Widen(got);
}
```

`Widen` is an exhaustive switch from the callee's union to the caller's
([`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs)), since no union converts to another
(unions finding 5). It stops compiling when the callee gains a case the caller lacks. When the two
unions have different success types, the source's success arm is unreachable after the `is not`
test and throws `UnreachableException`.

### 4.3 Async: adopt as is

`Task<TUnion>` and `ValueTask<TUnion>` need no helpers: `return x;` in an async method converts `x`
to the union. `Task<A>` never converts to `Task<B>`, so await before widening.

## 5. Boundaries

### 5.1 Adapters turn exceptions into values: adopt

An adapter around code we don't own is the one place its exceptions become values, each through a
catch filter that names exactly what it converts
([`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs)):

1. A status the API documents becomes a case: 404 `UserNotFound`, 401/403 `Unauthorized`,
   429/503/5xx `Unavailable` carrying `Retry-After`.
2. `HttpRequestException` with no status (refused, reset, DNS) becomes `Unavailable`.
3. `TaskCanceledException` while the caller's token is not cancelled is `HttpClient.Timeout`, and
   becomes `TimedOut`.
4. A status the API does not document is a bug in the client and throws, as does the caller's
   cancellation.

[`ProcessRunner.cs`](../src/ErrorHandling.Patterns/Boundaries/ProcessRunner.cs) does the same for a
subprocess, which already reports failure as data: a non-zero exit is `ExitedWithError` with
stderr, a missing binary (`Win32Exception`) is `CouldNotStart`, and the runner's own deadline is
`ProcessTimedOut`. The caller's cancellation kills the process tree and rethrows.

### 5.2 Escalation with `Expect<T>()`: adopt at the top only

Where nothing can handle an error, such as startup or a one-shot CLI command,
`result.Expect<User>()` returns the success case or throws `UnhandledErrorException` carrying the
`IError`. Anywhere a caller could still act, match instead.

## 6. Consumers

### 6.1 Polly retries on values: adopt

`RetryPipelines.RetryTransient<TUnion>()`
([`RetryPipelines.cs`](../src/ErrorHandling.Patterns/Consumers/RetryPipelines.cs)) builds one
pipeline for any union: `ShouldHandle` is `HandleResult(r => r.IsTransient)` and the delay honors
`RetryAfter`, falling back to exponential backoff. It does not retry exceptions, which here are bugs
or cancellation.

### 6.2 HTTP mapping per endpoint: adopt

Each result union maps to an `IResult` with an exhaustive switch, and `Failure` maps once for every
endpoint: `TimedOut` 504, `Unavailable` 503, `Unauthorized` 502, since a dependency rejecting our
credentials is not the caller's fault
([`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs)). Errors become
ProblemDetails with the error's `Code` as an extension.

Never return a result union from an endpoint directly. ASP.NET Core serializes only the active case,
with status 200, so an error would reach the client as a success.

### 6.3 Worker dispositions: adopt

A queue worker turns a result into a `Disposition(Ack, RetryLater, DeadLetter)`
([`MessageDispositions.cs`](../src/ErrorHandling.Patterns/Consumers/MessageDispositions.cs)):
success acks, a domain error dead-letters because redelivery cannot change it, and a transient
`Failure` retries after its `RetryAfter`.

## 7. Inputs and defaults

### 7.1 Validation collects every problem: adopt

Input validation returns `ValidateResult(NewUser, Invalid)`, where `Invalid` lists every
`FieldError` found rather than the first
([`Validation.cs`](../src/ErrorHandling.Patterns/Validation/Validation.cs)).

### 7.2 Default-union guards: adopt at entry points

`default(TUnion)` holds no case, and an exhaustive switch over it throws `SwitchExpressionException`
without any compiler warning (unions finding 9). Call `EnsureInitialized()` where a default can
enter: a field, an array element, a deserialized payload.

## 8. Open questions

1. **Error granularity.** Hybrid, precise or shared, as compared in [3.3](#33-error-granularity-open).
2. **Error payload.** Whether `Code` and `Message` are enough or cases carry structured context
   for logs and ProblemDetails.
3. **Switch-statement ban.** Switch statements over unions are never checked for exhaustiveness
   (unions finding 8); enforcing a ban needs an analyzer.
