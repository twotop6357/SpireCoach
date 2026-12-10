using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SpireCoach.Core;

/// <summary>설치된 Slay the Spire 2의 위치와 버전.</summary>
/// <param name="Root">게임 설치 폴더.</param>
/// <param name="Version"><c>release_info.json</c>의 버전 문자열(예: v0.114.0). 못 읽으면 "unknown".</param>
public sealed record GameInstall(string Root, string Version)
{
    private const string PckName = "SlayTheSpire2.pck";

    /// <summary>카드 텍스트가 들어 있는 Godot 리소스 팩.</summary>
    public string PckPath => Path.Combine(Root, PckName);

    /// <summary>카드 클래스가 들어 있는 게임 어셈블리.</summary>
    public string AssemblyPath => Path.Combine(Root, "data_sts2_windows_x86_64", "sts2.dll");

    /// <summary>Steam 라이브러리 폴더들에서 게임을 찾는다. 없으면 null.</summary>
    public static GameInstall? Find()
    {
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam)
            return null;

        var libraries = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            libraries.AddRange(Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")
                .Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));

        foreach (var library in libraries)
        {
            var root = Path.Combine(library, "steamapps", "common", "Slay the Spire 2");
            if (File.Exists(Path.Combine(root, PckName)))
                return new GameInstall(Path.GetFullPath(root), ReadVersion(root));
        }
        return null;
    }

    private static string ReadVersion(string root)
    {
        var info = Path.Combine(root, "release_info.json");
        if (!File.Exists(info)) return "unknown";
        using var doc = JsonDocument.Parse(File.ReadAllText(info));
        return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() ?? "unknown" : "unknown";
    }
}
