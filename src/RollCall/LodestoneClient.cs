using System.Net;
using System.Net.Http;

namespace RollCall;

/// <summary>Downloads public Lodestone pages, one at a time and spaced out.</summary>
public sealed class LodestoneClient : IDisposable
{
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan BusyPause = TimeSpan.FromSeconds(20);

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SemaphoreSlim turn = new(1, 1);

    public LodestoneClient() => http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; RollCall)");

    /// <summary>The English site is used on purpose: page counters and addresses are read from its text.</summary>
    public async Task<string> GetAsync(string path, CancellationToken cancel)
    {
        await turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var url = $"https://na.finalfantasyxiv.com/lodestone/{path}";
            try
            {
                return await http.GetStringAsync(url, cancel).ConfigureAwait(false);
            }
            catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                await Task.Delay(BusyPause, cancel).ConfigureAwait(false);
                return await http.GetStringAsync(url, cancel).ConfigureAwait(false);
            }
        }
        finally
        {
            await Task.Delay(Gap, CancellationToken.None).ConfigureAwait(false);
            turn.Release();
        }
    }

    public void Dispose() => http.Dispose();
}
