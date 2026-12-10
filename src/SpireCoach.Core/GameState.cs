using System.Text.Json;

namespace SpireCoach.Core;

/// <summary>게임에 지금 떠 있는 선택 화면 하나.</summary>
/// <param name="Kind"><see cref="Cards"/>, <see cref="Relics"/>, <see cref="Upgrade"/>, <see cref="Remove"/>, <see cref="Shop"/> 중 하나.</param>
/// <param name="Options">선택지의 카드 또는 유물 ID. 같은 것이 여러 번 들어 있을 수 있다. 상점에서는 유물 ID 앞에 <see cref="RelicPrefix"/>가 붙는다.</param>
/// <param name="Min">반드시 골라야 하는 개수. 0이면 넘길 수 있다.</param>
/// <param name="Max">고를 수 있는 최대 개수.</param>
/// <param name="InCombat">true면 전투 중에 뜬 선택이라 고른 카드가 덱에 남지 않을 수 있다.</param>
public sealed record GameChoice(string Kind, IReadOnlyList<string> Options, int Min, int Max, bool InCombat)
{
    /// <summary>덱에 넣을 카드를 고르는 화면(카드 보상, n장 중 n장 선택 등).</summary>
    public const string Cards = "cards";

    /// <summary>유물을 고르는 화면.</summary>
    public const string Relics = "relics";

    /// <summary>강화할 카드를 고르는 화면. 선택지는 강화할 수 있는 내 덱 카드다.</summary>
    public const string Upgrade = "upgrade";

    /// <summary>덱에서 제거할 카드를 고르는 화면(상점의 카드 제거, 이벤트, 유물). 선택지는 제거할 수 있는 내 덱 카드다.</summary>
    public const string Remove = "remove";

    /// <summary>상점이 열려 있다. 선택지는 팔고 있는 카드와 유물이고, 고르는 개수는 의미가 없다.</summary>
    public const string Shop = "shop";

    /// <summary>상점 선택지에서 유물 ID 앞에 붙는 표시. 카드 ID와 구분한다.</summary>
    public const string RelicPrefix = "relic:";
}

/// <summary>게임 안 모드가 파일로 내보내는 현재 상태.</summary>
/// <param name="Character">내 캐릭터 ID(예: IRONCLAD). 런 중이 아니면 null.</param>
/// <param name="Deck">내 덱의 카드 ID. 같은 카드가 여러 장이면 여러 번 들어 있다.</param>
/// <param name="Relics">내가 가진 유물 ID.</param>
/// <param name="Choice">지금 떠 있는 선택 화면. 없으면 null.</param>
public sealed record GameState(string? Character, IReadOnlyList<string> Deck, IReadOnlyList<string> Relics, GameChoice? Choice)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>모드가 상태를 쓰는 위치. 모드의 <c>StateExporter</c>와 같은 경로여야 한다.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpireCoach", "state.json");

    /// <summary>
    /// 상태 JSON을 해석한다. 형식:
    /// <c>{"character":"IRONCLAD","deck":["BASH"],"relics":["BURNING_BLOOD"],"choice":{"kind":"cards","options":["ANGER"],"min":0,"max":1,"inCombat":false}}</c>
    /// </summary>
    public static GameState Parse(string json)
    {
        var raw = JsonSerializer.Deserialize<Raw>(json, Options) ?? throw new JsonException("State file is empty.");
        var choice = raw.Choice is { Kind: not null, Options.Count: > 0 } c
            ? new GameChoice(c.Kind, c.Options, c.Min, c.Max, c.InCombat)
            : null;
        return new GameState(raw.Character, raw.Deck ?? [], raw.Relics ?? [], choice);
    }

    /// <summary>상태 파일을 읽는다. 파일이 없거나, 모드가 쓰는 중이거나, 내용이 덜 쓰였으면 null(다음 주기에 다시 읽으면 된다).</summary>
    public static GameState? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            // 읽는 동안에도 모드가 파일을 교체할 수 있게 공유 모드를 모두 연다.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null; // 모드가 쓰는 중이라 잠겼거나 덜 쓰인 내용이다
        }
    }

    private sealed record Raw(string? Character, List<string>? Deck, List<string>? Relics, RawChoice? Choice);
    private sealed record RawChoice(string? Kind, List<string>? Options, int Min, int Max, bool InCombat);
}
