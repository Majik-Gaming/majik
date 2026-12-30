using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 115.7, 603.2c. Each distinct matching permanent is one occurrence within the targeting event.</summary>
internal sealed class PermanentsBecomeTargetsCondition(ObjectFilter what, Player builtFor, bool self,
    TriggerPlayer who, bool spellOnly, bool firstEachTurn = false, bool enchantedCreature = false) : ITriggerCondition
{
    public Type EventType => typeof(TargetsChosenEvent);

    internal bool KeepsTargetingEntry => spellOnly;

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is TargetsChosenEvent chosen && ability is TriggeredAbility trigger && Count(chosen, trigger) != 0;

    internal int Count(TargetsChosenEvent chosen, TriggeredAbility ability)
    {
        var you = Triggers.You(ability, builtFor);
        var actor = chosen.TargetingController;
        if (spellOnly && chosen.TargetingSpell is null) return 0;
        if (who == TriggerPlayer.You && actor.Id != you.Id
            || who == TriggerPlayer.AnOpponent && !ContextOpponents.AreOpposed(you, actor)) return 0;

        var bearer = (Permanent)ability.Source!;
        if (firstEachTurn)
            return chosen.FirstOfTurn(bearer, byTargetingController: who == TriggerPlayer.You) ? 1 : 0;
        var targets = chosen.Targets;
        if (self || enchantedCreature)
        {
            var watched = enchantedCreature ? bearer.AttachedTo : bearer;
            if (watched is null || enchantedCreature && !watched.IsEffectivelyCreature()) return 0;
            for (var i = 0; i < targets.Count; i++)
                if (targets[i] is Target { TargetObject: Permanent permanent } && ReferenceEquals(permanent, watched))
                    return 1;
            return 0;
        }
        var scope = new LiveScope(bearer, you, bearer.ActiveEffects);
        Permanent? first = null;
        HashSet<ObjectRef>? matched = null;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i] is not Target { TargetType: TargetType.Permanent, TargetObject: Permanent permanent }
                || !permanent.IsPresentOnBattlefield || !ReferenceEquals(permanent.Controller, you)
                || ReferenceEquals(permanent, first) || matched?.Contains(permanent.Ref) == true
                || !LiveDefinition.Matches(what, scope, permanent)) continue;

            if (first is null) first = permanent;
            else (matched ??= []).Add(permanent.Ref);
        }

        if (first is null) return 0;
        ability.SetTriggeringPlayer(actor);
        return 1 + (matched?.Count ?? 0);
    }
}
