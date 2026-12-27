using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicLab;

public record CoverArtCandidate(string Id, string Title, string Artist, string Year, string CoverData, string Source);

public static class CoverArtService
{
    sealed class SearchResponse
    {
        [JsonPropertyName("release-groups")] public List<ReleaseGroup> ReleaseGroups { get; set; } = [];
    }

    sealed class ReleaseGroup
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("first-release-date")] public string Date { get; set; } = "";
        [JsonPropertyName("artist-credit")] public List<ArtistCredit> Credits { get; set; } = [];
    }

    sealed class ArtistCredit
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
    }

    sealed class ArtResponse
    {
        [JsonPropertyName("images")] public List<ArtImage> Images { get; set; } = [];
    }

    sealed class ArtImage
    {
        [JsonPropertyName("front")] public bool Front { get; set; }
        [JsonPropertyName("approved")] public bool Approved { get; set; }
        [JsonPropertyName("image")] public string Image { get; set; } = "";
        [JsonPropertyName("thumbnails")] public Dictionary<string, string> Thumbnails { get; set; } = [];
    }

    sealed class DeezerResponse
    {
        [JsonPropertyName("data")] public List<DeezerAlbum> Data { get; set; } = [];
    }

    sealed class DeezerAlbum
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("cover_big")] public string CoverBig { get; set; } = "";
        [JsonPropertyName("artist")] public DeezerArtist Artist { get; set; } = new();
    }

    sealed class DeezerArtist
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
    }

    readonly record struct ProviderResult(IReadOnlyList<CoverArtCandidate> Results, bool Failed);

    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 5_000_000 };
    static readonly ConcurrentDictionary<string, (DateTime Saved, IReadOnlyList<CoverArtCandidate> Results)> Cache = new(StringComparer.OrdinalIgnoreCase);

    static CoverArtService() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("FirstDraft/0.17.0 (+https://github.com/dottereldesign/first-draft)");

    public static async Task<IReadOnlyList<CoverArtCandidate>> Find(string artist, string album, string title, CancellationToken cancellationToken = default)
    {
        artist = Clean(artist, 200);
        album = Clean(album, 300);
        title = Clean(title, 300);
        string release = string.IsNullOrWhiteSpace(album) ? title : album;
        if (string.IsNullOrWhiteSpace(release)) throw new InvalidDataException("Add an album or song title before finding cover art.");

        string key = artist + '\n' + release;
        if (Cache.TryGetValue(key, out var cached) && cached.Saved > DateTime.UtcNow.AddMinutes(-20)) return cached.Results;

        var musicBrainzTask = TryProvider(() => FindMusicBrainz(artist, release, cancellationToken), cancellationToken);
        var deezerTask = TryProvider(() => FindDeezer(artist, release, cancellationToken), cancellationToken);
        await Task.WhenAll(musicBrainzTask, deezerTask);
        var musicBrainz = await musicBrainzTask;
        var deezer = await deezerTask;

        var results = musicBrainz.Results.Concat(deezer.Results)
            .GroupBy(x => Normalize(x.Artist) + "\n" + Normalize(x.Title), StringComparer.Ordinal)
            .Select(x => x.First())
            .Take(10)
            .ToArray();
        if (results.Length == 0 && musicBrainz.Failed && deezer.Failed)
            throw new InvalidOperationException("The cover services are unavailable right now. You can still choose an image manually.");

        Cache[key] = (DateTime.UtcNow, results);
        return results;
    }

    static async Task<ProviderResult> TryProvider(Func<Task<IReadOnlyList<CoverArtCandidate>>> find, CancellationToken token)
    {
        try { return new(await find(), false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new([], true); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException) { return new([], true); }
    }

    static async Task<IReadOnlyList<CoverArtCandidate>> FindMusicBrainz(string artist, string release, CancellationToken token)
    {
        string query = (string.IsNullOrWhiteSpace(artist) ? "" : $"artist:{Quote(artist)} AND ") + $"releasegroup:{Quote(release)}";
        string url = "https://musicbrainz.org/ws/2/release-group/?fmt=json&limit=10&query=" + Uri.EscapeDataString(query);
        var found = await MusicBrainz<SearchResponse>(url, token) ?? new();
        var results = new List<CoverArtCandidate>();
        foreach (var group in (found.ReleaseGroups ?? []).Where(x => x != null && Guid.TryParse(x.Id, out _)).Take(8))
        {
            var candidate = await MusicBrainzCandidate(group, token);
            if (candidate != null) results.Add(candidate);
            if (results.Count == 6) break;
        }
        return results;
    }

    static async Task<IReadOnlyList<CoverArtCandidate>> FindDeezer(string artist, string release, CancellationToken token)
    {
        string query = (string.IsNullOrWhiteSpace(artist) ? "" : $"artist:{Quote(artist)} ") + $"album:{Quote(release)}";
        string url = "https://api.deezer.com/search/album?limit=12&q=" + Uri.EscapeDataString(query);
        var found = await Client.GetFromJsonAsync<DeezerResponse>(url, Json.Options, token) ?? new();
        string wantedArtist = Normalize(artist), wantedRelease = Normalize(release);
        var matches = (found.Data ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x.CoverBig) && TitleMatches(wantedRelease, Normalize(x.Title)) && ArtistMatches(wantedArtist, Normalize(x.Artist?.Name ?? "")))
            .Take(6);
        var results = new List<CoverArtCandidate>();
        foreach (var match in matches)
        {
            string? coverData = await DownloadImage(match.CoverBig, uri => uri.Host.EndsWith(".dzcdn.net", StringComparison.OrdinalIgnoreCase), token);
            if (coverData != null) results.Add(new($"deezer-{match.Id}", Clean(match.Title, 300), Clean(match.Artist?.Name ?? "", 300), "", coverData, "Deezer"));
        }
        return results;
    }

    static async Task<T?> MusicBrainz<T>(string url, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            if (attempt < 2 && response.StatusCode is System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(1100 * (attempt + 1)), token);
                continue;
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(Json.Options, token);
        }
    }

    static async Task<CoverArtCandidate?> MusicBrainzCandidate(ReleaseGroup group, CancellationToken token)
    {
        try
        {
            var art = await Client.GetFromJsonAsync<ArtResponse>($"https://coverartarchive.org/release-group/{group.Id}", Json.Options, token);
            var image = art?.Images?.OrderByDescending(x => x.Front).ThenByDescending(x => x.Approved).FirstOrDefault();
            if (image == null) return null;
            string imageUrl = image.Thumbnails?.GetValueOrDefault("500") ?? image.Thumbnails?.GetValueOrDefault("250") ?? image.Image;
            string? coverData = await DownloadImage(imageUrl, uri => uri.Host.Equals("coverartarchive.org", StringComparison.OrdinalIgnoreCase), token, upgradeTrustedHttp: true);
            if (coverData == null) return null;
            string credited = string.Join(" & ", (group.Credits ?? []).Select(x => x.Name).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase));
            string date = group.Date ?? "";
            return new(group.Id, Clean(group.Title ?? "", 300), Clean(credited, 300), date.Length >= 4 ? date[..4] : "", coverData, "MusicBrainz · Cover Art Archive");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException) { return null; }
    }

    static async Task<string?> DownloadImage(string imageUrl, Func<Uri, bool> trustedHost, CancellationToken token, bool upgradeTrustedHttp = false)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) || !trustedHost(uri)) return null;
        if (upgradeTrustedHttp && uri.Scheme == Uri.UriSchemeHttp) uri = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
        if (uri.Scheme != Uri.UriSchemeHttps) return null;
        using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode) return null;
        string mime = response.Content.Headers.ContentType?.MediaType ?? "";
        if (mime is not ("image/jpeg" or "image/png")) return null;
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(token);
        if (bytes.Length is < 1 or > 4_000_000) return null;
        return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
    }

    static bool TitleMatches(string wanted, string found) => wanted == found || (wanted.Length >= 5 && (wanted.Contains(found, StringComparison.Ordinal) || found.Contains(wanted, StringComparison.Ordinal)));
    static bool ArtistMatches(string wanted, string found) => string.IsNullOrWhiteSpace(wanted) || wanted == found || (wanted.Length >= 4 && (wanted.Contains(found, StringComparison.Ordinal) || found.Contains(wanted, StringComparison.Ordinal)));
    static string Normalize(string value) => new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    static string Quote(string value) => '"' + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + '"';
    static string Clean(string value, int max) => new string(value.Where(x => !char.IsControl(x)).Take(max).ToArray()).Trim();
}
