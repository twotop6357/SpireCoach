using System.Text.Json;

namespace SpireCoach.Core;

/// <summary>GitHub 저장소에 올라온 배포판 하나.</summary>
/// <param name="Version">릴리스 태그(예: v0.2.0)에서 읽은 버전.</param>
/// <param name="PackageUrl">배포 묶음(<see cref="PackageName"/>)을 내려받는 주소.</param>
public sealed record Release(Version Version, string PackageUrl)
{
    /// <summary>업데이트를 확인하는 GitHub 저장소(소유자/이름).</summary>
    public const string Repository = "twotop6357/SpireCoach";

    /// <summary>릴리스에 첨부하는 배포 묶음의 파일 이름.</summary>
    public const string PackageName = "SpireCoach.zip";

    /// <summary>GitHub "최신 릴리스" API 응답을 읽는다. 응답은 신뢰 경계라 태그와 주소를 검사한다.</summary>
    /// <exception cref="InvalidDataException">태그가 버전이 아니거나, 배포 묶음이 없거나, 주소가 GitHub HTTPS가 아닐 때.</exception>
    public static Release Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var version))
            throw new InvalidDataException($"Release tag '{tag}' is not a version.");

        foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != PackageName) continue;
            var url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com")
                throw new InvalidDataException($"Release package URL is not a GitHub HTTPS address: {url}");
            return new Release(version, url);
        }
        throw new InvalidDataException($"Release {tag} has no {PackageName} asset.");
    }

    /// <summary>저장소의 최신 릴리스를 조회한다. 저장소가 비공개거나 릴리스가 없으면 HTTP 404로 실패한다.</summary>
    public static async Task<Release> FetchLatestAsync(HttpClient http, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("SpireCoach-Setup"); // GitHub API는 User-Agent가 없으면 거절한다
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(ct));
    }
}
