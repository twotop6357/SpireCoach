using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace SpireCoach.Core;

/// <summary>카드 목록을 언어 모델에 넘겨 덱 아키타입·티어·카드 점수를 만들고 검증한다.</summary>
public sealed class MetaGenerator(ILlm llm)
{
    /// <summary>캐릭터 전용이 아닌 공용 카드풀의 제목.</summary>
    public const string ColorlessPool = "colorless";

    private const double MaxMissingRatio = 0.2; // 응답에서 빠진 카드가 이 비율을 넘으면 실패로 본다

    private const string SystemPrompt =
        "You are an expert Slay the Spire 2 deck-building analyst helping a player choose card rewards. " +
        "The card data you are given comes from the player's installed game build and is authoritative: " +
        "the game is in early access and changes often, so trust the data over your memory of older builds. " +
        "Write every `name`, `summary` and `note` value in Korean.";

    private const string Schema = """
        {
          "type": "object", "additionalProperties": false, "required": ["archetypes", "cards"],
          "properties": {
            "archetypes": { "type": "array", "items": {
              "type": "object", "additionalProperties": false,
              "required": ["id", "name", "tier", "summary", "core_cards"],
              "properties": {
                "id": { "type": "string" }, "name": { "type": "string" },
                "tier": { "type": "string", "enum": ["S", "A", "B", "C"] },
                "summary": { "type": "string" },
                "core_cards": { "type": "array", "items": { "type": "string" } } } } },
            "cards": { "type": "array", "items": {
              "type": "object", "additionalProperties": false, "required": ["id", "base", "fits", "note"],
              "properties": {
                "id": { "type": "string" }, "base": { "type": "integer" },
                "fits": { "type": "array", "items": {
                  "type": "object", "additionalProperties": false, "required": ["archetype", "score"],
                  "properties": { "archetype": { "type": "string" }, "score": { "type": "integer" } } } },
                "note": { "type": "string" } } } }
          }
        }
        """;

    private static readonly JsonSerializerOptions SnakeCase = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>웹에서 현재 메타를 조사해 메모로 돌려준다. 결과는 참고 자료일 뿐이다.</summary>
    public Task<string> ResearchAsync(IEnumerable<string> characterPools, string gameVersion, CancellationToken ct) =>
        llm.AskAsync(SystemPrompt,
            $"Search the web for the current Slay the Spire 2 meta (game build {gameVersion}). " +
            $"For each character ({string.Join(", ", characterPools)}) find the strongest deck archetypes and the cards " +
            "with the highest win rate or pick rate, preferring statistics sites (metabot.gg, op.gg, untapped.gg) and " +
            "recent tier lists over old guides. Reply in English with concise notes per character (under 200 words " +
            "each), giving the date of each source when known. If you find nothing reliable for a character, say so.",
            jsonSchema: null, webSearch: true, ct);

    /// <summary>카드풀 하나의 아키타입과 카드 점수를 만든다.</summary>
    /// <param name="isCharacter">false면 공용 카드풀로 보고 아키타입 없이 기본 점수만 만든다.</param>
    public async Task<PoolMeta> GenerateAsync(string pool, bool isCharacter, IReadOnlyList<CardInfo> cards,
        string researchNotes, string gameVersion, CancellationToken ct)
    {
        var prompt = new StringBuilder();
        prompt.AppendLine($"Game build: {gameVersion}. Card pool: {pool}.");
        prompt.AppendLine();
        prompt.AppendLine("Cards, one per line (ID | English name | Korean name | cost | type | rarity | text):");
        foreach (var c in cards)
            prompt.AppendLine($"{c.Id} | {c.NameEn} | {c.NameKo} | {c.Cost} | {c.Type} | {c.Rarity} | {c.Text}");
        prompt.AppendLine();
        prompt.AppendLine("Community research notes (may be empty, outdated or wrong; the card data above wins on conflict):");
        prompt.AppendLine(string.IsNullOrWhiteSpace(researchNotes) ? "(none)" : researchNotes);
        prompt.AppendLine();
        prompt.AppendLine(isCharacter
            ? "1. `archetypes`: the 4 to 7 viable deck directions for this character. `id` is a short snake_case key. " +
              "`tier` (S/A/B/C) is how strong and reliable the finished deck is on high ascension. `summary` is one Korean " +
              "sentence of at most 60 characters on how the deck wins. `core_cards` lists the 4 to 8 card IDs that define " +
              "it, most important first."
            : "1. `archetypes`: return an empty list. These cards are shared by every character, so score them for a typical deck.");
        prompt.AppendLine(
            "2. `cards`: one entry for EVERY card ID above, including starter Strike and Defend cards. `base` (0-100) is " +
            "the value of picking the card into an average early deck that has no direction yet: 90 and up is take almost " +
            "always, 70 is solid, 50 is situational, 30 is usually skip, 10 is actively harmful. `fits` lists only the " +
            "archetypes where the card is a key piece or where its value differs clearly from `base`, each with a 0-100 " +
            "score for a deck already committed to that archetype. `note` is one Korean phrase of at most 30 characters " +
            "saying why.");
        prompt.AppendLine("Use only card IDs from the list and only archetype ids you defined.");

        var json = await llm.AskAsync(SystemPrompt, prompt.ToString(), Schema, webSearch: false, ct);
        return Validate(pool, cards, json);
    }

    // 모델 응답을 신뢰 경계로 보고 검증한다: 모르는 ID는 버리고, 점수는 0~100으로 자르고, 빠진 카드는 중립 점수로 채운다.
    private static PoolMeta Validate(string pool, IReadOnlyList<CardInfo> cards, string json)
    {
        var response = JsonSerializer.Deserialize<Response>(json, SnakeCase)
            ?? throw new InvalidDataException("Model returned an empty JSON document.");
        var knownCards = cards.Select(c => c.Id).ToHashSet();

        var archetypes = (response.Archetypes ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.Id))
            .Select(a => new Archetype(a.Id, a.Name ?? a.Id, a.Tier is "S" or "A" or "B" or "C" ? a.Tier : "B",
                a.Summary ?? "", (a.CoreCards ?? []).Where(knownCards.Contains).ToList()))
            .ToList();
        var knownArchetypes = archetypes.Select(a => a.Id).ToHashSet();

        var scores = new Dictionary<string, CardScore>();
        foreach (var c in response.Cards ?? [])
        {
            if (!knownCards.Contains(c.Id)) continue;
            var fits = (c.Fits ?? [])
                .Where(f => knownArchetypes.Contains(f.Archetype))
                .GroupBy(f => f.Archetype)
                .ToDictionary(g => g.Key, g => Math.Clamp(g.First().Score, 0, 100));
            scores[c.Id] = new CardScore(c.Id, Math.Clamp(c.Base, 0, 100), fits, c.Note ?? "");
        }

        var missing = knownCards.Where(id => !scores.ContainsKey(id)).ToList();
        if (missing.Count > cards.Count * MaxMissingRatio)
            throw new InvalidDataException($"Model response for pool '{pool}' is missing {missing.Count} of {cards.Count} cards.");
        if (missing.Count > 0)
            Trace.TraceWarning($"[MetaGenerator] Pool '{pool}': {missing.Count} cards missing from response, using neutral score: {string.Join(",", missing)}");
        foreach (var id in missing) scores[id] = new CardScore(id, 50, new Dictionary<string, int>(), "");

        return new PoolMeta(pool, archetypes, cards.Select(c => scores[c.Id]).ToList());
    }

    // 모델 응답의 JSON 모양(snake_case).
    private sealed record Response(List<ArchetypeDto>? Archetypes, List<CardDto>? Cards);
    private sealed record ArchetypeDto(string Id, string? Name, string? Tier, string? Summary, List<string>? CoreCards);
    private sealed record CardDto(string Id, int Base, List<FitDto>? Fits, string? Note);
    private sealed record FitDto(string Archetype, int Score);
}
