using System.Diagnostics;
using System.IO;
using System.Windows;

namespace SpireCoach.Overlay;

/// <summary>
/// 앱 진입점. 로그 파일을 연결하고 창을 만든다.
/// 게임 안 모드가 <c>--game-pid &lt;프로세스 ID&gt;</c>로 띄우면 런이 시작될 때까지 창을 숨기고, 게임이 끝나면 함께 끝난다.
/// </summary>
public partial class App : Application
{
    private const string GamePidOption = "--game-pid";

    private Process? _game; // 따라 끝날 게임 프로세스. 직접 실행했으면 null
    private Mutex? _single; // 실행 중인 동안 쥐고 있는 중복 실행 방지용 이름 있는 뮤텍스

    protected override void OnStartup(StartupEventArgs e)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpireCoach");
        Directory.CreateDirectory(folder);
        // shortcut: 로그 파일이 계속 커진다, 크기가 문제가 되면 날짜별 파일로 바꾼다
        Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(folder, "overlay.log")));
        Trace.AutoFlush = true;
        // 처리하지 않은 예외는 기록만 하고 그대로 종료되게 둔다.
        DispatcherUnhandledException += (_, args) => Trace.TraceError($"[App] Unhandled exception: {args.Exception}");
        base.OnStartup(e);

        // 게임이 띄운 것과 직접 실행한 것이 겹쳐 창이 두 개 뜨지 않게 한다. 먼저 뜬 쪽이 남는다.
        _single = new Mutex(true, "SpireCoach.Overlay", out bool first);
        if (!first)
        {
            Trace.TraceInformation("[App] Already running, exiting");
            Shutdown();
            return;
        }

        int option = Array.IndexOf(e.Args, GamePidOption);
        bool followsGame = option >= 0;
        if (followsGame && !WatchGame(e.Args.ElementAtOrDefault(option + 1)))
        {
            Shutdown();
            return;
        }
        MainWindow = new MainWindow(hideWithoutRun: followsGame);
        if (!followsGame) MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _game?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }

    // 게임 프로세스가 끝나면 앱을 끝내도록 건다. 게임을 찾지 못했거나 이미 끝났으면 false.
    private bool WatchGame(string? pidText)
    {
        try
        {
            if (!int.TryParse(pidText, out int pid)) throw new ArgumentException($"Invalid process id '{pidText}'.");
            _game = Process.GetProcessById(pid);
            _game.EnableRaisingEvents = true;
            _game.Exited += (_, _) => Dispatcher.BeginInvoke(new Action(Shutdown)); // 워커 스레드에서 오므로 UI 스레드로 넘긴다
            return !_game.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Trace.TraceError($"[App] Cannot follow the game process, exiting: {ex.Message}");
            return false;
        }
    }
}
