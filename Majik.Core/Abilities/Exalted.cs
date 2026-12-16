using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.83 — each instance of exalted gives the lone attacker
/// +1/+1 until end of turn. Each firing names the object that attacked (CR 400.7).</summary>
public static class Exalted
{
    private static readonly EffectDef.ModifyPt Bonus = new(new Affected.TriggeringPermanent(),
        new QuantityDef.Fixed(1), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn);

    private static bool WhenAttacksAlone(CreatureAttacksEvent e, ITriggeredAbility ability)
    {
        if (ability is not TriggeredAbility { Source: Permanent { Controller: { } controller } } triggered
            || !ReferenceEquals(e.Attacker.Controller, controller)
            || CombatStatus.Of(controller)?.WasDeclaredAlone(e.Attacker) != true) return false;

        triggered.SetTriggeringObject(e.Attacker);
        return true;
    }

    /// <summary>The exalted trigger of a permanent, including noncreatures.</summary>
    public static TriggeredAbility Build(Permanent source, Player controller) => Build(source, controller, restored: null);

    internal static TriggeredAbility Build(Permanent source, Player controller, TriggerIdentity? restored)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(controller);

        return new TriggeredAbility(restored, source, controller, new EventTriggerCondition<CreatureAttacksEvent>(WhenAttacksAlone),
            effects: [new Effect($"{source.Name}: Exalted — a creature attacking alone gets +1/+1 EOT",
                static context => Bonus.Resolve(new EffectContext(context, context.SourceCard)))],
            activeZones: [ZoneType.Battlefield]) { KeywordName = "Exalted", Program = TriggerProgram.OfKeyword("Exalted") };
    }
}
