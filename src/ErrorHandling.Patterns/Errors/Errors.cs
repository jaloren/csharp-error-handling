namespace ErrorHandling.Patterns.Errors;

/// <summary>Implemented by every error case record, so code generic over any union can read it.</summary>
public interface IError
{
    string Code { get; }
    string Message { get; }
}

// Named TimedOut because System.Threading.Timeout is in every file's implicit usings.
public sealed record TimedOut(string Operation, TimeSpan? RetryAfter = null) : IError
{
    public string Code => "timed_out";
    public string Message => $"{Operation} timed out";
}

public sealed record Unavailable(string Dependency, TimeSpan? RetryAfter = null) : IError
{
    public string Code => "unavailable";
    public string Message => $"{Dependency} is unavailable";
}

public sealed record Unauthorized(string Dependency) : IError
{
    public string Code => "unauthorized";
    public string Message => $"{Dependency} rejected our credentials";
}

/// <summary>
/// Infrastructure and cross-cutting failures, embedded as one case in each operation's union so
/// callers propagate them in one line.
/// </summary>
public union Failure(TimedOut, Unavailable, Unauthorized);

public static class FailureRetry
{
    // Exhaustive on purpose: a new kind of failure does not compile until someone decides whether
    // retrying it can help.
    public static bool IsRetryable(this Failure failure) => failure switch
    {
        TimedOut => true,
        Unavailable => true,
        Unauthorized => false,
    };

    public static TimeSpan? RetryAfter(this Failure failure) => failure switch
    {
        TimedOut t => t.RetryAfter,
        Unavailable u => u.RetryAfter,
        Unauthorized => null,
    };
}

/// <summary>Thrown when an error value reaches code that cannot handle it.</summary>
public sealed class UnhandledErrorException(IError error)
    : Exception($"{error.Code}: {error.Message}")
{
    public IError Error { get; } = error;
}
