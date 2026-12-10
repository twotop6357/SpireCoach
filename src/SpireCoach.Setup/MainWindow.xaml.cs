using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using SpireCoach.Core;

namespace SpireCoach.Setup;

/// <summary>
/// 설치 마법사 창. 설치된 게임의 위치·버전과 설치된 SpireCoach 버전을 먼저 보여 주고,
/// GitHub 저장소의 최신 릴리스를 확인해 내려받아 설치한다.
/// <c>--package &lt;zip 경로&gt;</c>로 실행하면 내려받지 않고 그 파일을 설치한다(인터넷 없이 설치, 배포 전 확인용).
/// </summary>
public partial class MainWindow : Window
{
    private const string PackageOption = "--package";
    private const double BytesPerMegabyte = 1024 * 1024;
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);    // 최신 버전 확인을 기다리는 시간
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10); // 배포 묶음 내려받기를 기다리는 시간

    private readonly HttpClient _http = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly string _dataDir = PackageInstaller.DefaultDataDir;

    private GameInstall? _game;
    private Release? _latest;       // GitHub에서 확인한 최신 릴리스. 확인하지 못했으면 null
    private string? _localPackage;  // --package로 받은 zip 경로. 없으면 null
    private bool _installing;       // true면 내려받거나 설치하는 중이라 설치 버튼을 다시 받지 않는다
    private bool _copying;          // true면 파일을 복사하는 중이라 창을 닫지 못하게 한다

    public MainWindow() => InitializeComponent();

    // 이벤트 진입점. 감지와 버전 확인의 실패는 화면에 보여 주고 기록한다.
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await DetectAsync();
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // 창을 닫는 중이다
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[MainWindow] Detection failed: {ex}");
            MessageText.Text = "설치 상태를 확인하지 못했습니다: " + FirstLine(ex.Message);
        }
    }

    // 게임 위치·버전, 설치된 버전, 최신 버전을 차례로 채운다.
    private async Task DetectAsync()
    {
        _game = GameInstall.Find();
        GamePathText.Text = _game?.Root ?? "찾지 못했습니다";
        GameVersionText.Text = _game?.Version ?? "-";
        var installed = PackageInstaller.InstalledVersion(_dataDir);
        InstalledText.Text = installed is null ? "설치되어 있지 않음" : $"v{installed}";

        var args = Environment.GetCommandLineArgs();
        int option = Array.IndexOf(args, PackageOption);
        if (option >= 0)
        {
            _localPackage = args.ElementAtOrDefault(option + 1);
            if (!File.Exists(_localPackage)) throw new FileNotFoundException($"Package file '{_localPackage}' was not found.");
            LatestText.Text = "파일에서 설치: " + Path.GetFileName(_localPackage);
        }
        else
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
                timeout.CancelAfter(CheckTimeout);
                _latest = await Release.FetchLatestAsync(_http, timeout.Token);
                LatestText.Text = $"v{_latest.Version}" + (installed is null ? "" : installed >= _latest.Version ? " (최신 상태입니다)" : " (업데이트가 있습니다)");
            }
            catch (Exception ex) when (!_closing.IsCancellationRequested)
            {
                Trace.TraceError($"[MainWindow] Update check failed: {ex}");
                LatestText.Text = "확인하지 못했습니다";
                MessageText.Text = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound }
                    ? "아직 배포된 버전이 없습니다."
                    : "최신 버전을 확인하지 못했습니다. 인터넷 연결을 확인한 뒤 다시 실행해 주세요.\n" + FirstLine(ex.Message);
            }
        }

        if (_game is null)
            MessageText.Text = "Slay the Spire 2가 설치된 위치를 찾지 못했습니다. Steam에서 게임을 설치한 뒤 다시 실행해 주세요.";
        bool upToDate = installed is not null && _latest is not null && installed >= _latest.Version;
        InstallButton.Content = installed is null ? "설치" : upToDate ? "다시 설치" : "업데이트";
        InstallButton.IsEnabled = _game is not null && (_latest is not null || _localPackage is not null);
    }

    // 이벤트 진입점. 내려받아 설치하고, 실패하면 첫 화면으로 돌아가 이유를 보여 준다. 자동으로 다시 시도하지 않는다.
    private async void OnInstall(object sender, RoutedEventArgs e)
    {
        if (_installing || _game is null) return; // 연타 방지
        if (IsRunning("SlayTheSpire2") || IsRunning("SpireCoach.Overlay"))
        {
            MessageText.Text = "Slay the Spire 2와 SpireCoach 오버레이를 끈 뒤 다시 눌러 주세요.";
            return;
        }

        _installing = true;
        InstallButton.IsEnabled = false;
        MessageText.Text = "";
        Show(ProgressPanel, "설치하는 중", "끝날 때까지 창을 닫지 마세요.");
        string? download = null;
        try
        {
            var package = _localPackage;
            if (package is null)
            {
                download = Path.Combine(_dataDir, "setup-download.zip");
                await DownloadAsync(_latest!.PackageUrl, download);
                package = download;
            }

            ProgressText.Text = "파일을 설치하는 중입니다.";
            Progress.IsIndeterminate = true;
            _copying = true;
            string saveNote = ""; // 세이브 복사 결과. 완료 화면에 덧붙인다
            try
            {
                await Task.Run(() => PackageInstaller.Install(package, _game.Root, _dataDir));
                try
                {
                    int profiles = await Task.Run(() => SaveCopier.CopyToModded(SaveCopier.DefaultSaveRoot));
                    if (profiles > 0) saveNote = $"기존 세이브(프로필 {profiles}개)를 모드용 세이브로 복사했습니다. 원래 세이브는 그대로 있습니다.\n\n";
                    Trace.TraceInformation($"[MainWindow] Copied saves of {profiles} profile(s) to the modded save folder");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 세이브 복사는 부가 기능이라 실패해도 설치는 끝난 것으로 본다. 원래 세이브는 건드리지 않는다.
                    Trace.TraceError($"[MainWindow] Save copy failed: {ex}");
                    saveNote = "기존 세이브를 모드용 세이브로 복사하지 못했습니다. 게임에서 진행도가 비어 보이면 README의 세이브 안내를 참고해 주세요.\n\n";
                }
            }
            finally
            {
                _copying = false;
            }

            DoneText.Text = $"SpireCoach{(_latest is null ? "" : $" v{_latest.Version}")}를 설치했습니다.\n\n" + saveNote +
                "1. 게임 설정에서 화면 모드를 테두리 없는 창 모드로 바꿉니다.\n" +
                "2. 게임을 켜고 런을 시작하면 오버레이가 화면 오른쪽 위에 나타납니다.\n\n" +
                "업데이트가 나오면 이 설치 프로그램을 다시 실행하면 됩니다.";
            Show(DonePanel, "설치 완료", "설치가 끝났습니다.");
            InstallButton.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // 창을 닫는 중이다
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[MainWindow] Install failed: {ex}");
            Show(DetectPanel, "SpireCoach 설치", "설치하지 못했습니다. 아래 내용을 확인한 뒤 다시 눌러 주세요.");
            MessageText.Text = "설치하지 못했습니다: " + FirstLine(ex.Message);
            InstallButton.IsEnabled = true;
        }
        finally
        {
            _installing = false;
            if (download is not null) File.Delete(download);
        }
    }

    // 배포 묶음을 파일로 내려받으며 진행률을 보여 준다.
    private async Task DownloadAsync(string url, string path)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        timeout.CancelAfter(DownloadTimeout);
        ProgressText.Text = "내려받는 중입니다.";
        Progress.IsIndeterminate = true;
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? 0; // 바이트. 서버가 알려 주지 않으면 0
        Progress.IsIndeterminate = total == 0;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
        await using var target = File.Create(path);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            done += read;
            if (total == 0) continue;
            Progress.Value = 100.0 * done / total;
            ProgressText.Text = $"내려받는 중입니다. {done / BytesPerMegabyte:F0} / {total / BytesPerMegabyte:F0} MB";
        }
    }

    // 세 단계 중 하나만 보이게 하고 머리말을 바꾼다.
    private void Show(UIElement panel, string title, string subtitle)
    {
        foreach (var each in new UIElement[] { DetectPanel, ProgressPanel, DonePanel })
            each.Visibility = each == panel ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Text = title;
        SubtitleText.Text = subtitle;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    // 파일을 복사하는 도중에 닫으면 설치가 반쯤 된 채로 남으므로 막는다. 내려받는 중에는 닫을 수 있다.
    private void OnClosing(object? sender, CancelEventArgs e) => e.Cancel = _copying;

    private void OnClosed(object? sender, EventArgs e)
    {
        _closing.Cancel();
        _closing.Dispose();
        _http.Dispose();
    }

    private static bool IsRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static string FirstLine(string text) => text.Split('\n')[0].Trim();
}
