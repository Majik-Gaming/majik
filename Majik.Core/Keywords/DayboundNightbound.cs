using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 702.145 and 732. Entry and designation for daybound and nightbound.</summary>
public static class DayboundNightbound
{
    public const string DayboundKeyword = "Daybound";
    public const string NightboundKeyword = "Nightbound";

    public static bool HasDaybound(Card card) => HasKeyword(card, DayboundKeyword);
    public static bool HasNightbound(Card card) => HasKeyword(card, NightboundKeyword);

    private static bool HasKeyword(Card card, string keyword)
    {
        if (card is Permanent { IsPresentOnBattlefield: true } permanent)
            return permanent.ActiveEffects?.ContainsKeyword(permanent, keyword, null) ?? permanent.HasEffectiveKeyword(keyword);

        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is KeywordAbility ability && string.Equals(ability.Keyword, keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static void OnDayNightChanged(IEnumerable<Card> permanents, DayNightDesignation designation) =>
        Transforming.ForDayNight(permanents.OfType<Permanent>(), designation);

    /// <summary>CR 702.145b. At night a daybound card enters back face up.</summary>
    public static void OnEnter(Card card, DayNightDesignation designation)
    {
        if (EntersBackFace(card, designation)) card.MdfcState!.TurnBackFaceUpToEnter();
    }

    internal static bool EntersBackFace(Card card, DayNightDesignation designation) =>
        designation == DayNightDesignation.Night && card is Permanent { IsFaceDown: false,
            MdfcState: { IsBackFace: false, BackFaceCharacteristics: not null } } && HasDaybound(card);

    public static DayNightDesignation EntryDesignation(Card card, DayNightDesignation current)
    {
        if (current != DayNightDesignation.Neither) return current;
        if (HasDaybound(card)) return DayNightDesignation.Day;
        if (HasNightbound(card)) return DayNightDesignation.Night;
        return current;
    }

    // CR 702.145c/d/f/g. Also check when continuous effects can have changed
    // the effective keywords, independently of changes to the designation.
    internal static void Reconcile(Game.Game game, bool designationChanged = false)
    {
        var state = game.DayNight;
        if (state.IsNeither)
        {
            SetFirstDesignation(game);
            return;
        }

        if (!designationChanged && !HasFaceToTurn(game, state.Designation)) return;

        var permanents = Services.ApnapOrdering.By(game.Players
            .SelectMany(player => player.Zones.Battlefield.GetCards()).OfType<Permanent>(),
            static card => card.Controller, game.Players, game.Services.Effects.ActivePlayer);
        Transforming.ForDayNight(permanents, state.Designation);
        if (designationChanged) game.Services.EventBus.Publish(new DayNightChangedEvent(state.Designation));
    }

    private static void SetFirstDesignation(Game.Game game)
    {
        if (!game.Services.Effects.MayHaveRuleKeyword(game.Players, RuleKeyword.Daybound | RuleKeyword.Nightbound))
            return;
        var nightbound = false;
        var players = game.Players;
        for (var seat = 0; seat < players.Count; seat++)
        {
            var cards = players[seat].Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent { IsPresentOnBattlefield: true } permanent) continue;
                if (game.Services.Effects.EntryWork is { } work) work.DayNightReads++;
                if (HasDaybound(permanent))
                {
                    game.DayNight.BecomeDay();
                    return;
                }
                nightbound = nightbound || HasNightbound(permanent);
            }
        }
        if (nightbound) game.DayNight.BecomeNight();
    }

    private static bool HasFaceToTurn(Game.Game game, DayNightDesignation designation)
    {
        var players = game.Players;
        var needed = designation == DayNightDesignation.Day ? RuleKeyword.Nightbound : RuleKeyword.Daybound;
        if (!game.Services.Effects.MayHaveRuleKeyword(players, needed)) return false;
        for (var seat = 0; seat < players.Count; seat++)
        {
            var cards = players[seat].Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent { IsPresentOnBattlefield: true } permanent) continue;
                if (game.Services.Effects.EntryWork is { } work) work.DayNightReads++;
                if (Transforming.CanTurnForDayNight(permanent, designation)) return true;
            }
        }
        return false;
    }
}

/// <summary>CR 702.145b, 616.1d. Check daybound after any incoming copy has been chosen.</summary>
internal sealed class DayboundEntry : IReplacementEffect<ZoneMoveIntent>
{
    internal static readonly DayboundEntry Instance = new();
    public ReplacementStep Step => ReplacementStep.EnterBackFaceUp;
    public bool OneShot => false;
    public object Tag => this;

    public bool Applies(ZoneMoveIntent move, IReadOnlyList<object> history) =>
        move is { ToZone: ZoneType.Battlefield, FromZone: not ZoneType.Battlefield, EnteringFaceOrdinal: 0,
            Card: Permanent { IsFaceDown: false, MdfcState: { IsBackFace: false, BackFaceCharacteristics: not null } } card }
        && (move.Controller ?? card.Owner)?.Game?.DayNight.Designation == DayNightDesignation.Night
        && (Layers.Legacy.LegacyBoard.EntryCharacteristics(move, Layers.CharacteristicSet.Abilities)?.HasKeyword(DayboundNightbound.DayboundKeyword)
            ?? DayboundNightbound.HasDaybound(card));

    public ZoneMoveIntent Replace(ZoneMoveIntent move, IReadOnlyList<object> history) =>
        move with { EntersTransformed = true };

    public ZoneMoveIntent Preview(ZoneMoveIntent move, IReadOnlyList<object> history) => Replace(move, history);
}
