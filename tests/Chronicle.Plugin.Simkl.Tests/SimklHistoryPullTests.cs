using System.Net;
using System.Text;

namespace Chronicle.Plugin.Simkl.Tests;

/// <summary>
/// SIMKL has no GET /sync/history: since 2026-11-28 it answers 405 to every verb but POST there, which failed every delta
/// sync. Watch history is read from the all-items lists only.
/// </summary>
public class SimklHistoryPullTests
{
    private sealed class Fake : HttpMessageHandler
    {
        public readonly List<string> Paths = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            lock (Paths) Paths.Add(request.Method + " " + path);
            if (path.StartsWith("/sync/history"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.MethodNotAllowed));
            var json = path switch
            {
                _ when path.StartsWith("/sync/all-items/shows") => "{\"shows\":[]}",
                _ when path.StartsWith("/sync/all-items/anime") => "{\"anime\":[]}",
                _ => "{\"movies\":[{\"status\":\"completed\",\"last_watched_at\":\"2026-11-28T01:00:00Z\"," +
                     "\"movie\":{\"title\":\"Heat\",\"year\":1995,\"ids\":{\"simkl\":42}}}]}",
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    private static (SimklImportProvider Provider, Fake Api) Provider()
    {
        var settings = new Dictionary<string, string> { ["client_id"] = "id", ["access_token"] = new string('f', 64) };
        var provider = new SimklImportProvider();
        provider.Configure(settings);
        var credentials = new SimklCredentials(() => DateTimeOffset.UtcNow);
        credentials.Apply(settings);
        var api = new Fake();
        provider.UseClient(new SimklClient(credentials, new SimklOAuthClient(new Fake()), api));
        return (provider, api);
    }

    [Fact]
    public async Task A_delta_pull_never_asks_for_sync_history_and_still_returns_what_was_watched()
    {
        var (provider, api) = Provider();

        var events = await provider.GetWatchHistoryAsync(DateTimeOffset.Parse("2026-11-27T00:00:00Z"));

        Assert.DoesNotContain(api.Paths, p => p.Contains("/sync/history"));
        var heat = Assert.Single(events);
        Assert.Equal("simkl:movie:42", heat.ExternalId);
    }

    [Fact]
    public async Task A_delta_pull_leaves_out_what_was_watched_before_the_last_sync()
    {
        var (provider, _) = Provider();

        Assert.Empty(await provider.GetWatchHistoryAsync(DateTimeOffset.Parse("2026-11-28T02:00:00Z")));
    }
}
