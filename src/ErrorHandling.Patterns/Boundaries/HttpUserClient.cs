using System.Net;
using System.Net.Http.Json;
using ErrorHandling.Patterns.Errors;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Boundaries;

/// <summary>
/// An adapter is the one place exceptions from code we don't own become values. Every exception it
/// doesn't convert is a bug or a cancellation and propagates.
/// </summary>
public sealed class HttpUserClient(HttpClient http)
{
    private const string Dependency = "users-api";

    public async Task<GetUserResult> GetUser(string id, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync($"users/{Uri.EscapeDataString(id)}", ct);
            return response.StatusCode switch
            {
                HttpStatusCode.OK => (await response.Content.ReadFromJsonAsync<User>(ct))!,
                HttpStatusCode.NotFound => new UserNotFound(id),
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => (Failure)new Unauthorized(Dependency),
                HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable =>
                    (Failure)new Unavailable(Dependency, response.Headers.RetryAfter?.Delta),
                >= HttpStatusCode.InternalServerError => (Failure)new Unavailable(Dependency),
                // Any other status means this client and the API disagree: a bug, not an outcome.
                var status => throw new InvalidOperationException($"{Dependency} returned {(int)status} for user {id}"),
            };
        }
        catch (HttpRequestException e) when (e.StatusCode is null)
        {
            // No response at all: DNS, refused connection, reset.
            return (Failure)new Unavailable(Dependency);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            // HttpClient.Timeout surfaces as a cancellation the caller did not request.
            return (Failure)new TimedOut($"GET {Dependency}/users");
        }
    }
}
