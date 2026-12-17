using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Abilities;

/// <summary>A CR 605 read shared by live activation and the ordered payment projection.</summary>
internal enum ManaReadFrom { Battlefield, Graveyard, SourceCounters, FixedChoice }

/// <param name="current">For a read whose source depends on the board: what it reads now,
/// in place of <paramref name="from"/>.</param>
internal sealed class ManaRead<T>(ManaReadFrom from, Func<ManaPaymentState?, T> evaluate, Func<ManaReadFrom>? current = null)
{
    internal ManaReadFrom From => current?.Invoke() ?? from;
    internal T Live() => evaluate(null);
    internal T In(ManaPaymentState state) => evaluate(state);
}

internal static class ManaRead
{
    // The transition and ManaAbility already check declared player costs.
    // Use this for source checks the transition can account for, such as counters.
    private sealed record CostCondition(Func<bool> Check)
    {
        internal bool Live() => Check();
    }

    internal static Func<bool> Cost(Func<bool> check) => new CostCondition(check).Live;
    internal static bool IsCost(Func<bool>? check) => check is null || check.Target is CostCondition;

    internal static Func<T> Battlefield<T>(Permanent source, Func<IEnumerable<ICard>, T> evaluate) =>
        new ManaRead<T>(ManaReadFrom.Battlefield, state =>
        {
            // A preview of a card outside the battlefield uses its owner. In
            // play, read the current controller, including after a control change.
            var controller = source.Controller ?? (source.Zone == Zones.ZoneType.Battlefield ? null : source.Owner);
            var cards = controller?.Zones.Battlefield.GetCards() ?? [];
            return evaluate(state == null ? cards : cards.Where(c => !state.Unavailable.Contains(c)));
        }).Live;

    /// <summary>CR 109.5 — a read of "your graveyard": its controller's.
    /// <paramref name="evaluate"/> must not give more for fewer cards: the
    /// payment search takes what it gives now as the most it can give
    /// (<see cref="Payments.ManaPaymentState.CanShowMoreLater"/>).</summary>
    internal static Func<T> Graveyard<T>(Permanent source, Func<IEnumerable<ICard>, T> evaluate) =>
        new ManaRead<T>(ManaReadFrom.Graveyard, state =>
        {
            var cards = (source.Controller ?? source.Owner)?.Zones.Graveyard.GetCards() ?? [];
            return evaluate(state == null ? cards : cards.Where(c => !state.Unavailable.Contains(c)));
        }).Live;

    /// <summary>CR 106.7 — whether <paramref name="type"/> is among what the lands of
    /// <paramref name="scope"/> could produce for whoever controls <paramref name="source"/>
    /// now. A payment leaves out what it has already removed. Your own payment normally
    /// cannot change what an opponent's lands could produce, so that read is fixed, unless
    /// the answer goes through a land of yours.</summary>
    internal static Func<bool> CouldProduce(Permanent source, Player owner, ReflectedLands scope, ManaTypes type)
    {
        Player Reader() => source.Controller ?? owner;
        return new ManaRead<bool>(ManaReadFrom.Battlefield,
            state => source.Zone == Zones.ZoneType.Battlefield
                && ManaCouldProduce.Has(Reader(), scope, type, state?.Unavailable),
            scope == ReflectedLands.OpponentControls
                ? () => ManaCouldProduce.ReadsLandsOf(Reader(), scope) ? ManaReadFrom.Battlefield : ManaReadFrom.FixedChoice
                : null).Live;
    }

    internal static Func<bool> ControlsSubtype(Permanent source, params CardSubtype[] types) =>
        Battlefield(source, cards => cards.Any(card => types.Any(type => CurrentTypes.HasSubtype(card, type))));

    internal static Func<T> Counters<T>(Permanent source, CounterType kind, Func<int, T> evaluate) =>
        new ManaRead<T>(ManaReadFrom.SourceCounters, state => evaluate(source.Counters.Count(kind)
            + (state?.CounterChanges.GetValueOrDefault((source, kind)) ?? 0))).Live;

    internal static Func<T> FixedChoice<T>(Func<T> choice) =>
        new ManaRead<T>(ManaReadFrom.FixedChoice, _ => choice()).Live;
}
