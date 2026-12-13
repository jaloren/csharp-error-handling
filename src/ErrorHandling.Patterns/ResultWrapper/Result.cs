using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.ResultWrapper;

public sealed record Ok<T>(T Value);

public sealed record Err<E>(E Error);

// Ok/Err wrappers keep the cases distinct when T and E are the same type (docs/unions.md, finding 10).
public union Result<T, E>(Ok<T>, Err<E>)
{
    public static implicit operator Result<T, E>(T value) => new Ok<T>(value);

    public static implicit operator Result<T, E>(E error) => new Err<E>(error);
}

public static class Result
{
    public static Result<U, E> Map<T, U, E>(this Result<T, E> result, Func<T, U> map) => result switch
    {
        Ok<T>(var value) => map(value),
        Err<E> err => err,
    };

    public static Result<U, E> Bind<T, U, E>(this Result<T, E> result, Func<T, Result<U, E>> next) => result switch
    {
        Ok<T>(var value) => next(value),
        Err<E> err => err,
    };

    /// <summary>Bind needs one error type, so each step's error union is widened into the caller's.</summary>
    public static Result<T, F> MapError<T, E, F>(this Result<T, E> result, Func<E, F> map) => result switch
    {
        Ok<T> ok => ok,
        Err<E>(var error) => map(error),
    };
}

public union GetUserError(UserNotFound, Failure);

public union ChangeEmailError(UserNotFound, EmailTaken, Failure);

public static class ResultExample
{
    public static Result<User, GetUserError> Find(IReadOnlyDictionary<string, User> users, string id) =>
        users.TryGetValue(id, out var user)
            ? user
            // Case to error union to Result is two conversions, so the case needs a cast
            // (docs/unions.md, finding 14).
            : (GetUserError)new UserNotFound(id);

    public static Result<User, ChangeEmailError> CheckEmailFree(IReadOnlyDictionary<string, User> users, User user, string email) =>
        users.Values.Any(u => u.Email == email && u.Id != user.Id)
            ? (ChangeEmailError)new EmailTaken(email)
            : user with { Email = email };

    public static Result<User, ChangeEmailError> ChangeEmail(IReadOnlyDictionary<string, User> users, string id, string email) =>
        Find(users, id)
            .MapError(e => e switch
            {
                UserNotFound n => (ChangeEmailError)n,
                Failure f => f,
            })
            .Bind(user => CheckEmailFree(users, user, email));
}
