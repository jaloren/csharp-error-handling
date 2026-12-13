using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace ErrorHandling.Patterns.Consumers;

/// <summary>
/// Maps result unions to HTTP responses. Returning a union from an endpoint directly serializes the
/// active case with status 200, errors included, so each endpoint maps explicitly.
/// </summary>
public static class HttpMapping
{
    public static IResult ToHttp(this GetUserResult result) => result switch
    {
        User user => TypedResults.Ok(user),
        UserNotFound e => Problem(StatusCodes.Status404NotFound, e.Code, e.Message),
        Failure f => f.ToHttp(),
    };

    public static IResult ToHttp(this ChangeEmailResult result) => result switch
    {
        User user => TypedResults.Ok(user),
        UserNotFound e => Problem(StatusCodes.Status404NotFound, e.Code, e.Message),
        EmailTaken e => Problem(StatusCodes.Status409Conflict, e.Code, e.Message),
        Failure f => f.ToHttp(),
    };

    /// <summary>Failure maps the same way for every endpoint, so it is mapped once.</summary>
    public static IResult ToHttp(this Failure failure) => failure switch
    {
        TimedOut e => Problem(StatusCodes.Status504GatewayTimeout, e.Code, e.Message),
        Unavailable e => Problem(StatusCodes.Status503ServiceUnavailable, e.Code, e.Message),
        // A dependency rejecting our credentials is our misconfiguration, not the caller's.
        Unauthorized e => Problem(StatusCodes.Status502BadGateway, e.Code, e.Message),
    };

    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/users/{id}", async (string id, IUserStore store, CancellationToken ct) =>
            (await store.GetUser(id, ct)).ToHttp());
        app.MapPut("/users/{id}/email", async (string id, string email, UserService users, CancellationToken ct) =>
            (await users.ChangeEmail(id, email, ct)).ToHttp());
        return app;
    }

    private static ProblemHttpResult Problem(int status, string code, string message) =>
        TypedResults.Problem(
            title: message,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
