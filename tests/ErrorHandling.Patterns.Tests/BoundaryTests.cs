using System.Net;
using System.Net.Http.Headers;
using ErrorHandling.Patterns.Boundaries;
using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Tests;

public class BoundaryTests
{
    [Fact]
    public async Task Http_success_is_the_user()
    {
        var client = new HttpUserClient(FakeHandler.Client(HttpStatusCode.OK, """{"id":"u1","email":"a@example.com"}"""));

        var result = await client.GetUser("u1", CancellationToken.None);

        Assert.Equal(new User("u1", "a@example.com"), result.Value);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, typeof(UserNotFound))]
    [InlineData(HttpStatusCode.Unauthorized, typeof(Unauthorized))]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(Unavailable))]
    [InlineData(HttpStatusCode.BadGateway, typeof(Unavailable))]
    public async Task Http_statuses_become_values(HttpStatusCode status, Type expected)
    {
        var result = await new HttpUserClient(FakeHandler.Client(status)).GetUser("u1", CancellationToken.None);

        Assert.IsType(expected, result.Value is Failure f ? f.Value : result.Value);
    }

    [Fact]
    public async Task Http_retry_after_is_carried_on_the_value()
    {
        var client = FakeHandler.Client((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return response;
        });

        var result = await new HttpUserClient(client).GetUser("u1", CancellationToken.None);

        var unavailable = Assert.IsType<Unavailable>(Assert.IsType<Failure>(result.Value).Value);
        Assert.Equal(TimeSpan.FromSeconds(7), unavailable.RetryAfter);
    }

    [Fact]
    public async Task Http_unexpected_status_is_a_bug_and_throws()
    {
        var client = new HttpUserClient(FakeHandler.Client(HttpStatusCode.BadRequest));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetUser("u1", CancellationToken.None));
    }

    [Fact]
    public async Task Http_connection_failure_and_timeout_become_values()
    {
        var refused = new HttpUserClient(FakeHandler.Client((_, _) => throw new HttpRequestException("refused")));
        var slow = new HttpUserClient(FakeHandler.Client((_, _) => throw new TaskCanceledException("HttpClient.Timeout")));

        Assert.True(await refused.GetUser("u1", CancellationToken.None) is Failure { Value: Unavailable });
        Assert.True(await slow.GetUser("u1", CancellationToken.None) is Failure { Value: TimedOut });
    }

    [Fact]
    public async Task Http_caller_cancellation_still_throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var client = new HttpUserClient(FakeHandler.Client(HttpStatusCode.OK));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetUser("u1", cts.Token));
    }

    [Fact]
    public async Task Process_outcomes_are_values()
    {
        var timeout = TimeSpan.FromSeconds(10);

        var ok = await ProcessRunner.Run("sh", ["-c", "echo hi"], timeout, CancellationToken.None);
        var failed = await ProcessRunner.Run("sh", ["-c", "echo oops >&2; exit 3"], timeout, CancellationToken.None);
        var missing = await ProcessRunner.Run("no-such-binary-for-tests", [], timeout, CancellationToken.None);

        Assert.Equal("hi\n", Assert.IsType<Completed>(ok.Value).Stdout);
        var error = Assert.IsType<ExitedWithError>(failed.Value);
        Assert.Equal((3, "oops\n"), (error.ExitCode, error.Stderr));
        Assert.IsType<CouldNotStart>(missing.Value);
    }

    [Fact]
    public async Task Process_timeout_is_a_value_and_cancellation_throws()
    {
        var timedOut = await ProcessRunner.Run("sleep", ["10"], TimeSpan.FromMilliseconds(200), CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        Assert.IsType<ProcessTimedOut>(timedOut.Value);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ProcessRunner.Run("sleep", ["10"], TimeSpan.FromSeconds(10), cts.Token));
    }
}
