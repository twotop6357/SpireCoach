using System.Diagnostics;
using System.IO;
using System.Windows;

namespace SpireCoach.Overlay;

/// <summary>앱 진입점. 로그 파일을 연결한다.</summary>
public partial class App : Application
{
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
    }
}
