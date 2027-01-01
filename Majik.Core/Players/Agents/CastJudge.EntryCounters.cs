using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    /// <summary>Read the same replacement the game will use. For a paid cast whose size depends on its payment,
    /// leave the final decision to payment and X selection (CR 601.2h, 614.12).</summary>
    internal static bool OwnEntryCountersAreWorthCasting(GameContext game, ICard card, bool free)
    {
        if (card is not Permanent { Definition.Faces: [var face] } creature || !creature.IsEffectivelyCreature()) return true;
        var hasOwnEntryCounters = false;
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is not OwnEntryCountersDef frame) continue;
            hasOwnEntryCounters = true;
            if (!free && game.CanPrepareForCombat && game.ActivePlayer == game.Self
                && frame is { Unless: false, Condition: { } check } && frame.Kind == CounterType.PlusOnePlusOne
                && (ConditionDef.AsksADeath(check) || check is ConditionDef.YouAttackedWithAtLeast)
                && !check.Holds(creature, game.Self)
                && AttackMayQualify(game, check))
                return false;
            if (!free && (frame.Amount.NeedsCastValues || frame.Condition is ConditionDef.CountAtLeast
                { Count.NeedsCastValues: true })) return true;
        }

        return !hasOwnEntryCounters
            || PreviewOwnEntryGrowth(creature, game.Self, ZoneType.Stack, x: 0) is not { } growth
            || creature.GetEffectiveToughness() + growth > 0;
    }

    /// <summary>The change in a creature's size from its definition's entry counters in the current position.
    /// What was paid is known after payment, so a count of the colors spent (CR 601.2h) is taken from
    /// <paramref name="payableColors"/>. Returns null for a card without the frame.</summary>
    public static int? EntryCounterGrowth(ICard card, Player controller, int x, Func<int>? payableColors = null) =>
        EntryCounterGrowth(card, controller, x, payableColors, payableTotal: null);

    internal static int? EntryCounterGrowth(ICard card, Player controller, int x, Func<int>? payableColors,
        Func<int>? payableTotal) =>
        card is Permanent creature && creature.IsEffectivelyCreature()
            ? PreviewOwnEntryGrowth(creature, controller, ZoneType.Stack, x, payableColors, payableTotal) : null;

    internal static int? PreviewOwnEntryGrowth(Permanent card, Player controller, ZoneType from, int x,
        Func<int>? payableColors = null, Func<int>? payableTotal = null)
    {
        if (card is not { Definition.Faces: [var face], IsFaceDown: false }) return null;
        ZoneMoveIntent? entry = null;
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is not OwnEntryCountersDef frame) continue;
            entry ??= new ZoneMoveIntent(card, from, ZoneType.Battlefield, controller) { CastX = x };
            var n = payableColors is not null && frame is
                { Condition: null, Amount: QuantityDef.Scaled { Inner: QuantityDef.CastManaSpent.Colors, Multiplier: var each } }
                ? each * payableColors()
                : payableTotal is not null && frame is { Condition: null, Amount: QuantityDef.CastManaSpent.Total }
                    ? payableTotal() : frame.Counters(entry, card, controller);
            if (n > 0) entry = entry.WithExtraCounter(frame.Kind, n);
        }
        if (entry is null) return null;
        var placed = EntryCounters.Preview(entry);
        return placed.PlusOneCountersOnEnter + placed.CountersOnEnter.GetValueOrDefault(CounterType.PlusOnePlusOne)
            - placed.CountersOnEnter.GetValueOrDefault(CounterType.MinusOneMinusOne);
    }

    /// <summary>Whether this turn's combat can still bring what <paramref name="asked"/> asks: an attack, a death
    /// (CR 700.4) or a departure from under your control (CR 603.10a).</summary>
    internal static bool AttackMayQualify(GameContext game, ConditionDef asked)
    {
        var opponents = game.Opponents;
        var departure = ConditionDef.AsksADeparture(asked);
        // Any creature dying answers "a creature died", and none does unless an opponent has one to block with.
        if (!departure && ConditionDef.AsksADeath(asked) && !opponents.Any(opponent => opponent.Zones.Battlefield.CardsView
            .OfType<Permanent>().Any(blocker => blocker.IsPresentOnBattlefield && blocker.IsEffectivelyCreature() && !blocker.IsTapped)))
            return false;
        var effects = game.Self.Game?.Services.Effects;
        return game.Self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(attacker =>
            CombatDeclarationRules.AttackerReason(attacker, game.Self, effects) is null
            && CombatDeclarationRules.DefendersFor(attacker, opponents, effects).Count > 0
            // One of yours has to go: an attacker that some blocker would kill (CR 509.1b, 704.5g).
            && (!departure || opponents.Any(opponent => opponent.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Any(blocker => blocker.IsPresentOnBattlefield && BlockLegality.CanBlock(blocker, attacker, effects)
                    && FightPolicy.TakesLethalDamage(attacker, blocker)))));
    }
}
