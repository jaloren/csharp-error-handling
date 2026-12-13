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
separate cases. Error cases from different domains can share an interface or base type where they
genuinely mean the same thing to every caller that sees them, but that takes care: a shared type that
every domain's errors are pushed into is the shape the
[philosophy](error-handling-philosophy.md#2-judgment-over-rules) warns against, because what an error
means depends on where it happens.

### 1.2 Several successes: one union, or a success union and a failure union

When an operation has several success cases, there are two ways to arrange them.

The usual one is a single union: every success is a direct case, beside one failure case, which may
itself be a nested failure family. A caller destructures one union, and each success matches as
plainly as any other case. Its cost shows when a caller only wants to know whether the operation
succeeded: it has to name every success case, and must be updated when one is added.

The other splits the outcomes into a union of successes and a union of failures, inside an outer
union with those two cases. A caller destructures twice, once to pick a side and again within it.
"Did it succeed?" becomes one type test, and code that handles only successes, such as auditing or
collecting a batch's results, can take the success union as its parameter. The cost is the nesting of
1.6 on both sides: every success return needs a cast to its side's union, and every match goes two
levels deep.

Either is valid. Start with the single union, and split once callers keep needing to treat all the
successes, or all the failures, as one.

### 1.3 Group failures that callers usually treat alike

Some failures come in families that most callers handle the same way, such as the ways a dependency
can fail. Such a family can be its own union, nested as a single case in each operation that can
produce it. Callers that don't care which member occurred handle the family in one arm; callers that
do can still match each member. The grouping follows the domain and its dependencies, so a system
usually has several of these families, and an operation includes only the ones it can produce.
Flattening the members into the operation's union instead makes them plainer to match but costs an
arm per member wherever errors are passed up. One family for the whole application is the shape to
avoid: every caller then handles errors its operation can never return.

### 1.4 Match with switch expressions, and ignore cases only by decision

A switch expression over a union fails to compile when it misses a case, so adding a case lists every
place that has to decide what it means. A `switch` statement gets no such check. A discard arm, or
taking one case with `is` and doing nothing otherwise, is a statement that the remaining
cases, including ones added later, need no handling there; write one only where that is true.

### 1.5 Pass errors up by widening

No union converts to another, so passing a callee's errors into a caller's union takes an explicit
mapping: a switch with one arm per callee case. The switch stops compiling when the callee gains a
case the caller lacks.

When several places widen the same pair of unions and every callee case, successes included, has a
place in the caller's union, the mapping can live once on the caller's union as a conversion
operator, and its switch stays exhaustive. The operator can be implicit or explicit:

1. **Implicit** lets a call site write `return got;`. It reads cleanly but hides that anything was
   mapped, so a reader cannot tell a widening from returning a value of the caller's own type.
2. **Explicit** makes each call site write the cast, `return (ChangeEmailResult)got;`. The mapping is
   still declared once, and every place it is applied is visible and searchable; leaving the cast off
   does not compile.

Prefer explicit when it matters that a reader sees errors being passed up, which this repository's
philosophy says is a decision; implicit fits where the widening is routine and frequent. Either way,
an operator must handle every callee case without throwing, so when a callee case has no place in the
caller's union, such as a different success type, keep the switch at the call site instead.

### 1.6 Look inside a nested union explicitly

A nested union is stored whole inside its parent, so a type test or conversion on the parent never
sees the nested union's members. Matching a member, returning one, or asking a question about one
always goes through the nested union by name.

### 1.7 Ask questions about a family with a switch over it

A question that spans the members of a failure family, such as whether retrying could help or what
message to show, is a function that switches over the family's members. Because the switch is
exhaustive, adding a member forces every such question to be answered for it.

### 1.8 Use an enum case for outcomes that carry no data

When outcomes are a short list of names with nothing attached, an enum case says each in one word,
like a set of status codes that reads as English. It works for failures and successes alike. Match
the values that need their own handling, then take the rest as the enum type. A new enum value does
not break the build the way a new record case does, so switch to records once an outcome needs data.

### 1.9 Map a union to a transport explicitly

An HTTP endpoint, a queue or any other transport gets an explicit mapping from each case to its own
representation, such as a status code. Handing the union to a framework to serialize loses the
difference between success and failure.

### 1.10 Guard against the default union

A union is a struct, so its default value holds no case at all and the compiler does not notice.
Where a default can enter, such as a field, an array element or deserialized input, check for it
before switching.

## 2. A worked example: a user store

The code below is in [`src/ErrorHandling.Patterns`](../src/ErrorHandling.Patterns) and tested in
[`tests/ErrorHandling.Patterns.Tests`](../tests/ErrorHandling.Patterns.Tests). It is one way to apply
section 1 to one small domain; the names, the groupings and the choices about what to retry are this
example's, not rules.

### 2.1 The outcomes and a failure family (1.1, 1.3)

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
application-wide `AppError` union that 1.3 says to avoid.

### 2.2 Matching at the HTTP edge (1.4, 1.6, 1.9)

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

### 2.3 Passing a lookup's errors up (1.5)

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
could instead declare the mapping once on `ChangeEmailResult` as a conversion operator:

```csharp
public union ChangeEmailResult(User, UserNotFound, EmailTaken, Failure)
{
    public static explicit operator ChangeEmailResult(GetUserResult result) => result switch
    {
        User u => u,
        UserNotFound e => e,
        Failure f => f,
    };
}

if (got is not User user)
{
    return (ChangeEmailResult)got;   // with `implicit` instead of `explicit`: return got;
}
```

Both forms stay exhaustive, and the explicit one does not compile without the cast (probes p22,
p22b, p23, p23b).

### 2.4 Deciding what to retry (1.7)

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

### 2.5 Statuses as enums (1.8)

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

### 2.6 A cached result (1.10)

A field of type `GetUserResult` starts as `default(GetUserResult)`, which holds no case, and an
exhaustive switch over it throws `SwitchExpressionException` (unions finding 9). The example checks
first, so the failure names the problem:

```csharp
var text = _cached.EnsureInitialized() switch { … };
```

`EnsureInitialized()` and the escalation helper `Expect<T>()` are extension members on every union
([`UnionExtensions.cs`](../src/ErrorHandling.Patterns/Errors/UnionExtensions.cs)).

### 2.7 A sync with several successes, shaped both ways (1.2)

Syncing a user from an external directory can create the user, update it or find nothing to change,
and can fail because the directory entry is invalid or a dependency failed. The example shapes those
same outcomes both ways
([`SyncOutcomes.cs`](../src/ErrorHandling.Patterns/Outcomes/SyncOutcomes.cs)).

As one union, the three successes sit beside a single failure case:

```csharp
public union SyncFailed(InvalidEntry, Failure);
public union SyncUserResult(Created, Updated, Unchanged, SyncFailed);

return result switch
{
    Created c => $"created {c.User.Id}",
    Updated u => $"updated {u.User.Id}: {string.Join(", ", u.ChangedFields)}",
    Unchanged u => $"unchanged {u.User.Id}",
    SyncFailed { Value: InvalidEntry e } => e.Message,
    SyncFailed { Value: Failure f } => f.Message(),
};

bool succeeded = result is Created or Updated or Unchanged;   // names every success
```

As a success union and a failure union, the caller picks a side, then destructures it:

```csharp
public union SyncSucceeded(Created, Updated, Unchanged);
public union SyncUserOutcome(SyncSucceeded, SyncFailed);

return (SyncSucceeded)new Created(incoming);   // the cast picks the side

return outcome switch
{
    SyncSucceeded s => s switch
    {
        Created c => $"created {c.User.Id}",
        Updated u => $"updated {u.User.Id}: {string.Join(", ", u.ChangedFields)}",
        Unchanged u => $"unchanged {u.User.Id}",
    },
    SyncFailed f => f switch
    {
        InvalidEntry e => e.Message,
        Failure x => x.Message(),
    },
};

bool succeeded = outcome is SyncSucceeded;     // one test, and a SyncSucceeded can be passed on alone
```

The single union reads more simply in each switch; the split pays off in code like a batch sync that
collects every success into a `List<SyncSucceeded>` without caring which kind each was.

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
different errors go through `MapError` first, which is the same widening switch as 1.5. A `Result`
earns its place as a helper local to a long pipeline of steps that share one error type, such as a
parser, where `Bind` replaces a run of early returns:

```csharp
Parse(text).Bind(Normalize).Bind(Validate).Bind(Resolve)
```
