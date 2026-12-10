using System.Text.Json;

namespace SpireCoach.Mod;

/// <summary>지금 떠 있는 선택 화면 하나.</summary>
/// <param name="Kind">"cards"(덱에 넣을 카드 선택), "relics"(유물 선택), "upgrade"(강화할 카드 선택), "remove"(제거할 카드 선택), "shop"(상점에서 파는 것).</param>
/// <param name="Options">선택지의 카드 또는 유물 ID. 상점에서는 유물 ID 앞에 "relic:"이 붙는다.</param>
/// <param name="Min">반드시 골라야 하는 개수. 0이면 넘길 수 있다.</param>
/// <param name="Max">고를 수 있는 최대 개수.</param>
/// <param name="InCombat">true면 전투 중에 뜬 선택이라 고른 카드가 덱에 남지 않을 수 있다.</param>
internal sealed record Choice(string Kind, IReadOnlyList<string> Options, int Min, int Max, bool InCombat);

/// <summary>오버레이가 읽을 현재 게임 상태를 JSON 파일로 내보낸다.</summary>
internal static class StateExporter
{
    // 오버레이(SpireCoach.Core의 GameState.DefaultPath)와 같은 경로여야 한다.
    private static readonly string StatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpireCoach", "state.json");

    // 마지막으로 쓴 내용. 같은 상태를 반복해서 쓰지 않으려고 둔다.
    private static string? _lastJson;

    /// <summary>
    /// 상태를 쓴다. 형식:
    /// <c>{"character":"IRONCLAD","deck":["BASH"],"relics":["BURNING_BLOOD"],"choice":{"kind":"cards","options":["ANGER"],"min":0,"max":1,"inCombat":false}}</c>
    /// </summary>
    /// <param name="character">내 캐릭터 ID. 런 중이 아니면 null.</param>
    /// <param name="choice">지금 떠 있는 선택 화면. 없으면 null.</param>
    public static void Write(string? character, IEnumerable<string> deck, IEnumerable<string> relics, Choice? choice)
    {
        var json = JsonSerializer.Serialize(new
        {
            character, deck, relics,
            choice = choice is null ? null : new { kind = choice.Kind, options = choice.Options, min = choice.Min, max = choice.Max, inCombat = choice.InCombat },
        });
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
