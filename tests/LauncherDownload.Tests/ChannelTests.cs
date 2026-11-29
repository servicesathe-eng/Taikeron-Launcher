using System.Net;
using System.Text.Json;
using Taikeron.Launcher.Models;
using Taikeron.Launcher.Services;

static class ChannelTests
{
    public static async Task RunAsync()
    {
        var settings = JsonSerializer.Deserialize<LauncherSettings>("{\"TlReleaseChannel\":\"beta\"}")!;
        Check(settings.GetReleaseChannel("TL") == "beta" && settings.GetReleaseChannel("TMB") == "stable" &&
            settings.GetReleaseChannel("TMC") == "stable", "legacy defaults");
        settings.SetReleaseChannel("TMB", "beta");
        settings.SetReleaseChannel("TMC", "stable");
        var restored = JsonSerializer.Deserialize<LauncherSettings>(JsonSerializer.Serialize(settings))!;
        Check(restored.TmbReleaseChannel == "beta" && restored.TmcReleaseChannel == "stable" &&
            restored.TlReleaseChannel == "beta", "independent persistence");
        Check(MapReleaseChannels.IsDowngrade("1.0.0", "0.5.19"), "explicit downgrade");
        Check(!MapReleaseChannels.IsDowngrade("0.5.19", "1.0.0"), "normal upgrade");
        var stable = "https://example.test/tmb/stable.json";
        var beta = "https://example.test/tmb/beta.json";
        var handler = new ManifestHandler(req => {
            var channel = req.AbsolutePath.EndsWith("beta.json") ? "beta" : "stable";
            return Json("TMB", channel, true, channel == "beta" ? "1.0.0" : "0.5.19");
        });
        using var client = new HttpClient(handler);
        async Task<TmbReleaseManifest?> Read(string channel, bool refresh = false) =>
            await MapReleaseChannels.ReadAsync<TmbReleaseManifest>(client, stable, beta, channel, "TMB",
                m => (m.Product, m.Channel, m.Available, m.Version, m.Url, m.Sha256, m.Bytes), refresh);
        Check((await Read("stable"))?.Version == "0.5.19", "stable TMB");
        Check((await Read("beta", true))?.Version == "1.0.0" &&
            handler.Last!.AbsolutePath.EndsWith("beta.json") && handler.Last.Query.Contains("refresh="), "beta TMB");
        handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        Check(await Read("beta") is null, "missing beta no fallback");
        handler.Respond = _ => Json("TMB", "beta", false, "0.5.8");
        Check(await Read("beta") is null, "unavailable beta no install");
        handler.Respond = _ => Json("TMB", "stable", true, "0.5.19");
        await Reject(() => Read("beta"));
        handler.Respond = _ => Json("TMC", "beta", true, "1.0.0");
        await Reject(() => Read("beta"));
        var tmc = await MapReleaseChannels.ReadAsync<TmcReleaseManifest>(client,
            "https://example.test/tmc/stable.json", "https://example.test/tmc/beta.json", "beta", "TMC",
            m => (m.Product, m.Channel, m.Available, m.Version, m.Url, m.Sha256, m.Bytes));
        Check(tmc?.Version == "1.0.0" && handler.Last!.AbsolutePath == "/tmc/beta.json", "TMC channel");
        Console.WriteLine("Independent release channels verified.");
    }
    static void Check(bool value, string name) { if (!value) throw new Exception("FAILED: " + name); }
    static async Task Reject(Func<Task> action)
    {
        try { await action(); } catch (InvalidDataException) { return; }
        throw new Exception("Wrong manifest accepted");
    }
    static HttpResponseMessage Json(string product, string channel, bool available, string version) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new {
            product, channel, available, version, platforms = new Dictionary<string, object> {
                ["windows-x64-portable"] = new { fileName = "portable.exe", url = "https://example.test/portable.exe",
                    sha256 = new string('a',64), bytes = 4 }
            }
        })) };
    sealed class ManifestHandler(Func<Uri,HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Func<Uri,HttpResponseMessage> Respond { get; set; } = respond;
        public Uri? Last { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { Last = request.RequestUri!; return Task.FromResult(Respond(Last)); }
    }
}
