using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpireCoach.Core;

namespace SpireCoach.Overlay;

/// <summary>오버레이의 한 줄: 등급 배지, 제목, 설명.</summary>
public sealed record Row(string Badge, Brush BadgeColor, string Title, string Detail);

/// <summary>
/// 게임 위에 떠 있는 오버레이 창. 모드가 쓰는 상태 파일을 주기적으로 읽어
/// 캐릭터, 카드 보상 추천, 덱 방향, 덱 티어리스트를 보여 준다.
/// </summary>
public partial class MainWindow : Window
{
    private const int CoreCardsShown = 4;     // 장. 티어리스트 한 줄에 보여 줄 핵심 카드 수
    private const double ScreenMargin = 20;   // 픽셀. 처음 띄울 때 화면 오른쪽 위 모서리와의 간격
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private static readonly Dictionary<string, Brush> GradeBrushes = new()
    {
        ["S"] = Frozen("#FF7A59"), ["A"] = Frozen("#F2C14E"), ["B"] = Frozen("#7BC67B"),
        ["C"] = Frozen("#6FA8DC"), ["D"] = Frozen("#8C8C8C"),
    };

    private readonly DispatcherTimer _timer = new() { Interval = PollInterval };
    private readonly CancellationTokenSource _closing = new();
    private readonly MetaStore _store = new(MetaStore.DefaultPath);

    private GameInstall? _game;
    private CardCatalog? _catalog;
    private MetaFile? _meta;
    private Advisor? _advisor;
    private GameState? _state;
    private string? _stateKey;  // 마지막으로 그린 상태. 바뀌지 않았으면 다시 그리지 않는다
    private string? _notice;    // 생성 진행 상황이나 오류. 있으면 안내 문구 대신 보여 준다
    private bool _generating;   // true면 덱 데이터를 생성하는 중이라 버튼을 숨긴다

    public MainWindow()
    {
        InitializeComponent();
        Left = SystemParameters.WorkArea.Right - Width - ScreenMargin;
        Top = SystemParameters.WorkArea.Top + ScreenMargin;
        _timer.Tick += (_, _) => Poll();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "게임 데이터를 읽는 중입니다.";
            (_game, _catalog) = await Task.Run(() =>
            {
                var game = GameInstall.Find();
                return (game, game is null ? null : CardCatalog.Build(game));
            });
            if (_game is null || _catalog is null)
            {
                StatusText.Text = "Slay the Spire 2가 설치된 위치를 찾지 못했습니다.";
                return;
            }
            SetMeta(_store.Load(_game.Version));
            _timer.Start();
            Poll();
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[MainWindow] Failed to read game data: {ex}");
            StatusText.Text = "게임 데이터를 읽지 못했습니다: " + FirstLine(ex.Message);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _timer.Stop();
        _closing.Cancel();
        _closing.Dispose();
    }

    private void OnDrag(object sender, MouseButtonEventArgs e) => DragMove();

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // 상태 파일을 읽어 바뀌었을 때만 다시 그린다.
    private void Poll()
    {
        var state = GameState.TryRead(GameState.DefaultPath);
        if (state is null) return; // 파일이 없거나 모드가 쓰는 중이다. 다음 주기에 다시 읽는다

        var key = $"{state.Character}|{string.Join(',', state.Deck)}|{string.Join(',', state.Relics)}|{(state.Choice is null ? "-" : $"{state.Choice.Kind} {state.Choice.Min} {state.Choice.Max} {state.Choice.InCombat} {string.Join(',', state.Choice.Options)}")}";
        if (key == _stateKey) return;
        _stateKey = key;
        _state = state;
        Render();
    }

    private void SetMeta(MetaFile meta)
    {
        _meta = meta;
        _advisor = new Advisor(_catalog!, meta);
        Render();
    }

    // 아직 생성되지 않은 카드풀. 지금 플레이 중인 캐릭터를 맨 앞에 둔다.
    private List<string> MissingPools()
    {
        var current = _state?.Character?.ToLowerInvariant();
        return _catalog!.CharacterPools
            .OrderBy(pool => pool == current ? 0 : 1)
            .Append(MetaGenerator.ColorlessPool)
            .Where(pool => _meta!.Pools.All(done => done.Pool != pool))
            .ToList();
    }

    // 사용자가 버튼을 눌렀을 때만 Claude API를 호출한다. 실패해도 자동으로 다시 시도하지 않는다.
    private async void OnGenerate(object sender, RoutedEventArgs e)
    {
        if (_generating || _game is null || _catalog is null) return; // 연타 방지
        _generating = true;
        _notice = "덱 데이터 생성을 시작합니다.";
        Render();
        try
        {
            var service = new MetaService(_store, new MetaGenerator(new ClaudeLlm()));
            var progress = new Progress<string>(text =>
            {
                _notice = text;
                Render();
            });
            while (MissingPools() is [var pool, ..])
                SetMeta(await service.EnsureAsync(_catalog, _game.Version, pool, progress, _closing.Token));
            _notice = null;
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            return; // 창을 닫는 중이다
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[MainWindow] Meta generation failed: {ex}");
            _notice = $"생성 실패: {FirstLine(ex.Message)}\nANTHROPIC_API_KEY 또는 ant auth login 설정을 확인한 뒤 다시 눌러 주세요. 만든 데이터까지는 저장되어 있습니다.";
        }
        finally
        {
            _generating = false;
        }
        Render();
    }

    private void Render()
    {
        if (_catalog is null || _meta is null || _advisor is null) return;

        var character = _state?.Character;
        bool hasData = character is not null && _advisor.TierList(character).Count > 0;
        CharacterText.Text = character is null ? "SpireCoach" : _catalog.CharacterNames.GetValueOrDefault(character, character);
        GenerateButton.Visibility = !_generating && MissingPools().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = _notice
            ?? (_state is null ? "게임에서 SpireCoach 모드가 켜져 있어야 합니다. 게임을 실행하면 연결됩니다."
                : character is null ? "런을 시작하면 캐릭터를 감지합니다."
                : hasData ? ""
                : "이 캐릭터의 덱 데이터가 아직 없습니다.");
        StatusText.Visibility = StatusText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var run = new RunContext(character ?? "", _state?.Deck ?? [], []);
        var advice = hasData && _state!.Choice is { Kind: GameChoice.Cards } offered ? _advisor.Cards(run, offered.Options, offered.Min, offered.Max) : null;
        var rewards = advice?.Options ?? [];
        RewardHeading.Text = advice is { Skip: true } ? "카드 보상 · 모두 낮음, 넘기기 권장" : "카드 보상";
        RewardList.ItemsSource = rewards
            .Select(r => new Row(r.Grade, GradeBrushes[r.Grade], $"{r.Name}  {r.Score}점", r.Note)).ToList();
        RewardPanel.Visibility = rewards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var directions = hasData ? _advisor.Directions(run) : [];
        DirectionList.ItemsSource = directions
            .Select(d => new Row(d.Tier, TierBrush(d.Tier), $"{d.Name} · 진행 {d.Progress}%",
                d.NextCards.Count > 0 ? $"{d.Summary}\n다음 목표: {string.Join(", ", d.NextCards)}" : d.Summary)).ToList();
        DirectionPanel.Visibility = directions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var tiers = hasData ? _advisor.TierList(character!) : [];
        TierList.ItemsSource = tiers
            .Select(a => new Row(a.Tier, TierBrush(a.Tier), a.Name,
                $"{a.Summary}\n핵심: {string.Join(", ", a.CoreCards.Take(CoreCardsShown).Select(_advisor.Name))}")).ToList();
        TierPanel.Visibility = tiers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Brush TierBrush(string tier) => GradeBrushes.GetValueOrDefault(tier, GradeBrushes["D"]);

    private static string FirstLine(string text) => text.Split('\n')[0].Trim();

    private static Brush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
