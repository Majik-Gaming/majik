using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;

namespace Majik.Core.Combat;

/// <summary>CR 702.25 — every instance of flanking is a separate triggered ability.</summary>
internal sealed class Flanking : ITriggerCondition
{
    internal const string Keyword = "Flanking";

    private static readonly EffectDef.ModifyPt Debuff = new(new Affected.TriggeringPermanent(),
        new QuantityDef.Fixed(-1), new QuantityDef.Fixed(-1), DurationDef.UntilEndOfTurn);

    internal static TriggeredAbility[] For(AttackerBlockedByCreature blocked)
    {
        var attacker = blocked.Attacker;
        var instances = attacker.ActiveEffects?.CountKeywordInstances(attacker, Keyword)
            ?? attacker.Abilities.OfType<KeywordAbility>().Count(a => string.Equals(a.Keyword, Keyword, StringComparison.OrdinalIgnoreCase));
        if (instances == 0 || attacker.Controller is not { } controller || CombatAbilities.HasKeyword(blocked.Blocker, Keyword))
            return [];

        var abilities = new TriggeredAbility[instances];
        for (var i = 0; i < instances; i++)
        {
            abilities[i] = new TriggeredAbility(attacker, controller, new Flanking(),
                effects: [new Effect($"{attacker.Name}: flanking", WeakenBlocker)]) { KeywordName = Keyword };
        }
        return abilities;
    }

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
