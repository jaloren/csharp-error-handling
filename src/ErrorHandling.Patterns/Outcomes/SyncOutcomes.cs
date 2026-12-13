using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Outcomes;

// Syncing a user from an external directory can succeed three ways and fail two. The same outcomes
// are shaped two ways below.

public sealed record Created(User User);

public sealed record Updated(User User, IReadOnlyList<string> ChangedFields);

public sealed record Unchanged(User User);

public sealed record InvalidEntry(string Reason)
{
    public string Code => "invalid_entry";
    public string Message => $"directory entry is invalid: {Reason}";
}

public union SyncFailed(InvalidEntry, Failure);

/// <summary>One union: every success is a direct case, beside a single failure case.</summary>
public static class OneUnion
{
    public union SyncUserResult(Created, Updated, Unchanged, SyncFailed);

    public static SyncUserResult Sync(User? existing, User incoming)
    {
        if (string.IsNullOrWhiteSpace(incoming.Email))
        {
            return (SyncFailed)new InvalidEntry("email is empty");
        }

        if (existing is null)
        {
            return new Created(incoming);
        }

        return existing == incoming ? new Unchanged(existing) : new Updated(incoming, ["email"]);
    }

    public static string Describe(SyncUserResult result) => result switch
    {
        Created c => $"created {c.User.Id}",
        Updated u => $"updated {u.User.Id}: {string.Join(", ", u.ChangedFields)}",
        Unchanged u => $"unchanged {u.User.Id}",
        SyncFailed { Value: InvalidEntry e } => e.Message,
        SyncFailed { Value: Failure f } => f.Message(),
    };

    // "Did it succeed?" has to name every success case.
    public static bool Succeeded(SyncUserResult result) => result is Created or Updated or Unchanged;
}

/// <summary>Two unions: the successes in one, the failures in another, both inside an outer union.</summary>
public static class SuccessAndFailure
{
    public union SyncSucceeded(Created, Updated, Unchanged);

    public union SyncUserOutcome(SyncSucceeded, SyncFailed);

    public static SyncUserOutcome Sync(User? existing, User incoming)
    {
        if (string.IsNullOrWhiteSpace(incoming.Email))
        {
            return (SyncFailed)new InvalidEntry("email is empty");
        }

        // Each success needs a cast to its side's union, since conversions do not chain.
        if (existing is null)
        {
            return (SyncSucceeded)new Created(incoming);
        }

        return existing == incoming
            ? (SyncSucceeded)new Unchanged(existing)
            : (SyncSucceeded)new Updated(incoming, ["email"]);
    }

    public static string Describe(SyncUserOutcome outcome) => outcome switch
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

    // "Did it succeed?" is one type test, and a whole side can be passed on by itself.
    public static bool Succeeded(SyncUserOutcome outcome) => outcome is SyncSucceeded;

    public static IReadOnlyList<SyncSucceeded> Successes(IEnumerable<SyncUserOutcome> outcomes)
    {
        var successes = new List<SyncSucceeded>();
        foreach (var outcome in outcomes)
        {
            if (outcome is SyncSucceeded s)
            {
                successes.Add(s);
            }
        }

        return successes;
    }
}
