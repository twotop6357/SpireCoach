using System.Diagnostics;

namespace SpireCoach.Core;

/// <summary>필요한 카드풀의 생성 결과가 캐시에 있는지 확인하고, 없는 것만 한 번 생성해 저장한다.</summary>
public sealed class MetaService(MetaStore store, MetaGenerator generator)
{
    /// <summary>
    /// 캐릭터 카드풀과 공용 카드풀의 결과를 보장한다. 이미 캐시에 있으면 모델을 부르지 않는다.
    /// 카드풀 하나를 만들 때마다 저장하므로, 도중에 실패해도 만든 것까지는 남는다.
    /// </summary>
    /// <param name="progress">사용자에게 보여 줄 진행 문구.</param>
    public async Task<MetaFile> EnsureAsync(CardCatalog catalog, string gameVersion, string characterPool,
        IProgress<string>? progress, CancellationToken ct)
    {
        var meta = store.Load(gameVersion);
        var wanted = new[] { characterPool, MetaGenerator.ColorlessPool }
            .Distinct()
            .Where(p => meta.Pools.All(m => m.Pool != p) && catalog.Cards.Any(c => c.Pool == p))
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
                // 웹 조사는 참고 자료라 실패해도 카드 데이터만으로 계속한다. 저장하지 않으므로 다음 생성 때 다시 시도한다.
                Trace.TraceWarning($"[MetaService] Web research failed, continuing with card data only: {e}");
            }
        }

        foreach (var pool in wanted)
        {
            progress?.Report($"{pool} 덱 데이터 생성 중 (최초 1회, 1~3분)");
            var cards = catalog.Cards.Where(c => c.Pool == pool).ToList();
            var generated = await generator.GenerateAsync(pool, catalog.CharacterPools.Contains(pool), cards, notes, gameVersion, ct);
            meta = meta with { Pools = [.. meta.Pools, generated] };
            store.Save(meta);
            Trace.TraceInformation($"[MetaService] Generated pool '{pool}': {generated.Archetypes.Count} archetypes, {generated.Cards.Count} cards");
        }
        return meta;
    }
}
