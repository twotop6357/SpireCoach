using System.Diagnostics;

namespace SpireCoach.Core;

/// <summary>필요한 카드풀의 생성 결과가 캐시에 있는지 확인하고, 없는 것만 한 번 생성해 저장한다.</summary>
public sealed class MetaService(MetaStore store, MetaGenerator generator)
{
    /// <summary>
    /// 카드풀의 생성 결과가 다 있는지. 캐릭터 카드풀은 카드 점수와 유물 점수, 덱마다의 운영법이 모두 있어야 true다.
    /// </summary>
    public static bool IsComplete(CardCatalog catalog, MetaFile meta, string pool) =>
        meta.Pools.FirstOrDefault(m => m.Pool == pool) is { } generated
        && (generated.Relics is not null || !NeedsRelics(catalog, pool))
        && generated.Archetypes.All(a => a.Guide is not null);

    /// <summary>
    /// 캐릭터 카드풀과 공용 카드풀의 결과를 보장한다. 이미 캐시에 있으면 모델을 부르지 않는다.
    /// 모델을 한 번 부를 때마다 저장하므로, 도중에 실패해도 만든 것까지는 남고 다음에 이어서 만든다.
    /// </summary>
    /// <param name="progress">사용자에게 보여 줄 진행 문구.</param>
    public async Task<MetaFile> EnsureAsync(CardCatalog catalog, string gameVersion, string characterPool,
        IProgress<string>? progress, CancellationToken ct)
    {
        var meta = store.Load(gameVersion);
        var wanted = new[] { characterPool, MetaGenerator.ColorlessPool }
            .Distinct()
            .Where(p => catalog.Cards.Any(c => c.Pool == p) && !IsComplete(catalog, meta, p))
            .ToList();
        if (wanted.Count == 0) return meta;

        string notes = meta.ResearchNotes ?? "";
        if (meta.ResearchNotes is null)
        {
            progress?.Report("최신 메타 조사 중 (최초 1회)");
            try
            {
                notes = await generator.ResearchAsync(catalog.CharacterPools, gameVersion, ct);
                meta = meta with { ResearchNotes = notes };
                store.Save(meta);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // 웹 조사는 참고 자료라 실패해도 게임 데이터만으로 계속한다. 저장하지 않으므로 다음 생성 때 다시 시도한다.
                Trace.TraceWarning($"[MetaService] Web research failed, continuing with game data only: {e}");
            }
        }

        foreach (var pool in wanted)
        {
            var generated = meta.Pools.FirstOrDefault(m => m.Pool == pool);
            if (generated is null)
            {
                progress?.Report($"{pool} 덱 데이터 생성 중 (최초 1회, 1~3분)");
                var cards = catalog.Cards.Where(c => c.Pool == pool).ToList();
                generated = await generator.GenerateAsync(pool, catalog.CharacterPools.Contains(pool), cards, notes, gameVersion, ct);
                meta = meta with { Pools = [.. meta.Pools, generated] };
                store.Save(meta);
                Trace.TraceInformation($"[MetaService] Generated pool '{pool}': {generated.Archetypes.Count} archetypes, {generated.Cards.Count} cards");
            }

            if (generated.Relics is null && NeedsRelics(catalog, pool))
            {
                progress?.Report($"{pool} 유물 데이터 생성 중 (최초 1회, 1~3분)");
                var relics = await generator.GenerateRelicsAsync(pool, generated.Archetypes, catalog.RelicsFor(pool), notes, gameVersion, ct);
                generated = generated with { Relics = relics };
                meta = Replace(meta, generated);
                store.Save(meta);
                Trace.TraceInformation($"[MetaService] Generated relics for '{pool}': {relics.Count} relics");
            }

            if (generated.Archetypes.Any(a => a.Guide is null))
            {
                progress?.Report($"{pool} 덱 운영법 생성 중 (최초 1회, 1~2분)");
                var guides = await generator.GenerateGuidesAsync(pool, generated.Archetypes,
                    catalog.Cards.Where(c => c.Pool == pool).ToList(), notes, gameVersion, ct);
                // 모델이 빠뜨린 덱은 빈 문자열로 두어 다시 요청하지 않는다(오버레이는 운영법 없이 보여 준다).
                generated = generated with { Archetypes = generated.Archetypes.Select(a => a with { Guide = a.Guide ?? guides.GetValueOrDefault(a.Id, "") }).ToList() };
                meta = Replace(meta, generated);
                store.Save(meta);
                Trace.TraceInformation($"[MetaService] Generated guides for '{pool}': {guides.Count} of {generated.Archetypes.Count} archetypes");
            }
        }
        return meta;
    }

    private static MetaFile Replace(MetaFile meta, PoolMeta pool) =>
        meta with { Pools = meta.Pools.Select(m => m.Pool == pool.Pool ? pool : m).ToList() };

    // 유물 점수는 캐릭터별로 만든다. 공용 카드풀이나 유물 정보가 없는 카탈로그에는 필요 없다.
    private static bool NeedsRelics(CardCatalog catalog, string pool) =>
        catalog.CharacterPools.Contains(pool) && catalog.RelicsFor(pool).Count > 0;
}
