using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Statuses;

namespace ErrorHandling.Patterns.Tests;

public class StatusTests
{
    [Fact]
    public void Enum_case_reports_failure_statuses()
    {
        Assert.Equal("account locked; contact support", StatusExamples.Describe(SignInRejected.Locked));
        Assert.Equal("sign-in rejected: PasswordExpired", StatusExamples.Describe(SignInRejected.PasswordExpired));
        Assert.Equal("signed in u1", StatusExamples.Describe(new Session("u1", "t")));
        // Failure is a case of both unions, so an untyped Failure argument would make the call ambiguous.
        SignInResult failed = (Failure)new Unavailable("db");
        Assert.Equal("db is unavailable", StatusExamples.Describe(failed));
    }

    [Fact]
    public void Enum_case_reports_success_statuses()
    {
        Assert.Equal("nothing to do", StatusExamples.Describe(Synced.Unchanged));
        Assert.Equal("user created", StatusExamples.Describe(Synced.Created));
    }
}
