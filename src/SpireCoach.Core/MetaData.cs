using System.Diagnostics;
using System.Text.Json;

namespace SpireCoach.Core;

/// <summary>덱 방향(아키타입) 하나.</summary>
/// <param name="Id">카드 적합도에서 가리키는 짧은 키.</param>
/// <param name="Tier">완성된 덱의 강함. S, A, B, C 중 하나.</param>
/// <param name="CoreCards">이 덱을 정의하는 카드 ID. 중요한 순서.</param>
/// <param name="Guide">어떤 키 카드를 어떻게 쓰는지 한두 문장. null이면 아직 만들지 않았고, 빈 문자열이면 만들었지만 모델이 빠뜨렸다.</param>
public sealed record Archetype(string Id, string Name, string Tier, string Summary, IReadOnlyList<string> CoreCards, string? Guide = null);

/// <summary>카드 한 장의 추천 점수.</summary>
/// <param name="Base">방향이 없는 초반 덱 기준 픽 가치(0~100).</param>
/// <param name="Fits">아키타입 ID → 그 덱으로 굳었을 때의 가치(0~100). 기본 점수와 다른 것만 들어 있다.</param>
/// <param name="Upgrade">이 카드를 쓰는 덱에서 강화했을 때 좋아지는 정도(0~100).</param>
/// <param name="Dupe">덱에 이미 있는 같은 카드 한 장마다 더하는 점수(-30~10). 음수면 겹칠수록 손해, 양수면 겹칠수록 이득, 0이면 무관.</param>
public sealed record CardScore(string Id, int Base, IReadOnlyDictionary<string, int> Fits, string Note, int Upgrade = 50, int Dupe = 0);

/// <summary>유물 하나의 추천 점수.</summary>
/// <param name="Base">평균적인 덱 기준 획득 가치(0~100).</param>
/// <param name="Fits">아키타입 ID → 그 덱으로 굳었을 때의 가치(0~100). 기본 점수와 다른 것만 들어 있다.</param>
public sealed record RelicScore(string Id, int Base, IReadOnlyDictionary<string, int> Fits, string Note);

/// <summary>카드풀 하나(캐릭터 또는 colorless)에 대해 Claude가 만든 결과.</summary>
/// <param name="Relics">그 캐릭터가 얻을 수 있는 유물의 점수. null이면 아직 만들지 않았다(공용 카드풀은 항상 null).</param>
public sealed record PoolMeta(string Pool, IReadOnlyList<Archetype> Archetypes, IReadOnlyList<CardScore> Cards,
    IReadOnlyList<RelicScore>? Relics = null);

/// <summary>디스크에 캐시하는 생성 결과 전체.</summary>
/// <param name="GameVersion">생성에 쓴 게임 버전. 설치된 게임과 다르면 오버레이가 알려 준다.</param>
/// <param name="ResearchNotes">웹 조사 메모. null이면 아직 조사하지 않았다.</param>
public sealed record MetaFile(string GameVersion, string? ResearchNotes, IReadOnlyList<PoolMeta> Pools);

/// <summary>생성 결과를 JSON 파일로 저장하고 읽는다.</summary>
public sealed class MetaStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>기본 캐시 위치(사용자별 로컬 앱 데이터).</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpireCoach", "meta.json");

    /// <summary>
    /// 캐시를 읽는다. 파일이 없거나 깨졌으면 <paramref name="gameVersion"/>의 빈 결과를 돌려준다.
    /// 게임 버전이 달라도 버리지 않는다. 배포한 데이터를 게임 패치 뒤에도 쓰기 위해서다.
    /// </summary>
    public MetaFile Load(string gameVersion)
    {
        var empty = new MetaFile(gameVersion, null, []);
        if (!File.Exists(path)) return empty;
        try
        {
            return JsonSerializer.Deserialize<MetaFile>(File.ReadAllText(path), Options) ?? empty;
        }
        catch (JsonException e)
        {
            Trace.TraceError($"[MetaStore] Cache file is corrupted, regenerating: {e}");
            return empty;
        }
    }

    /// <summary>임시 파일에 쓴 뒤 교체해, 쓰는 도중 종료되어도 기존 캐시가 깨지지 않게 한다.</summary>
    public void Save(MetaFile meta)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(meta, Options));
        File.Move(temp, path, overwrite: true);
    }
}
