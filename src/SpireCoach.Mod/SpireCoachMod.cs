using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Runs;

namespace SpireCoach.Mod;

/// <summary>
/// 모드 진입점. 게임 상태(캐릭터, 덱, 카드 보상)가 바뀔 때마다 파일로 내보내기만 한다.
/// 게임 동작은 바꾸지 않으며, 여기서 난 예외가 게임으로 넘어가지 않게 모두 잡아 로그로 남긴다.
/// </summary>
[ModInitializer(nameof(Initialize))]
public static class SpireCoachMod
{
    // 변경 알림을 구독 중인 내 덱. 런이 끝나면 구독을 푼다.
    private static CardPile? _watchedDeck;

    // 지금 떠 있는 보상 카드 ID. 보상 화면이 아니면 null.
    private static IReadOnlyList<string>? _reward;

    /// <summary>게임이 모드를 로드할 때 한 번 호출한다.</summary>
    public static void Initialize()
    {
        RunManager.Instance.RunStarted += _ => Guard(WatchDeck);
        RunManager.Instance.RoomEntered += () => Guard(Export);
        Guard(() => new Harmony("spirecoach").PatchAll(typeof(SpireCoachMod).Assembly));
        Guard(Export); // 지난 실행에서 남은 상태를 "런 없음"으로 덮어쓴다
        Log.Info("[SpireCoachMod] Initialized");
    }

    // 런이 시작되면 내 덱의 변경 알림을 구독한다.
    private static void WatchDeck()
    {
        UnwatchDeck();
        _reward = null;
        _watchedDeck = LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState())?.Deck;
        if (_watchedDeck is not null) _watchedDeck.ContentsChanged += OnDeckChanged;
        Export();
    }

    private static void UnwatchDeck()
    {
        if (_watchedDeck is not null) _watchedDeck.ContentsChanged -= OnDeckChanged;
        _watchedDeck = null;
    }

    private static void OnDeckChanged() => Guard(Export);

    // 현재 상태를 읽어 내보낸다. 런이 없으면 캐릭터가 null이다.
    private static void Export()
    {
        var me = LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState());
        StateExporter.Write(
            me?.Character.Id.Entry,
            me?.Deck.Cards.Select(card => card.Id.Entry) ?? [],
            me is null ? null : _reward);
    }

    private static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log.Error($"[SpireCoachMod] State export failed: {e}");
        }
    }

    /// <summary>카드 보상 화면이 뜨거나 보상이 다시 뽑혔을 때 제시된 카드를 기록한다.</summary>
    [HarmonyPatch(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen.RefreshOptions))]
    private static class RewardShown
    {
        private static void Postfix(IReadOnlyList<CardCreationResult> options) => Guard(() =>
        {
            _reward = options.Select(option => option.Card.Id.Entry).ToList();
            Export();
        });
    }

    /// <summary>카드 보상 화면이 닫히면 보상을 지운다.</summary>
    [HarmonyPatch(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen._ExitTree))]
    private static class RewardClosed
    {
        private static void Postfix() => Guard(() =>
        {
            _reward = null;
            Export();
        });
    }

    /// <summary>런이 끝나거나 메인 메뉴로 나가면 "런 없음" 상태를 내보낸다.</summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
    private static class RunEnded
    {
        private static void Postfix() => Guard(() =>
        {
            UnwatchDeck();
            _reward = null;
            Export();
        });
    }
}
