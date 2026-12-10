using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SpireCoach.Core;

/// <summary>카드 한 장의 정적 정보.</summary>
/// <param name="Id">게임 내 카드 ID(예: BASH). 세이브·모드가 쓰는 값과 같다.</param>
/// <param name="Pool">카드풀 제목(예: ironclad, colorless).</param>
/// <param name="Cost">표시용 비용. 숫자, "X"(X 비용), "-"(사용 불가), "?"(어셈블리에서 못 읽음).</param>
/// <param name="Text">수치를 채운 영문 설명(강화 전 기준).</param>
/// <param name="Upgrade">강화하면 바뀌는 것(예: "Damage+2, cost-1"). 모르면 빈 문자열.</param>
public sealed record CardInfo(string Id, string Pool, string NameKo, string NameEn, string Type, string Rarity,
    string Cost, string Text, string Upgrade = "");

/// <summary>유물 하나의 정적 정보.</summary>
/// <param name="Id">게임 내 유물 ID(예: BURNING_BLOOD).</param>
/// <param name="Pool">유물풀 이름. shared(공용), event(이벤트·고대 존재), 또는 캐릭터 이름(소문자).</param>
/// <param name="Text">수치를 채운 영문 설명.</param>
public sealed record RelicInfo(string Id, string Pool, string NameKo, string NameEn, string Rarity, string Text);

/// <summary>게임의 공식 용어 하나(카드 키워드 또는 상태 효과).</summary>
/// <param name="Key">코드에서 쓰는 이름의 대문자형(예: EXHAUST, VULNERABLE). 상태 효과는 끝의 _POWER를 뗀다.</param>
/// <param name="NameKo">게임 한국어판의 표기.</param>
public sealed record GameTerm(string Key, string NameEn, string NameKo);

/// <summary>설치된 게임 파일에서 만든 카드 목록.</summary>
/// <param name="CharacterPools">캐릭터 전용 카드풀 제목들(소문자).</param>
public sealed record CardCatalog(IReadOnlyList<CardInfo> Cards, IReadOnlyList<string> CharacterPools)
{
    private static readonly HashSet<string> Formatters =
        ["diff", "inverseDiff", "plural", "energyIcons", "starIcons", "show", "choose", "percentMore", "percentLess"];

    /// <summary>캐릭터 ID(예: IRONCLAD) → 한글 이름.</summary>
    public IReadOnlyDictionary<string, string> CharacterNames { get; init; } = new Dictionary<string, string>();

    /// <summary>게임의 모든 유물.</summary>
    public IReadOnlyList<RelicInfo> Relics { get; init; } = [];

    /// <summary>카드 키워드와 상태 효과의 공식 영문·한글 표기. 한글 용어를 지어내지 않으려고 게임 파일에서 읽는다.</summary>
    public IReadOnlyList<GameTerm> Terms { get; init; } = [];

    /// <summary>캐릭터가 얻을 수 있는 유물: 공용, 이벤트, 그 캐릭터 전용.</summary>
    public IReadOnlyList<RelicInfo> RelicsFor(string characterPool) =>
        Relics.Where(r => r.Pool is "shared" or "event" || r.Pool == characterPool).ToList();

    /// <summary>게임을 실행하지 않고 PCK(이름·설명)와 어셈블리(수치·카드풀)를 읽어 목록을 만든다.</summary>
    public static CardCatalog Build(GameInstall game)
    {
        const string titleSuffix = ".title";
        var noVars = new Dictionary<string, decimal>();
        const string powerSuffix = "_POWER";
        Dictionary<string, string> english, korean, characterNames, relicsEnglish, relicsKorean;
        var terms = new List<GameTerm>();
        using (var pck = new PckArchive(game.PckPath))
        {
            foreach (var file in new[] { "card_keywords.json", "powers.json" })
            {
                var termsKorean = ReadStrings(pck.ReadText("localization/kor/" + file));
                foreach (var (key, nameEn) in ReadStrings(pck.ReadText("localization/eng/" + file)))
                {
                    if (!key.EndsWith(titleSuffix) || !termsKorean.TryGetValue(key, out var nameKo)) continue;
                    var id = key[..^titleSuffix.Length];
                    terms.Add(new GameTerm(id.EndsWith(powerSuffix) ? id[..^powerSuffix.Length] : id, Render(nameEn, noVars), Render(nameKo, noVars)));
                }
            }
            relicsEnglish = ReadStrings(pck.ReadText("localization/eng/relics.json"));
            relicsKorean = ReadStrings(pck.ReadText("localization/kor/relics.json"));
            english = ReadStrings(pck.ReadText("localization/eng/cards.json"));
            korean = ReadStrings(pck.ReadText("localization/kor/cards.json"));
            characterNames = ReadStrings(pck.ReadText("localization/kor/characters.json"))
                .Where(p => p.Key.EndsWith(titleSuffix))
                .ToDictionary(p => p.Key[..^titleSuffix.Length], p => Render(p.Value, noVars));
        }

        using var il = new CardIlReader(game.AssemblyPath);
        var codes = il.ReadCards();
        var pools = il.ReadPools();
        var characters = il.ReadCharacters().Select(c => c.ToLowerInvariant()).ToHashSet();

        var cards = new List<CardInfo>();
        foreach (var (pool, classNames) in pools)
        {
            foreach (var className in classNames)
            {
                var id = Slugify(className);
                codes.TryGetValue(className, out var code);
                var nameEn = Title(english, id) ?? className;
                var vars = code?.Vars ?? noVars;
                var description = english.GetValueOrDefault(id + ".description", "");
                var text = Render(description, vars);
                cards.Add(new CardInfo(id, pool,
                    Title(korean, id) ?? nameEn, nameEn,
                    code?.Type ?? "Unknown", code?.Rarity ?? "Unknown",
                    code is null ? "?" : code.XCost ? "X" : code.Cost < 0 ? "-" : code.Cost.ToString(CultureInfo.InvariantCulture),
                    text, DescribeUpgrade(code?.Upgrade ?? "", text, Render(description, vars, upgraded: true))));
            }
        }

        var relicCodes = il.ReadRelics();
        var relics = new List<RelicInfo>();
        foreach (var (pool, classNames) in il.ReadRelicPools())
        {
            foreach (var className in classNames)
            {
                var id = Slugify(className);
                relicCodes.TryGetValue(className, out var code);
                var nameEn = Title(relicsEnglish, id) ?? className;
                relics.Add(new RelicInfo(id, pool, Title(relicsKorean, id) ?? nameEn, nameEn,
                    code?.Rarity ?? "Unknown",
                    Render(relicsEnglish.GetValueOrDefault(id + ".description", ""), code?.Vars ?? noVars)));
            }
        }

        return new CardCatalog(cards, pools.Keys.Where(characters.Contains).ToList())
        {
            CharacterNames = characterNames,
            Relics = relics,
            Terms = terms,
        };
    }

    /// <summary>
    /// 클래스 이름을 게임과 같은 규칙(게임의 <c>StringHelper.Slugify</c>)으로 ID로 바꾼다.
    /// 대문자 앞마다 밑줄을 넣는다: PactsEnd → PACTS_END, IAmInvincible → I_AM_INVINCIBLE.
    /// </summary>
    public static string Slugify(string className)
    {
        var text = Regex.Replace(className.Trim(), @"([A-Za-z0-9]|\G(?!^))([A-Z])", "$1_$2").ToUpperInvariant();
        return Regex.Replace(Regex.Replace(text, @"\s+", "_"), "[^A-Z0-9_]", "");
    }

    // 이름 문자열. 강화 단계에 따라 이름이 바뀌는 카드는 "<ID>.title" 없이 "<ID>.title.<단계>"만 있어, 파일에 먼저 나오는(기본) 이름을 쓴다.
    private static string? Title(Dictionary<string, string> strings, string id) =>
        strings.TryGetValue(id + ".title", out var title) ? title
        : strings.FirstOrDefault(p => p.Key.StartsWith(id + ".title.", StringComparison.Ordinal)).Value;

    /// <summary>
    /// 게임 설명문 템플릿의 자리표시자를 수치로 채우고 서식 태그를 지운다.
    /// 전투 중에만 보이는 문구와 강화 후 문구는 버린다. 모르는 변수는 "X"로 둔다.
    /// </summary>
    /// <param name="upgraded">true면 강화 후에만 보이는 문구 쪽을 고른다(수치는 그대로).</param>
    public static string Render(string template, IReadOnlyDictionary<string, decimal> vars, bool upgraded = false)
    {
        var text = Regex.Replace(Expand(template, vars, upgraded), @"\[/?[^\[\]]*\]", "");
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    // 수치 변화에, 강화하면 문구 자체가 달라지는 경우 그 문구를 덧붙인다.
    private static string DescribeUpgrade(string changes, string text, string upgradedText) =>
        upgradedText == text ? changes
        : changes.Length == 0 ? $"text becomes \"{upgradedText}\""
        : $"{changes}, text becomes \"{upgradedText}\"";

    private static Dictionary<string, string> ReadStrings(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.String)
            .ToDictionary(p => p.Name, p => p.Value.GetString()!);
    }

    // 중괄호 자리표시자를 바깥쪽부터 풀어 쓴다. 자리표시자 안에 자리표시자가 들어갈 수 있다.
    private static string Expand(string text, IReadOnlyDictionary<string, decimal> vars, bool upgraded)
    {
        var result = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '{') { result.Append(text[i]); continue; }

            int depth = 1, end = i + 1;
            while (end < text.Length && depth > 0)
            {
                if (text[end] == '{') depth++;
                else if (text[end] == '}') depth--;
                end++;
            }
            if (depth != 0) { result.Append(text[i..]); break; } // 닫히지 않은 중괄호는 그대로 둔다
            result.Append(Evaluate(text[(i + 1)..(end - 1)], vars, upgraded));
            i = end - 1;
        }
        return result.ToString();
    }

    // "이름", "이름:서식(인자)", "이름:서식:선택지|선택지", "이름:참일 때|거짓일 때" 형태를 평가한다.
    private static string Evaluate(string inner, IReadOnlyDictionary<string, decimal> vars, bool upgraded)
    {
        var parts = SplitTop(inner, ':', 2);
        string value = vars.TryGetValue(parts[0], out var number)
            ? number.ToString("0.##", CultureInfo.InvariantCulture)
            : "X";
        if (parts.Count == 1) return value;

        var spec = SplitTop(parts[1], ':', 2);
        var match = Regex.Match(spec[0], @"^(\w+)(?:\((.*)\))?$");
        if (!match.Success || !Formatters.Contains(match.Groups[1].Value))
            return Expand(SplitTop(parts[1], '|', int.MaxValue)[^1], vars, upgraded); // 조건문: 거짓(전투 밖·강화 전) 쪽

        string argument = match.Groups[2].Value;
        var options = SplitTop(spec.Count > 1 ? spec[1] : "", '|', int.MaxValue);
        switch (match.Groups[1].Value)
        {
            case "plural":
                return Expand(value == "1" ? options[0] : options[^1], vars, upgraded);
            case "show":
                return Expand(upgraded ? options[0] : options[^1], vars, upgraded); // 앞이 강화 후, 뒤가 강화 전
            case "choose":
                int index = argument.Split('|').ToList().IndexOf(value);
                return Expand(index >= 0 && index < options.Count ? options[index] : options[^1], vars, upgraded);
            case "energyIcons":
                return (argument.Length > 0 ? argument : value) + " Energy";
            case "starIcons":
                return value + " Stars";
            default:
                return value;
        }
    }

    // 중괄호 밖에 있는 구분자로만 나눈다. 최대 max 조각.
    private static List<string> SplitTop(string text, char separator, int max)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}') depth--;
            else if (text[i] == separator && depth == 0 && parts.Count < max - 1)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }
}
