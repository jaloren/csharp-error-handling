# Error handling with unions

When an operation can fail in several ways its callers tell apart, it returns a union. This page
covers how to shape those unions and work with them; the [patterns](error-handling-patterns.md) cover
when to return, throw, handle or pass up an error, and the [philosophy](error-handling-philosophy.md)
wins over both. How unions behave in the compiler, including the numbered findings cited below, is in
the [unions reference](unions.md). Working code is in
[`src/ErrorHandling.Patterns`](../src/ErrorHandling.Patterns).

## 1. Shape a result union

```csharp
public union Failure(TimedOut, Unavailable, Unauthorized);
public union GetUserResult(User, UserNotFound, Failure);
public union ChangeEmailResult(User, UserNotFound, EmailTaken, Failure);
```

This is an example of a common shape, not a template every operation follows. These operations
belong to one domain, users, and call the same kinds of dependencies, so each union lists its
success type, the user domain's errors, and `Failure`, a union of the infrastructure failures those
dependencies produce. You will use this shape often, because most operations that call a database or
another service fail in some of the same ways. An operation in another domain lists that domain's
errors, and includes `Failure` only if its dependencies fail the same way.

Each case is a record carrying what its callers need
([`Errors.cs`](../src/ErrorHandling.Patterns/Errors/Errors.cs), [`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs)).
No interface or base type unites error cases across domains. A question asked across kinds of
failure, such as whether retrying can help or what message to show, is an exhaustive switch over
`Failure`, so a new kind of failure forces every such question to be answered for it.

## 2. Switch with expressions, and discard only by decision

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
same, because the compiler never checks it for exhaustiveness (unions finding 8), so code review asks
for a switch expression instead.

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

[`Directory.Build.props`](../Directory.Build.props) makes a missed case a build error, so adding a
case lists every place that must decide what it means. A discard arm is right where every unlisted
case, including ones added later, needs no handling, and the same holds for taking the success case
with `is` and doing nothing otherwise:

```csharp
if (await cache.Lookup(id, ct) is User user)
{
    Warm(user);   // a failed lookup just means nothing to warm
}
```

## 3. Widen to pass errors up

No union converts to another (unions finding 5), so passing a callee's errors to a caller takes a
switch:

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

All of `Failure` passes in one arm, and the switch stops compiling when the callee gains a case the
caller lacks. When the two unions have different success types, the source's success arm is
unreachable after the `is not` test and throws `UnreachableException`. In async code, await before
widening, since `Task<A>` never converts to `Task<B>`.

When several places widen the same union into the same caller's union, and both succeed with the same
type, the switch can live on the target union as an implicit operator, so each call site returns the
callee's result directly:

```csharp
public union ChangeEmailResult(User, UserNotFound, EmailTaken, Failure)
{
    public static implicit operator ChangeEmailResult(GetUserResult result) => result switch
    {
        User u => u,
        UserNotFound e => e,
        Failure f => f,
    };
}

var got = await store.GetUser(id, ct);
if (got is not User user)
{
    return got;   // widened by the operator
}
```

The operator applies at `return` in ordinary and async methods and at assignment, and its switch is
still checked: a case added to `GetUserResult` breaks the build until the operator handles it
(probes p22, p22b). The cost is that the mapping is no longer visible where the error is passed up,
and the target union carries one operator per union that widens into it. When the success types
differ, keep the explicit `Widen`: the operator would have to throw for the source's success case,
and an implicit conversion that can throw is a trap.

## 4. Reach into `Failure` deliberately

Failures sit one level down, inside `Failure`. Each is still its own type, but code that forgets the
nesting goes wrong.

Bad:

```csharp
if (result.Value is TimedOut) { … }          // always false: Value holds the Failure, not the TimedOut
var text = result switch { TimedOut t => … }; // error CS8121: Value never holds a TimedOut directly
return new TimedOut("GET users");            // error CS0029: conversions don't chain
```

Good:

```csharp
if (result is Failure { Value: TimedOut }) { … }
var text = result switch { Failure { Value: TimedOut t } => …, … };
return (Failure)new TimedOut("GET users");
```

Matching a specific failure takes the `Failure { Value: … }` pattern, and the compiler checks
exhaustiveness through it (unions findings 2–4).

## 5. Extension members for every union

`IsDefault`, `EnsureInitialized()` and `Expect<T>()` work on every union without knowing its cases
([`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs)). `Expect<T>()` unwraps
nested unions such as `Failure`, so the exception it throws carries the failure itself.

A generic method inside a generic extension block needs the block's type parameter spelled out
whenever its own is, as in `result.Expect<GetUserResult, User>()`. `Expect<T>` therefore lives in a
non-generic `extension(IUnion)` block, which boxes the union, so callers write
`result.Expect<User>()`.

## 6. Never return a union from an endpoint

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

`ToHttp` is an exhaustive switch like section 2's. `Failure` maps once for every endpoint: `TimedOut`
to 504, `Unavailable` to 503, and `Unauthorized` to 502, since a dependency rejecting our credentials
is not the caller's fault ([`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs)).

## 7. Guard against default unions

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

## 8. Choose failure granularity per context

How failures are grouped is chosen where they are used, never fixed for the whole system. The
options below are examples of shapes you will meet often, each shown on the same user lookup in
[`Granularity.cs`](../src/ErrorHandling.Patterns/Granularity/Granularity.cs).

One `Failure` union fits where callers do not tell failures apart. It passes every failure up in one
arm, but a switch must list failures an operation cannot produce, such as `Unauthorized` for a
subprocess:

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

One error union for the whole application is the shape to avoid. It needs no widening at all, but
every caller must handle errors its operation can never return, and the union grows with every
domain added. No error shape fits every domain
([philosophy, section 2](error-handling-philosophy.md#2-judgment-over-rules)):

```csharp
public union AppError(UserNotFound, EmailTaken, TimedOut, Unavailable, Unauthorized /* , every other domain's errors */);
public union GetUserResult(User, AppError);
```

## 9. Use an enum case for statuses that carry no data

When the outcomes are a short list of names with nothing attached, an enum case says each one in a
word, like a set of status codes that reads as English. It works for failures and for successes
([`Statuses.cs`](../src/ErrorHandling.Patterns/Statuses/Statuses.cs)):

```csharp
public enum SignInRejected { WrongPassword, Locked, Disabled, PasswordExpired }
public union SignInResult(Session, SignInRejected, Failure);

public enum Synced { Created, Updated, Unchanged }
public union SyncUserResult(Synced, Failure);
```

A record per reason would say the same thing with four types and no data in any of them. Match the
values that need their own handling, then take the rest as the enum type:

```csharp
return result switch
{
    Session s => $"signed in {s.UserId}",
    SignInRejected.Locked => "account locked; contact support",
    SignInRejected reason => $"sign-in rejected: {reason}",
    Failure f => f.Message(),
};
```

The `SignInRejected reason` arm covers every value the enum can hold, so the switch compiles without
warnings. Listing each value instead raises CS8524, because an enum can hold values it doesn't name,
and a new enum value doesn't break the build the way a new record case does. Use a record case once
an outcome needs data, such as the time a lock expires.

## 10. `Result<T, E>`: avoid as the general return type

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
different errors go through `MapError` first, which is the same widening switch as section 3.
Retries, HTTP mapping and workers switch over the cases they care about directly, so nothing here
needs what a `Result` adds.

Good, as a local helper: a long pipeline of steps that share one error type, such as a parser, where
`Bind` replaces a run of early returns:

```csharp
Parse(text).Bind(Normalize).Bind(Validate).Bind(Resolve)
```
