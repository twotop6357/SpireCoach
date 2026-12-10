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
}

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
