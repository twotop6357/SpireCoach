using System.Text.Json;

namespace SpireCoach.Mod;

/// <summary>오버레이가 읽을 현재 게임 상태를 JSON 파일로 내보낸다.</summary>
internal static class StateExporter
{
    // 오버레이(SpireCoach.Core의 GameState.DefaultPath)와 같은 경로여야 한다.
    private static readonly string StatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpireCoach", "state.json");

    // 마지막으로 쓴 내용. 같은 상태를 반복해서 쓰지 않으려고 둔다.
    private static string? _lastJson;

    /// <summary>
    /// 상태를 쓴다. 형식: <c>{"character":"IRONCLAD","deck":["BASH"],"reward":["ANGER"]}</c>
    /// </summary>
    /// <param name="character">내 캐릭터 ID. 런 중이 아니면 null.</param>
    /// <param name="reward">지금 떠 있는 보상 카드 ID. 보상 화면이 아니면 null.</param>
    public static void Write(string? character, IEnumerable<string> deck, IReadOnlyList<string>? reward)
    {
        var json = JsonSerializer.Serialize(new { character, deck, reward });
        if (json == _lastJson) return;

        // 임시 파일에 쓴 뒤 교체해, 오버레이가 반쯤 쓰인 파일을 읽지 않게 한다.
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        var temp = StatePath + ".tmp";
        File.WriteAllText(temp, json);
        try
        {
            File.Move(temp, StatePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 오버레이가 마침 파일을 읽는 중이면 Windows가 교체를 거부한다. 그때는 덮어쓴다.
            // 오버레이는 덜 쓰인 내용을 읽으면 버리고 다음 주기에 다시 읽는다.
            File.WriteAllText(StatePath, json);
        }
        _lastJson = json;
    }
}
