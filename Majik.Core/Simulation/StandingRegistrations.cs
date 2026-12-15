using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Simulation;

/// <summary>
/// #5822 — a copy of the game is the same game state: no object changes zones
/// (CR 400.7 does not apply), so what is in force in the game is in force in
/// the copy (CR 611.3a, 613.7, 614). Each store carries its own registrations
/// into the copy's store, in their order and with their timestamps, through
/// the copy's one <see cref="SimRebinder"/>; the copied cards' entries while
/// on the battlefield go through it too, so an entry, its undo and the object
/// on the service are one copied object, and a card that leaves or enters in
/// the copy undoes or makes exactly those registrations.
///
/// </summary>
internal static class StandingRegistrations
{
    /// <param name="players">The copied game's players.</param>
    /// <param name="source">The services of the game they are seated in; null
    /// for a hand-made position, whose effects and replacements are found on its
    /// permanents and players.</param>
    /// <param name="copy">The copy's services, its players seated.</param>
    internal static void Carry(IReadOnlyList<Player> players, GameServices? source, GameServices copy, ClonedGame state, SeatFork? seat)
    {
        var rebinder = state.Rebinder;
        var wiring = source?.Wiring;

        // CR 400.2 — a seat's copy always has the service: whether the game has an effect waiting can be a hidden card's.
        if ((seat is null ? LiveEffects(players, source) : source?.Effects) is { } effects)
        {
            // The seats only: an effect keeps this lambda, and one that reached
            // the ClonedGame would hold the copy's own rebinder.
            var seats = state.Players;
            effects.CarryInto(copy.Effects, rebinder, () => seats, seat);
            state.Effects = copy.Effects;
            // Every permanent of the copy asks its one service, the ones that
            // only receive an effect too.
            foreach (var player in state.Players)
            {
                var battlefield = player.Zones.Battlefield.CardsView;
                for (var i = 0; i < battlefield.Count; i++)
                    if (battlefield[i] is Cards.Permanent permanent) permanent.ActiveEffects = copy.Effects;
            }
        }

        Replacements(players, source)?.CarryInto(copy.Replacements, rebinder, wiring, seat);
        // CR 122.1h, 400.2 — a rule the game learns from the first card that mentions it. A seat's copy always has
        // it: that it is there would say that a hidden card mentions it.
        if (seat is not null) FinalityCounterReplacement.Register(copy.Replacements);

        if (source?.EventBus is EventBus bus && copy.EventBus is EventBus copied)
            bus.CarryInto(copied, rebinder, wiring!, seat);

        // CR 603.2, 603.6 — the triggered abilities in force (#5823).
        source?.Triggers.CarryInto(copy.Triggers, rebinder, state.CardMap, wiring!, seat);

        // #5824 — the rule registries: locks, taxes, grants, permissions, skips.
        source?.Registries.CarryInto(copy.Registries, rebinder, wiring);

        // The cards' own entries last: their undo refers to the objects just carried.
        foreach (var (card, entry) in state.PendingRegistrations)
            card.ImportBattlefieldRegistration((Cards.BattlefieldRegistrations.Entry)rebinder.Rebind(entry)!);
    }

    // All permanents of a game share one service, so the first that has one
    // names it. A seated game can have a graveyard grant with an empty
    // battlefield.
    private static ContinuousEffectsService? LiveEffects(IReadOnlyList<Player> players, GameServices? source)
    {
        foreach (var player in players)
        {
            var battlefield = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < battlefield.Count; i++)
                if (battlefield[i] is Cards.Permanent { ActiveEffects: { } effects }) return effects;
        }
        return source?.Effects is { EffectCount: > 0 } seated ? seated : null;
    }

    private static ReplacementBus? Replacements(IReadOnlyList<Player> players, GameServices? source)
    {
        foreach (var player in players)
            if (player.Replacements is { } bus) return bus;
        return source?.Replacements;
    }
}
