public record User(string Id); public record UserNotFound(string Id); public record EmailTaken(string E); public record TimedOut(string Op);
public union Failure(TimedOut);
public record Banned(string Id); public union GetUserResult(User, UserNotFound, Failure, Banned);
public union ChangeEmailResult(User, UserNotFound, EmailTaken, Failure)
{
    public static implicit operator ChangeEmailResult(GetUserResult r) => r switch
    {
        User u => u,
        UserNotFound e => e,
        Failure f => f,
    };
}
public static class P
{
    static GetUserResult Get(string id) => id == "x" ? new UserNotFound(id) : (Failure)new TimedOut("db");
    static ChangeEmailResult Change(string id)
    {
        var got = Get(id);
        if (got is not User user) return got;        // implicit widening
        return user;
    }
    static async Task<ChangeEmailResult> ChangeAsync(string id)
    {
        await Task.Yield();
        var got = Get(id);
        if (got is not User user) return got;
        return user;
    }
    public static async Task Main()
    {
        Console.WriteLine(Change("x").Value);
        Console.WriteLine(Change("y").Value is Failure { Value: TimedOut });
        Console.WriteLine((await ChangeAsync("x")).Value);
        ChangeEmailResult direct = Get("x");             // also implicit at assignment
        Console.WriteLine(direct.Value);
    }
}
