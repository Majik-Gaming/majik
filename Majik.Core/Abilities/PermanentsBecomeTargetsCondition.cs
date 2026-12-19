using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 115.7, 603.2c. Each distinct matching permanent is one occurrence within the targeting event.</summary>
internal sealed class PermanentsBecomeTargetsCondition(ObjectFilter what, Player builtFor) : ITriggerCondition
{
    public Type EventType => typeof(TargetsChosenEvent);

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is TargetsChosenEvent chosen && ability is TriggeredAbility trigger && Count(chosen, trigger) != 0;

    internal int Count(TargetsChosenEvent chosen, TriggeredAbility ability)
    {
        var you = Triggers.You(ability, builtFor);
        var opponent = chosen.StackObject.Controller;
        if (opponent.Id == you.Id || you.Game?.AreOpponents(you.Id, opponent.Id) == false) return 0;

        var bearer = (Permanent)ability.Source!;
        var scope = new LiveScope(bearer, you, bearer.ActiveEffects);
        Permanent? first = null;
        HashSet<ObjectRef>? matched = null;
        var targets = chosen.Targets;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i] is not Target { TargetType: TargetType.Permanent, TargetObject: Permanent permanent }
                || permanent.Zone != ZoneType.Battlefield || !ReferenceEquals(permanent.Controller, you)
                || ReferenceEquals(permanent, first) || matched?.Contains(permanent.Ref) == true
                || !LiveDefinition.Matches(what, scope, permanent)) continue;

            if (first is null) first = permanent;
            else (matched ??= []).Add(permanent.Ref);
        }

        if (first is null) return 0;
        ability.SetTriggeringPlayer(opponent);
        return 1 + (matched?.Count ?? 0);
    }
}
