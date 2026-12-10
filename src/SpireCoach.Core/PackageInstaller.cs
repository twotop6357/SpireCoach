using System.IO.Compression;

namespace SpireCoach.Core;

/// <summary>
/// 배포 묶음(zip)을 설치한다. 묶음 안의 <c>mod/</c>는 게임의 <c>mods\SpireCoach</c>로,
/// <c>app/</c>(오버레이)와 <c>meta.json</c>(덱 데이터)은 데이터 폴더로 간다.
/// </summary>
public static class PackageInstaller
{
    private const string ModId = "SpireCoach";         // 게임 mods 폴더 안의 폴더 이름
    private const string VersionFile = "version.txt";  // app 폴더 안에 설치된 버전을 적어 두는 파일

    // 묶음에 반드시 있어야 하는 파일. 하나라도 없으면 아무것도 설치하지 않는다.
    private static readonly string[] RequiredFiles =
        ["mod/SpireCoach.dll", "mod/SpireCoach.json", "app/SpireCoach.Overlay.exe", "app/" + VersionFile, "meta.json"];

    /// <summary>기본 데이터 폴더(사용자별 로컬 앱 데이터의 SpireCoach).</summary>
    public static string DefaultDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpireCoach");

    /// <summary>설치된 버전. 설치되어 있지 않거나 설치가 도중에 끊겼으면 null.</summary>
    public static Version? InstalledVersion(string dataDir)
    {
        var file = Path.Combine(dataDir, "app", VersionFile);
        return File.Exists(file) && Version.TryParse(File.ReadAllText(file).Trim(), out var version) ? version : null;
    }

    /// <summary>묶음을 풀어 검사한 뒤 설치한다. 기존 파일은 덮어쓰고, 덱 데이터도 묶음의 것으로 바꾼다.</summary>
    /// <param name="gameRoot">게임 설치 폴더.</param>
    /// <exception cref="InvalidDataException">묶음에 필요한 파일이 없을 때.</exception>
    public static void Install(string packageZip, string gameRoot, string dataDir)
    {
        var staging = Path.Combine(dataDir, "setup-staging");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        try
        {
            ZipFile.ExtractToDirectory(packageZip, staging); // 폴더 밖으로 나가는 항목은 .NET이 예외로 막는다
            foreach (var required in RequiredFiles)
                if (!File.Exists(Path.Combine(staging, required)))
                    throw new InvalidDataException($"Package is missing {required}.");

            // 버전 파일을 먼저 지워, 복사가 도중에 실패하면 "설치 안 됨"으로 보이게 한다.
            Directory.CreateDirectory(Path.Combine(dataDir, "app")); // 첫 설치면 폴더가 없어 File.Delete가 실패한다
            File.Delete(Path.Combine(dataDir, "app", VersionFile));
            CopyDirectory(Path.Combine(staging, "mod"), Path.Combine(gameRoot, "mods", ModId));
            File.Copy(Path.Combine(staging, "meta.json"), Path.Combine(dataDir, "meta.json"), overwrite: true);
            CopyDirectory(Path.Combine(staging, "app"), Path.Combine(dataDir, "app"));
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }
}
