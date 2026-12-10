// 자체 검사: 외부 패키지 없이 핵심 로직을 확인한다. 실패가 하나라도 있으면 종료 코드 1.
// 게임 파일이 필요한 검사는 게임이 설치되어 있을 때만 돌린다(게임은 실행하지 않는다).
using SpireCoach.Core;

int failed = 0;
void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
    if (!ok) failed++;
}

// --- 설명문 렌더링 ---
var vars = new Dictionary<string, decimal> { ["Damage"] = 8, ["VulnerablePower"] = 2, ["HitCount"] = 2, ["Cards"] = 1 };
Check(CardCatalog.Render("Deal {Damage:diff()} damage.\nApply {VulnerablePower:diff()} [gold]Vulnerable[/gold].", vars)
      == "Deal 8 damage. Apply 2 Vulnerable.", "render: diff and tags");
Check(CardCatalog.Render("Draw {Cards} {Cards:plural:card|cards}.", vars) == "Draw 1 card.", "render: plural");
Check(CardCatalog.Render("Hit {HitCount:choose(2):twice|{HitCount:diff()} times}.", vars) == "Hit twice.", "render: nested choose");
Check(CardCatalog.Render("Upgrade {IfUpgraded:show:ALL cards|a card}.{InCombat:\n(Deals {Calc:diff()})|}", vars)
      == "Upgrade a card.", "render: upgrade and in-combat branches dropped");
Check(CardCatalog.Render("Upgrade {IfUpgraded:show:ALL cards|a card}.", vars, upgraded: true) == "Upgrade ALL cards.", "render: upgraded text");
Check(CardCatalog.Render("Gain {energyPrefix:energyIcons(1)}. Lose {Unknown:diff()} HP.", vars) == "Gain 1 Energy. Lose X HP.",
    "render: energy icons and unknown variable");
Check(CardCatalog.Slugify("PactsEnd") == "PACTS_END" && CardCatalog.Slugify("StrikeIronclad") == "STRIKE_IRONCLAD", "slugify");

// --- 설치된 게임에서 카드 목록 만들기 ---
var game = GameInstall.Find();
if (game is null)
{
    Console.WriteLine("SKIP game file checks: Slay the Spire 2 is not installed");
}
else
{
    var catalog = CardCatalog.Build(game);
    Console.WriteLine($"INFO game {game.Version}: {catalog.Cards.Count} cards, character pools: {string.Join(", ", catalog.CharacterPools)}");
    foreach (var pool in catalog.Cards.GroupBy(c => c.Pool))
        Console.WriteLine($"INFO   {pool.Key,-12} {pool.Count(),3} cards, cost unread {pool.Count(c => c.Cost == "?"),2}, unresolved text {pool.Count(c => c.Text.Contains('X') && c.Cost != "X"),2}, no korean name {pool.Count(c => c.NameKo == c.NameEn),2}");

    var bash = catalog.Cards.FirstOrDefault(c => c.Id == "BASH");
    Check(bash is { Pool: "ironclad", Cost: "2", Type: "Attack", Rarity: "Basic", NameEn: "Bash" }, "catalog: Bash stats");
    Check(bash?.Text == "Deal 8 damage. Apply 2 Vulnerable.", $"catalog: Bash text ({bash?.Text})");
    Check(bash is not null && bash.NameKo != bash.NameEn, "catalog: Bash has a Korean name");
    var whirlwind = catalog.Cards.FirstOrDefault(c => c.Id == "WHIRLWIND");
    Check(whirlwind is { Cost: "X", Rarity: "Uncommon" }, $"catalog: Whirlwind is X cost ({whirlwind?.Text})");
    Check(catalog.Cards.Count(c => c.Pool == "ironclad") == 90, "catalog: ironclad pool has 90 cards");
    Check(catalog.CharacterPools.Contains("ironclad") && !catalog.CharacterPools.Contains("colorless"), "catalog: character pools");
    Check(catalog.Cards.Count(c => c.Cost == "?") * 20 < catalog.Cards.Count, "catalog: under 5% of cards have unread stats");
    Check(bash?.Upgrade == "Damage+2, Vulnerable+1", $"catalog: Bash upgrade ({bash?.Upgrade})");
    var noUpgrade = catalog.Cards.Where(c => catalog.CharacterPools.Contains(c.Pool) && c.Upgrade.Length == 0).Select(c => c.Id).ToList();
    Console.WriteLine($"INFO character cards without readable upgrade: {noUpgrade.Count} ({string.Join(", ", noUpgrade.Take(8))})");
    Console.WriteLine($"INFO upgrade samples: {string.Join(" | ", catalog.Cards.Where(c => c.Upgrade.Contains("cost") || c.Upgrade.Contains('-')).Take(5).Select(c => $"{c.Id}: {c.Upgrade}"))}");
    foreach (var pool in catalog.Relics.GroupBy(r => r.Pool))
        Console.WriteLine($"INFO   relics {pool.Key,-12} {pool.Count(),3}, rarity unread {pool.Count(r => r.Rarity == "Unknown"),2}, unresolved text {pool.Count(r => r.Text.Contains(" X ") || r.Text.Length == 0),2}, no korean name {pool.Count(r => r.NameKo == r.NameEn),2}");
    var burningBlood = catalog.Relics.FirstOrDefault(r => r.Id == "BURNING_BLOOD");
    Check(burningBlood is { Pool: "ironclad", Rarity: "Starter", NameEn: "Burning Blood" } && burningBlood.NameKo != burningBlood.NameEn,
        $"catalog: Burning Blood ({burningBlood?.Rarity}, {burningBlood?.Text})");
    Check(catalog.Relics.FirstOrDefault(r => r.Id == "AKABEKO") is { Pool: "shared", Rarity: "Uncommon", Text: "At the start of each combat, gain 8 Vigor." },
        $"catalog: Akabeko text ({catalog.Relics.FirstOrDefault(r => r.Id == "AKABEKO")?.Text})");
    var forIronclad = catalog.RelicsFor("ironclad");
    Check(forIronclad.Any(r => r.Pool == "event") && forIronclad.Count(r => r.Pool is not ("shared" or "event")) == 8,
        $"catalog: relics for a character = shared + event + own ({forIronclad.Count})");
    Check(catalog.CharacterPools.All(p => catalog.CharacterNames.ContainsKey(p.ToUpperInvariant())),
        $"catalog: every character has a Korean name ({string.Join(", ", catalog.CharacterPools.Select(p => catalog.CharacterNames.GetValueOrDefault(p.ToUpperInvariant(), "?")))})");
}

// --- 생성 결과 검증, 캐시, 추천 (가짜 모델 사용: 토큰을 쓰지 않는다) ---
CardInfo Card(string id, string pool, string rarity = "Common") => new(id, pool, id + "_KO", id, "Attack", rarity, "1", "text");
var testCatalog = new CardCatalog(
    [Card("STRIKE", "hero", "Basic"), Card("FLEX", "hero"), Card("LIMIT", "hero"), Card("WALL", "hero"), Card("POKE", "hero"),
     Card("SWIFT", "colorless")],
    ["hero"])
{
    Relics = [new("ANCHOR", "shared", "ANCHOR_KO", "Anchor", "Common", "text"), new("GIRYA", "hero", "GIRYA_KO", "Girya", "Rare", "text"),
              new("OTHER", "villain", "OTHER_KO", "Other", "Rare", "text")],
};
const string heroJson = """
    {"archetypes":[
       {"id":"strength","name":"힘","tier":"S","summary":"힘을 쌓는다","core_cards":["LIMIT","FLEX","GHOST"]},
       {"id":"block","name":"방어","tier":"B","summary":"막는다","core_cards":["WALL"]}],
     "cards":[
       {"id":"STRIKE","base":20,"fits":[{"archetype":"strength","score":90}],"note":"기본"},
       {"id":"FLEX","base":60,"upgrade":90,"fits":[{"archetype":"strength","score":100}],"note":"힘"},
       {"id":"LIMIT","base":55,"fits":[{"archetype":"strength","score":250},{"archetype":"nope","score":90}],"note":"힘 두 배"},
       {"id":"WALL","base":65,"fits":[{"archetype":"block","score":95}],"note":"방어"},
       {"id":"GHOST","base":99,"fits":[],"note":"없는 카드"}]}
    """;
var fake = new FakeLlm { Json = heroJson };
var generator = new MetaGenerator(fake);
var heroCards = testCatalog.Cards.Where(c => c.Pool == "hero").ToList();
var hero = await generator.GenerateAsync("hero", true, heroCards, "", "v1", CancellationToken.None);
Check(hero.Cards.Count == 5 && hero.Cards.All(c => c.Id != "GHOST"), "generator: unknown card dropped, every pool card present");
Check(hero.Cards.Single(c => c.Id == "POKE") is { Base: 50, Fits.Count: 0 }, "generator: missing card gets neutral score");
var limit = hero.Cards.Single(c => c.Id == "LIMIT");
Check(limit.Fits.Count == 1 && limit.Fits["strength"] == 100, "generator: score clamped, unknown archetype dropped");
Check(hero.Archetypes[0].CoreCards.SequenceEqual(["LIMIT", "FLEX"]), "generator: unknown core card dropped");
Check(hero.Cards.Single(c => c.Id == "FLEX").Upgrade == 90 && hero.Cards.Single(c => c.Id == "STRIKE").Upgrade == 50,
    "generator: upgrade value read, neutral when missing");
var heroRelics = await generator.GenerateRelicsAsync("hero", hero.Archetypes, testCatalog.RelicsFor("hero"), "", "v1", CancellationToken.None);
Check(heroRelics.Select(r => r.Id).SequenceEqual(["ANCHOR", "GIRYA"]), "generator: only this character's relics, unknown relic dropped");
Check(heroRelics[1] is { Base: 40 } && heroRelics[1].Fits["strength"] == 100 && heroRelics[0].Fits["block"] == 95,
    "generator: relic fits validated against the character's archetypes");
fake.Json = """{"archetypes":[],"cards":[{"id":"FLEX","base":1,"fits":[],"note":""}]}""";
bool rejected = false;
try { await generator.GenerateAsync("hero", true, heroCards, "", "v1", CancellationToken.None); }
catch (InvalidDataException) { rejected = true; }
Check(rejected, "generator: response missing most cards is rejected");

var cachePath = Path.Combine(Path.GetTempPath(), $"spirecoach-selfcheck-{Guid.NewGuid():N}.json");
try
{
    var store = new MetaStore(cachePath);
    fake.Json = heroJson;
    fake.Calls = 0;
    var service = new MetaService(store, generator);
    var built = await service.EnsureAsync(testCatalog, "v1", "hero", null, CancellationToken.None);
    Check(fake.Calls == 4 && built.Pools.Count == 2 && built.ResearchNotes == "notes" && built.Pools[0].Relics?.Count == 2 && built.Pools[1].Relics is null,
        "service: research + hero cards + hero relics + colorless generated once");
    await service.EnsureAsync(testCatalog, "v1", "hero", null, CancellationToken.None);
    Check(fake.Calls == 4, "service: second call is served from cache without the model");
    store.Save(built with { Pools = built.Pools.Select(p => p with { Relics = null }).ToList() });
    Check(!MetaService.IsComplete(testCatalog, store.Load("v1"), "hero") && MetaService.IsComplete(testCatalog, store.Load("v1"), "colorless"),
        "service: character pool without relic scores is incomplete");
    built = await service.EnsureAsync(testCatalog, "v1", "hero", null, CancellationToken.None);
    Check(fake.Calls == 5 && built.Pools[0].Relics?.Count == 2, "service: cache from before relic scores is completed with one call");
    Check(store.Load("v2").Pools.Count == 0, "store: cache from another game version is ignored");
    File.WriteAllText(cachePath, "{ broken");
    Check(store.Load("v1").Pools.Count == 0, "store: corrupted cache is treated as empty");

    var advisor = new Advisor(testCatalog, built);
    Check(advisor.TierList("HERO").Select(a => a.Tier).SequenceEqual(["S", "B"]), "advisor: tier list sorted, character id is case-insensitive");
    var early = advisor.ScoreRewards("HERO", ["STRIKE", "STRIKE"], ["LIMIT", "WALL"]);
    Check(early[0] is { Id: "WALL", Score: 65 } && early[1].Score == 55, "advisor: no direction yet -> base scores (starter cards ignored)");
    var committed = advisor.ScoreRewards("HERO", ["STRIKE", "FLEX", "FLEX", "FLEX", "FLEX"], ["LIMIT", "WALL", "SWIFT"]);
    Check(committed[0] is { Id: "LIMIT", Score: 100, Grade: "S" }, "advisor: committed deck raises the on-plan card to its fit");
    Check(committed.Single(a => a.Id == "WALL").Score == 50, "advisor: off-plan card is penalised");
    Check(committed.Single(a => a.Id == "SWIFT").Name == "SWIFT_KO", "advisor: colorless card is scored and named");
    var direction = advisor.Directions("HERO", ["FLEX", "FLEX"]);
    Check(direction.Count == 1 && direction[0] is { Name: "힘", Progress: 50 } && direction[0].NextCards.SequenceEqual(["LIMIT_KO"]),
        "advisor: direction shows progress and missing core cards");
    Check(advisor.Directions("HERO", ["STRIKE"]) is [{ Tier: "S", Progress: 0 }], "advisor: no evidence -> best tier deck at 0%");
    Check(advisor.ScoreRewards("NOBODY", [], ["WHAT"]) is [{ Score: 50, Note: "데이터 없음" }], "advisor: unknown character and card do not throw");
}
finally
{
    File.Delete(cachePath);
}

var state = GameState.Parse("""{"character":"IRONCLAD","deck":["BASH","BASH"],"reward":null}""");
Check(state is { Character: "IRONCLAD", Deck.Count: 2, Reward: null }, "state: parse without reward");
Check(GameState.Parse("""{"character":null,"deck":null,"reward":["A"]}""") is { Character: null, Deck.Count: 0, Reward.Count: 1 },
    "state: nulls tolerated");
Check(GameState.TryRead(Path.Combine(Path.GetTempPath(), "spirecoach-no-such-file.json")) is null, "state: missing file -> null");

// 오버레이가 파일을 연 동안 Windows는 임시 파일 교체를 거부하므로 모드는 그때 덮어쓴다.
// 그 덮어쓰기가 되는지, 덜 쓰인 내용을 읽어도 예외 없이 넘어가는지 확인한다.
var statePath = Path.Combine(Path.GetTempPath(), $"spirecoach-state-{Guid.NewGuid():N}.json");
try
{
    File.WriteAllText(statePath, """{"character":"OLD","deck":[],"reward":null}""");
    using (new FileStream(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        File.WriteAllText(statePath, """{"character":"NEW","deck":[],"reward":null}""");
    Check(GameState.TryRead(statePath)?.Character == "NEW", "state: file can be overwritten while a reader has it open");
    File.WriteAllText(statePath, """{"character":"NE""");
    Check(GameState.TryRead(statePath) is null, "state: half-written file -> null");
}
finally
{
    File.Delete(statePath);
}

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;

/// <summary>정해 둔 답을 돌려주는 가짜 모델. 스키마가 없으면 조사 메모, 있으면 JSON을 돌려준다.</summary>
sealed class FakeLlm : ILlm
{
    public string Json = "";
    public int Calls;

    public Task<string> AskAsync(string system, string user, string? jsonSchema, bool webSearch, CancellationToken ct)
    {
        Calls++;
        if (jsonSchema is null) return Task.FromResult("notes");
        if (user.Contains("Relics this character can obtain"))
            return Task.FromResult("""
                {"relics":[
                  {"id":"ANCHOR","base":70,"fits":[{"archetype":"block","score":95}],"note":"방어"},
                  {"id":"GIRYA","base":40,"fits":[{"archetype":"strength","score":300}],"note":"힘"},
                  {"id":"OTHER","base":99,"fits":[],"note":"남의 유물"}]}
                """);
        return Task.FromResult(user.Contains("Card pool: colorless")
            ? """{"archetypes":[],"cards":[{"id":"SWIFT","base":70,"fits":[],"note":"범용"}]}"""
            : Json);
    }
}
