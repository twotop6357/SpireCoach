namespace SpireCoach.Core;

/// <summary>추천 방식.</summary>
public enum AdvisorMode
{
    /// <summary>유연성 모드: 지금까지 고른 카드·유물에 따라 덱 방향을 정해 나간다.</summary>
    Flexible,

    /// <summary>대깨 모드: 정해 둔 덱 하나를 완성하는 데 맞춰 고른다.</summary>
    Committed,
}

/// <summary>추천에 필요한 지금 런의 상태와 사용자가 고른 추천 방식.</summary>
/// <param name="Character">캐릭터 ID(예: IRONCLAD).</param>
/// <param name="Target">대깨 모드에서 목표로 정한 아키타입 ID. null이거나 모르는 ID면 지금 덱에 가장 가까운 덱을 목표로 삼는다.</param>
public sealed record RunContext(string Character, IReadOnlyList<string> Deck, IReadOnlyList<string> Relics,
    AdvisorMode Mode = AdvisorMode.Flexible, string? Target = null);

/// <summary>선택지 하나(카드 또는 유물)에 대한 추천.</summary>
/// <param name="Score">지금 런 기준 추천 점수(0~100).</param>
/// <param name="Grade">점수를 S/A/B/C/D로 나눈 등급.</param>
/// <param name="Pick">true면 고르라고 추천하는 선택지.</param>
public sealed record OptionAdvice(string Id, string Name, int Score, string Grade, string Note, bool Pick);

/// <summary>선택 화면 하나에 대한 추천.</summary>
/// <param name="Options">추천하는 선택지가 고르는 순서대로 먼저 오고, 나머지는 점수 높은 순.</param>
/// <param name="Skip">true면 아무것도 고르지 않고 넘기기를 추천한다.</param>
public sealed record ChoiceAdvice(IReadOnlyList<OptionAdvice> Options, bool Skip);

/// <summary>지금 덱이 향하고 있는 덱 방향 하나.</summary>
/// <param name="Progress">그 방향으로 굳은 정도(0~100).</param>
/// <param name="NextCards">아직 없는 핵심 카드 이름. 중요한 순서.</param>
/// <param name="Guide">이 덱의 운영법. 없으면 빈 문자열.</param>
public sealed record DeckDirection(string Name, string Tier, int Progress, string Summary, IReadOnlyList<string> NextCards, string Guide = "");

/// <summary>캐시된 생성 결과만으로 추천을 계산한다. 모델을 부르지 않는다.</summary>
public sealed class Advisor(CardCatalog catalog, MetaFile meta)
{
    private const double FullCommitCards = 4;  // 장. 적합도 100짜리 카드·유물이 이만큼 있으면 그 덱으로 완전히 굳었다고 본다
    private const int FitThreshold = 60;       // 점. 이 적합도 이상인 카드·유물만 덱 방향의 근거로 센다
    private const int OffPlanPenalty = 15;     // 점. 굳은 덱 방향에 언급이 없는 카드에서 깎는 점수(덱이 묽어지는 비용)
    private const int NeutralScore = 50;       // 점. 생성 결과에 없는 카드·유물에 주는 점수
    private const int MaxNextCards = 3;        // 장. 방향 조언에 보여 줄 다음 목표 카드 수
    private const int CardSkipBelow = 45;      // 점. 가장 좋은 카드가 이 점수 미만이면 넘기기를 추천한다(덱이 작을 때의 기준)
    private const int SkipBarFromCards = 4;    // 장. 기본 카드가 아닌 카드가 이보다 많아지면 넘기기 기준을 덱 평균 쪽으로 올리기 시작한다
    private const int SkipBarFullCards = 14;   // 장. 기본 카드가 아닌 카드가 이만큼이면 넘기기 기준이 덱 평균에 다다른다
    private const int SkipBarMargin = 5;       // 점. 덱 평균보다 이만큼 낮은 카드까지는 받아도 된다고 본다
    private const int MaxDupeCopies = 3;       // 장. 중복 점수를 따질 때 세는 같은 카드의 최대 장수
    private const int ManyCopiesPenalty = 5;   // 점. 겹쳐도 무관한 카드라도 세 번째 장부터 한 장마다 깎는 점수(같은 카드만 쌓이면 대응 폭이 줄어든다)
    private const int MaxManyCopies = 4;       // 장. 위 감점을 적용하는 최대 장수
    private const int RelicSkipBelow = 30;     // 점. 유물은 덱을 묽게 하지 않으므로 해로운 수준일 때만 넘긴다
    private const double UpgradeFloor = 0.4;   // 비율(0~1). 강화 점수 중 카드 자체 점수와 무관하게 반영하는 몫
    private const string NoData = "데이터 없음";
    private const string CurseType = "Curse";  // 게임 카드 데이터에서 저주 카드의 종류 이름

    private readonly Dictionary<string, CardInfo> _cards = catalog.Cards
        .GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());

    private readonly Dictionary<string, RelicInfo> _relics = catalog.Relics
        .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());

    /// <summary>캐릭터의 덱 티어리스트(S가 먼저). 생성 결과가 없으면 빈 목록.</summary>
    public IReadOnlyList<Archetype> TierList(string character) =>
        (Pool(character)?.Archetypes ?? []).OrderBy(a => TierRank(a.Tier)).ToList();

    /// <summary>
    /// 대깨 모드에서 지금 목표로 삼는 덱. 사용자가 정한 덱이 없으면 지금 덱에 가장 가까운 덱(근거가 없으면 티어가 가장 높은 덱)이다.
    /// 유연성 모드이거나 생성 결과가 없으면 null.
    /// </summary>
    public Archetype? Target(RunContext run)
    {
        if (run.Mode != AdvisorMode.Committed || Pool(run.Character) is not { Archetypes.Count: > 0 } pool) return null;
        return pool.Archetypes.FirstOrDefault(a => a.Id == run.Target) ?? Ranked(pool, Commitment(pool, run)).First();
    }

    /// <summary>
    /// 유연성 모드에서는 지금 덱이 향하는 방향을 굳은 정도 순으로 최대 2개(근거가 없으면 티어가 가장 높은 덱 하나를 진행도 0으로),
    /// 대깨 모드에서는 목표 덱 하나만 돌려준다.
    /// </summary>
    public IReadOnlyList<DeckDirection> Directions(RunContext run)
    {
        var pool = Pool(run.Character);
        if (pool is null || pool.Archetypes.Count == 0) return [];

        var commitment = Commitment(pool, run);
        IEnumerable<Archetype> shown = Target(run) is { } target
            ? [target]
            : Ranked(pool, commitment).Where((a, index) => commitment[a.Id] > 0 || index == 0).Take(2);
        return shown.Select(a => new DeckDirection(a.Name, a.Tier, (int)Math.Round(commitment[a.Id] * 100), a.Summary,
            a.CoreCards.Where(id => !run.Deck.Contains(id)).Take(MaxNextCards).Select(Name).ToList(), a.Guide ?? "")).ToList();
    }

    /// <summary>
    /// 제시된 카드 중 무엇을 고를지 추천한다. 여러 장을 고를 수 있으면 한 장씩 골라 덱에 넣어 보며 다음 장을 정한다.
    /// 덜 골라도 되는데 남은 카드가 덱에 도움이 안 되면 거기서 멈추고, 한 장도 고르지 않으면 넘기기를 추천한다.
    /// 덱에 이미 있는 같은 카드는 카드마다 정해 둔 중복 점수만큼 점수를 바꾸고, 넘기기 기준은 덱이 커질수록 덱의 평균 가치에 가까워진다.
    /// </summary>
    /// <param name="min">반드시 골라야 하는 장수. 0이면 넘길 수 있다.</param>
    /// <param name="max">고를 수 있는 최대 장수.</param>
    public ChoiceAdvice Cards(RunContext run, IReadOnlyList<string> offered, int min, int max) =>
        Choose(run, offered, min, max, CardSkipBelow, isCard: true);

    /// <summary>제시된 유물 중 무엇을 고를지 추천한다. 규칙은 <see cref="Cards"/>와 같다.</summary>
    public ChoiceAdvice Relics(RunContext run, IReadOnlyList<string> offered, int min, int max) =>
        Choose(run, offered, min, max, RelicSkipBelow, isCard: false);

    /// <summary>
    /// 강화할 수 있는 카드 중 무엇을 강화할지 추천한다. 강화 효과가 크고, 지금 덱 방향에서 값진 카드일수록 점수가 높다.
    /// 같은 카드는 한 번만 나온다.
    /// </summary>
    /// <param name="max">강화할 수 있는 장수.</param>
    public ChoiceAdvice Upgrades(RunContext run, IReadOnlyList<string> upgradable, int max)
    {
        var pool = Pool(run.Character);
        var weights = Weights(pool, run);
        var ranked = upgradable.Distinct().Select(id =>
        {
            if (FindCard(pool, id) is not { } card) return new OptionAdvice(id, Name(id), NeutralScore, Grade(NeutralScore), NoData, false);
            double value = Value(card.Base, card.Fits, weights, OffPlanPenalty) / 100.0;
            int score = (int)Math.Round(card.Upgrade * (UpgradeFloor + (1 - UpgradeFloor) * value));
            var change = _cards.TryGetValue(id, out var info) && info.Upgrade.Length > 0 ? info.Upgrade : card.Note;
            return new OptionAdvice(id, Name(id), score, Grade(score), change, false);
        }).OrderByDescending(a => a.Score).ToList();
        return new ChoiceAdvice(ranked.Select((a, index) => a with { Pick = index < max }).ToList(), Skip: false);
    }

    /// <summary>
    /// 제거할 수 있는 카드 중 무엇을 제거할지 추천한다. 지금 덱 방향에서 가치가 낮은 카드일수록 제거 점수가 높고, 저주는 가장 먼저다.
    /// 같은 카드는 한 줄로 나오고, 여러 장을 제거하라고 추천하면 이름에 장수가 붙는다. 제거 비용(골드)은 따지지 않는다.
    /// </summary>
    /// <param name="max">제거할 수 있는 장수.</param>
    public ChoiceAdvice Removals(RunContext run, IReadOnlyList<string> removable, int max)
    {
        var pool = Pool(run.Character);
        var weights = Weights(pool, run);
        var ranked = removable.Distinct().Select(id =>
        {
            if (_cards.TryGetValue(id, out var info) && info.Type == CurseType)
                return new OptionAdvice(id, Name(id), 100, Grade(100), "저주 카드", false);
            if (FindCard(pool, id) is not { } card) return new OptionAdvice(id, Name(id), NeutralScore, Grade(NeutralScore), NoData, false);
            // 한 장을 빼고 남는 같은 카드 수만큼 카드의 중복 점수를 반영한다(겹쳐서 손해인 카드는 먼저 제거).
            int dupe = card.Dupe * Math.Clamp(removable.Count(c => c == id) - 1, 0, MaxDupeCopies);
            int score = 100 - Math.Clamp(Value(card.Base, card.Fits, weights, OffPlanPenalty) + dupe, 0, 100);
            return new OptionAdvice(id, Name(id), score, Grade(score), card.Note, false);
        }).OrderByDescending(a => a.Score).ToList();

        // 제거 점수가 높은 카드부터, 덱에 있는 장수만큼 제거 대상으로 센다(타격 4장 중 2장 제거 등).
        var picks = ranked.SelectMany(a => Enumerable.Repeat(a.Id, removable.Count(id => id == a.Id))).Take(Math.Max(0, max)).ToList();
        return new ChoiceAdvice(ranked.Select(a => picks.Count(id => id == a.Id) switch
        {
            0 => a,
            1 => a with { Pick = true },
            var count => a with { Pick = true, Name = $"{a.Name} ×{count}" },
        }).ToList(), Skip: false);
    }

    /// <summary>상점에서 파는 카드와 유물을 지금 런 기준 점수가 높은 순으로 돌려준다. 가격과 가진 골드는 따지지 않아 고를 것을 정해 주지는 않는다.</summary>
    /// <param name="onSale">카드 ID와, <see cref="GameChoice.RelicPrefix"/>가 붙은 유물 ID.</param>
    public ChoiceAdvice Shop(RunContext run, IReadOnlyList<string> onSale) =>
        new(onSale.Distinct()
            .Select(id => id.StartsWith(GameChoice.RelicPrefix, StringComparison.Ordinal)
                ? Score(run, id[GameChoice.RelicPrefix.Length..], isCard: false)
                : Score(run, id, isCard: true))
            .OrderByDescending(a => a.Score).ToList(), Skip: false);

    /// <summary>점수를 등급으로 바꾼다. 85 이상 S, 70 이상 A, 55 이상 B, 40 이상 C, 그 밖은 D.</summary>
    public static string Grade(int score) => score >= 85 ? "S" : score >= 70 ? "A" : score >= 55 ? "B" : score >= 40 ? "C" : "D";

    /// <summary>카드 ID의 한글 이름. 모르는 ID면 ID 그대로.</summary>
    public string Name(string id) => _cards.TryGetValue(id, out var card) ? card.NameKo : id;

    // 가장 좋은 것부터 하나씩 고르고, 고른 것을 덱(또는 유물)에 넣은 상태로 다음 것을 다시 채점한다.
    private ChoiceAdvice Choose(RunContext run, IReadOnlyList<string> offered, int min, int max, int skipBelow, bool isCard)
    {
        var start = run;
        var remaining = offered.ToList();
        var picked = new List<OptionAdvice>();
        if (isCard) skipBelow = SkipBar(run);
        min = Math.Clamp(min, 0, remaining.Count);
        max = Math.Clamp(max, min, remaining.Count);
        while (picked.Count < max)
        {
            var best = remaining.Select(id => Score(run, id, isCard)).MaxBy(a => a.Score)!;
            if (picked.Count >= min && best.Score < skipBelow) break;
            picked.Add(best with { Pick = true });
            remaining.Remove(best.Id);
            run = isCard ? run with { Deck = [.. run.Deck, best.Id] } : run with { Relics = [.. run.Relics, best.Id] };
        }
        // 고르지 않은 것은 지금 덱 그대로의 점수로 보여 준다(다른 것을 골랐다고 가정한 점수는 헷갈린다).
        var rest = remaining.Select(id => Score(start, id, isCard)).OrderByDescending(a => a.Score);
        return new ChoiceAdvice([.. picked, .. rest], Skip: picked.Count == 0 && offered.Count > 0);
    }

    private OptionAdvice Score(RunContext run, string id, bool isCard)
    {
        var pool = Pool(run.Character);
        if (isCard)
        {
            if (FindCard(pool, id) is not { } card) return new OptionAdvice(id, Name(id), NeutralScore, Grade(NeutralScore), NoData, false);
            int dupe = DupeDelta(card, run.Deck.Count(c => c == id));
            int score = Math.Clamp(Value(card.Base, card.Fits, Weights(pool, run), OffPlanPenalty) + dupe, 0, 100);
            return new OptionAdvice(id, Name(id), score, Grade(score), dupe == 0 ? card.Note : $"{card.Note} · 중복 {dupe:+#;-#}", false);
        }

        var name = _relics.TryGetValue(id, out var info) ? info.NameKo : id;
        if (pool?.Relics?.FirstOrDefault(r => r.Id == id) is not { } relic) return new OptionAdvice(id, name, NeutralScore, Grade(NeutralScore), NoData, false);
        // 유물은 덱을 묽게 하지 않으므로, 덱 방향에 언급이 없어도 기본 점수 그대로다.
        int relicScore = Value(relic.Base, relic.Fits, Weights(pool, run), offPlanPenalty: 0);
        return new OptionAdvice(id, name, relicScore, Grade(relicScore), relic.Note, false);
    }

    // 덱에 같은 카드가 owned장 있을 때 점수에 더할 값. 겹칠수록 강해지는 카드(Dupe > 0)가 아니면 세 번째 장부터 조금씩 더 깎는다.
    private static int DupeDelta(CardScore card, int owned) => card.Dupe * Math.Clamp(owned, 0, MaxDupeCopies)
        - (card.Dupe > 0 ? 0 : ManyCopiesPenalty * Math.Clamp(owned - 1, 0, MaxManyCopies));

    // 카드 보상을 넘길 기준 점수. 덱이 작을 때는 고정 기준이고, 기본 카드가 아닌 카드가 늘수록 그 카드들의 평균 가치에 가까워진다.
    // 덱 평균보다 못한 카드는 좋은 카드를 뽑을 확률만 낮추기 때문이다.
    private int SkipBar(RunContext run)
    {
        var pool = Pool(run.Character);
        var weights = Weights(pool, run);
        var values = run.Deck
            .Where(id => !(_cards.TryGetValue(id, out var info) && info.Rarity == "Basic"))
            .Select(id => FindCard(pool, id)).OfType<CardScore>()
            .Select(card => Value(card.Base, card.Fits, weights, OffPlanPenalty)).ToList();
        if (values.Count <= SkipBarFromCards) return CardSkipBelow;
        double grown = Math.Min(1, (values.Count - SkipBarFromCards) / (double)(SkipBarFullCards - SkipBarFromCards));
        return (int)Math.Round(CardSkipBelow + grown * Math.Max(0, values.Average() - SkipBarMargin - CardSkipBelow));
    }

    // 기본 점수에서 출발해 덱 방향 가중치만큼 그 덱에서의 적합도 쪽으로 옮긴 점수.
    private static int Value(int baseScore, IReadOnlyDictionary<string, int> fits, Dictionary<string, double> weights, int offPlanPenalty)
    {
        double score = baseScore;
        foreach (var (archetype, weight) in weights)
        {
            int fit = fits.TryGetValue(archetype, out var value) ? value : Math.Max(0, baseScore - offPlanPenalty);
            score += weight * (fit - baseScore);
        }
        return (int)Math.Round(score);
    }

    // 아키타입 ID → 점수에 반영할 가중치(합이 1 이하).
    // 대깨 모드는 목표 덱에 1, 유연성 모드는 굳은 정도만큼(여러 방향에 걸쳐 있으면 굳은 정도 비율로 나눈다).
    private Dictionary<string, double> Weights(PoolMeta? pool, RunContext run)
    {
        if (pool is null || pool.Archetypes.Count == 0) return [];
        if (Target(run) is { } target) return new() { [target.Id] = 1 };

        var commitment = Commitment(pool, run);
        double total = commitment.Values.Sum();
        return total <= 0 ? [] : commitment.ToDictionary(c => c.Key, c => c.Value * c.Value / total);
    }

    // 아키타입 ID → 런이 그 방향으로 굳은 정도(0~1). 시작 덱의 기본 카드와 시작 유물은 근거로 세지 않는다.
    private Dictionary<string, double> Commitment(PoolMeta pool, RunContext run)
    {
        var colorless = Colorless();
        var fits = run.Deck
            .Where(id => !(_cards.TryGetValue(id, out var info) && info.Rarity == "Basic"))
            .Select(id => (pool.Cards.FirstOrDefault(c => c.Id == id) ?? colorless?.Cards.FirstOrDefault(c => c.Id == id))?.Fits)
            .Concat(run.Relics
                .Where(id => !(_relics.TryGetValue(id, out var info) && info.Rarity == "Starter"))
                .Select(id => pool.Relics?.FirstOrDefault(r => r.Id == id)?.Fits))
            .OfType<IReadOnlyDictionary<string, int>>()
            .ToList();
        return pool.Archetypes.ToDictionary(a => a.Id, a => Math.Min(1,
            fits.Sum(f => f.TryGetValue(a.Id, out var fit) && fit >= FitThreshold ? fit / 100.0 : 0) / FullCommitCards));
    }

    // 굳은 정도가 큰 순, 같으면 티어가 높은 순.
    private static IOrderedEnumerable<Archetype> Ranked(PoolMeta pool, Dictionary<string, double> commitment) =>
        pool.Archetypes.OrderByDescending(a => commitment[a.Id]).ThenBy(a => TierRank(a.Tier));

    private CardScore? FindCard(PoolMeta? pool, string id) =>
        pool?.Cards.FirstOrDefault(c => c.Id == id) ?? Colorless()?.Cards.FirstOrDefault(c => c.Id == id);

    private PoolMeta? Colorless() => meta.Pools.FirstOrDefault(p => p.Pool == MetaGenerator.ColorlessPool);

    // 모드가 주는 캐릭터 ID(예: IRONCLAD)는 카드풀 제목의 대문자형이다.
    private PoolMeta? Pool(string character) =>
        meta.Pools.FirstOrDefault(p => p.Pool.Equals(character, StringComparison.OrdinalIgnoreCase));

    private static int TierRank(string tier) => "SABC".IndexOf(tier, StringComparison.Ordinal) is var i and >= 0 ? i : 9;
}
