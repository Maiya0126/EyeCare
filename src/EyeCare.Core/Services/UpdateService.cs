using System.Text.Json;

namespace EyeCare.Services;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Failed,
}

public sealed record UpdateRelease(
    Version Version,
    string TagName,
    string Name,
    string HtmlUrl,
    string DownloadUrl,
    string Notes);

public sealed record UpdateCheckResult(UpdateCheckStatus Status, UpdateRelease? Release, string? ErrorMessage = null);

/// <summary>通过 GitHub Releases API 检查新版，并解析发布信息。</summary>
public static class UpdateService
{
    public const string Owner = "Maiya0126";
    public const string Repo = "EyeCare";
    public const string LatestReleaseUrl = "https://api.github.com/repos/Maiya0126/EyeCare/releases/latest";
    public const string ReleasesPageUrl = "https://github.com/Maiya0126/EyeCare/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("EyeCare-UpdateChecker/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version NormalizeVersion(Version value) =>
        new(Math.Max(value.Major, 0), Math.Max(value.Minor, 0), Math.Max(value.Build, 0));

    public static string FormatVersion(Version value)
    {
        var normalized = NormalizeVersion(value);
        return $"{normalized.Major}.{normalized.Minor}.{normalized.Build}";
    }

    /// <summary>把 Release 的 tag_name（如 v1.2.3 或 1.2.3-beta）解析为三段版本号。</summary>
    public static Version? ParseVersionTag(string? tag)
    {
        var text = (tag ?? "").Trim();
        if (text.Length == 0) return null;
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text[1..];
        var cut = text.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) text = text[..cut];
        return Version.TryParse(text, out var parsed) ? NormalizeVersion(parsed) : null;
    }

    public static bool IsNewer(Version latest, Version current) =>
        NormalizeVersion(latest) > NormalizeVersion(current);

    public static bool TryParseLatestRelease(string? json, out UpdateRelease? release)
    {
        release = null;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return false;
            if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) return false;

            var tag = ReadString(root, "tag_name");
            var version = ParseVersionTag(tag);
            if (version is null) return false;

            var htmlUrl = ReadString(root, "html_url");
            if (htmlUrl.Length == 0) htmlUrl = ReleasesPageUrl;
            var name = ReadString(root, "name");
            if (name.Length == 0) name = tag;
            var notes = ReadString(root, "body");

            var downloadUrl = "";
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object) continue;
                    var assetName = ReadString(asset, "name");
                    if (!assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    downloadUrl = ReadString(asset, "browser_download_url");
                    if (assetName.Equals("EyeCare.exe", StringComparison.OrdinalIgnoreCase)) break;
                }
            }

            release = new UpdateRelease(version, tag, name, htmlUrl, downloadUrl, notes);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? (value.GetString() ?? "").Trim()
            : "";

    public static async Task<UpdateCheckResult> CheckAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await Http.GetAsync(LatestReleaseUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(UpdateCheckStatus.Failed, null, $"GitHub 返回 {(int)response.StatusCode}");
            }
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!TryParseLatestRelease(json, out var release) || release is null)
            {
                return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "无法解析更新信息");
            }
            return IsNewer(release.Version, currentVersion)
                ? new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, release)
                : new UpdateCheckResult(UpdateCheckStatus.UpToDate, release);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Failed, null, ex.Message);
        }
    }
}
