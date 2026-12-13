using System.Runtime.CompilerServices;

public sealed record TimedOut(string Operation,
    [CallerMemberName] string Origin = "", [CallerFilePath] string File = "", [CallerLineNumber] int Line = 0);

public sealed record UserNotFound(string Id,
    [CallerMemberName] string Origin = "", [CallerLineNumber] int Line = 0)
{
    public bool Equals(UserNotFound? other) => other is not null && Id == other.Id;
    public override int GetHashCode() => Id.GetHashCode();
}

public sealed record Plain(string Id, [CallerLineNumber] int Line = 0);

public record User(string Id);
public union Failure(TimedOut);
public union GetUserResult(User, UserNotFound, Failure);
public union ChangeEmailResult(User, UserNotFound, Failure);

public static class Repository
{
    public static GetUserResult GetUser(string id) => id switch
    {
        "missing" => new UserNotFound(id),
        "slow" => (Failure)new TimedOut("SELECT users"),
        _ => new User(id),
    };
}

public static class P
{
    static ChangeEmailResult ChangeEmail(string id)
    {
        var got = Repository.GetUser(id);
        if (got is not User user)
        {
            return got switch { User u => u, UserNotFound e => e, Failure f => f };
        }
        return user;
    }

    static string Handle(string id) => ChangeEmail(id) switch
    {
        User u => $"200 {u.Id}",
        UserNotFound e => $"404 {e.Id} {e.Origin}:{e.Line}",
        Failure { Value: TimedOut t } => $"504 {t.Operation} {t.Origin} {System.IO.Path.GetFileName(t.File)}:{t.Line}",
    };

    public static void Main()
    {
        Console.WriteLine(Handle("missing"));
        Console.WriteLine(Handle("slow"));
        Console.WriteLine(new UserNotFound("x") == new UserNotFound("x"));
        var first = new Plain("x");
        var second = new Plain("x");
        Console.WriteLine(first == second);
    }
}
