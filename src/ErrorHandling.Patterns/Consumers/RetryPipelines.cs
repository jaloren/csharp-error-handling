using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;
using Polly;
using Polly.Retry;

namespace ErrorHandling.Patterns.Consumers;

public static class RetryPipelines
{
    /// <summary>
    /// Retries while <paramref name="shouldRetry"/> says the result is worth another attempt,
    /// waiting for <paramref name="retryAfter"/> when it gives a delay. Exceptions are not retried:
    /// in this design they are bugs or cancellation.
    /// </summary>
    public static ResiliencePipeline<TResult> RetryWhen<TResult>(
        Func<TResult, bool> shouldRetry,
        Func<TResult, TimeSpan?> retryAfter,
        int maxRetries,
        TimeSpan delay) =>
        new ResiliencePipelineBuilder<TResult>()
            .AddRetry(new RetryStrategyOptions<TResult>
            {
                ShouldHandle = new PredicateBuilder<TResult>().HandleResult(result => shouldRetry(result)),
                MaxRetryAttempts = maxRetries,
                Delay = delay,
                BackoffType = DelayBackoffType.Exponential,
                // A null delay falls back to the exponential backoff.
                DelayGenerator = args => ValueTask.FromResult(
                    args.Outcome.Exception is null ? retryAfter(args.Outcome.Result!) : null),
            })
            .Build();

    /// <summary>Retries a user lookup when its failure is one retrying can fix.</summary>
    public static ResiliencePipeline<GetUserResult> UserLookup(int maxRetries, TimeSpan delay) =>
        RetryWhen<GetUserResult>(
            shouldRetry: result => result is Failure f && f.IsRetryable(),
            retryAfter: result => result is Failure f ? f.RetryAfter() : null,
            maxRetries,
            delay);
}
