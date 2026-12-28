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
        if (card is not Creature { Definition.Faces: [var face] } creature) return true;
        var hasOwnEntryCounters = false;
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is not OwnEntryCountersDef frame) continue;
            hasOwnEntryCounters = true;
            if (!free && game.CanPrepareForCombat && frame is
                { Kind: var kind, Unless: false, Condition: ConditionDef.CountAtLeast
                    { Count: QuantityDef.TurnCount { Fact: var fact } } check }
                && kind == CounterType.PlusOnePlusOne
                && fact is QuantityDef.TurnFact.Attackers or QuantityDef.TurnFact.CreatureDeaths
                && !check.Holds(creature, game.Self)
                && AttackMayQualify(game, fact == QuantityDef.TurnFact.CreatureDeaths))
                return false;
            if (!free && (NeedsPayment(frame.Amount) || frame.Condition is ConditionDef.CountAtLeast
                { Count: QuantityDef.CastCount })) return true;
        }

        return !hasOwnEntryCounters
            || PreviewOwnEntryGrowth(creature, game.Self, ZoneType.Stack, x: 0) is not { } growth
            || creature.GetEffectiveToughness() + growth > 0;
    }

    /// <summary>The change in a creature's size from its definition's entry counters in the current position.
    /// Payment-specific values are available after payment. Returns null for a card without the frame.</summary>
    public static int? EntryCounterGrowth(ICard card, Player controller, int x) =>
        card is Creature creature ? PreviewOwnEntryGrowth(creature, controller, ZoneType.Stack, x) : null;

    internal static int? PreviewOwnEntryGrowth(Permanent card, Player controller, ZoneType from, int x)
    {
        if (card is not { Definition.Faces: [var face], IsFaceDown: false }) return null;
        ZoneMoveIntent? entry = null;
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is not OwnEntryCountersDef frame) continue;
            entry ??= new ZoneMoveIntent(card, from, ZoneType.Battlefield, controller) { CastX = x };
            var n = frame.Counters(entry, card, controller);
            if (n > 0) entry = entry.WithExtraCounter(frame.Kind, n);
        }
        if (entry is null) return null;
        var placed = EntryCounters.Preview(entry);
        return placed.PlusOneCountersOnEnter + placed.CountersOnEnter.GetValueOrDefault(CounterType.PlusOnePlusOne)
            - placed.CountersOnEnter.GetValueOrDefault(CounterType.MinusOneMinusOne);
    }

    private static bool NeedsPayment(QuantityDef amount) => amount switch
    {
        QuantityDef.X or QuantityDef.CastCount => true,
        QuantityDef.Scaled scaled => NeedsPayment(scaled.Inner),
        _ => false,
    };

    private static bool AttackMayQualify(GameContext game, bool needsDeath)
    {
        var opponents = game.Opponents;
        if (needsDeath && !opponents.Any(opponent => opponent.Zones.Battlefield.CardsView.OfType<Creature>()
            .Any(blocker => blocker.IsPresentOnBattlefield && !blocker.IsTapped))) return false;
        var effects = game.Self.Game?.Services.Effects;
        return game.Self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(attacker =>
            CombatDeclarationRules.AttackerReason(attacker, game.Self, effects) is null
            && CombatDeclarationRules.DefendersFor(attacker, opponents, effects).Count > 0);
    }
}
