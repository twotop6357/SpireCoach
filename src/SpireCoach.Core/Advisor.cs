namespace SpireCoach.Core;

/// <summary>보상 카드 한 장에 대한 추천.</summary>
/// <param name="Score">지금 덱 기준 추천 점수(0~100).</param>
/// <param name="Grade">점수를 S/A/B/C/D로 나눈 등급.</param>
public sealed record RewardAdvice(string Id, string Name, int Score, string Grade, string Note);

/// <summary>지금 덱이 향하고 있는 덱 방향 하나.</summary>
/// <param name="Progress">그 방향으로 굳은 정도(0~100).</param>
/// <param name="NextCards">아직 없는 핵심 카드 이름. 중요한 순서.</param>
public sealed record DeckDirection(string Name, string Tier, int Progress, string Summary, IReadOnlyList<string> NextCards);

/// <summary>캐시된 생성 결과만으로 추천을 계산한다. 모델을 부르지 않는다.</summary>
public sealed class Advisor(CardCatalog catalog, MetaFile meta)
{
    private const double FullCommitCards = 4; // 장. 적합도 100짜리 카드가 이만큼 있으면 그 덱으로 완전히 굳었다고 본다
    private const int FitThreshold = 60;      // 점. 이 적합도 이상인 카드만 덱 방향의 근거로 센다
    private const int OffPlanPenalty = 15;    // 점. 굳은 덱 방향에 언급이 없는 카드에서 깎는 점수
    private const int NeutralScore = 50;      // 점. 생성 결과에 없는 카드에 주는 점수
    private const int MaxNextCards = 3;       // 장. 방향 조언에 보여 줄 다음 목표 카드 수

    private readonly Dictionary<string, CardInfo> _cards = catalog.Cards
        .GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());

    /// <summary>캐릭터의 덱 티어리스트(S가 먼저). 생성 결과가 없으면 빈 목록.</summary>
    public IReadOnlyList<Archetype> TierList(string character) =>
        (Pool(character)?.Archetypes ?? []).OrderBy(a => TierRank(a.Tier)).ToList();

    /// <summary>
    /// 지금 덱이 향하는 방향을 굳은 정도 순으로 최대 2개 돌려준다.
    /// 아직 근거가 되는 카드가 없으면 티어가 가장 높은 덱 하나를 진행도 0으로 돌려준다.
    /// </summary>
    public IReadOnlyList<DeckDirection> Directions(string character, IReadOnlyList<string> deck)
    {
        var pool = Pool(character);
        if (pool is null || pool.Archetypes.Count == 0) return [];

        var commitment = Commitment(pool, deck);
        var ranked = pool.Archetypes
            .OrderByDescending(a => commitment[a.Id]).ThenBy(a => TierRank(a.Tier))
            .Where((a, index) => commitment[a.Id] > 0 || index == 0)
            .Take(2);
        return ranked.Select(a => new DeckDirection(a.Name, a.Tier, (int)Math.Round(commitment[a.Id] * 100), a.Summary,
            a.CoreCards.Where(id => !deck.Contains(id)).Take(MaxNextCards).Select(Name).ToList())).ToList();
    }

    /// <summary>
    /// 제시된 보상 카드를 지금 덱 기준으로 채점해 점수 높은 순으로 돌려준다.
    /// 덱 방향이 없으면 기본 점수 그대로이고, 방향이 굳을수록 그 덱에서의 적합도로 옮겨 간다.
    /// </summary>
    public IReadOnlyList<RewardAdvice> ScoreRewards(string character, IReadOnlyList<string> deck, IReadOnlyList<string> offered)
    {
        var pool = Pool(character);
        var colorless = meta.Pools.FirstOrDefault(p => p.Pool == MetaGenerator.ColorlessPool);
        var commitment = pool is null ? [] : Commitment(pool, deck);
        double total = commitment.Values.Sum();

        return offered.Select(id =>
        {
            var card = pool?.Cards.FirstOrDefault(c => c.Id == id) ?? colorless?.Cards.FirstOrDefault(c => c.Id == id);
            if (card is null) return new RewardAdvice(id, Name(id), NeutralScore, Grade(NeutralScore), "데이터 없음");

            double score = card.Base;
            foreach (var (archetype, weight) in commitment)
            {
                if (weight <= 0) continue;
                int fit = card.Fits.TryGetValue(archetype, out var value) ? value : Math.Max(0, card.Base - OffPlanPenalty);
                score += weight * weight / total * (fit - card.Base); // 여러 방향에 걸쳐 있으면 굳은 정도 비율로 나눈다
            }
            int rounded = (int)Math.Round(score);
            return new RewardAdvice(id, Name(id), rounded, Grade(rounded), card.Note);
        }).OrderByDescending(a => a.Score).ToList();
    }

    /// <summary>점수를 등급으로 바꾼다. 85 이상 S, 70 이상 A, 55 이상 B, 40 이상 C, 그 밖은 D.</summary>
    public static string Grade(int score) => score >= 85 ? "S" : score >= 70 ? "A" : score >= 55 ? "B" : score >= 40 ? "C" : "D";

    // 아키타입 ID → 덱이 그 방향으로 굳은 정도(0~1). 기본 카드(시작 덱)는 근거로 세지 않는다.
    private Dictionary<string, double> Commitment(PoolMeta pool, IReadOnlyList<string> deck)
    {
        var scores = pool.Cards.ToDictionary(c => c.Id);
        return pool.Archetypes.ToDictionary(a => a.Id, a =>
        {
            double sum = 0;
            foreach (var id in deck)
            {
                if (_cards.TryGetValue(id, out var info) && info.Rarity == "Basic") continue;
                if (scores.TryGetValue(id, out var card) && card.Fits.TryGetValue(a.Id, out var fit) && fit >= FitThreshold)
                    sum += fit / 100.0;
            }
            return Math.Min(1, sum / FullCommitCards);
        });
    }

    // 모드가 주는 캐릭터 ID(예: IRONCLAD)는 카드풀 제목의 대문자형이다.
    private PoolMeta? Pool(string character) =>
        meta.Pools.FirstOrDefault(p => p.Pool.Equals(character, StringComparison.OrdinalIgnoreCase));

    /// <summary>카드 ID의 한글 이름. 모르는 ID면 ID 그대로.</summary>
    public string Name(string id) => _cards.TryGetValue(id, out var card) ? card.NameKo : id;

    private static int TierRank(string tier) => "SABC".IndexOf(tier, StringComparison.Ordinal) is var i and >= 0 ? i : 9;
}
