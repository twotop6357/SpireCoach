namespace SpireCoach.Core;

/// <summary>
/// 모드를 켜면 게임이 세이브를 <c>modded</c> 폴더에 따로 둬서 진행도가 초기화된 것처럼 보인다.
/// 모드용 세이브가 비어 있는 프로필에 모드 없는 세이브를 복사해 준다. 이미 있는 파일은 덮어쓰지 않는다.
/// </summary>
public static class SaveCopier
{
    private const int ProfileCount = 3;                 // 게임의 세이브 프로필 수
    private const string ModdedDir = "modded";          // 모드를 켰을 때 게임이 쓰는 하위 폴더
    private const string SavesDir = "saves";
    private const string ProfileFile = "profile.save";  // 어느 프로필을 쓰는지 기록한 파일
    private const string ProgressFile = "progress.save"; // 해금과 진행도. 이 파일이 있으면 그 프로필에 세이브가 있다고 본다

    // 게임이 계정 폴더를 두는 플랫폼 폴더 이름(Steam, 그 밖의 실행).
    private static readonly string[] Platforms = ["steam", "default"];

    /// <summary>게임이 세이브를 두는 폴더(<c>%APPDATA%\SlayTheSpire2</c>).</summary>
    public static string DefaultSaveRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SlayTheSpire2");

    /// <summary>
    /// 모든 계정에서, 모드 없는 세이브는 있는데 모드용 세이브가 없는 프로필을 찾아 복사한다.
    /// 반복 호출해도 안전하다(복사가 끝난 프로필은 다시 건드리지 않는다).
    /// </summary>
    /// <returns>복사한 프로필 수.</returns>
    public static int CopyToModded(string saveRoot)
    {
        int copied = 0;
        foreach (var platform in Platforms.Select(p => Path.Combine(saveRoot, p)).Where(Directory.Exists))
        foreach (var account in Directory.GetDirectories(platform))
        {
            var modded = Path.Combine(account, ModdedDir);
            for (int profile = 1; profile <= ProfileCount; profile++)
            {
                var source = Path.Combine(account, $"profile{profile}", SavesDir);
                var target = Path.Combine(modded, $"profile{profile}", SavesDir);
                if (!File.Exists(Path.Combine(source, ProgressFile)) || File.Exists(Path.Combine(target, ProgressFile))) continue;

                // 진행도 파일을 맨 마지막에 복사해, 도중에 끊기면 다음 실행에서 이 프로필을 다시 복사하게 한다.
                foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories)
                             .OrderBy(f => Path.GetFileName(f) == ProgressFile ? 1 : 0))
                    CopyIfMissing(file, Path.Combine(target, Path.GetRelativePath(source, file)));
                copied++;
            }
            // 프로필을 하나라도 옮겼으면 어느 프로필을 쓰는지도 맞춰 준다.
            if (copied > 0 && File.Exists(Path.Combine(account, ProfileFile)))
                CopyIfMissing(Path.Combine(account, ProfileFile), Path.Combine(modded, ProfileFile));
        }
        return copied;
    }

    private static void CopyIfMissing(string source, string target)
    {
        if (File.Exists(target)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target);
    }
}
