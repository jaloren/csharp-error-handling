namespace ErrorHandling.Patterns.Errors;

// Named TimedOut because System.Threading.Timeout is in every file's implicit usings.
public sealed record TimedOut(string Operation, TimeSpan? RetryAfter = null)
{
    public string Code => "timed_out";
    public string Message => $"{Operation} timed out";
}

public sealed record Unavailable(string Dependency, TimeSpan? RetryAfter = null)
{
    public string Code => "unavailable";
    public string Message => $"{Dependency} is unavailable";
}

public sealed record Unauthorized(string Dependency)
{
    public string Code => "unauthorized";
    public string Message => $"{Dependency} rejected our credentials";
}

/// <summary>
/// An example of a shape shared by operations that call the same kinds of dependencies: their
/// infrastructure failures, embedded as one case in each of those operations' unions so callers
/// pass them up in one arm.
/// </summary>
public union Failure(TimedOut, Unavailable, Unauthorized);

// Each question about a failure is an exhaustive switch, so a new kind of failure does not compile
// until every question has an answer for it.
public static class FailureExtensions
{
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

    public static string Message(this Failure failure) => failure switch
    {
        TimedOut t => t.Message,
        Unavailable u => u.Message,
        Unauthorized a => a.Message,
    };
}

/// <summary>Thrown when an error value reaches code that cannot handle it.</summary>
public sealed class UnhandledErrorException(object error) : Exception($"Unhandled error: {error}")
{
    public object Error { get; } = error;
}
