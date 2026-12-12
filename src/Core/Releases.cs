using System.Text.Json;
using System.Text.RegularExpressions;

namespace DctLauncher;

public sealed record Release(string Id, string Version, string Title, string Summary, bool Experimental,
    string Url, string Sha256, long Size, string Page);

/// <summary>Release lists and downloads from GitHub. Nothing is used before its checksum matches.</summary>
public sealed class Releases
{
    // Tested with this exact build; later UE4SS builds may behave differently.
    public static readonly Release Ue4ss = new("UE4SS", "4.0.0", "UE4SS", "", false,
        "https://github.com/UE4SS-RE/RE-UE4SS/releases/download/v4.0.0/UE4SS_v4.0.0.zip",
        "251ad0d1381a241750e036f5918cbf2b5d7ec58ebc608cb2dd09d459d0c81e45", 8758673,
        "https://github.com/UE4SS-RE/RE-UE4SS/releases/tag/v4.0.0");
    public const string Ue4ssDllSha = "3843d81a8280096b0de3c750eebf15507e374c250dc551cbf07e7be7acc1e2ba";

    const long MaxDownload = 64 * 1024 * 1024;
    readonly string _cache;
    readonly HttpClient _http;

    public Releases(Env env, HttpMessageHandler? handler = null)
    {
        _cache = Path.Combine(env.DataDir, "cache");
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromMinutes(5);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DCT-Launcher");
    }

    /// <summary>The newest finished ModKit, or null. Every mod depends on it, so pre-releases are never offered.</summary>
    public async Task<Release?> ModKit(bool refresh) =>
        Parse(await Fetch("DCTModKit", refresh), "DCTModKit").FirstOrDefault(r => !r.Experimental);
    public async Task<List<Release>> Mods(bool refresh) => Parse(await Fetch("DCT-Mods", refresh), null);

    async Task<string> Fetch(string repo, bool refresh)
    {
        var file = Path.Combine(_cache, repo + ".json");
        var fresh = File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromMinutes(15);
        if (fresh && !refresh) return File.ReadAllText(file);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var json = await _http.GetStringAsync($"https://api.github.com/repos/MajinBarx/{repo}/releases?per_page=100", cts.Token);
            Parse(json, null);
            Util.WriteText(file, json);
            return json;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            if (File.Exists(file)) return File.ReadAllText(file);
            throw new UserError("GitHub can't be reached right now. Check your connection and try again.");
        }
    }

    /// <summary>Newest release per id; a pre-release only counts if there is no finished one. Tags are "Id-v1.2.3", or "v1.2.3" when the repo holds one thing (soleId).</summary>
    public static List<Release> Parse(string json, string? soleId)
    {
        var best = new Dictionary<string, Release>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            var m = Regex.Match(r.Str("tag_name") ?? "", @"^(?:(?<id>[\w-]+)-)?v(?<v>\d+(\.\d+)*)$");
            var id = soleId ?? m.Groups["id"].Value;
            if (!m.Success || id == "" || (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True)) continue;
            var version = m.Groups["v"].Value;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                var digest = a.Str("digest") ?? "";
                var url = a.Str("browser_download_url") ?? "";
                if (a.Str("name") != $"{id}-v{version}.zip" || !digest.StartsWith("sha256:") ||
                    !url.StartsWith("https://github.com/MajinBarx/", StringComparison.Ordinal)) continue;
                var pre = r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
                if (best.TryGetValue(id, out var old) &&
                    (old.Experimental == pre ? Util.CompareVersions(old.Version, version) >= 0 : pre)) continue;
                var title = Regex.Replace(r.Str("name") ?? id, @"\s*[-–]?\s*v?\d+\.\d+(\.\d+)?.*$", "").Trim();
                var summary = (r.Str("body") ?? "").Split('\n').Select(l => l.Trim())
                    .FirstOrDefault(l => l.Length > 0 && char.IsLetter(l[0])) ?? "";
                best[id] = new Release(id, version, title == "" ? id : title, summary,
                    pre, url, digest[7..].ToLowerInvariant(), a.GetProperty("size").GetInt64(), r.Str("html_url") ?? "");
            }
        }
        return [.. best.Values];
    }

    public async Task<string> Download(Release r)
    {
        Directory.CreateDirectory(_cache);
        var file = Path.Combine(_cache, $"{r.Id}-{r.Sha256[..12]}.zip");
        if (File.Exists(file) && Util.Sha256(file) == r.Sha256) return file;
        var tmp = file + ".part";
        try
        {
            using var res = await _http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead);
            res.EnsureSuccessStatusCode();
            await using (var src = await res.Content.ReadAsStreamAsync())
            await using (var dst = File.Create(tmp))
            {
                var buf = new byte[81920];
                long total = 0;
                int n;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    if ((total += n) > MaxDownload) throw new UserError($"The download of {r.Title} is larger than expected and was stopped.");
                    await dst.WriteAsync(buf.AsMemory(0, n));
                }
            }
            if (Util.Sha256(tmp) != r.Sha256)
                throw new UserError($"The download of {r.Title} is damaged or was changed. Nothing was installed. Try again.");
            File.Move(tmp, file, true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            throw new UserError($"{r.Title} could not be downloaded. Check your connection and try again.");
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
