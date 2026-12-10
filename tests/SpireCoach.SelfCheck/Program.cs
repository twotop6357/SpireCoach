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
    // 한글 이름과 용어는 게임 한국어판 파일의 표기 그대로여야 한다(지어낸 번역 금지)
    Check(bash?.NameKo == "강타" && burningBlood?.NameKo == "불타는 혈액", $"catalog: Korean names come from the game ({bash?.NameKo}, {burningBlood?.NameKo})");
    Check(CardCatalog.Slugify("IAmInvincible") == "I_AM_INVINCIBLE" && CardCatalog.Slugify("ExpectAFight") == "EXPECT_A_FIGHT" && CardCatalog.Slugify("PactsEnd") == "PACTS_END",
        "slugify: follows the game rule for consecutive capitals");
    Check(catalog.Cards.FirstOrDefault(c => c.Id == "I_AM_INVINCIBLE")?.NameKo == "나는 무적이다" && catalog.Cards.FirstOrDefault(c => c.Id == "EXPECT_A_FIGHT")?.NameKo == "싸움 준비",
        "catalog: cards with consecutive capitals get their Korean names");
    var dagger = catalog.Cards.FirstOrDefault(c => c.Id == "DINGY_DAGGER");
    Check(dagger is { NameEn: "Dingy Dagger" } && dagger.NameKo != dagger.NameEn, $"catalog: card whose name changes with upgrades uses its base name ({dagger?.NameKo})");
    var unnamed = catalog.Cards.Where(c => c.Text.Length == 0).Select(c => c.Id).Concat(catalog.Relics.Where(r => r.Text.Length == 0).Select(r => r.Id)).ToList();
    Console.WriteLine($"INFO cards and relics without a description in the game files: {unnamed.Count} ({string.Join(", ", unnamed.Take(10))})");
    var noHangul = catalog.Cards.Where(c => !c.NameKo.Any(ch => ch is >= (char)0xAC00 and <= (char)0xD7A3)).Select(c => c.NameKo).ToList();
    Check(noHangul.All(name => name is "FTL" or "Hello World" or "Null"), $"catalog: every card has a Korean name except the three the game keeps in English ({string.Join(", ", noHangul)})");
    Check(catalog.Relics.All(r => r.NameKo.Any(ch => ch is >= (char)0xAC00 and <= (char)0xD7A3)), "catalog: every relic has a Korean name");
    string? Term(string key) => catalog.Terms.FirstOrDefault(t => t.Key == key)?.NameKo;
    Check(Term("ETHEREAL") == "휘발성" && Term("EXHAUST") == "소멸" && Term("INNATE") == "선천성" && Term("RETAIN") == "보존"
          && Term("VULNERABLE") == "취약" && Term("WEAK") == "약화" && Term("STRENGTH") == "힘",
        $"catalog: official Korean keyword and status names ({catalog.Terms.Count} terms)");
    var forIronclad = catalog.RelicsFor("ironclad");
    Check(forIronclad.Any(r => r.Pool == "event") && forIronclad.Count(r => r.Pool is not ("shared" or "event")) == 8,
        $"catalog: relics for a character = shared + event + own ({forIronclad.Count})");
    Check(catalog.Cards.Any(c => c.Type == "Curse"), $"catalog: curse cards are read with the Curse type ({catalog.Cards.Count(c => c.Type == "Curse")})");
    Check(catalog.CharacterPools.All(p => catalog.CharacterNames.ContainsKey(p.ToUpperInvariant())),
        $"catalog: every character has a Korean name ({string.Join(", ", catalog.CharacterPools.Select(p => catalog.CharacterNames.GetValueOrDefault(p.ToUpperInvariant(), "?")))})");
}

// --- 생성 결과 검증, 캐시, 추천 (가짜 모델 사용: 토큰을 쓰지 않는다) ---
CardInfo Card(string id, string pool, string rarity = "Common") => new(id, pool, id + "_KO", id, "Attack", rarity, "1", "text");
var testCatalog = new CardCatalog(
    [Card("STRIKE", "hero", "Basic"), Card("FLEX", "hero"), Card("LIMIT", "hero"), Card("WALL", "hero"), Card("POKE", "hero"),
     Card("SWIFT", "colorless"), new("DOUBT", "curse", "DOUBT_KO", "Doubt", "Curse", "Curse", "1", "text")],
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
       {"id":"GHOST","base":99,"fits":[],"note":"없는 카드"}],
     "guides":[{"archetype":"strength","guide":" FLEX_KO로 힘을 쌓는다 "},{"archetype":"nope","guide":"없는 덱"}]}
    """;
var fake = new FakeLlm { Json = heroJson };
var generator = new MetaGenerator(fake) { Terms = [new("EXHAUST", "Exhaust", "소멸")] };
var heroCards = testCatalog.Cards.Where(c => c.Pool == "hero").ToList();
var hero = await generator.GenerateAsync("hero", true, heroCards, "", "v1", CancellationToken.None);
Check(hero.Cards.Count == 5 && hero.Cards.All(c => c.Id != "GHOST"), "generator: unknown card dropped, every pool card present");
Check(hero.Cards.Single(c => c.Id == "POKE") is { Base: 50, Fits.Count: 0 }, "generator: missing card gets neutral score");
var limit = hero.Cards.Single(c => c.Id == "LIMIT");
Check(limit.Fits.Count == 1 && limit.Fits["strength"] == 100, "generator: score clamped, unknown archetype dropped");
Check(hero.Archetypes[0].CoreCards.SequenceEqual(["LIMIT", "FLEX"]), "generator: unknown core card dropped");
Check(fake.LastUser.Contains("Exhaust = 소멸") && fake.LastUser.Contains("FLEX | FLEX | FLEX_KO") && fake.LastUser.Contains("never translate a name yourself"),
    "generator: prompt carries the game's Korean names and official terms");
Check(hero.Cards.Single(c => c.Id == "FLEX").Upgrade == 90 && hero.Cards.Single(c => c.Id == "STRIKE").Upgrade == 50,
    "generator: upgrade value read, neutral when missing");
var heroRelics = await generator.GenerateRelicsAsync("hero", hero.Archetypes, testCatalog.RelicsFor("hero"), "", "v1", CancellationToken.None);
Check(heroRelics.Select(r => r.Id).SequenceEqual(["ANCHOR", "GIRYA"]), "generator: only this character's relics, unknown relic dropped");
Check(heroRelics[1] is { Base: 40 } && heroRelics[1].Fits["strength"] == 100 && heroRelics[0].Fits["block"] == 95,
    "generator: relic fits validated against the character's archetypes");
var guides = await generator.GenerateGuidesAsync("hero", hero.Archetypes, heroCards, "", "v1", CancellationToken.None);
Check(guides.Count == 1 && guides["strength"] == "FLEX_KO로 힘을 쌓는다" && fake.LastUser.Contains("strength | 힘 | S") && fake.LastUser.Contains("FLEX | FLEX | FLEX_KO"),
    "generator: guides kept only for known archetypes, prompt lists archetypes and cards");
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
    Check(fake.Calls == 5 && built.Pools.Count == 2 && built.ResearchNotes == "notes" && built.Pools[0].Relics?.Count == 2 && built.Pools[1].Relics is null
          && built.Pools[0].Archetypes.Select(a => a.Guide).SequenceEqual(["FLEX_KO로 힘을 쌓는다", ""]),
        "service: research + hero cards + hero relics + hero guides + colorless generated once");
    await service.EnsureAsync(testCatalog, "v1", "hero", null, CancellationToken.None);
    Check(fake.Calls == 5, "service: second call is served from cache without the model");
    store.Save(built with { Pools = built.Pools.Select(p => p with { Relics = null }).ToList() });
    Check(!MetaService.IsComplete(testCatalog, store.Load("v1"), "hero") && MetaService.IsComplete(testCatalog, store.Load("v1"), "colorless"),
        "service: character pool without relic scores is incomplete");
    built = await service.EnsureAsync(testCatalog, "v1", "hero", null, CancellationToken.None);
    Check(fake.Calls == 6 && built.Pools[0].Relics?.Count == 2, "service: cache from before relic scores is completed with one call");
    store.Save(built with { Pools = built.Pools.Select(p => p with { Archetypes = p.Archetypes.Select(a => a with { Guide = null }).ToList() }).ToList() });
    Check(!MetaService.IsComplete(testCatalog, store.Load("v1"), "hero"), "service: character pool without play guides is incomplete");
    built = await service.EnsureAsync(testCatalog, "v1", "hero", null, CancellationToken.None);
    Check(fake.Calls == 7 && built.Pools[0].Archetypes[0].Guide == "FLEX_KO로 힘을 쌓는다" && new Advisor(testCatalog, built).Directions(new RunContext("HERO", ["FLEX"], [], AdvisorMode.Flexible, null))[0].Guide.Length > 0, "service: cache from before play guides is completed with one call");
    Check(store.Load("v2") is { GameVersion: "v1", Pools.Count: 2 }, "store: data from another game version is kept and reports its version");
    File.WriteAllText(cachePath, "{ broken");
    Check(store.Load("v1").Pools.Count == 0, "store: corrupted cache is treated as empty");

    var advisor = new Advisor(testCatalog, built);
    Check(advisor.TierList("HERO").Select(a => a.Tier).SequenceEqual(["S", "B"]), "advisor: tier list sorted, character id is case-insensitive");
    RunContext Run(string[] deck, string[]? relics = null, AdvisorMode mode = AdvisorMode.Flexible, string? target = null) =>
        new("HERO", deck, relics ?? [], mode, target);

    // 유연성 모드: 고른 것에 따라 방향이 정해진다
    var early = advisor.Cards(Run(["STRIKE", "STRIKE"]), ["LIMIT", "WALL"], 0, 1).Options;
    Check(early[0] is { Id: "WALL", Score: 65, Pick: true } && early[1] is { Score: 55, Pick: false },
        "advisor: no direction yet -> base scores (starter cards ignored), best one picked");
    var committed = advisor.Cards(Run(["STRIKE", "FLEX", "FLEX", "FLEX", "FLEX"]), ["LIMIT", "WALL", "SWIFT"], 0, 1).Options;
    Check(committed[0] is { Id: "LIMIT", Score: 100, Grade: "S" }, "advisor: committed deck raises the on-plan card to its fit");
    Check(committed.Single(a => a.Id == "WALL").Score == 50, "advisor: off-plan card is penalised");
    Check(committed.Single(a => a.Id == "SWIFT").Name == "SWIFT_KO", "advisor: colorless card is scored and named");
    var direction = advisor.Directions(Run(["FLEX", "FLEX"]));
    Check(direction.Count == 1 && direction[0] is { Name: "힘", Progress: 50 } && direction[0].NextCards.SequenceEqual(["LIMIT_KO"]),
        "advisor: direction shows progress and missing core cards");
    Check(advisor.Directions(Run(["STRIKE"])) is [{ Tier: "S", Progress: 0 }], "advisor: no evidence -> best tier deck at 0%");
    Check(advisor.Cards(new("NOBODY", [], []), ["WHAT"], 0, 1).Options is [{ Score: 50, Note: "데이터 없음" }],
        "advisor: unknown character and card do not throw");

    // 넘기기와 여러 장 선택
    Check(advisor.Cards(Run([]), ["STRIKE"], 0, 1) is { Skip: true, Options: [{ Pick: false, Score: 20 }] }, "advisor: weak reward -> skip");
    Check(advisor.Cards(Run([]), ["STRIKE"], 1, 1) is { Skip: false, Options: [{ Pick: true }] }, "advisor: forced choice is never skipped");
    var four = advisor.Cards(Run(["STRIKE"]), ["LIMIT", "WALL", "POKE", "SWIFT"], 0, 1);
    Check(four.Options.Count == 4 && four.Options.Count(a => a.Pick) == 1 && four.Options[0].Id == "SWIFT", "advisor: four options, one pick");
    var two = advisor.Cards(Run(["STRIKE"]), ["LIMIT", "WALL", "POKE", "SWIFT"], 0, 2);
    Check(two.Options.Where(a => a.Pick).Select(a => a.Id).SequenceEqual(["SWIFT", "WALL"]) && !two.Skip, "advisor: pick two of four");
    var partial = advisor.Cards(Run([]), ["STRIKE", "WALL", "STRIKE"], 0, 3);
    Check(partial.Options.Count(a => a.Pick) == 1 && partial.Options.Count == 3, "advisor: stops picking when the rest would hurt the deck");
    Check(advisor.Cards(Run([]), ["STRIKE", "POKE"], 2, 2).Options.All(a => a.Pick), "advisor: n of n -> everything picked");
    var synergy = advisor.Cards(Run(["FLEX", "FLEX"]), ["FLEX", "FLEX", "LIMIT", "WALL"], 0, 3);
    Check(synergy.Options.Where(a => a.Pick).Select(a => a.Id).SequenceEqual(["LIMIT", "FLEX", "FLEX"]) && synergy.Options[2].Score == 90,
        $"advisor: later picks are rescored with earlier picks in the deck ({string.Join(", ", synergy.Options.Select(o => $"{o.Id} {o.Score} {o.Pick}"))})");

    // 중복: 덱에 이미 있는 같은 카드 한 장마다 카드의 중복 점수를 더한다
    var dupeAdvisor = new Advisor(testCatalog, built with { Pools = built.Pools.Select(p => p with { Cards = p.Cards
        .Select(c => c with { Dupe = c.Id == "WALL" ? -25 : c.Id == "POKE" ? 8 : 0 }).ToList() }).ToList() });
    int Plain(string[] deck, string id) => advisor.Cards(Run(deck), [id], 1, 1).Options[0].Score;
    OptionAdvice Duped(string[] deck, string id) => dupeAdvisor.Cards(Run(deck), [id], 1, 1).Options[0];
    Check(Duped(["WALL"], "WALL").Score == Plain(["WALL"], "WALL") - 25 && Duped(["WALL"], "WALL").Note.EndsWith("중복 -25")
          && Duped(["STRIKE"], "WALL").Score == Plain(["STRIKE"], "WALL"),
        "advisor: copy already in the deck lowers a card that does not stack, first copy is unchanged");
    Check(Duped(["POKE"], "POKE").Score == Plain(["POKE"], "POKE") + 8 && Duped(["POKE"], "POKE").Note.EndsWith("중복 +8"),
        "advisor: copies raise a card that scales with copies");
    Check(advisor.Cards(Run(["WALL", "WALL"], mode: AdvisorMode.Committed, target: "block"), ["WALL"], 1, 1).Options[0] is { Score: 90, Note: var many } && many.EndsWith("중복 -5"),
        "advisor: third copy of an ordinary card is scored slightly lower");
    Check(dupeAdvisor.Cards(Run(["STRIKE"]), ["WALL", "WALL"], 0, 2).Options[1].Score == advisor.Cards(Run(["STRIKE"]), ["WALL", "WALL"], 0, 2).Options[1].Score - 25,
        "advisor: second copy in the same reward is scored as a duplicate");
    Check(dupeAdvisor.Removals(Run(["WALL", "WALL"]), ["WALL", "WALL"], 1).Options[0].Score == advisor.Removals(Run(["WALL", "WALL"]), ["WALL", "WALL"], 1).Options[0].Score + 25,
        "advisor: duplicate that does not stack is removed sooner");

    // 넘기기 기준: 덱이 커지면 덱 평균 가치에 가까워진다
    var bigDeck = Enumerable.Repeat("FLEX", 14).ToArray();
    int offPlan = Plain(bigDeck, "WALL");
    Check(offPlan >= 45 && advisor.Cards(Run(bigDeck), ["WALL"], 0, 1).Skip && !advisor.Cards(Run(bigDeck), ["LIMIT"], 0, 1).Skip,
        "advisor: grown deck skips a card below its average even above the fixed threshold, still takes a better one");

    // 대깨 모드: 정한 덱 하나에 맞춘다
    var blockRun = Run(["STRIKE"], mode: AdvisorMode.Committed, target: "block");
    Check(advisor.Cards(blockRun, ["LIMIT", "WALL"], 0, 1).Options is [{ Id: "WALL", Score: 95, Pick: true }, { Id: "LIMIT", Score: 40 }],
        "advisor: committed mode scores for the chosen deck from the first floor");
    Check(advisor.Cards(blockRun, ["LIMIT"], 0, 1).Skip && !advisor.Cards(Run(["STRIKE"]), ["LIMIT"], 0, 1).Skip,
        "advisor: card that the flexible mode takes is skipped when it does not fit the chosen deck");
    Check(advisor.Directions(Run(["FLEX", "FLEX"], mode: AdvisorMode.Committed, target: "block")) is [{ Name: "방어", Progress: 0 }],
        "advisor: committed mode shows only the chosen deck");
    Check(advisor.Target(Run(["WALL"], mode: AdvisorMode.Committed))?.Id == "block" && advisor.Target(Run([], mode: AdvisorMode.Committed, target: "gone"))?.Id == "strength"
          && advisor.Target(Run(["WALL"])) is null,
        "advisor: default target = closest deck, then best tier; none in flexible mode");

    // 유물
    Check(advisor.Relics(Run([]), ["GIRYA", "ANCHOR", "WHO"], 0, 1).Options is
            [{ Id: "ANCHOR", Name: "ANCHOR_KO", Score: 70, Pick: true }, { Id: "WHO", Score: 50, Note: "데이터 없음" }, { Id: "GIRYA", Score: 40 }],
        "advisor: relics scored by base value without a direction");
    Check(advisor.Relics(Run([], mode: AdvisorMode.Committed, target: "strength"), ["GIRYA", "ANCHOR"], 0, 1).Options is
            [{ Id: "GIRYA", Score: 100, Pick: true }, { Id: "ANCHOR", Score: 70 }],
        "advisor: relic that fits the chosen deck wins, others keep their base value");
    Check(advisor.Directions(Run([], relics: ["GIRYA"])) is [{ Name: "힘", Progress: 25 }], "advisor: owned relics count as direction evidence");

    // 강화
    var upgrades = advisor.Upgrades(Run(["STRIKE", "FLEX", "FLEX", "WALL"]), ["STRIKE", "FLEX", "FLEX", "WALL"], 1);
    Check(upgrades.Options.Select(a => a.Id).SequenceEqual(["FLEX", "WALL", "STRIKE"]) && upgrades.Options[0] is { Score: 75, Pick: true }
          && !upgrades.Options[1].Pick && !upgrades.Skip,
        $"advisor: upgrade ranks by upgrade value and card value, duplicates merged ({string.Join(", ", upgrades.Options.Select(a => $"{a.Id} {a.Score}"))})");

    // 제거: 지금 덱 방향에서 가치가 낮은 카드부터, 저주가 가장 먼저
    string[] removable = ["STRIKE", "STRIKE", "STRIKE", "FLEX", "WALL", "DOUBT"];
    var removals = advisor.Removals(Run(removable, mode: AdvisorMode.Committed, target: "block"), removable, 3);
    Check(removals.Options is [{ Id: "DOUBT", Score: 100, Pick: true }, { Id: "STRIKE", Score: 95, Pick: true, Name: "STRIKE_KO ×2" },
              { Id: "FLEX", Score: 55, Pick: false }, { Id: "WALL", Score: 5, Pick: false }] && !removals.Skip,
        $"advisor: removal ranks curses first, then cards the deck needs least, counting copies ({string.Join(", ", removals.Options.Select(a => $"{a.Name} {a.Score}"))})");

    // 상점: 카드와 유물을 한 목록으로 점수순, 고를 것은 정하지 않는다
    var shop = advisor.Shop(Run([]), ["FLEX", "relic:GIRYA", "WALL"]);
    Check(shop.Options.Select(a => a.Id).SequenceEqual(["WALL", "FLEX", "GIRYA"]) && shop.Options[2] is { Name: "GIRYA_KO", Score: 40 }
          && shop.Options.All(a => !a.Pick) && !shop.Skip,
        $"advisor: shop scores cards and relics together without picking ({string.Join(", ", shop.Options.Select(a => $"{a.Id} {a.Score}"))})");
}
finally
{
    File.Delete(cachePath);
}

var state = GameState.Parse("""{"character":"IRONCLAD","deck":["BASH","BASH"],"relics":["BURNING_BLOOD"],"choice":null}""");
Check(state is { Character: "IRONCLAD", Deck.Count: 2, Relics.Count: 1, Choice: null }, "state: parse without a choice");
Check(GameState.Parse("""{"character":"A","deck":[],"relics":[],"choice":{"kind":"cards","options":["X","Y","X"],"min":2,"max":3,"inCombat":true}}""").Choice
        is { Kind: GameChoice.Cards, Options.Count: 3, Min: 2, Max: 3, InCombat: true }, "state: choice parsed");
Check(GameState.Parse("""{"character":null,"deck":null,"reward":["A"],"choice":{"kind":"relics","options":[]}}""") is { Character: null, Deck.Count: 0, Relics.Count: 0, Choice: null },
    "state: nulls, old fields and empty choice tolerated");
Check(GameState.TryRead(Path.Combine(Path.GetTempPath(), "spirecoach-no-such-file.json")) is null, "state: missing file -> null");

// 오버레이가 파일을 연 동안 Windows는 임시 파일 교체를 거부하므로 모드는 그때 덮어쓴다.
// 그 덮어쓰기가 되는지, 덜 쓰인 내용을 읽어도 예외 없이 넘어가는지 확인한다.
var statePath = Path.Combine(Path.GetTempPath(), $"spirecoach-state-{Guid.NewGuid():N}.json");
try
{
    File.WriteAllText(statePath, """{"character":"OLD","deck":[]}""");
    using (new FileStream(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        File.WriteAllText(statePath, """{"character":"NEW","deck":[]}""");
    Check(GameState.TryRead(statePath)?.Character == "NEW", "state: file can be overwritten while a reader has it open");
    File.WriteAllText(statePath, """{"character":"NE""");
    Check(GameState.TryRead(statePath) is null, "state: half-written file -> null");
}
finally
{
    File.Delete(statePath);
}

// 업데이트 확인: GitHub 최신 릴리스 응답 읽기
string ReleaseJson(string tag, string asset, string url) =>
    $$"""{"tag_name":"{{tag}}","assets":[{"name":"notes.txt","browser_download_url":"https://github.com/o/r/notes.txt"},{"name":"{{asset}}","browser_download_url":"{{url}}"}]}""";
bool Rejects(Action action)
{
    try { action(); return false; }
    catch (InvalidDataException) { return true; }
}
const string packageUrl = "https://github.com/o/r/releases/download/v1.2.3/SpireCoach.zip";
Check(Release.Parse(ReleaseJson("v1.2.3", Release.PackageName, packageUrl)) is { PackageUrl: packageUrl } release && release.Version == new Version(1, 2, 3),
    "release: tag and package url read");
Check(Rejects(() => Release.Parse(ReleaseJson("latest", Release.PackageName, packageUrl))), "release: tag that is not a version is rejected");
Check(Rejects(() => Release.Parse(ReleaseJson("v1.2.3", "other.zip", packageUrl))), "release: release without the package is rejected");
Check(Rejects(() => Release.Parse(ReleaseJson("v1.2.3", Release.PackageName, "https://example.com/SpireCoach.zip")))
    && Rejects(() => Release.Parse(ReleaseJson("v1.2.3", Release.PackageName, "http://github.com/o/r/SpireCoach.zip"))),
    "release: package url outside GitHub HTTPS is rejected");

// 설치: 배포 묶음을 가짜 게임 폴더와 가짜 데이터 폴더에 설치한다
var installRoot = Path.Combine(Path.GetTempPath(), $"spirecoach-install-{Guid.NewGuid():N}");
try
{
    string gameDir = Path.Combine(installRoot, "game"), dataDir = Path.Combine(installRoot, "data");
    string MakePackage(string name, params (string Path, string Text)[] files)
    {
        var source = Path.Combine(installRoot, name);
        foreach (var (path, text) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(source, path))!);
            File.WriteAllText(Path.Combine(source, path), text);
        }
        System.IO.Compression.ZipFile.CreateFromDirectory(source, source + ".zip");
        return source + ".zip";
    }
    Directory.CreateDirectory(dataDir);
    File.WriteAllText(Path.Combine(dataDir, "meta.json"), "old data");
    Check(PackageInstaller.InstalledVersion(dataDir) is null, "install: nothing installed -> no version");

    var broken = MakePackage("broken", ("mod/SpireCoach.dll", "dll"), ("app/SpireCoach.Overlay.exe", "exe"), ("meta.json", "new data"));
    Check(Rejects(() => PackageInstaller.Install(broken, gameDir, dataDir)) && !Directory.Exists(Path.Combine(gameDir, "mods"))
        && File.ReadAllText(Path.Combine(dataDir, "meta.json")) == "old data", "install: package missing files is rejected and nothing is copied");

    var good = MakePackage("good", ("mod/SpireCoach.dll", "dll"), ("mod/SpireCoach.json", "{}"), ("app/SpireCoach.Overlay.exe", "exe"),
        ("app/version.txt", "1.2.3\n"), ("meta.json", "new data"));
    PackageInstaller.Install(good, gameDir, dataDir);
    Check(File.Exists(Path.Combine(gameDir, "mods", "SpireCoach", "SpireCoach.dll")) && File.Exists(Path.Combine(gameDir, "mods", "SpireCoach", "SpireCoach.json"))
        && File.Exists(Path.Combine(dataDir, "app", "SpireCoach.Overlay.exe")), "install: mod goes to the game mods folder, overlay to the data folder");
    Check(File.ReadAllText(Path.Combine(dataDir, "meta.json")) == "new data", "install: shipped deck data replaces the old data");
    Check(PackageInstaller.InstalledVersion(dataDir) == new Version(1, 2, 3) && !Directory.Exists(Path.Combine(dataDir, "setup-staging")),
        "install: installed version recorded, staging folder removed");
    PackageInstaller.Install(good, gameDir, dataDir);
    Check(PackageInstaller.InstalledVersion(dataDir) == new Version(1, 2, 3), "install: installing over an existing install works");

    // 세이브 복사: 모드용 세이브가 없는 프로필만 복사하고, 이미 있는 것은 덮어쓰지 않는다
    var account = Path.Combine(installRoot, "saves", "steam", "123");
    void Save(string relative, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(account, relative))!);
        File.WriteAllText(Path.Combine(account, relative), text);
    }
    string Read(string relative) => File.Exists(Path.Combine(account, relative)) ? File.ReadAllText(Path.Combine(account, relative)) : "";
    Save("profile.save", "active 2");
    Save(@"profile1\saves\progress.save", "plain 1");
    Save(@"profile1\saves\history\run1.run", "run");
    Save(@"profile2\saves\progress.save", "plain 2");
    Save(@"modded\profile2\saves\progress.save", "modded 2");
    Save(@"profile3\saves\prefs.save", "no progress");
    Check(SaveCopier.CopyToModded(Path.Combine(installRoot, "saves")) == 1 && Read(@"modded\profile1\saves\progress.save") == "plain 1"
          && Read(@"modded\profile1\saves\history\run1.run") == "run" && Read(@"modded\profile.save") == "active 2",
        "saves: profile without modded saves is copied with its history and the active profile");
    Check(Read(@"modded\profile2\saves\progress.save") == "modded 2" && !Directory.Exists(Path.Combine(account, "modded", "profile3")),
        "saves: existing modded saves are kept, profile without progress is skipped");
    Check(SaveCopier.CopyToModded(Path.Combine(installRoot, "saves")) == 0 && SaveCopier.CopyToModded(Path.Combine(installRoot, "missing")) == 0,
        "saves: second run and missing save folder copy nothing");
}
finally
{
    if (Directory.Exists(installRoot)) Directory.Delete(installRoot, recursive: true);
}

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;

/// <summary>정해 둔 답을 돌려주는 가짜 모델. 스키마가 없으면 조사 메모, 있으면 JSON을 돌려준다.</summary>
sealed class FakeLlm : ILlm
{
    public string Json = "";
    public int Calls;
    public string LastUser = "";

    public Task<string> AskAsync(string system, string user, string? jsonSchema, bool webSearch, CancellationToken ct)
    {
        Calls++;
        LastUser = user;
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
