using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Runs;

namespace SpireCoach.Mod;

/// <summary>
/// 모드 진입점. 게임 상태(캐릭터, 덱, 유물, 지금 떠 있는 선택 화면)가 바뀔 때마다 파일로 내보내기만 한다.
/// 게임 동작은 바꾸지 않으며, 여기서 난 예외가 게임으로 넘어가지 않게 모두 잡아 로그로 남긴다.
/// </summary>
[ModInitializer(nameof(Initialize))]
public static class SpireCoachMod
{
    private const string Cards = "cards";
    private const string Relics = "relics";
    private const string Upgrade = "upgrade";
    private const string SkipOptionId = "Skip"; // 게임이 카드 보상의 "넘기기" 선택지에 붙이는 ID

    // 변경 알림을 구독 중인 나. 런이 끝나면 구독을 푼다.
    private static Player? _watched;

    // 지금 떠 있는 선택 화면과 그것을 띄운 화면(또는 이벤트). 없으면 null.
    // 화면이 닫힐 때 자기가 띄운 선택만 지우려고 띄운 쪽을 함께 기억한다(다음 화면이 먼저 뜨고 이전 화면이 늦게 닫히는 경우).
    private static Choice? _choice;
    private static object? _choiceOwner;

    /// <summary>게임이 모드를 로드할 때 한 번 호출한다.</summary>
    public static void Initialize()
    {
        RunManager.Instance.RunStarted += _ => Guard(Watch);
        RunManager.Instance.RoomEntered += () => Guard(() => Hide(null));
        Guard(() => new Harmony("spirecoach").PatchAll(typeof(SpireCoachMod).Assembly));
        Guard(Export); // 지난 실행에서 남은 상태를 "런 없음"으로 덮어쓴다
        Guard(OverlayLauncher.Start); // 위에서 상태를 덮어쓴 뒤에 띄워야 지난 런의 화면이 뜨지 않는다
        Log.Info("[SpireCoachMod] Initialized");
    }

    // 런이 시작되면 내 덱과 유물의 변경 알림을 구독한다.
    private static void Watch()
    {
        Unwatch();
        _choice = null;
        _choiceOwner = null;
        _watched = LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState());
        if (_watched is not null)
        {
            _watched.Deck.ContentsChanged += OnChanged;
            _watched.RelicObtained += OnRelicChanged;
            _watched.RelicRemoved += OnRelicChanged;
        }
        Export();
    }

    private static void Unwatch()
    {
        if (_watched is not null)
        {
            _watched.Deck.ContentsChanged -= OnChanged;
            _watched.RelicObtained -= OnRelicChanged;
            _watched.RelicRemoved -= OnRelicChanged;
        }
        _watched = null;
    }

    private static void OnChanged() => Guard(Export);

    private static void OnRelicChanged(RelicModel relic) => Guard(Export);

    // 선택 화면이 떴다. owner가 null이면(화면을 만들지 못했으면) 아무것도 하지 않는다.
    private static void Show(object? owner, string kind, IEnumerable<string> options, int min, int max)
    {
        if (owner is null) return;
        _choiceOwner = owner;
        _choice = new Choice(kind, options.ToList(), min, max, CombatManager.Instance.IsInProgress);
        Export();
    }

    // 선택 화면이 닫혔다. owner가 null이면 누가 띄웠든 지운다.
    private static void Hide(object? owner)
    {
        if (owner is not null && !ReferenceEquals(owner, _choiceOwner)) return;
        _choice = null;
        _choiceOwner = null;
        Export();
    }

    // 현재 상태를 읽어 내보낸다. 런이 없으면 캐릭터가 null이다.
    private static void Export()
    {
        var me = LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState());
        StateExporter.Write(
            me?.Character.Id.Entry,
            me?.Deck.Cards.Select(card => card.Id.Entry) ?? [],
            me?.Relics.Select(relic => relic.Id.Entry) ?? [],
            me is null ? null : _choice);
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

    /// <summary>카드 보상 화면이 뜨거나 보상이 다시 뽑혔을 때 제시된 카드를 기록한다. 한 장을 고르고, 넘기기 선택지가 있으면 넘길 수 있다.</summary>
    [HarmonyPatch(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen.RefreshOptions))]
    private static class RewardShown
    {
        private static void Postfix(NCardRewardSelectionScreen __instance, IReadOnlyList<CardCreationResult> options,
            IReadOnlyList<CardRewardAlternative> extraOptions) => Guard(() =>
            Show(__instance, Cards, options.Select(option => option.Card.Id.Entry),
                min: extraOptions.Any(option => option.OptionId == SkipOptionId) ? 0 : 1, max: 1));
    }

    [HarmonyPatch(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen._ExitTree))]
    private static class RewardClosed
    {
        private static void Postfix(NCardRewardSelectionScreen __instance) => Guard(() => Hide(__instance));
    }

    /// <summary>카드·포션·유물 효과로 뜨는 "카드 한 장 고르기" 화면.</summary>
    [HarmonyPatch(typeof(NChooseACardSelectionScreen), nameof(NChooseACardSelectionScreen.ShowScreen))]
    private static class ChooseACardShown
    {
        private static void Postfix(NChooseACardSelectionScreen? __result, IReadOnlyList<CardModel> cards, bool canSkip) => Guard(() =>
            Show(__result, Cards, cards.Select(card => card.Id.Entry), min: canSkip ? 0 : 1, max: 1));
    }

    [HarmonyPatch(typeof(NChooseACardSelectionScreen), nameof(NChooseACardSelectionScreen._ExitTree))]
    private static class ChooseACardClosed
    {
        private static void Postfix(NChooseACardSelectionScreen __instance) => Guard(() => Hide(__instance));
    }

    /// <summary>이벤트·유물이 주는 "여러 장 중 n장을 골라 덱에 넣기" 화면. 덱에서 고르는 화면(제거·변환 등)과 구분하려고 보상용 오버로드만 잡는다.</summary>
    [HarmonyPatch(typeof(NSimpleCardSelectScreen), nameof(NSimpleCardSelectScreen.Create), typeof(IReadOnlyList<CardCreationResult>), typeof(CardSelectorPrefs))]
    private static class RewardGridShown
    {
        private static void Postfix(NSimpleCardSelectScreen? __result, IReadOnlyList<CardCreationResult> cards, CardSelectorPrefs prefs) => Guard(() =>
            Show(__result, Cards, cards.Select(card => card.Card.Id.Entry), prefs.MinSelect, prefs.MaxSelect));
    }

    /// <summary>휴식처 대장간이나 이벤트의 "강화할 카드 고르기" 화면. 선택지는 강화할 수 있는 내 덱 카드다.</summary>
    [HarmonyPatch(typeof(NDeckUpgradeSelectScreen), nameof(NDeckUpgradeSelectScreen.ShowScreen))]
    private static class UpgradeShown
    {
        private static void Postfix(NDeckUpgradeSelectScreen? __result, IReadOnlyList<CardModel> cards, CardSelectorPrefs prefs) => Guard(() =>
            Show(__result, Upgrade, cards.Select(card => card.Id.Entry), prefs.MinSelect, prefs.MaxSelect));
    }

    /// <summary>격자형 카드 선택 화면(보상 그리드, 강화 등)이 닫히면 그 화면이 띄운 선택을 지운다.</summary>
    [HarmonyPatch(typeof(NCardGridSelectionScreen), nameof(NCardGridSelectionScreen._ExitTree))]
    private static class GridClosed
    {
        private static void Postfix(NCardGridSelectionScreen __instance) => Guard(() => Hide(__instance));
    }

    /// <summary>"유물 하나 고르기" 화면. 넘기기 버튼이 항상 있다.</summary>
    [HarmonyPatch(typeof(NChooseARelicSelection), nameof(NChooseARelicSelection.ShowScreen))]
    private static class ChooseARelicShown
    {
        private static void Postfix(NChooseARelicSelection? __result, IReadOnlyList<RelicModel> relics) => Guard(() =>
            Show(__result, Relics, relics.Select(relic => relic.Id.Entry), min: 0, max: 1));
    }

    [HarmonyPatch(typeof(NChooseARelicSelection), nameof(NChooseARelicSelection._ExitTree))]
    private static class ChooseARelicClosed
    {
        private static void Postfix(NChooseARelicSelection __instance) => Guard(() => Hide(__instance));
    }

    /// <summary>
    /// 이벤트(고대 존재 등)의 선택지가 바뀔 때, 유물을 주는 선택지가 있으면 유물 선택으로 내보낸다.
    /// 모든 선택지가 유물이면 하나는 반드시 골라야 한다고 본다.
    /// </summary>
    [HarmonyPatch(typeof(EventModel), "SetEventState", typeof(LocString), typeof(IEnumerable<EventOption>))]
    private static class EventOptionsChanged
    {
        private static void Postfix(EventModel __instance) => Guard(() =>
        {
            if (!LocalContext.IsMine(__instance)) return;
            var open = __instance.CurrentOptions.Where(option => !option.IsLocked).ToList();
            var relics = open.Where(option => option.Relic is not null).Select(option => option.Relic!.Id.Entry).ToList();
            if (relics.Count == 0) Hide(__instance);
            else Show(__instance, Relics, relics, min: relics.Count == open.Count ? 1 : 0, max: 1);
        });
    }

    /// <summary>런이 끝나거나 메인 메뉴로 나가면 "런 없음" 상태를 내보낸다.</summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
    private static class RunEnded
    {
        private static void Postfix() => Guard(() =>
        {
            Unwatch();
            Hide(null);
        });
    }
}
