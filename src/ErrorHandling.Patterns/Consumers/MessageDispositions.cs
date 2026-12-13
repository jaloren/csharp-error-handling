using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Consumers;

public sealed record Ack;

public sealed record RetryLater(TimeSpan? After);

public sealed record DeadLetter(string Reason);

/// <summary>What a queue worker does with a message once its handler returns.</summary>
public union Disposition(Ack, RetryLater, DeadLetter);

public static class MessageDispositions
{
    public static Disposition Decide(ChangeEmailResult result) => result switch
    {
        User => new Ack(),
        // Redelivering cannot make a missing user appear or free a taken email.
        UserNotFound e => new DeadLetter(e.Message),
        EmailTaken e => new DeadLetter(e.Message),
        Failure f when f.IsRetryable() => new RetryLater(f.RetryAfter()),
        Failure f => new DeadLetter(f.Error!.Message),
    };
}
