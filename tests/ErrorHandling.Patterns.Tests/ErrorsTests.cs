using System.Runtime.CompilerServices;
using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Tests;

public class ErrorsTests
{
    [Fact]
    public void Extensions_look_through_the_nested_Failure_union()
    {
        GetUserResult result = (Failure)new TimedOut("lookup", TimeSpan.FromSeconds(2));

        Assert.False(result.Value is IError);
        Assert.True(result.IsError);
        Assert.Equal("timed_out", result.Error!.Code);
    }

    [Fact]
    public void Success_is_not_an_error()
    {
        GetUserResult result = new User("u1", "a@example.com");

        Assert.False(result.IsError);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Failure_decides_which_kinds_are_worth_retrying()
    {
        Failure timedOut = new TimedOut("lookup", TimeSpan.FromSeconds(2));
        Failure unauthorized = new Unauthorized("db");

        Assert.True(timedOut.IsRetryable());
        Assert.Equal(TimeSpan.FromSeconds(2), timedOut.RetryAfter());
        Assert.False(unauthorized.IsRetryable());
        Assert.Null(unauthorized.RetryAfter());
    }

    [Fact]
    public void Expect_returns_the_success_case()
    {
        GetUserResult result = new User("u1", "a@example.com");

        Assert.Equal("u1", result.Expect<User>().Id);
    }

    [Fact]
    public void Expect_escalates_an_error_to_an_exception()
    {
        GetUserResult result = new UserNotFound("u1");

        var thrown = Assert.Throws<UnhandledErrorException>(() => result.Expect<User>());
        Assert.IsType<UserNotFound>(thrown.Error);
    }

    [Fact]
    public void Default_union_is_detected_and_rejected()
    {
        GetUserResult[] slots = new GetUserResult[1];

        Assert.True(slots[0].IsDefault);
        Assert.Throws<InvalidOperationException>(() => slots[0].EnsureInitialized());
    }

    [Fact]
    public void Default_union_makes_an_exhaustive_switch_throw()
    {
        GetUserResult[] slots = new GetUserResult[1];

        Assert.Throws<SwitchExpressionException>(() => slots[0] switch
        {
            User => 1,
            UserNotFound => 2,
            Failure => 3,
        });
    }
}
