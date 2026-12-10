using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpireCoach.Core;

namespace SpireCoach.Overlay;

/// <summary>오버레이의 한 줄: 등급 칩, 제목, 설명, 오른쪽 숫자.</summary>
/// <param name="Key">이 줄을 눌렀을 때 구분할 값(티어리스트는 아키타입 ID). 누를 수 없는 줄은 빈 문자열.</param>
/// <param name="Value">오른쪽에 크게 보여 줄 숫자(점수, 진행도). 없으면 빈 문자열.</param>
/// <param name="Mark">제목 옆에 붙는 짧은 표시(추천, 목표). 있으면 줄을 강조한다. 없으면 빈 문자열.</param>
public sealed record Row(string Badge, Brush BadgeColor, string Title, string Detail, string Key = "", string Value = "", string Mark = "");

/// <summary>
/// 게임 위에 떠 있는 오버레이 창. 모드가 쓰는 상태 파일을 주기적으로 읽어
/// 캐릭터, 지금 떠 있는 선택(카드·유물·강화)의 추천, 덱 방향, 덱 티어리스트를 보여 준다.
/// </summary>
public partial class MainWindow : Window
{
    private const int CoreCardsShown = 4;     // 장. 티어리스트 한 줄에 보여 줄 핵심 카드 수
    private const int UpgradeRowsShown = 5;   // 줄. 강화·제거 추천에 보여 줄 카드 수
    private const int ShopRowsShown = 6;      // 줄. 상점에서 보여 줄 상품 수(점수 높은 순)
    private const double ScreenMargin = 20;   // 픽셀. 처음 띄울 때 화면 오른쪽 위 모서리와의 간격
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private static readonly Dictionary<string, Brush> GradeBrushes = new()
    {
        ["S"] = Frozen("#E0683C"), ["A"] = Frozen("#D4A23A"), ["B"] = Frozen("#4FA76E"),
        ["C"] = Frozen("#4A86C5"), ["D"] = Frozen("#6B6F7A"),
    };

    // 강화 변화에 나오는 이름 중 게임 용어(키워드·상태 효과)가 아닌 것 → 한글. 게임 한국어판 카드 설명의 표기를 따랐다.
    // 키워드와 상태 효과는 게임 파일에서 읽은 공식 표기(CardCatalog.Terms)를 쓴다.
    private static readonly Dictionary<string, string> UpgradeWords = new()
    {
        ["Damage"] = "피해", ["Block"] = "방어도", ["cost"] = "비용", ["Cards"] = "카드", ["Energy"] = "에너지",
    };

    private readonly DispatcherTimer _timer = new() { Interval = PollInterval };
    private readonly CancellationTokenSource _closing = new();
    private readonly MetaStore _store = new(MetaStore.DefaultPath);
    private readonly bool _hideWithoutRun; // true면 런 중이 아닐 때 창을 숨긴다(게임이 띄운 경우)

    private GameInstall? _game;
    private CardCatalog? _catalog;
    private MetaFile? _meta;
    private Advisor? _advisor;
    private GameState? _state;
    private string? _stateKey;  // 마지막으로 그린 상태. 바뀌지 않았으면 다시 그리지 않는다
    private Dictionary<string, string> _terms = []; // 게임 용어 키(예: EXHAUST) → 공식 한글 표기
    private string? _notice;    // 생성 진행 상황이나 오류. 있으면 안내 문구 대신 보여 준다
    private bool _generating;   // true면 덱 데이터를 생성하는 중이라 버튼을 숨긴다
    private AdvisorMode _mode = AdvisorMode.Flexible; // 추천 방식. 창을 닫으면 유연성 모드로 돌아간다
    private string? _target;    // 대깨 모드에서 사용자가 고른 목표 덱(아키타입 ID). null이면 지금 덱에 가장 가까운 덱

    /// <param name="hideWithoutRun">true면 런이 시작될 때 나타나고 런이 없으면 숨는다. 이때는 호출한 쪽이 창을 직접 띄우지 않는다.</param>
    public MainWindow(bool hideWithoutRun = false)
    {
        _hideWithoutRun = hideWithoutRun;
        InitializeComponent();
        Left = SystemParameters.WorkArea.Right - Width - ScreenMargin;
        Top = SystemParameters.WorkArea.Top + ScreenMargin;
        _timer.Tick += (_, _) => Poll();
        // 숨은 채로 시작할 수 있어 Loaded 이벤트를 기다리지 않고 바로 읽기 시작한다. 실패는 LoadAsync가 스스로 기록한다.
        Dispatcher.InvokeAsync(LoadAsync);
    }

    private async Task LoadAsync()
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
            _terms = _catalog.Terms.GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First().NameKo);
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

    // 모드 탭을 눌렀을 때. 창을 만드는 동안 기본 탭이 선택되며 한 번 불리는데, 그때는 모드가 같아 아무것도 하지 않는다.
    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        var mode = sender == CommittedTab ? AdvisorMode.Committed : AdvisorMode.Flexible;
        if (mode == _mode) return;
        _mode = mode;
        Render();
    }

    // 대깨 모드에서 티어리스트의 덱을 누르면 그 덱을 목표로 삼는다.
    private void OnTierClick(object sender, RoutedEventArgs e)
    {
        if (_mode != AdvisorMode.Committed || sender is not FrameworkElement { Tag: string archetype }) return;
        _target = archetype;
        Render();
    }

    // 상태 파일을 읽어 바뀌었을 때만 다시 그린다.
    private void Poll()
    {
        var state = GameState.TryRead(GameState.DefaultPath);
        if (state is null) return; // 파일이 없거나 모드가 쓰는 중이다. 다음 주기에 다시 읽는다

        var key = $"{state.Character}|{string.Join(',', state.Deck)}|{string.Join(',', state.Relics)}|{(state.Choice is null ? "-" : $"{state.Choice.Kind} {state.Choice.Min} {state.Choice.Max} {state.Choice.InCombat} {string.Join(',', state.Choice.Options)}")}";
        if (key == _stateKey) return;
        if (state.Character != _state?.Character) _target = null; // 다른 캐릭터의 덱은 목표가 될 수 없다
        _stateKey = key;
        _state = state;
        if (_hideWithoutRun)
        {
            if (state.Character is null) Hide();
            else if (!IsVisible) Show();
        }
        Render();
    }

    private void SetMeta(MetaFile meta)
    {
        _meta = meta;
        _advisor = new Advisor(_catalog!, meta);
        Render();
    }

    // 아직 다 생성되지 않은 카드풀(캐릭터는 유물 점수까지). 지금 플레이 중인 캐릭터를 맨 앞에 둔다.
    private List<string> MissingPools()
    {
        var current = _state?.Character?.ToLowerInvariant();
        return _catalog!.CharacterPools
            .OrderBy(pool => pool == current ? 0 : 1)
            .Append(MetaGenerator.ColorlessPool)
            .Where(pool => !MetaService.IsComplete(_catalog, _meta!, pool))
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
            var service = new MetaService(_store, new MetaGenerator(new ClaudeLlm()) { Terms = _catalog.Terms });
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
        CharacterText.Text = character is null ? "런 대기 중" : _catalog.CharacterNames.GetValueOrDefault(character, character);
        GenerateButton.Visibility = !_generating && MissingPools().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = _notice
            ?? (_state is null ? "게임에서 SpireCoach 모드가 켜져 있어야 합니다. 게임을 실행하면 연결됩니다."
                : character is null ? "런을 시작하면 캐릭터를 감지합니다."
                : !hasData ? "이 캐릭터의 덱 데이터가 아직 없습니다."
                : _meta.GameVersion != _game!.Version ? $"덱 데이터는 게임 {_meta.GameVersion} 기준입니다. 그 뒤 바뀐 카드는 점수가 맞지 않을 수 있습니다."
                : "");
        StatusText.Visibility = StatusText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var run = new RunContext(character ?? "", _state?.Deck ?? [], _state?.Relics ?? [], _mode, _target);
        var target = hasData ? _advisor.Target(run) : null;

        var (heading, rows) = hasData && _state!.Choice is { } choice ? ChoiceRows(run, choice) : ("", []);
        ChoiceHeading.Text = heading;
        ChoiceList.ItemsSource = rows;
        ChoicePanel.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var directions = hasData ? _advisor.Directions(run) : [];
        DirectionHeading.Text = target is null ? "덱 방향" : "목표 덱";
        DirectionList.ItemsSource = directions
            .Select(d => new Row(d.Tier, TierBrush(d.Tier), d.Name,
                d.NextCards.Count > 0 ? $"{d.Summary}\n다음 목표: {string.Join(", ", d.NextCards)}" : d.Summary, Value: $"{d.Progress}%")).ToList();
        DirectionPanel.Visibility = directions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var tiers = hasData ? _advisor.TierList(character!) : [];
        TierHeading.Text = target is null ? "덱 티어리스트" : "덱 티어리스트 · 눌러서 목표 덱 변경";
        TierList.ItemsSource = tiers
            .Select(a => new Row(a.Tier, TierBrush(a.Tier), a.Name,
                $"{a.Summary}\n핵심: {string.Join(", ", a.CoreCards.Take(CoreCardsShown).Select(_advisor.Name))}", a.Id,
                Mark: a.Id == target?.Id ? "목표" : "")).ToList();
        TierPanel.Visibility = tiers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // 지금 떠 있는 선택 화면의 제목과 추천 줄들. 모르는 종류의 선택이면 빈 목록.
    private (string Heading, List<Row> Rows) ChoiceRows(RunContext run, GameChoice choice)
    {
        string count = choice.Max <= 1 ? "" : choice.Min == choice.Max ? $" · {choice.Max}개 선택" : $" · {choice.Max}개까지 선택";
        ChoiceAdvice advice;
        string heading;
        switch (choice.Kind)
        {
            case GameChoice.Cards:
                advice = _advisor!.Cards(run, choice.Options, choice.Min, choice.Max);
                heading = choice.InCombat ? "카드 선택 · 전투 중이라 덱 기준 점수는 참고용" : "카드 선택" + count;
                break;
            case GameChoice.Relics:
                advice = _advisor!.Relics(run, choice.Options, choice.Min, choice.Max);
                heading = "유물 선택" + count;
                break;
            case GameChoice.Upgrade:
                advice = _advisor!.Upgrades(run, choice.Options, choice.Max);
                heading = "강화 추천" + count;
                break;
            case GameChoice.Remove:
                advice = _advisor!.Removals(run, choice.Options, choice.Max);
                heading = "제거 추천 · 점수가 높을수록 먼저 제거" + count;
                break;
            case GameChoice.Shop:
                advice = _advisor!.Shop(run, choice.Options);
                heading = "상점 · 가격과 골드는 반영하지 않음";
                break;
            default:
                return ("", []);
        }

        int shown = choice.Kind switch
        {
            GameChoice.Upgrade or GameChoice.Remove => UpgradeRowsShown,
            GameChoice.Shop => ShopRowsShown,
            _ => int.MaxValue,
        };
        // 덱에 넣을 카드를 고르는 화면에서는 같은 카드를 이미 몇 장 갖고 있는지 함께 보여 준다.
        bool showOwned = choice.Kind is GameChoice.Cards or GameChoice.Shop;
        var rows = advice.Options
            .Take(shown)
            .Select(a => new Row(a.Grade, GradeBrushes[a.Grade], a.Name,
                (choice.Kind == GameChoice.Upgrade ? UpgradeText(a.Note) : a.Note)
                    + (showOwned && run.Deck.Count(id => id == a.Id) is > 0 and var owned ? $" · 덱에 {owned}장" : ""),
                Value: a.Score.ToString(), Mark: a.Pick && !choice.InCombat ? "추천" : ""))
            .ToList();
        // 전투 중 선택은 덱에 남지 않는 경우가 많아, 덱 기준 점수로 넘기라고 하지 않는다.
        if (advice.Skip && !choice.InCombat)
            rows.Insert(0, new Row("–", GradeBrushes["D"], "넘기기", "지금 덱에 도움이 되는 선택지가 없습니다.", Mark: "추천"));
        return (heading, rows);
    }

    // 강화 변화(예: "Damage+2, cost-1, text becomes ...")를 한글로 바꾼다. 바뀐 문구 전체는 길어서 "효과 변경"으로 줄인다.
    // 게임 용어는 게임의 공식 한글 표기로 바꾸고, 표기를 모르는 이름은 지어내지 않고 영문 그대로 둔다.
    private string UpgradeText(string change)
    {
        int text = change.IndexOf("text becomes", StringComparison.Ordinal);
        if (text >= 0) change = change[..text] + "효과 변경";
        return Regex.Replace(change, "[A-Za-z]+", m =>
        {
            var word = m.Value.EndsWith("Power") ? m.Value[..^"Power".Length] : m.Value;
            return UpgradeWords.GetValueOrDefault(word) ?? _terms.GetValueOrDefault(CardCatalog.Slugify(word), m.Value);
        });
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
