using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.23 and 509.3c. Each instance triggers once as the bearer becomes blocked and counts
/// the blockers still in combat on resolution.</summary>
internal static class Rampage
{
    internal const string Keyword = "Rampage";
    private static readonly Affected Bearer = new Affected.TriggeringPermanent();

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value) =>
        Build(bearer, controller, value, restored: null);

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value, TriggerIdentity? restored) =>
        new(restored, bearer, controller, Triggers.BecomesBlockedSelf(),
            effects: [new Effect($"{bearer.Name}: rampage {value}", context => Pump(context, value))],
            activeZones: [ZoneType.Battlefield])
        {
            KeywordName = Keyword,
            KeywordValue = value,
            Program = TriggerProgram.OfKeyword(Keyword, value),
        };

    private static ValueTask Pump(ResolutionContext context, int value)
    {
        if (context.TriggeringObject is not { Card: Permanent attacker } original || attacker.Ref != original.Object
            || context.Game?.Combat is not { } combat)
            return ValueTask.CompletedTask;

        var bonus = Bonus(value, combat.LiveBlockerCount(attacker));
        if (bonus == 0) return ValueTask.CompletedTask;

        var amount = new QuantityDef.Fixed(bonus);
        return new EffectDef.ModifyPt(Bearer, amount, amount, DurationDef.UntilEndOfTurn)
            .Resolve(new EffectContext(context, attacker));
    }

    internal static int Bonus(long value, int blockers) =>
        (int)Math.Min(int.MaxValue, Math.Max(0, blockers - 1) * Math.Min(value, int.MaxValue));
}
