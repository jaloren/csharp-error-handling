# Error-handling patterns

These patterns apply the [error-handling philosophy](error-handling-philosophy.md), which wins where
they disagree. An operation that can fail in ways its caller can act on returns those failures as
values, using the simplest mechanism that keeps them impossible to overlook. Only bugs,
process-fatal conditions and cancellation throw.

Each section below shows a bad way and a good way to handle one kind of error. When an operation can
fail in several ways its callers tell apart, the examples return a union; how to shape and work with
those is in [error handling with unions](union-error-handling.md). The good code follows
[`src/ErrorHandling.Patterns`](../src/ErrorHandling.Patterns), tested in
[`tests/ErrorHandling.Patterns.Tests`](../tests/ErrorHandling.Patterns.Tests); the examples use a small
user store only to have something concrete to fail.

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

The signature lists every outcome, including the database failing, and a caller that ignores
`UserNotFound` does not compile.

## 2. Pick the simplest mechanism that keeps failure visible

A union earns its ceremony when an operation can fail in several ways a caller tells apart. When
there is less to say, say less.

Bad:

```csharp
public sealed record CacheMiss;
public union CacheLookup(User, CacheMiss);   // a whole type to say "not there"
```

Good:

```csharp
public User? Find(string id);   // absence is the only outcome; nullable warnings are build errors here

if (cache.Find(id) is { } user) { … }
```

A synchronous operation with one way to fail, where the caller needs no reason, fits a try-method:

```csharp
if (!Port.TryParse(text, out var port))
{
    return new Invalid([new FieldError("port", "is not a port number")]);
}
```

A run of similar steps, where skipping the rest after a failure is harmless, fits an object that
remembers its first failure and reports it once:

```csharp
var report = new ReportWriter(stream);
report.WriteHeader(header);   // after a failure, later writes do nothing
report.WriteRows(rows);
report.WriteFooter(footer);
return report.Complete();     // Written, or the first WriteFailed
```

Reach for a union once a caller needs the reason, there is more than one way to fail, or the
operation is async.

## 3. Throw for bugs; don't return them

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

## 4. Convert exceptions narrowly, in the adapter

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

## 5. Let cancellation throw

Bad:

```csharp
catch (OperationCanceledException)
{
    return (Failure)new TimedOut("GET users");
}
```

The caller asked to stop, and gets back a transient failure that a retry policy will happily retry.

Good: filter on the caller's token, as in section 4, so only a timeout the caller did not request
becomes `TimedOut`. Cancellation stays an exception because ASP.NET Core, hosted services, Polly and
every awaited BCL API signal it by throwing.

## 6. Handle every outcome that matters; ignore one only by decision

Bad:

```csharp
var user = (await store.GetUser(id, ct)).Value as User;
Send(user!.Email);   // a missing user or a database failure becomes a NullReferenceException later
```

Good: when every outcome matters, handle each one, so a new outcome breaks the build until someone
decides what it means; for unions that is an exhaustive switch expression
([unions, section 2](union-error-handling.md#2-switch-with-expressions-and-discard-only-by-decision)).
When only success matters, say so in the code:

```csharp
if (await cache.Lookup(id, ct) is User user)
{
    Warm(user);   // a failed lookup just means nothing to warm
}
```

## 7. Handle errors where they happen

Bad:

```csharp
var cached = await cache.GetUser(id, ct);
if (cached is not User user)
{
    return Widen(cached);   // a cache outage becomes every caller's problem
}
```

This layer knows the cache is only a shortcut, so it is the one place that can decide a cache failure
doesn't matter. Passing it up makes every caller above learn about a cache it never asked for.

Good:

```csharp
var cached = await cache.GetUser(id, ct);
if (cached is User hit)
{
    return hit;
}

if (cached.Error is { } error)
{
    logger.LogWarning("User cache failed, reading the store: {Code} {Message}", error.Code, error.Message);
}

return await store.GetUser(id, ct);   // a miss or a cache failure both mean: ask the source of truth
```

The layer recovers, and records why where it decided, under its own logging category. When a layer
cannot recover, it can still restate the failure in its own terms so callers above see their
domain, not its dependencies:

```csharp
UserNotFound e => new RecipientUnknown(e.Id),   // a mailer's caller thinks in recipients, not users
```

## 8. Pass up only what this layer can't handle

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
    return Widen(got);   // the caller's union, same errors
}
```

Changing an email cannot proceed without the user and has no better answer than its caller, so it
returns the failure as a value
([unions, section 3](union-error-handling.md#3-widen-to-pass-errors-up)).

## 9. Map every outcome at the edge

At an HTTP endpoint, each outcome becomes a status code: not found 404, conflict 409, a timed-out
dependency 504, an unavailable one 503, and a dependency rejecting our credentials 502, since that is
not the caller's fault
([`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs)). Errors become
ProblemDetails carrying their `Code`.

Bad:

```csharp
app.MapGet("/users/{id}", (string id, IUserStore store, CancellationToken ct) => store.GetUser(id, ct));
```

Good:

```csharp
app.MapGet("/users/{id}", async (string id, IUserStore store, CancellationToken ct) =>
    (await store.GetUser(id, ct)).ToHttp());
```

Returning the result directly sends a missing user to the client as a 200
([unions, section 6](union-error-handling.md#6-never-return-a-union-from-an-endpoint)).

## 10. Retry transient values, not exceptions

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
RetryPipelines.RetryWhen<GetUserResult>(
    shouldRetry: result => result is Failure f && f.IsRetryable(),
    retryAfter: result => result is Failure f ? f.RetryAfter() : null,
    maxRetries: 3,
    delay: TimeSpan.FromMilliseconds(200));
```

The pipeline retries only results the caller says are worth another attempt, waits as long as the
failure asks when it says, and lets exceptions through
([`RetryPipelines.cs`](../src/ErrorHandling.Patterns/Consumers/RetryPipelines.cs)). Which failures are
worth retrying is an exhaustive switch over `Failure`, so a new kind of failure does not compile until
someone decides ([`Errors.cs`](../src/ErrorHandling.Patterns/Errors/Errors.cs)). A queue worker
decides the same way: success acks, a domain error dead-letters because redelivery cannot change it,
and a retryable failure retries
([`MessageDispositions.cs`](../src/ErrorHandling.Patterns/Consumers/MessageDispositions.cs)).

## 11. Keep the system running

A bug in one request or message is reported and contained, and everything else keeps working.

Bad:

```csharp
while (!ct.IsCancellationRequested)
{
    var message = await queue.Receive(ct);
    var result = await handler.Handle(message, ct);   // one bug ends the loop, and the worker with it
    await queue.Settle(message, MessageDispositions.Decide(result), ct);
}
```

Good:

```csharp
while (!ct.IsCancellationRequested)
{
    var message = await queue.Receive(ct);
    try
    {
        var result = await handler.Handle(message, ct);
        await queue.Settle(message, MessageDispositions.Decide(result), ct);
    }
    catch (Exception e) when (e is not OperationCanceledException)
    {
        logger.LogError(e, "Bug handling message {MessageId}", message.Id);
        await queue.Settle(message, new DeadLetter("unhandled exception"), ct);
    }
}
```

The worker's loop is the boundary, like ASP.NET Core's exception handling for a request: it reports
the bug, fails that one message, and moves on. Containment is only safe if the failed message left
no shared state half-changed, so build a change to shared data completely, then publish it in one
step:

```csharp
// Bad: a throw halfway through leaves the index partly updated for every later request
foreach (var user in changed) _index[user.Id] = user;

// Good: build the new index, then swap it in at once
var next = _index.SetItems(changed.Select(u => KeyValuePair.Create(u.Id, u)));   // ImmutableDictionary
Volatile.Write(ref _index, next);
```

## 12. Escalate only where nothing can act

Section 8's bad example is `Expect<T>()` called too low. At startup, or at the top of a one-shot
command, there is no caller left to act, and stopping is how the failure gets reported:

```csharp
var config = (await LoadConfig(ct)).Expect<AppConfig>();   // throws UnhandledErrorException with the error
```

## 13. Report every validation problem at once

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

## 14. Open questions

1. **Error payload:** whether `Code` and `Message` are enough, or errors carry structured context for
   the handler's report and ProblemDetails.

## Reference

| Practice | Section | Code |
|---|---|---|
| Return expected failures as values | [1](#1-return-expected-failures-dont-throw-them) | [`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs) |
| Nullable, try-method or first-failure object before a union | [2](#2-pick-the-simplest-mechanism-that-keeps-failure-visible) | |
| Throw for undocumented responses and other bugs | [3](#3-throw-for-bugs-dont-return-them) | [`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs) |
| Catch with filters, only in adapters | [4](#4-convert-exceptions-narrowly-in-the-adapter) | [`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs), [`ProcessRunner.cs`](../src/ErrorHandling.Patterns/Boundaries/ProcessRunner.cs) |
| Let cancellation throw | [5](#5-let-cancellation-throw) | [`HttpUserClient.cs`](../src/ErrorHandling.Patterns/Boundaries/HttpUserClient.cs) |
| Handle every outcome; ignore only by decision | [6](#6-handle-every-outcome-that-matters-ignore-one-only-by-decision) | [`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs) |
| Recover or translate where the error happens, and log there | [7](#7-handle-errors-where-they-happen) | |
| Return what this layer can't handle as a value | [8](#8-pass-up-only-what-this-layer-cant-handle) | [`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs) |
| Map every outcome to a status at the endpoint | [9](#9-map-every-outcome-at-the-edge) | [`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs) |
| Retry transient values only | [10](#10-retry-transient-values-not-exceptions) | [`RetryPipelines.cs`](../src/ErrorHandling.Patterns/Consumers/RetryPipelines.cs), [`MessageDispositions.cs`](../src/ErrorHandling.Patterns/Consumers/MessageDispositions.cs) |
| Contain bugs at the boundary; publish shared changes in one step | [11](#11-keep-the-system-running) | |
| `Expect<T>()` only at the top | [12](#12-escalate-only-where-nothing-can-act) | [`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs) |
| Collect every validation problem | [13](#13-report-every-validation-problem-at-once) | [`Validation.cs`](../src/ErrorHandling.Patterns/Validation/Validation.cs) |
