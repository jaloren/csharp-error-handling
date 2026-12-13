# Error handling with unions

## 1. The approach

1. **An operation returns its errors.** Each operation returns a union of its success type, the
   domain errors a caller can act on, and `Failure`, a union of infrastructure failures such as
   timeouts and unavailable dependencies.
2. **Only three things throw:** bugs, process-fatal conditions, and cancellation.
3. **Exceptions become values in one place:** the adapter around code we don't own, such as
   `HttpClient` or a subprocess.
4. **Code that can't handle an error passes it up** with an early return.
5. **The edges handle every case.** HTTP endpoints, queue workers and retry policies switch over the
   union, and the compiler rejects a switch that misses a case.

Working code for everything here is in [`src/ErrorHandling.Patterns`](../src/ErrorHandling.Patterns),
with tests in [`tests/ErrorHandling.Patterns.Tests`](../tests/ErrorHandling.Patterns.Tests). The
examples use a small user store only to have something concrete to fail. How unions themselves
behave, including the numbered findings cited below, is in the [unions reference](unions.md).

## 2. One operation end to end

Changing a user's email crosses every layer:

```csharp
// The operation's outcomes (Users.cs)
public union Failure(TimedOut, Unavailable, Unauthorized);
public union GetUserResult(User, UserNotFound, Failure);
public union ChangeEmailResult(User, UserNotFound, EmailTaken, Failure);

// Adapter: HTTP responses and exceptions become values (HttpUserClient.cs)
HttpStatusCode.NotFound => new UserNotFound(id),
HttpStatusCode.ServiceUnavailable => (Failure)new Unavailable(Dependency, retryAfter),

// Service: pass up what it can't handle (UserService in Users.cs)
var got = await store.GetUser(id, ct);
if (got is not User user)
{
    return Widen(got);
}

// Edge: every case mapped to a response (HttpMapping.cs)
User u => TypedResults.Ok(u),
UserNotFound e => Problem(404, e),
EmailTaken e => Problem(409, e),
Failure f => f.ToHttp(),
```

If `ChangeEmailResult` gains a case, the HTTP mapping, the worker's disposition and every other
switch over it stop compiling until they handle it.

## 3. What throws

Domain errors and infrastructure failures are values. These throw:

1. **Bugs and broken invariants**, including a response an API never documented: the code is wrong,
   and no caller can fix it.
2. **Process-fatal conditions** such as out of memory or missing startup configuration.
3. **Cancellation.** ASP.NET Core, hosted services, Polly and every awaited BCL API signal it by
   throwing `OperationCanceledException`, so a value would mean catching it at every await.

## 4. Declaring errors

Each error is a record implementing `IError`, which gives it a `Code` and a `Message`. One that may
succeed on retry implements `ITransient`, which adds `RetryAfter`
([`Errors.cs`](../src/ErrorHandling.Patterns/Errors/Errors.cs)). Generic code such as the retry policy
reads errors through these interfaces, never through a union's specific cases.

Domain errors are direct cases of the operation's union, so they match and return plainly:

```csharp
UserNotFound e => …
return new UserNotFound(id);
```

Failures sit one level down inside `Failure`. Each is still its own type that a caller can switch on,
and the compiler checks exhaustiveness through the nesting, but matching and returning take more
syntax, since union conversions don't chain (unions findings 2–4):

```csharp
Failure { Value: TimedOut t } => …
return (Failure)new TimedOut("GET users");
```

## 5. Passing errors up

A union never converts to another union (unions finding 5), so passing a callee's errors to a
caller takes a widening switch:

```csharp
static ChangeEmailResult Widen(GetUserResult result) => result switch
{
    User u => u,
    UserNotFound e => e,
    Failure f => f,
};
```

All of `Failure` passes up in one arm. The switch stops compiling when the callee gains a case the
caller lacks, which is the point where someone must decide what that case means to the caller.

Async code needs nothing extra: `return x;` in an `async Task<TUnion>` method converts `x`. Await
before widening, since `Task<A>` never converts to `Task<B>`.

## 6. Adapters

An adapter converts exactly the exceptions it understands, each through a catch filter, and lets
everything else through
([`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs)):

1. A documented status becomes a case: 404 is `UserNotFound`, 401 and 403 are `Unauthorized`, and
   429, 503 and other 5xx are `Unavailable`, carrying `Retry-After`.
2. No response at all (refused, reset, DNS) is `Unavailable`.
3. `HttpClient.Timeout` surfaces as a `TaskCanceledException` while the caller's token is not
   cancelled, and becomes `TimedOut`.
4. An undocumented status throws, because the client and the API disagree. The caller's
   cancellation throws too.

A subprocess already reports failure as data
([`ProcessRunner.cs`](../src/ErrorHandling.Patterns/Boundaries/ProcessRunner.cs)): a non-zero exit is
`ExitedWithError` with stderr, a missing binary is `CouldNotStart`, and the runner's deadline is
`ProcessTimedOut`. Cancellation kills the process tree and rethrows.

## 7. The edges

1. **HTTP.** Each endpoint maps its union to a response with one switch, and `Failure` maps once
   for all endpoints: `TimedOut` to 504, `Unavailable` to 503, and `Unauthorized` to 502, since a
   dependency rejecting our credentials is not the caller's fault. Errors become ProblemDetails
   carrying their `Code` ([`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs)).
   Never return a union from an endpoint directly: ASP.NET Core serializes the active case with
   status 200, so an error reaches the client as a success.
2. **Retries.** One Polly pipeline serves every union: it retries while the result is `ITransient`,
   waits for `RetryAfter` when the error gives one, and never retries an exception
   ([`RetryPipelines.cs`](../src/ErrorHandling.Patterns/Consumers/RetryPipelines.cs)).
3. **Queue workers.** A result becomes `Ack`, `RetryLater` or `DeadLetter`: success acks, a domain
   error dead-letters because redelivery cannot change it, and a transient failure retries
   ([`MessageDispositions.cs`](../src/ErrorHandling.Patterns/Consumers/MessageDispositions.cs)).
4. **Nowhere to go.** At startup or in a one-shot command, `result.Expect<User>()` returns the success
   case or throws `UnhandledErrorException` with the error. Anywhere a caller could still act,
   switch instead.

## 8. Helpers and guards

Extension members on every union answer questions without knowing its cases: `IsError`, `Error`,
`IsTransient`, `RetryAfter`, `IsDefault`, `EnsureInitialized()` and `Expect<T>()`
([`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs)). They look inside
`Failure`, because `result.Value is ITransient` is false when the transient error sits in a nested
union.

The build and these helpers close the gaps the compiler leaves:

1. `Directory.Build.props` makes a switch expression that misses a case a build error.
2. A `switch` statement over a union is never checked for exhaustiveness (unions finding 8), so use
   switch expressions only.
3. `default(TUnion)` holds no case and slips past the compiler (unions finding 9). Call
   `EnsureInitialized()` where a default can enter: a field, an array element, a deserialized
   payload.

Input validation returns every problem at once: `Invalid` lists each `FieldError`
([`Validation.cs`](../src/ErrorHandling.Patterns/Validation/Validation.cs)).

## 9. Open: how fine-grained the failures are

Every failure kind can be switched on, so the question is how they are grouped. Each option is in
[`Granularity.cs`](../src/ErrorHandling.Patterns/Granularity/Granularity.cs).

1. **One `Failure` union (used on this page).** A single arm passes every failure up, but a switch
   must list failures an operation cannot produce, such as `Unauthorized` for a subprocess.
2. **One failure union per kind of dependency**, such as `HttpFailure` and `DbFailure`. Passing up
   stays one arm per failure union, and a switch lists only failures that can happen. An operation
   calling two kinds of dependency carries both.
3. **Every failure a direct case.** Matching and returning are as plain as for domain errors, but
   every widening switch needs an arm per failure, and a new failure kind edits every union it
   passes through.

A fourth option, one application-wide error union, needs no widening at all but forces every caller
to handle errors its operation can never return.

## 10. Alternative: a `Result<T, E>` type

A generic `Result<T, E>` with `Ok<T>` and `Err<E>` cases works in C# 15
([`Result.cs`](../src/ErrorHandling.Patterns/ResultWrapper/Result.cs)), but as the general return
type it costs more than it gives:

1. **Every error sits one level down.** Domain errors included, each return needs a cast,
   `return (GetUserError)new UserNotFound(id);`, and each match goes two levels deep,
   `Err<GetUserError>(UserNotFound e) =>`.
2. **`Bind` saves nothing.** Chaining needs one error type, so steps with different errors go
   through `MapError` first, which is the same widening switch a union per operation needs.
   `ResultExample.ChangeEmail` is no shorter than `UserService.ChangeEmail`.
3. **Its generic power is already there.** Retries, HTTP mapping and workers read errors through
   `IError` and the union extensions. Only a generic `Bind` or `Map` over the success case needs a
   `Result`, and nothing here does.
4. **It divides C# developers**, where a union per operation is plain pattern matching.

A `Result` earns its place in a long pipeline of steps that share one error type, such as a parser or
a validation chain, where `Bind` replaces a run of early returns. Write it as a helper local to that
pipeline.

## 11. Open questions

1. **Failure granularity**, as laid out in [9](#9-open-how-fine-grained-the-failures-are).
2. **Error payload:** whether `Code` and `Message` are enough, or errors carry structured context
   for logs and ProblemDetails.
3. **Enforcing switch expressions:** banning `switch` statements over unions needs an analyzer.
