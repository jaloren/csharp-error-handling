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

        Assert.False(result.Value is ITransient);
        Assert.True(result.IsTransient);
        Assert.True(result.IsError);
        Assert.Equal(TimeSpan.FromSeconds(2), result.RetryAfter);
        Assert.Equal("timed_out", result.Error!.Code);
    }

    [Fact]
    public void Success_is_neither_error_nor_transient()
    {
        GetUserResult result = new User("u1", "a@example.com");

        Assert.False(result.IsError);
        Assert.False(result.IsTransient);
        Assert.Null(result.RetryAfter);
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
