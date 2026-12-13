# Error handling with unions

When an operation can fail in several ways its callers tell apart, it can return a union of its
outcomes. Section 1 describes the patterns for designing and using those unions in general terms.
Section 2 walks through one worked example, a small user store, to show each pattern in code; it is
an illustration, not a template, and your domain's unions will look different. The
[patterns](error-handling-patterns.md) cover when to return, throw, handle or pass up an error, the
[philosophy](error-handling-philosophy.md) wins over both pages, and how unions behave in the
compiler, including the numbered findings cited below, is in the [unions reference](unions.md).

## 1. The patterns

### 1.1 A union lists an operation's outcomes

An operation's union has a case for each outcome its callers act on differently, successes and
failures alike. Sometimes that is one success and one failure. Often an operation can succeed in
several ways a caller needs to tell apart, such as creating a record, updating it or finding nothing
to change, just as it can fail in several, and each of those outcomes gets its own case. Each case
is its own type, usually a record carrying what the caller needs to act. If two outcomes always get
the same handling, they can share a case; if a caller ever needs to tell them apart, they need
separate cases. Nothing unites error cases across domains: no common interface or
base type, because what an error means depends on where it happens.

### 1.2 Group failures that callers usually treat alike

Some failures come in families that most callers handle the same way, such as the ways a dependency
can fail. Such a family can be its own union, nested as a single case in each operation that can
produce it. Callers that don't care which member occurred handle the family in one arm; callers that
do can still match each member. The grouping follows the domain and its dependencies, so a system
usually has several of these families, and an operation includes only the ones it can produce.
Flattening the members into the operation's union instead makes them plainer to match but costs an
arm per member wherever errors are passed up. One family for the whole application is the shape to
avoid: every caller then handles errors its operation can never return.

### 1.3 Match with switch expressions, and ignore cases only by decision

A switch expression over a union fails to compile when it misses a case, so adding a case lists every
place that has to decide what it means. A `switch` statement gets no such check. A discard arm, or
taking one case with `is` and doing nothing otherwise, is a statement that the remaining
cases, including ones added later, need no handling there; write one only where that is true.

### 1.4 Pass errors up by widening

No union converts to another, so passing a callee's errors into a caller's union takes an explicit
mapping: a switch with one arm per callee case. The switch stops compiling when the callee gains a
case the caller lacks. When several places widen the same pair of unions and every callee case,
successes included, has a place in the caller's union, the mapping can live once on the caller's
union as an implicit conversion.

### 1.5 Look inside a nested union explicitly

A nested union is stored whole inside its parent, so a type test or conversion on the parent never
sees the nested union's members. Matching a member, returning one, or asking a question about one
always goes through the nested union by name.

### 1.6 Ask questions about a family with a switch over it

A question that spans the members of a failure family, such as whether retrying could help or what
message to show, is a function that switches over the family's members. Because the switch is
exhaustive, adding a member forces every such question to be answered for it.

### 1.7 Use an enum case for outcomes that carry no data

When outcomes are a short list of names with nothing attached, an enum case says each in one word,
like a set of status codes that reads as English. It works for failures and successes alike. Match
the values that need their own handling, then take the rest as the enum type. A new enum value does
not break the build the way a new record case does, so switch to records once an outcome needs data.

### 1.8 Map a union to a transport explicitly

An HTTP endpoint, a queue or any other transport gets an explicit mapping from each case to its own
representation, such as a status code. Handing the union to a framework to serialize loses the
difference between success and failure.

### 1.9 Guard against the default union

A union is a struct, so its default value holds no case at all and the compiler does not notice.
Where a default can enter, such as a field, an array element or deserialized input, check for it
before switching.

## 2. A worked example: a user store

The code below is in [`src/ErrorHandling.Patterns`](../src/ErrorHandling.Patterns) and tested in
[`tests/ErrorHandling.Patterns.Tests`](../tests/ErrorHandling.Patterns.Tests). It is one way to apply
section 1 to one small domain; the names, the groupings and the choices about what to retry are this
example's, not rules.

### 2.1 The outcomes and a failure family (1.1, 1.2)

The store looks users up and changes their email. Its dependencies, a database and an HTTP API, can
time out, be unavailable, or reject our credentials, and most callers treat those alike, so the
example groups them into a family called `Failure`:

```csharp
public union Failure(TimedOut, Unavailable, Unauthorized);

public union GetUserResult(User, UserNotFound, Failure);
public union ChangeEmailResult(User, UserNotFound, EmailTaken, Failure);
```

`UserNotFound` and `EmailTaken` are the user domain's own outcomes and stay direct cases. `Failure`
is a shape this example uses often because every operation here calls the same dependencies; an
operation that talks only to a subprocess would have a different family, or none
([`Errors.cs`](../src/ErrorHandling.Patterns/Errors/Errors.cs), [`Users.cs`](../src/ErrorHandling.Patterns/Users/Users.cs)).
The same lookup grouped other ways, with a family per dependency or with every failure flattened, is
in [`Granularity.cs`](../src/ErrorHandling.Patterns/Granularity/Granularity.cs), next to the
application-wide `AppError` union that 1.2 says to avoid.

### 2.2 Matching at the HTTP edge (1.3, 1.5, 1.8)

The endpoint maps every case to a response in one switch expression:

```csharp
public static IResult ToHttp(this ChangeEmailResult result) => result switch
{
    User user => TypedResults.Ok(user),
    UserNotFound e => Problem(StatusCodes.Status404NotFound, e.Code, e.Message),
    EmailTaken e => Problem(StatusCodes.Status409Conflict, e.Code, e.Message),
    Failure f => f.ToHttp(),
};

public static IResult ToHttp(this Failure failure) => failure switch
{
    TimedOut e => Problem(StatusCodes.Status504GatewayTimeout, e.Code, e.Message),
    Unavailable e => Problem(StatusCodes.Status503ServiceUnavailable, e.Code, e.Message),
    Unauthorized e => Problem(StatusCodes.Status502BadGateway, e.Code, e.Message),
};
```

The family is handled as one arm, then mapped member by member once, for every endpoint
([`HttpMapping.cs`](../src/ErrorHandling.Patterns/Consumers/HttpMapping.cs)). Writing `TimedOut t =>`
directly against `ChangeEmailResult` would not compile (CS8121), because the timeout sits inside
`Failure`; reaching it from the outer union takes `Failure { Value: TimedOut t }`, and returning one
takes `(Failure)new TimedOut(…)`, since conversions do not chain (unions findings 2–4). Returning the
union from the endpoint instead of mapping it would send a missing user to the client as a 200.

### 2.3 Passing a lookup's errors up (1.4)

Changing an email needs the user first, and it has no better answer than its own caller for a lookup
that fails, so it widens the lookup's result:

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

The whole `Failure` family passes in one arm. Because both unions succeed with `User`, the example
could instead declare the mapping once on `ChangeEmailResult` as an implicit conversion and write
`return got;`; it stays exhaustive (probes p22, p22b).

### 2.4 Deciding what to retry (1.6)

The example decides that timeouts and unavailability are worth retrying and rejected credentials are
not, as a switch over `Failure`:

```csharp
public static bool IsRetryable(this Failure failure) => failure switch
{
    TimedOut => true,
    Unavailable => true,
    Unauthorized => false,
};
```

The retry pipeline and the queue worker both ask this question, so a new member of `Failure` does not
compile until someone decides whether retrying it helps
([`Errors.cs`](../src/ErrorHandling.Patterns/Errors/Errors.cs),
[`RetryPipelines.cs`](../src/ErrorHandling.Patterns/Consumers/RetryPipelines.cs),
[`MessageDispositions.cs`](../src/ErrorHandling.Patterns/Consumers/MessageDispositions.cs)).

### 2.5 Statuses as enums (1.7)

Signing in can be refused for reasons that carry no data, and a sync succeeds in one of three ways;
the example names each with an enum case
([`Statuses.cs`](../src/ErrorHandling.Patterns/Statuses/Statuses.cs)):

```csharp
public enum SignInRejected { WrongPassword, Locked, Disabled, PasswordExpired }
public union SignInResult(Session, SignInRejected, Failure);

public enum Synced { Created, Updated, Unchanged }
public union SyncUserResult(Synced, Failure);

return result switch
{
    Session s => $"signed in {s.UserId}",
    SignInRejected.Locked => "account locked; contact support",
    SignInRejected reason => $"sign-in rejected: {reason}",
    Failure f => f.Message(),
};
```

The `SignInRejected reason` arm covers every value the enum can hold, so the switch compiles without
warnings; listing each value instead raises CS8524.

### 2.6 A cached result (1.9)

A field of type `GetUserResult` starts as `default(GetUserResult)`, which holds no case, and an
exhaustive switch over it throws `SwitchExpressionException` (unions finding 9). The example checks
first, so the failure names the problem:

```csharp
var text = _cached.EnsureInitialized() switch { … };
```

`EnsureInitialized()` and the escalation helper `Expect<T>()` are extension members on every union
([`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs)).

## 3. `Result<T, E>`: avoid as the general return type

A generic `Result<T, E>` with `Ok<T>` and `Err<E>` cases works in C# 15
([`Result.cs`](../src/ErrorHandling.Patterns/ResultWrapper/Result.cs)), but as the return type of
every operation it costs more than it gives:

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
different errors go through `MapError` first, which is the same widening switch as 1.4. A `Result`
earns its place as a helper local to a long pipeline of steps that share one error type, such as a
parser, where `Bind` replaces a run of early returns:

```csharp
Parse(text).Bind(Normalize).Bind(Validate).Bind(Resolve)
```
