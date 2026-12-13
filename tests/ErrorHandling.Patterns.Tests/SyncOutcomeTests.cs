using ErrorHandling.Patterns.Outcomes;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Tests;

public class SyncOutcomeTests
{
    private static readonly User Alice = new("u1", "alice@example.com");
    private static readonly User AliceMoved = new("u1", "alice@new.example.com");
    private static readonly User NoEmail = new("u1", "");

    [Fact]
    public void One_union_tells_every_outcome_apart()
    {
        Assert.Equal("created u1", OneUnion.Describe(OneUnion.Sync(null, Alice)));
        Assert.Equal("updated u1: email", OneUnion.Describe(OneUnion.Sync(Alice, AliceMoved)));
        Assert.Equal("unchanged u1", OneUnion.Describe(OneUnion.Sync(Alice, Alice)));
        Assert.Equal("directory entry is invalid: email is empty", OneUnion.Describe(OneUnion.Sync(Alice, NoEmail)));
        Assert.True(OneUnion.Succeeded(OneUnion.Sync(Alice, Alice)));
        Assert.False(OneUnion.Succeeded(OneUnion.Sync(Alice, NoEmail)));
    }

    [Fact]
    public void Success_and_failure_unions_tell_every_outcome_apart()
    {
        Assert.Equal("created u1", SuccessAndFailure.Describe(SuccessAndFailure.Sync(null, Alice)));
        Assert.Equal("updated u1: email", SuccessAndFailure.Describe(SuccessAndFailure.Sync(Alice, AliceMoved)));
        Assert.Equal("unchanged u1", SuccessAndFailure.Describe(SuccessAndFailure.Sync(Alice, Alice)));
        Assert.Equal("directory entry is invalid: email is empty", SuccessAndFailure.Describe(SuccessAndFailure.Sync(Alice, NoEmail)));
        Assert.True(SuccessAndFailure.Succeeded(SuccessAndFailure.Sync(Alice, Alice)));
        Assert.False(SuccessAndFailure.Succeeded(SuccessAndFailure.Sync(Alice, NoEmail)));
    }

    [Fact]
    public void Success_union_can_be_collected_on_its_own()
    {
        var outcomes = new[]
        {
            SuccessAndFailure.Sync(null, Alice),
            SuccessAndFailure.Sync(Alice, NoEmail),
            SuccessAndFailure.Sync(Alice, Alice),
        };

        var successes = SuccessAndFailure.Successes(outcomes);

        Assert.Equal(2, successes.Count);
        Assert.IsType<Created>(successes[0].Value);
        Assert.IsType<Unchanged>(successes[1].Value);
    }
}
