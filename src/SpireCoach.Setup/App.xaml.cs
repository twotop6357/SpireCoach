using System.Diagnostics;
using System.IO;
using System.Windows;
using SpireCoach.Core;

namespace SpireCoach.Setup;

/// <summary>설치 마법사 진입점. 로그 파일을 연결한다. 창은 <c>App.xaml</c>의 StartupUri가 띄운다.</summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        Directory.CreateDirectory(PackageInstaller.DefaultDataDir);
        Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(PackageInstaller.DefaultDataDir, "setup.log")));
        Trace.AutoFlush = true;
        // 처리하지 않은 예외는 기록만 하고 그대로 종료되게 둔다.
        DispatcherUnhandledException += (_, args) => Trace.TraceError($"[App] Unhandled exception: {args.Exception}");
        base.OnStartup(e);
    }
}
