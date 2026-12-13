using ErrorHandling.Patterns.Errors;

namespace ErrorHandling.Patterns.Statuses;

public sealed record Session(string UserId, string Token);

/// <summary>Why a sign-in was refused. None of these carry data, so each is one readable word.</summary>
public enum SignInRejected { WrongPassword, Locked, Disabled, PasswordExpired }

public union SignInResult(Session, SignInRejected, Failure);

/// <summary>What a sync did. Every outcome succeeded; the caller only needs to know which.</summary>
public enum Synced { Created, Updated, Unchanged }

public union SyncUserResult(Synced, Failure);

public static class StatusExamples
{
    // Name the values that need their own handling, then take the rest as the enum type, which
    // covers every value the enum can hold.
    public static string Describe(SignInResult result) => result switch
    {
        Session s => $"signed in {s.UserId}",
        SignInRejected.Locked => "account locked; contact support",
        SignInRejected reason => $"sign-in rejected: {reason}",
        Failure f => f.Message(),
    };

    public static string Describe(SyncUserResult result) => result switch
    {
        Synced.Unchanged => "nothing to do",
        Synced outcome => $"user {outcome.ToString().ToLowerInvariant()}",
        Failure f => f.Message(),
    };
}
