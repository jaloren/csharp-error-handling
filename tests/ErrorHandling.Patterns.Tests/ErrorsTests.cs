using System.Runtime.CompilerServices;
using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Tests;

public class ErrorsTests
{
    [Fact]
    public void Expect_escalates_the_failure_inside_a_nested_union()
    {
        GetUserResult result = (Failure)new TimedOut("lookup");

        var thrown = Assert.Throws<UnhandledErrorException>(() => result.Expect<User>());
        Assert.IsType<TimedOut>(thrown.Error);
    }

    [Fact]
    public void Failure_answers_each_question_per_kind()
    {
        Failure timedOut = new TimedOut("lookup", TimeSpan.FromSeconds(2));
        Failure unauthorized = new Unauthorized("db");

        Assert.True(timedOut.IsRetryable());
        Assert.Equal(TimeSpan.FromSeconds(2), timedOut.RetryAfter());
        Assert.Equal("lookup timed out", timedOut.Message());
        Assert.False(unauthorized.IsRetryable());
        Assert.Null(unauthorized.RetryAfter());
        Assert.Equal("db rejected our credentials", unauthorized.Message());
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
