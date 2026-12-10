using System.Text.Json;

namespace SpireCoach.Core;

/// <summary>게임 안 모드가 파일로 내보내는 현재 상태.</summary>
/// <param name="Character">내 캐릭터 ID(예: IRONCLAD). 런 중이 아니면 null.</param>
/// <param name="Deck">내 덱의 카드 ID. 같은 카드가 여러 장이면 여러 번 들어 있다.</param>
/// <param name="Reward">지금 떠 있는 보상 카드 ID. 보상 화면이 아니면 null.</param>
public sealed record GameState(string? Character, IReadOnlyList<string> Deck, IReadOnlyList<string>? Reward)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>모드가 상태를 쓰는 위치. 모드의 <c>StateExporter</c>와 같은 경로여야 한다.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpireCoach", "state.json");

    /// <summary>상태 JSON을 해석한다. 형식: <c>{"character":"IRONCLAD","deck":["BASH"],"reward":["ANGER"]}</c></summary>
    public static GameState Parse(string json)
    {
        var raw = JsonSerializer.Deserialize<Raw>(json, Options) ?? throw new JsonException("State file is empty.");
        return new GameState(raw.Character, raw.Deck ?? [], raw.Reward);
    }

    /// <summary>상태 파일을 읽는다. 파일이 없거나, 모드가 쓰는 중이거나, 내용이 덜 쓰였으면 null(다음 주기에 다시 읽으면 된다).</summary>
    public static GameState? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            // 읽는 동안에도 모드가 파일을 교체할 수 있게 공유 모드를 모두 연다.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null; // 모드가 쓰는 중이라 잠겼거나 덜 쓰인 내용이다
        }
    }

    private sealed record Raw(string? Character, List<string>? Deck, List<string>? Reward);
}
