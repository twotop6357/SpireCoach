using SpireCoach.Core;

// 배포판에 넣을 덱 데이터를 게임을 켜지 않고 모든 캐릭터에 대해 생성한다.
// 사용: dotnet run --project tools/SpireCoach.Generate [-- --run] [출력 경로]
//   --run 없이 실행하면 무엇을 만들지만 보여 주고 Claude API를 부르지 않는다(과금 없음).
//   모델을 한 번 부를 때마다 저장하므로, 도중에 끊겨도 다시 실행하면 남은 것만 만든다.
const string RunOption = "--run";
bool run = args.Contains(RunOption);
string output = Path.GetFullPath(args.FirstOrDefault(a => a != RunOption) ?? Path.Combine("data", "meta.json"));

if (GameInstall.Find() is not { } game)
{
    Console.Error.WriteLine("[Generate] Slay the Spire 2 is not installed (card data is read from the game files).");
    return 1;
}

var catalog = CardCatalog.Build(game);
var store = new MetaStore(output);
string[] pools = [.. catalog.CharacterPools, MetaGenerator.ColorlessPool];
var missing = pools.Where(pool => !MetaService.IsComplete(catalog, store.Load(game.Version), pool)).ToList();

Console.WriteLine($"게임 {game.Version}, 출력 {output}");
foreach (var pool in pools)
    Console.WriteLine($"  {pool,-12} {(missing.Contains(pool) ? "생성 필요" : "있음")}");
if (missing.Count == 0)
{
    Console.WriteLine("모든 카드풀의 데이터가 이미 있습니다.");
    return 0;
}
if (!run)
{
    Console.WriteLine($"Claude API를 호출해 생성하려면 {RunOption}을 붙여 다시 실행하세요(과금됩니다). ANTHROPIC_API_KEY 또는 ant auth login이 필요합니다.");
    return 0;
}

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // 진행 중인 호출을 취소하고 저장된 것까지 남긴 채 끝낸다
    cancel.Cancel();
};
var service = new MetaService(store, new MetaGenerator(new ClaudeLlm()) { Terms = catalog.Terms });
var progress = new Progress<string>(text => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {text}"));
try
{
    // 공용(무색) 카드풀은 캐릭터 카드풀을 만들 때 함께 만들어진다.
    foreach (var pool in catalog.CharacterPools)
        await service.EnsureAsync(catalog, game.Version, pool, progress, cancel.Token);
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("[Generate] Cancelled. Finished pools are saved; run again to continue.");
    return 2;
}
catch (Exception e)
{
    Console.Error.WriteLine($"[Generate] Generation failed: {e}");
    Console.Error.WriteLine("ANTHROPIC_API_KEY 또는 ant auth login 설정을 확인한 뒤 다시 실행하세요. 만든 데이터까지는 저장되어 있습니다.");
    return 1;
}

Console.WriteLine($"완료: {output}");
return 0;
