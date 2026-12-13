# Error handling with unions

An operation that can fail in ways its caller can act on returns those failures as values: a union
of its success type, its domain errors, and `Failure`, a union of infrastructure failures such as
timeouts and unavailable dependencies. Only bugs, process-fatal conditions and cancellation throw.
The compiler then checks that every caller handles every outcome.

Each section below shows a bad way and a good way to handle one kind of error. The good code follows
[`src/ErrorHandling.Patterns`](../src/ErrorHandling.Patterns), tested in
[`tests/ErrorHandling.Patterns.Tests`](../tests/ErrorHandling.Patterns.Tests); the examples use a small
user store only to have something concrete to fail. Why errors are handled this way is in the
[error-handling philosophy](error-handling-philosophy.md), which wins where this page disagrees. How
unions themselves behave, including the numbered findings cited below, is in the
[unions reference](unions.md).

## 1. Return expected failures; don't throw them

Bad:

```csharp
public async Task<User> GetUser(string id, CancellationToken ct) =>
    await db.Find(id, ct) ?? throw new UserNotFoundException(id);
```

Nothing in the signature says the user may be missing. A caller who forgets the `catch` compiles
fine and fails in production, and a caller who remembers it has to know the exception type from
reading the implementation.

Good:

```csharp
public union GetUserResult(User, UserNotFound, Failure);

public async Task<GetUserResult> GetUser(string id, CancellationToken ct)
{
    var user = await db.Find(id, ct);
    if (user is null)
    {
        return new UserNotFound(id);
    }

    return user;
}
```

The signature lists every outcome, and a caller's switch that skips `UserNotFound` does not compile.
Each error is a record implementing `IError` (a `Code` and a `Message`); one worth retrying
implements `ITransient`, which adds `RetryAfter`
([`Errors.cs`](../src/ErrorHandling.Patterns/Errors/Errors.cs)).

## 2. Throw for bugs; don't return them

Bad:

```csharp
return response.StatusCode switch
{
    HttpStatusCode.NotFound => new UserNotFound(id),
    _ => (Failure)new Unavailable(Dependency),
};
```

A 400 means our request is malformed. Reporting it as `Unavailable` tells callers to retry a request
that can never succeed, and hides the bug behind a failure that looks like the other service's fault.

Good:

```csharp
var status => throw new InvalidOperationException($"{Dependency} returned {(int)status} for user {id}"),
```

A value is for an outcome some caller can act on. A response the API never documents means the
client is wrong, and no caller can fix that
([`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs)).

## 3. Convert exceptions narrowly, in the adapter

Bad:

```csharp
try
{
    using var response = await http.GetAsync($"users/{id}", ct);
    // …
}
catch (Exception)
{
    return (Failure)new Unavailable(Dependency);
}
```

This turns a `NullReferenceException` in our own code, a JSON bug and the caller's cancellation all
into "the users API is down".

Good:

```csharp
catch (HttpRequestException e) when (e.StatusCode is null)
{
    // No response at all: DNS, refused connection, reset.
    return (Failure)new Unavailable(Dependency);
}
catch (TaskCanceledException) when (!ct.IsCancellationRequested)
{
    // HttpClient.Timeout surfaces as a cancellation the caller did not request.
    return (Failure)new TimedOut($"GET {Dependency}/users");
}
```

Each filter names exactly what it converts, and everything else keeps propagating. Only the adapter
around code we don't own catches at all. A subprocess needs even less: it reports failure through its
exit code, so [`ProcessRunner.cs`](../src/ErrorHandling.Patterns/Boundaries/ProcessRunner.cs) catches
only the `Win32Exception` for a binary that won't start.

## 4. Let cancellation throw

Bad:

```csharp
catch (OperationCanceledException)
{
    return (Failure)new TimedOut("GET users");
}
```

The caller asked to stop, and gets back a transient failure that a retry policy will happily retry.

Good: filter on the caller's token, as in section 3, so only a timeout the caller did not request
becomes `TimedOut`. Cancellation stays an exception because ASP.NET Core, hosted services, Polly and
every awaited BCL API signal it by throwing.

## 5. Handle every case that matters; discard only by decision

Bad:

```csharp
return result switch
{
    User u => TypedResults.Ok(u),
    UserNotFound e => Problem(StatusCodes.Status404NotFound, e),
    _ => Problem(StatusCodes.Status500InternalServerError),
};
```

Every error here needs its own response, yet when `EmailTaken` joins the union it silently becomes a
500. The `_` arm switched off the check that would have flagged it. A `switch` statement does the
same, because the compiler never checks it for exhaustiveness (unions finding 8).

Good:

```csharp
return result switch
{
    User user => TypedResults.Ok(user),
    UserNotFound e => Problem(StatusCodes.Status404NotFound, e),
    EmailTaken e => Problem(StatusCodes.Status409Conflict, e),
    Failure f => f.ToHttp(),
};
```

A switch expression with one arm per case. [`Directory.Build.props`](../Directory.Build.props) makes
a missed case a build error, so adding a case lists every place that must decide what it means.

A discard arm is right where every unlisted case, including ones added later, needs no handling, and
the same holds for taking the success case with `is` and doing nothing otherwise:

```csharp
if (await cache.Lookup(id, ct) is User user)
{
    Warm(user);   // a failed lookup just means nothing to warm
}
```

## 6. Pass errors up with a widening switch

Bad:

```csharp
var got = await store.GetUser(id, ct);
var user = got.Expect<User>();   // throws UnhandledErrorException for UserNotFound
```

The service turns an outcome its caller could handle into an exception, and the endpoint above it
answers 500 instead of 404.

Good:

```csharp
var got = await store.GetUser(id, ct);
if (got is not User user)
{
    return Widen(got);
}

static ChangeEmailResult Widen(GetUserResult result) => result switch
{
    User u => u,
    UserNotFound e => e,
    Failure f => f,
};
```

No union converts to another (unions finding 5), so passing a callee's errors to a caller takes a
switch. All of `Failure` passes in one arm, and the switch stops compiling when the callee gains a
case the caller lacks ([`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs)). In async code,
await before widening, since `Task<A>` never converts to `Task<B>`.

## 7. Reach into `Failure` deliberately

Failures sit one level down, inside `Failure`. Each is still its own type, but code that forgets the
nesting goes wrong.

Bad:

```csharp
if (result.Value is ITransient) { … }       // always false: Value holds the Failure, not the TimedOut
var text = result switch { TimedOut t => … }; // error CS8121: Value never holds a TimedOut directly
return new TimedOut("GET users");            // error CS0029: conversions don't chain
```

Good:

```csharp
if (result.IsTransient) { … }                    // the extension looks inside nested unions
var text = result switch { Failure { Value: TimedOut t } => …, … };
return (Failure)new TimedOut("GET users");
```

The `IsTransient`, `RetryAfter` and `Error` extension members work on every union and unwrap
`Failure` for you ([`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs)).
Matching a specific failure still takes the `Failure { Value: … }` pattern, and the compiler checks
exhaustiveness through it (unions findings 2–4).

## 8. Map unions to responses at the HTTP edge

Bad:

```csharp
app.MapGet("/users/{id}", (string id, IUserStore store, CancellationToken ct) => store.GetUser(id, ct));
```

ASP.NET Core serializes whichever case the union holds, with status 200, so a missing user reaches
the client as a successful response with an error body.

Good:

```csharp
app.MapGet("/users/{id}", async (string id, IUserStore store, CancellationToken ct) =>
    (await store.GetUser(id, ct)).ToHttp());
```

`ToHttp` is the exhaustive switch from section 5. `Failure` maps once for every endpoint: `TimedOut`
to 504, `Unavailable` to 503, and `Unauthorized` to 502, since a dependency rejecting our credentials
is not the caller's fault ([`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs)).

## 9. Retry transient values, not exceptions

Bad:

```csharp
new ResiliencePipelineBuilder<GetUserResult>()
    .AddRetry(new RetryStrategyOptions<GetUserResult>())
    .Build();
```

Polly's default retries every exception except `OperationCanceledException` and no result value. So
it retries our bugs, and never retries a `TimedOut` returned as a value.

Good:

```csharp
ShouldHandle = new PredicateBuilder<TUnion>().HandleResult(result => result.IsTransient),
DelayGenerator = args => ValueTask.FromResult(
    args.Outcome.Exception is null ? args.Outcome.Result!.RetryAfter : null),
```

One pipeline serves every union: it retries while the result is `ITransient`, waits for the error's
`RetryAfter` when it has one, and lets exceptions through
([`RetryPipelines.cs`](../src/ErrorHandling.Patterns/Consumers/RetryPipelines.cs)). A queue worker
decides the same way: success acks, a domain error dead-letters because redelivery cannot change it,
and a transient failure retries
([`MessageDispositions.cs`](../src/ErrorHandling.Patterns/Consumers/MessageDispositions.cs)).

## 10. Escalate only where nothing can act

Section 6's bad example is `Expect<T>()` called too low. At startup, or at the top of a one-shot
command, there is no caller left to act, and escalating is right:

```csharp
var config = (await LoadConfig(ct)).Expect<AppConfig>();   // throws UnhandledErrorException with the error
```

## 11. Report every validation problem at once

Bad:

```csharp
if (string.IsNullOrWhiteSpace(id)) return new Invalid("id is required");
if (string.IsNullOrWhiteSpace(email)) return new Invalid("email is required");
```

The user fixes one field, resubmits, and only then learns about the next.

Good:

```csharp
var errors = new List<FieldError>();
if (string.IsNullOrWhiteSpace(id)) errors.Add(new FieldError("id", "is required"));
if (string.IsNullOrWhiteSpace(email)) errors.Add(new FieldError("email", "is required"));
return errors.Count == 0 ? new NewUser(id!, email!) : new Invalid(errors);
```

([`Validation.cs`](../src/ErrorHandling.Patterns/Validation/Validation.cs))

## 12. Guard against default unions

Bad:

```csharp
private GetUserResult _cached;   // default: holds no case at all

var text = _cached switch { User u => …, UserNotFound e => …, Failure f => … };   // throws at run time
```

A union is a struct, so a field, an array element or a deserialized payload can hold
`default(GetUserResult)`, which holds no case. The compiler does not warn, and the exhaustive switch
throws `SwitchExpressionException` (unions finding 9).

Good:

```csharp
var text = _cached.EnsureInitialized() switch { … };   // throws InvalidOperationException naming the union
```

Call `EnsureInitialized()` wherever a default can enter, so the failure names the problem.

## 13. Choose failure granularity per context

How failures are grouped is chosen where they are used, never fixed for the whole system. Each
option is in [`Granularity.cs`](../src/ErrorHandling.Patterns/Granularity/Granularity.cs).

One `Failure` union, as this page uses, fits where callers do not tell failures apart. It passes every
failure up in one arm, but a switch must list failures an operation cannot produce, such as
`Unauthorized` for a subprocess:

```csharp
public union Failure(TimedOut, Unavailable, Unauthorized);
public union GetUserResult(User, UserNotFound, Failure);
```

One failure union per kind of dependency keeps propagation at one arm and lists only failures that
can happen; an operation calling two kinds of dependency carries both:

```csharp
public union DbFailure(TimedOut, Unavailable, Deadlock);
public union GetUserResult(User, UserNotFound, DbFailure);
```

Making every failure a direct case removes the nesting, so matching and returning are as plain as for
domain errors, but every widening switch needs an arm per failure:

```csharp
public union GetUserResult(User, UserNotFound, TimedOut, Unavailable, Deadlock);
```

## 14. `Result<T, E>`: avoid as the general return type

A generic `Result<T, E>` with `Ok<T>` and `Err<E>` cases works in C# 15
([`Result.cs`](../src/ErrorHandling.Patterns/ResultWrapper/Result.cs)), but as the return type of
every operation it costs more than it gives.

Bad, as the general type:

```csharp
public Result<User, GetUserError> Find(string id) =>
    users.TryGetValue(id, out var user) ? user : (GetUserError)new UserNotFound(id);

var text = Find(id) switch
{
    Ok<User>(var u) => …,
    Err<GetUserError>(UserNotFound e) => …,
    Err<GetUserError>(Failure f) => …,
};
```

Every error, domain errors included, sits one level down: each return needs a cast and each match
goes two levels deep. Its selling point, chaining with `Bind`, needs one error type, so steps with
different errors go through `MapError` first, which is the same widening switch as section 6.
Retries, HTTP mapping and workers already read errors through `IError` and the union extensions, so
nothing here needs what a `Result` adds.

Good, as a local helper: a long pipeline of steps that share one error type, such as a parser, where
`Bind` replaces a run of early returns:

```csharp
Parse(text).Bind(Normalize).Bind(Validate).Bind(Resolve)
```

## 15. Open questions

1. **Error payload:** whether `Code` and `Message` are enough, or errors carry structured context for
   logs and ProblemDetails.
2. **Enforcing switch expressions:** banning `switch` statements over unions needs an analyzer.

## Reference

| Practice | Section | Code |
|---|---|---|
| Return expected failures as union cases | [1](#1-return-expected-failures-dont-throw-them) | [`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs) |
| Throw for undocumented responses and other bugs | [2](#2-throw-for-bugs-dont-return-them) | [`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs) |
| Catch with filters, only in adapters | [3](#3-convert-exceptions-narrowly-in-the-adapter) | [`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs), [`ProcessRunner.cs`](../src/ErrorHandling.Patterns/Boundaries/ProcessRunner.cs) |
| Let cancellation throw | [4](#4-let-cancellation-throw) | [`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs) |
| Exhaustive switch expressions; `_` only by decision | [5](#5-handle-every-case-that-matters-discard-only-by-decision) | [`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs) |
| Early return plus a widening switch | [6](#6-pass-errors-up-with-a-widening-switch) | [`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs) |
| `IsTransient`, `Failure { Value: … }`, `(Failure)` casts | [7](#7-reach-into-failure-deliberately) | [`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs) |
| Map to `IResult` at the endpoint | [8](#8-map-unions-to-responses-at-the-http-edge) | [`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs) |
| Retry on `ITransient` values only | [9](#9-retry-transient-values-not-exceptions) | [`RetryPipelines.cs`](../src/ErrorHandling.Patterns/Consumers/RetryPipelines.cs), [`MessageDispositions.cs`](../src/ErrorHandling.Patterns/Consumers/MessageDispositions.cs) |
| `Expect<T>()` only at the top | [10](#10-escalate-only-where-nothing-can-act) | [`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs) |
| Collect every validation problem | [11](#11-report-every-validation-problem-at-once) | [`Validation.cs`](../src/ErrorHandling.Patterns/Validation/Validation.cs) |
| `EnsureInitialized()` where defaults enter | [12](#12-guard-against-default-unions) | [`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs) |
