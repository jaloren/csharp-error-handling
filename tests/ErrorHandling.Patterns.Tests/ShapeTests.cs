using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Granularity;
using ErrorHandling.Patterns.ResultWrapper;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Tests;

public class ShapeTests
{
    private static readonly User Alice = new("u1", "alice@example.com");

    [Fact]
    public async Task ChangeEmail_succeeds()
    {
        var service = new UserService(new FakeUserStore(Alice));

        var result = await service.ChangeEmail("u1", "new@example.com", CancellationToken.None);

        Assert.Equal("new@example.com", Assert.IsType<User>(result.Value).Email);
    }

    [Fact]
    public async Task ChangeEmail_propagates_lookup_errors()
    {
        var notFound = await new UserService(new FakeUserStore(new UserNotFound("u1")))
            .ChangeEmail("u1", "x@example.com", CancellationToken.None);
        var failed = await new UserService(new FakeUserStore((Failure)new Unavailable("db")))
            .ChangeEmail("u1", "x@example.com", CancellationToken.None);

        Assert.IsType<UserNotFound>(notFound.Value);
        Assert.True(failed is Failure { Value: Unavailable });
    }

    [Fact]
    public async Task ChangeEmail_propagates_save_errors()
    {
        var store = new FakeUserStore(Alice) { NextSave = new EmailTaken("x@example.com") };

        var result = await new UserService(store).ChangeEmail("u1", "x@example.com", CancellationToken.None);

        Assert.IsType<EmailTaken>(result.Value);
    }

    [Fact]
    public void Result_chain_short_circuits_on_the_first_error()
    {
        var users = new Dictionary<string, User>
        {
            ["u1"] = Alice,
            ["u2"] = new("u2", "bob@example.com"),
        };

        var changed = ResultExample.ChangeEmail(users, "u1", "carol@example.com");
        var missing = ResultExample.ChangeEmail(users, "u9", "carol@example.com");
        var taken = ResultExample.ChangeEmail(users, "u1", "bob@example.com");

        Assert.True(changed is Ok<User>({ Email: "carol@example.com" }));
        Assert.True(missing is Err<ChangeEmailError>(UserNotFound));
        Assert.True(taken is Err<ChangeEmailError>(EmailTaken));
    }

    [Fact]
    public void Each_granularity_widens_a_lookup_failure()
    {
        Assert.True(Precise.Widen(new TimedOut("lookup")) is TimedOut);
        Assert.True(Hybrid.Widen((Failure)new TimedOut("lookup")) is Failure { Value: TimedOut });
        Assert.True(Shared.Widen((Shared.AppError)new TimedOut("lookup")) is Shared.AppError { Value: TimedOut });
    }

    [Fact]
    public void Shared_errors_force_callers_to_handle_impossible_cases()
    {
        Assert.Equal("lookup timed out", Hybrid.Describe((Failure)new TimedOut("lookup")));
        Assert.Equal("lookup timed out", Shared.Describe((Shared.AppError)new TimedOut("lookup")));
        Assert.Throws<InvalidOperationException>(() =>
            Shared.Describe((Shared.AppError)new EmailTaken("x@example.com")));
    }
}
