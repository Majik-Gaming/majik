using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.45 — each instance pumps the battlefield object that blocked or became blocked.</summary>
internal sealed class Bushido : ITriggerCondition
{
    internal const string Keyword = "Bushido";
    private static readonly Bushido Condition = new();

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value) => Build(bearer, controller, value, restored: null);

    internal static TriggeredAbility Build(Permanent bearer, Player controller, int value, TriggerIdentity? restored)
    {
        var amount = new QuantityDef.Fixed(value);
        var bonus = new EffectDef.ModifyPt(new Affected.TriggeringPermanent(), amount, amount, DurationDef.UntilEndOfTurn);
        return new TriggeredAbility(restored, bearer, controller, Condition,
            effects: [new Effect($"{bearer.Name}: Bushido {value}",
                context => bonus.Resolve(new EffectContext(context, context.SourceCard)))],
            activeZones: [ZoneType.Battlefield])
        {
            KeywordName = Keyword,
            KeywordValue = value,
            Program = TriggerProgram.OfKeyword(Keyword, value),
        };
    }

    public Type EventType => typeof(ICombatBlockEvent);

    public bool Matches(GameEvent e, ITriggeredAbility ability)
    {
        if (ability is not TriggeredAbility { Source: Permanent bearer } firing) return false;
        var matches = e switch
        {
            BlockersDeclaredEvent declared => declared.Combat.BlockedOrBecameBlockedInDeclaration(bearer.Ref),
            AttackerBecameBlockedEvent blocked => bearer.Ref == blocked.Attacker,
            _ => false,
        };
        if (matches) firing.SetTriggeringObject(bearer);
        return matches;
    }
}
