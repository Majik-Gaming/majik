using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Combat;

/// <summary>CR 702.25 — every instance of flanking is a separate triggered ability.</summary>
internal sealed class Flanking : ITriggerCondition
{
    internal const string Keyword = "Flanking";

    private static readonly EffectDef.ModifyPt Debuff = new(new Affected.TriggeringPermanent(),
        new QuantityDef.Fixed(-1), new QuantityDef.Fixed(-1), DurationDef.UntilEndOfTurn);

    internal static int InstancesOn(Permanent bearer) =>
        bearer.ActiveEffects?.CountKeywordInstances(bearer, Keyword)
            ?? bearer.Abilities.OfType<KeywordAbility>().Count(a => string.Equals(a.Keyword, Keyword, StringComparison.OrdinalIgnoreCase));

    internal static TriggeredAbility[] For(AttackerBlockedByCreature blocked)
    {
        var attacker = blocked.Attacker;
        var instances = InstancesOn(attacker);
        if (instances == 0 || attacker.Controller is not { } controller || CombatAbilities.HasKeyword(blocked.Blocker, Keyword))
            return [];

        var abilities = new TriggeredAbility[instances];
        for (var i = 0; i < instances; i++)
        {
            abilities[i] = Build(attacker, controller);
        }
        return abilities;
    }

    internal static TriggeredAbility Build(Permanent attacker, Player controller, TriggerIdentity? restored = null) =>
        new(restored, attacker, controller, new Flanking(),
            effects: [new Effect($"{attacker.Name}: flanking", WeakenBlocker)])
        {
            KeywordName = Keyword,
            Program = TriggerProgram.OfRule(RuleTrigger.Flanking),
        };

    public Type EventType => typeof(AttackerBlockedByCreature);

    public bool Matches(GameEvent e, ITriggeredAbility ability)
    {
        if (e is not AttackerBlockedByCreature blocked || !ReferenceEquals(ability.Source, blocked.Attacker)
            || ability is not TriggeredAbility triggered) return false;
        triggered.SetTriggeringObject(blocked.Blocker, blocked.BlockerObject);
        return true;
    }

    private static ValueTask WeakenBlocker(ResolutionContext context) =>
        Debuff.Resolve(new EffectContext(context, context.SourceCard));
}
