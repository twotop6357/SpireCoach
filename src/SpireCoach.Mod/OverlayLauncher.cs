using System.Diagnostics;
using MegaCrit.Sts2.Core.Logging;

namespace SpireCoach.Mod;

/// <summary>게임이 켜질 때 오버레이를 함께 띄운다. 오버레이는 런이 시작되면 나타나고 게임이 끝나면 스스로 끝난다.</summary>
internal static class OverlayLauncher
{
    // 설치 스크립트(tools/install-mod.ps1)가 오버레이를 두는 위치와 같아야 한다.
    private static readonly string OverlayPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpireCoach", "app", "SpireCoach.Overlay.exe");

    /// <summary>오버레이를 띄운다. 설치되어 있지 않으면 로그만 남긴다(오버레이를 직접 실행해 쓰는 경우).</summary>
    public static void Start()
    {
        if (!File.Exists(OverlayPath))
        {
            Log.Info("[OverlayLauncher] Overlay is not installed, start it manually");
            return;
        }
        // 게임 프로세스 ID를 넘겨, 오버레이가 게임이 끝나는 것을 보고 함께 끝나게 한다.
        using var process = Process.Start(new ProcessStartInfo(OverlayPath, $"--game-pid {Environment.ProcessId}") { UseShellExecute = false });
        Log.Info("[OverlayLauncher] Started the overlay");
    }
}
