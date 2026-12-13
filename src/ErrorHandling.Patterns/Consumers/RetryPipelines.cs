using System.Runtime.CompilerServices;
using ErrorHandling.Patterns.Errors;
using Polly;
using Polly.Retry;

namespace ErrorHandling.Patterns.Consumers;

public static class RetryPipelines
{
    /// <summary>
    /// Retries any operation whose union result holds an <see cref="ITransient"/> error, honoring
    /// its RetryAfter. Exceptions are not retried: in this design they are bugs or cancellation.
    /// </summary>
    public static ResiliencePipeline<TUnion> RetryTransient<TUnion>(int maxRetries, TimeSpan delay)
        where TUnion : IUnion =>
        new ResiliencePipelineBuilder<TUnion>()
            .AddRetry(new RetryStrategyOptions<TUnion>
            {
                ShouldHandle = new PredicateBuilder<TUnion>().HandleResult(result => result.IsTransient),
                MaxRetryAttempts = maxRetries,
                Delay = delay,
                BackoffType = DelayBackoffType.Exponential,
                // A null delay falls back to the exponential backoff.
                DelayGenerator = args => ValueTask.FromResult(
                    args.Outcome.Exception is null ? args.Outcome.Result!.RetryAfter : null),
            })
            .Build();
}
