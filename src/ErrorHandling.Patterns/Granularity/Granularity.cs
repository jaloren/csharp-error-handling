using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Granularity;

// The same lookup modeled at three granularities. Users.cs uses the hybrid: precise domain cases
// plus one Failure case.

/// <summary>Precise: every error kind is its own case.</summary>
public static class Precise
{
    public union GetUserResult(User, UserNotFound, TimedOut, Unavailable, Unauthorized);

    public union ChangeEmailResult(User, UserNotFound, EmailTaken, TimedOut, Unavailable, Unauthorized);

    // One arm per case at every boundary, and every infrastructure case added to the system adds
    // an arm to every widening switch.
    public static ChangeEmailResult Widen(GetUserResult result) => result switch
    {
        User u => u,
        UserNotFound e => e,
        TimedOut e => e,
        Unavailable e => e,
        Unauthorized e => e,
    };
}

/// <summary>Hybrid: domain cases are precise, infrastructure failures travel as one case.</summary>
public static class Hybrid
{
    public static ChangeEmailResult Widen(GetUserResult result) => result switch
    {
        User u => u,
        UserNotFound e => e,
        Failure f => f,
    };

    /// <summary>A caller that only cares whether the lookup worked handles Failure as a whole.</summary>
    public static string Describe(GetUserResult result) => result switch
    {
        User u => $"found {u.Id}",
        UserNotFound e => e.Message,
        Failure f => f.Message(),
    };
}

/// <summary>
/// Shared: one error union for the whole application, shown as the shape to avoid; no error shape
/// fits every domain.
/// </summary>
public static class Shared
{
    public union AppError(UserNotFound, EmailTaken, TimedOut, Unavailable, Unauthorized);

    public union GetUserResult(User, AppError);

    public union ChangeEmailResult(User, AppError);

    // Propagation needs no widening.
    public static ChangeEmailResult Widen(GetUserResult result) => result switch
    {
        User u => u,
        AppError e => e,
    };

    // A caller that matches error kinds must handle EmailTaken, which a lookup never returns.
    public static string Describe(GetUserResult result) => result switch
    {
        User u => $"found {u.Id}",
        AppError { Value: UserNotFound e } => e.Message,
        AppError { Value: EmailTaken } => throw new InvalidOperationException("a lookup cannot return EmailTaken"),
        AppError { Value: TimedOut t } => t.Message,
        AppError { Value: Unavailable u } => u.Message,
        AppError { Value: Unauthorized a } => a.Message,
    };
}
