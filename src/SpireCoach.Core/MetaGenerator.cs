using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace SpireCoach.Core;

/// <summary>카드·유물 목록을 언어 모델에 넘겨 덱 아키타입·티어·점수를 만들고 검증한다.</summary>
public sealed class MetaGenerator(ILlm llm)
{
    /// <summary>캐릭터 전용이 아닌 공용 카드풀의 제목.</summary>
    public const string ColorlessPool = "colorless";

    private const double MaxMissingRatio = 0.2; // 응답에서 빠진 항목이 이 비율을 넘으면 실패로 본다
    private const int NeutralScore = 50;        // 점. 응답에서 빠진 항목에 주는 점수

    private const string SystemPrompt =
        "You are an expert Slay the Spire 2 deck-building analyst helping a player choose card rewards, relics and upgrades. " +
        "The card and relic data you are given comes from the player's installed game build and is authoritative: " +
        "the game is in early access and changes often, so trust the data over your memory of older builds. " +
        "Write every `name`, `summary`, `note` and `guide` value in Korean.";

    // 점수 항목(카드·유물)에 공통인 fits 속성의 스키마.
    private const string FitsSchema = """
        "fits": { "type": "array", "items": {
                  "type": "object", "additionalProperties": false, "required": ["archetype", "score"],
                  "properties": { "archetype": { "type": "string" }, "score": { "type": "integer" } } } }
        """;

    private const string CardSchema = $$"""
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
              "type": "object", "additionalProperties": false, "required": ["id", "base", "upgrade", "dupe", "fits", "note"],
              "properties": {
                "id": { "type": "string" }, "base": { "type": "integer" }, "upgrade": { "type": "integer" }, "dupe": { "type": "integer" },
                {{FitsSchema}},
                "note": { "type": "string" } } } }
          }
        }
        """;

    private const string RelicSchema = $$"""
        {
          "type": "object", "additionalProperties": false, "required": ["relics"],
          "properties": {
            "relics": { "type": "array", "items": {
              "type": "object", "additionalProperties": false, "required": ["id", "base", "fits", "note"],
              "properties": {
                "id": { "type": "string" }, "base": { "type": "integer" },
                {{FitsSchema}},
                "note": { "type": "string" } } } }
          }
        }
        """;

    private const string GuideSchema = """
        {
          "type": "object", "additionalProperties": false, "required": ["guides"],
          "properties": {
            "guides": { "type": "array", "items": {
              "type": "object", "additionalProperties": false, "required": ["archetype", "guide"],
              "properties": { "archetype": { "type": "string" }, "guide": { "type": "string" } } } }
          }
        }
        """;

    /// <summary>프롬프트에 넣을 게임 공식 용어. 모델이 한글 용어를 지어내지 않게 한다.</summary>
    public IReadOnlyList<GameTerm> Terms { get; init; } = [];

    private static readonly JsonSerializerOptions SnakeCase = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>웹에서 현재 메타를 조사해 메모로 돌려준다. 결과는 참고 자료일 뿐이다.</summary>
    public Task<string> ResearchAsync(IEnumerable<string> characterPools, string gameVersion, CancellationToken ct) =>
        llm.AskAsync(SystemPrompt,
            $"Search the web for the current Slay the Spire 2 meta (game build {gameVersion}). " +
            $"For each character ({string.Join(", ", characterPools)}) find the strongest deck archetypes, the cards " +
            "with the highest win rate or pick rate, and the strongest relics, preferring statistics sites (metabot.gg, " +
            "op.gg, untapped.gg) and recent tier lists over old guides. Reply in English with concise notes per " +
            "character (under 200 words each), giving the date of each source when known. If you find nothing " +
            "reliable for a character, say so.",
            jsonSchema: null, webSearch: true, ct);

    /// <summary>카드풀 하나의 아키타입과 카드 점수를 만든다. 유물 점수는 <see cref="GenerateRelicsAsync"/>로 따로 만든다.</summary>
    /// <param name="isCharacter">false면 공용 카드풀로 보고 아키타입 없이 기본 점수만 만든다.</param>
    public async Task<PoolMeta> GenerateAsync(string pool, bool isCharacter, IReadOnlyList<CardInfo> cards,
        string researchNotes, string gameVersion, CancellationToken ct)
    {
        var prompt = new StringBuilder();
        prompt.AppendLine($"Game build: {gameVersion}. Card pool: {pool}.");
        prompt.AppendLine();
        prompt.AppendLine("Cards, one per line (ID | English name | Korean name | cost | type | rarity | text | what upgrading changes):");
        foreach (var c in cards)
            prompt.AppendLine($"{c.Id} | {c.NameEn} | {c.NameKo} | {c.Cost} | {c.Type} | {c.Rarity} | {c.Text} | {(c.Upgrade.Length > 0 ? c.Upgrade : "unknown")}");
        AppendNotes(prompt, researchNotes);
        prompt.AppendLine(isCharacter
            ? "1. `archetypes`: the 4 to 7 viable deck directions for this character. `id` is a short snake_case key. " +
              "`tier` (S/A/B/C) is how strong and reliable the finished deck is on high ascension. `summary` is one Korean " +
              "sentence of at most 60 characters on how the deck wins. `core_cards` lists the 4 to 8 card IDs that define " +
              "it, most important first."
            : "1. `archetypes`: return an empty list. These cards are shared by every character, so score them for a typical deck.");
        prompt.AppendLine(
            "2. `cards`: one entry for EVERY card ID above, including starter Strike and Defend cards. `base` (0-100) is " +
            "the value of picking the card into an average early deck that has no direction yet: 90 and up is take almost " +
            "always, 70 is solid, 50 is situational, 30 is usually skip, 10 is actively harmful. `upgrade` (0-100) is how " +
            "much upgrading this card improves a deck that plays it: 90 is upgrade it first, 50 is an ordinary upgrade, " +
            "10 barely matters. `dupe` (-30 to 10) is added to the score once for each copy of the same card already in " +
            "the deck: -25 when a second copy does almost nothing (effects that do not stack, once per combat or once per " +
            "turn effects), -12 when extra copies are clearly worse (slow setup, win-more, expensive or narrow cards), -6 " +
            "when slightly worse, 0 when copies are as good as the first, and up to 8 only when copies make each other " +
            "stronger. `fits` lists only the archetypes where the card is a key piece or where its value differs " +
            "clearly from `base`, each with a 0-100 score for a deck already committed to that archetype. `note` is one " +
            "Korean phrase of at most 30 characters saying why.");
        prompt.AppendLine("Use only card IDs from the list and only archetype ids you defined.");

        var response = Parse(await llm.AskAsync(SystemPrompt, prompt.ToString(), CardSchema, webSearch: false, ct));
        var knownCards = cards.Select(c => c.Id).ToHashSet();
        var archetypes = (response.Archetypes ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.Id))
            .Select(a => new Archetype(a.Id, a.Name ?? a.Id, a.Tier is "S" or "A" or "B" or "C" ? a.Tier : "B",
                a.Summary ?? "", (a.CoreCards ?? []).Where(knownCards.Contains).ToList()))
            .ToList();
        var scores = Validate($"cards of pool '{pool}'", cards.Select(c => c.Id).ToList(), response.Cards, archetypes);
        return new PoolMeta(pool, archetypes,
            scores.Select(s => new CardScore(s.Id, s.Base, s.Fits, s.Note, s.Upgrade, s.Dupe)).ToList());
    }

    /// <summary>캐릭터가 얻을 수 있는 유물의 점수를 그 캐릭터의 아키타입 기준으로 만든다.</summary>
    public async Task<IReadOnlyList<RelicScore>> GenerateRelicsAsync(string pool, IReadOnlyList<Archetype> archetypes,
        IReadOnlyList<RelicInfo> relics, string researchNotes, string gameVersion, CancellationToken ct)
    {
        var prompt = new StringBuilder();
        prompt.AppendLine($"Game build: {gameVersion}. Character: {pool}.");
        prompt.AppendLine();
        prompt.AppendLine("Deck archetypes already defined for this character (id | name | tier | summary | core cards):");
        foreach (var a in archetypes)
            prompt.AppendLine($"{a.Id} | {a.Name} | {a.Tier} | {a.Summary} | {string.Join(", ", a.CoreCards)}");
        prompt.AppendLine();
        prompt.AppendLine("Relics this character can obtain, one per line (ID | English name | Korean name | rarity | source | text):");
        foreach (var r in relics)
            prompt.AppendLine($"{r.Id} | {r.NameEn} | {r.NameKo} | {r.Rarity} | {r.Pool} | {r.Text}");
        AppendNotes(prompt, researchNotes);
        prompt.AppendLine(
            "`relics`: one entry for EVERY relic ID above. `base` (0-100) is the value of obtaining the relic for this " +
            "character with an average deck: 90 and up is run-defining, 70 is strong, 50 is fine, 30 is marginal, 10 is " +
            "harmful or has a drawback that usually outweighs it. `fits` lists only the archetypes where the relic is " +
            "clearly better or worse than `base`, each with a 0-100 score for a deck committed to that archetype. `note` " +
            "is one Korean phrase of at most 30 characters saying why.");
        prompt.AppendLine("Use only relic IDs from the list and only the archetype ids listed above.");

        var response = Parse(await llm.AskAsync(SystemPrompt, prompt.ToString(), RelicSchema, webSearch: false, ct));
        return Validate($"relics of '{pool}'", relics.Select(r => r.Id).ToList(), response.Relics, archetypes)
            .Select(s => new RelicScore(s.Id, s.Base, s.Fits, s.Note)).ToList();
    }

    /// <summary>아키타입마다 그 덱을 어떻게 플레이하는지 짧은 운영법을 만든다. 응답에서 빠진 아키타입은 결과에 없다.</summary>
    /// <returns>아키타입 ID → 운영법.</returns>
    public async Task<IReadOnlyDictionary<string, string>> GenerateGuidesAsync(string pool, IReadOnlyList<Archetype> archetypes,
        IReadOnlyList<CardInfo> cards, string researchNotes, string gameVersion, CancellationToken ct)
    {
        var prompt = new StringBuilder();
        prompt.AppendLine($"Game build: {gameVersion}. Character: {pool}.");
        prompt.AppendLine();
        prompt.AppendLine("Deck archetypes already defined for this character (id | name | tier | summary | core cards):");
        foreach (var a in archetypes)
            prompt.AppendLine($"{a.Id} | {a.Name} | {a.Tier} | {a.Summary} | {string.Join(", ", a.CoreCards)}");
        prompt.AppendLine();
        prompt.AppendLine("Cards of this character, one per line (ID | English name | Korean name | cost | type | rarity | text):");
        foreach (var c in cards)
            prompt.AppendLine($"{c.Id} | {c.NameEn} | {c.NameKo} | {c.Cost} | {c.Type} | {c.Rarity} | {c.Text}");
        AppendNotes(prompt, researchNotes);
        prompt.AppendLine(
            "`guides`: one entry for EVERY archetype id above. `guide` is a terse play instruction for that deck, written " +
            "as one or two short Korean sentences of at most 90 characters in total, in the form \"do X with key card A and B, " +
            "then finish with C\". Name the 2 to 4 key cards by their Korean names and say what each is used for. Do not " +
            "explain the deck concept, do not repeat the summary, and do not add advice that names no card.");
        prompt.AppendLine("Use only the archetype ids listed above.");

        var response = Parse(await llm.AskAsync(SystemPrompt, prompt.ToString(), GuideSchema, webSearch: false, ct));
        var known = archetypes.Select(a => a.Id).ToHashSet();
        return (response.Guides ?? [])
            .Where(g => known.Contains(g.Archetype) && !string.IsNullOrWhiteSpace(g.Guide))
            .GroupBy(g => g.Archetype)
            .ToDictionary(g => g.Key, g => g.First().Guide!.Trim());
    }

    private void AppendNotes(StringBuilder prompt, string researchNotes)
    {
        prompt.AppendLine();
        prompt.AppendLine("Korean wording rules: whenever a `name`, `summary`, `note` or `guide` mentions a card or relic, write its Korean name " +
            "exactly as given in the list above and never translate a name yourself. For keywords and status effects use only the " +
            "official Korean terms of the game listed below; if a term is not listed, describe the effect in plain Korean instead.");
        if (Terms.Count > 0)
            prompt.AppendLine("Official terms (English = Korean): " + string.Join("; ", Terms.Select(t => $"{t.NameEn} = {t.NameKo}")));
        prompt.AppendLine();
        prompt.AppendLine("Community research notes (may be empty, outdated or wrong; the game data above wins on conflict):");
        prompt.AppendLine(string.IsNullOrWhiteSpace(researchNotes) ? "(none)" : researchNotes);
        prompt.AppendLine();
    }

    private static Response Parse(string json) =>
        JsonSerializer.Deserialize<Response>(json, SnakeCase) ?? throw new InvalidDataException("Model returned an empty JSON document.");

    // 모델 응답을 신뢰 경계로 보고 검증한다: 모르는 ID는 버리고, 점수는 0~100으로 자르고, 빠진 항목은 중립 점수로 채운다.
    // 결과는 ids와 같은 순서다.
    private static List<Scored> Validate(string what, IReadOnlyList<string> ids, List<ItemDto>? items, IReadOnlyList<Archetype> archetypes)
    {
        var knownIds = ids.ToHashSet();
        var knownArchetypes = archetypes.Select(a => a.Id).ToHashSet();
        var scores = new Dictionary<string, Scored>();
        foreach (var item in items ?? [])
        {
            if (!knownIds.Contains(item.Id)) continue;
            var fits = (item.Fits ?? [])
                .Where(f => knownArchetypes.Contains(f.Archetype))
                .GroupBy(f => f.Archetype)
                .ToDictionary(g => g.Key, g => Math.Clamp(g.First().Score, 0, 100));
            scores[item.Id] = new Scored(item.Id, Math.Clamp(item.Base, 0, 100), fits, item.Note ?? "",
                Math.Clamp(item.Upgrade ?? NeutralScore, 0, 100), Math.Clamp(item.Dupe ?? 0, MinDupe, MaxDupe));
        }

        var missing = knownIds.Where(id => !scores.ContainsKey(id)).ToList();
        if (missing.Count > knownIds.Count * MaxMissingRatio)
            throw new InvalidDataException($"Model response for {what} is missing {missing.Count} of {knownIds.Count} entries.");
        if (missing.Count > 0)
            Trace.TraceWarning($"[MetaGenerator] {what}: {missing.Count} entries missing from response, using neutral score: {string.Join(",", missing)}");
        foreach (var id in missing) scores[id] = new Scored(id, NeutralScore, new Dictionary<string, int>(), "", NeutralScore, 0);

        return ids.Distinct().Select(id => scores[id]).ToList();
    }

    private const int MinDupe = -30; // 점. 같은 카드가 겹칠 때 한 장마다 깎는 점수의 한계
    private const int MaxDupe = 10;  // 점. 같은 카드가 겹칠 때 한 장마다 더하는 점수의 한계

    // 검증을 마친 점수 항목. 유물은 Upgrade와 Dupe를 쓰지 않는다.
    private sealed record Scored(string Id, int Base, IReadOnlyDictionary<string, int> Fits, string Note, int Upgrade, int Dupe);

    // 모델 응답의 JSON 모양(snake_case).
    private sealed record Response(List<ArchetypeDto>? Archetypes, List<ItemDto>? Cards, List<ItemDto>? Relics, List<GuideDto>? Guides);
    private sealed record GuideDto(string Archetype, string? Guide);
    private sealed record ArchetypeDto(string Id, string? Name, string? Tier, string? Summary, List<string>? CoreCards);
    private sealed record ItemDto(string Id, int Base, List<FitDto>? Fits, string? Note, int? Upgrade, int? Dupe);
    private sealed record FitDto(string Archetype, int Score);
}
