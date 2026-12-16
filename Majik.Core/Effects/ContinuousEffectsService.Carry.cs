using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    /// <summary>
    /// #5822 — every effect in force here is in force in <paramref name="copy"/>,
    /// the service of a simulated copy of the game, in the same order and with
    /// the same timestamps (CR 611.3a, 613.7). The effects are installed, not
    /// registered: nothing starts again, is announced or takes a new stamp. An
    /// effect that cannot be bound to the copy throws; none is left out.
    /// </summary>
    internal void CarryInto(ContinuousEffectsService copy, SimRebinder rebinder, Func<IReadOnlyList<Player>> players,
        SeatFork? seat = null)
    {
        copy._currentTurnNumber = _currentTurnNumber;
        if (_effects.Count == 0) return;
        var before = copy._effects.Count;

        // Rule 613.2a: a copy effect carries its whole materialized set, including suspended
        // registrations. Binding a child a second time here would leave an unowned duplicate.
        HashSet<ContinuousEffect>? ownedByCopies = null;
        foreach (var effect in _effects)
            if (effect is DefinedEffect { Copy: { } gifts })
                (ownedByCopies ??= []).UnionWith(gifts.Effects);

        List<(DefinedEffect Effect, CopyGifts Gifts)>? copiesToBind = null;
        // CR 400.2 — a permanent's own effects are made with the card. The rest keep the order they came in.
        foreach (var effect in seat is null ? _effects : [.. seat.InOrder(_effects, effect => (effect as StaticAbilityEffect)?.StaticSource)])
        {
            // An effect that is over for good is not in force (the same test
            // Prune uses, #3805). One that only does not apply now is carried.
            if (ownedByCopies?.Contains(effect) == true || seat?.Drops(effect) == true || effect.HasEnded()) continue;
            var made = BoundFor(effect, rebinder, players);
            if (effect is DefinedEffect { Copy: { } gifts } && made is DefinedEffect copied)
                (copiesToBind ??= []).Add((copied, gifts));
            copy.Add(made);
        }

        // A battlefield registration can hold the undo for one of the effects just made.
        // Bind the receipts after those effects have identities in the shared rebinder.
        if (copiesToBind is not null)
            foreach (var (effect, gifts) in copiesToBind) effect.Copy = (CopyGifts)rebinder.Rebind(gifts)!;

        // A discarded printed effect must leave no mark in the seat's cache counters.
        if (seat is null || copy._effects.Count != before) copy.BumpGeneration();
    }

    private static ContinuousEffect BoundFor(
        ContinuousEffect effect, SimRebinder rebinder, Func<IReadOnlyList<Player>> players)
    {
        // A card's behaviour that holds the effect already has the copy's object
        // for it. A control or copy effect is made anew: its state differs in a
        // copy (the control is already given, the gifts are bound last).
        if (effect is not DefinedEffect { Control: not null } and not DefinedEffect { Copy: not null }
            && rebinder.Held(effect) is ContinuousEffect held)
            return held;

        var made = effect.SimAnchorPermanent is { } anchor
            ? effect.CloneForSim((Permanent)rebinder.CopyOf(anchor), players)
            : null;
        if (made is null) return (ContinuousEffect)rebinder.Rebind(effect)!;

        // #4757 — what the effect's own copy still shares with the live effect
        // (a power function, a keyword list) is the copy's own.
        rebinder.RebindInPlace(effect, made);
        made.CopyStateFrom(effect, rebinder);
        return made;
    }
}
