using System.Net;
using ErrorHandling.Patterns.Users;

namespace ErrorHandling.Patterns.Tests;

internal sealed class FakeUserStore(params GetUserResult[] lookups) : IUserStore
{
    private readonly Queue<GetUserResult> _lookups = new(lookups);

    public int Lookups { get; private set; }

    public SaveUserResult NextSave { get; set; }

    public Task<GetUserResult> GetUser(string id, CancellationToken ct)
    {
        Lookups++;
        return Task.FromResult(_lookups.Count > 1 ? _lookups.Dequeue() : _lookups.Peek());
    }

    public Task<SaveUserResult> Save(User user, CancellationToken ct) =>
        Task.FromResult(NextSave.IsDefault() ? (SaveUserResult)user : NextSave);
}

internal sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(respond(request, ct));
    }

    public static HttpClient Client(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) =>
        new(new FakeHandler(respond)) { BaseAddress = new Uri("http://users.test/") };

    public static HttpClient Client(HttpStatusCode status, string body = "") =>
        Client((_, _) => new HttpResponseMessage(status) { Content = new StringContent(body) });
}

internal static class SaveUserResultExtensions
{
    public static bool IsDefault(this SaveUserResult result) => result.Value is null;
}
