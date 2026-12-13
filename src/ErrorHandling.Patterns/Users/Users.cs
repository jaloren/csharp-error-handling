using ErrorHandling.Patterns.Errors;

namespace ErrorHandling.Patterns.Users;

public sealed record User(string Id, string Email);

public sealed record UserNotFound(string Id) : IError
{
    public string Code => "user_not_found";
    public string Message => $"No user {Id}";
}

public sealed record EmailTaken(string Email) : IError
{
    public string Code => "email_taken";
    public string Message => $"{Email} belongs to another user";
}

// Flat result unions: success is one case beside the operation's domain errors and Failure.
public union GetUserResult(User, UserNotFound, Failure);

public union SaveUserResult(User, EmailTaken, Failure);

public union ChangeEmailResult(User, UserNotFound, EmailTaken, Failure);

public interface IUserStore
{
    Task<GetUserResult> GetUser(string id, CancellationToken ct);

    Task<SaveUserResult> Save(User user, CancellationToken ct);
}

public sealed class UserService(IUserStore store)
{
    public async Task<ChangeEmailResult> ChangeEmail(string id, string email, CancellationToken ct)
    {
        var got = await store.GetUser(id, ct);
        if (got is not User user)
        {
            return Widen(got);
        }

        var saved = await store.Save(user with { Email = email }, ct);
        return saved switch
        {
            User updated => updated,
            EmailTaken e => e,
            Failure f => f,
        };
    }

    // No union converts to another (docs/unions.md, finding 5), so widening is a switch. It stops
    // compiling when GetUserResult gains a case ChangeEmailResult lacks.
    private static ChangeEmailResult Widen(GetUserResult result) => result switch
    {
        User u => u,
        UserNotFound e => e,
        Failure f => f,
    };
}
