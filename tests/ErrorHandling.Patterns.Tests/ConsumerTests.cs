using ErrorHandling.Patterns.Consumers;
using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;
using ErrorHandling.Patterns.Validation;
using Microsoft.AspNetCore.Http;

namespace ErrorHandling.Patterns.Tests;

public class ConsumerTests
{
    private static readonly User Alice = new("u1", "alice@example.com");

    [Fact]
    public async Task Retry_repeats_transient_results_until_success()
    {
        var store = new FakeUserStore((Failure)new TimedOut("lookup"), (Failure)new Unavailable("db"), Alice);
        var pipeline = RetryPipelines.RetryTransient<GetUserResult>(maxRetries: 3, delay: TimeSpan.Zero);

        var result = await pipeline.ExecuteAsync(ct => new ValueTask<GetUserResult>(store.GetUser("u1", ct)));

        Assert.Equal(Alice, result.Value);
        Assert.Equal(3, store.Lookups);
    }

    [Fact]
    public async Task Retry_returns_non_transient_errors_at_once()
    {
        var store = new FakeUserStore(new UserNotFound("u1"));
        var pipeline = RetryPipelines.RetryTransient<GetUserResult>(maxRetries: 3, delay: TimeSpan.Zero);

        var result = await pipeline.ExecuteAsync(ct => new ValueTask<GetUserResult>(store.GetUser("u1", ct)));

        Assert.IsType<UserNotFound>(result.Value);
        Assert.Equal(1, store.Lookups);
    }

    [Fact]
    public async Task Retry_does_not_retry_exceptions()
    {
        var calls = 0;
        var pipeline = RetryPipelines.RetryTransient<GetUserResult>(maxRetries: 3, delay: TimeSpan.Zero);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await pipeline.ExecuteAsync<GetUserResult>(_ =>
            {
                calls++;
                throw new InvalidOperationException("bug");
            }));
        Assert.Equal(1, calls);
    }

    [Theory]
    [MemberData(nameof(HttpCases))]
    public void Http_mapping_sets_the_status(ChangeEmailResult result, int status)
    {
        var http = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result.ToHttp());

        Assert.Equal(status, http.StatusCode);
    }

    public static TheoryData<ChangeEmailResult, int> HttpCases => new()
    {
        { Alice, StatusCodes.Status200OK },
        { new UserNotFound("u1"), StatusCodes.Status404NotFound },
        { new EmailTaken("x@example.com"), StatusCodes.Status409Conflict },
        { (Failure)new TimedOut("lookup"), StatusCodes.Status504GatewayTimeout },
        { (Failure)new Unavailable("db"), StatusCodes.Status503ServiceUnavailable },
        { (Failure)new Unauthorized("db"), StatusCodes.Status502BadGateway },
    };

    [Fact]
    public void Worker_acks_dead_letters_or_retries()
    {
        Assert.IsType<Ack>(MessageDispositions.Decide(Alice).Value);
        Assert.IsType<DeadLetter>(MessageDispositions.Decide(new UserNotFound("u1")).Value);
        Assert.IsType<DeadLetter>(MessageDispositions.Decide((Failure)new Unauthorized("db")).Value);
        var retry = Assert.IsType<RetryLater>(
            MessageDispositions.Decide((Failure)new Unavailable("db", TimeSpan.FromSeconds(5))).Value);
        Assert.Equal(TimeSpan.FromSeconds(5), retry.After);
    }

    [Fact]
    public void Validation_reports_every_problem()
    {
        var result = NewUserValidator.Validate(id: "", email: "not-an-email");

        var invalid = Assert.IsType<Invalid>(result.Value);
        Assert.Equal(["id", "email"], invalid.Errors.Select(e => e.Field));
        Assert.IsType<NewUser>(NewUserValidator.Validate("u1", "a@example.com").Value);
    }
}
