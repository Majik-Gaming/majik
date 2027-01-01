using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Abilities;

/// <summary>CR 115.7, 603.2c. Each distinct matching permanent or player is one occurrence within the targeting event.</summary>
internal sealed class PermanentsBecomeTargetsCondition(TriggerDef.BecomesTarget words, Player builtFor) : ITriggerCondition
{
    public Type EventType => typeof(TargetsChosenEvent);

    /// <summary>Whether a firing holds the spell or ability that aimed: "a spell" events do, and any whose instruction
    /// names that spell or ability.</summary>
    internal bool KeepsTargetingEntry(ITriggeredAbility ability) =>
        words.SpellOnly || (ability as TriggeredAbility)?.Definition?.Effect.NamesTargetingEntry == true;

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is TargetsChosenEvent chosen && ability is TriggeredAbility trigger && Count(chosen, trigger) != 0;

    // CR 113.1, 205.2a, 102.2: which spells and abilities, and whose.
    private static bool Takes(TriggerDef.BecomesTarget words, Player you, Player actor, ICard? spell) =>
        !(words.SpellOnly && spell is null || words.AbilityOnly && spell is not null)
        && (!words.InstantOrSorcery || spell is not null && (CurrentCharacteristics.HasType(spell, CardType.Instant)
            || CurrentCharacteristics.HasType(spell, CardType.Sorcery)))
        && (!words.AuraSpell || spell is not null && CurrentCharacteristics.HasSubtype(spell, CardSubtype.Aura))
        && (words.Who != TriggerPlayer.You || actor.Id == you.Id)
        && (words.Who != TriggerPlayer.AnOpponent || ContextOpponents.AreOpposed(you, actor));

    /// <summary>Whether <paramref name="actor"/> aiming at <paramref name="chosen"/> on turn <paramref name="turn"/> would set the
    /// trigger off. "For the first time each turn" is spent by an earlier aim (CR 603.2), after "you control" by one of
    /// <paramref name="actor"/>'s.</summary>
    internal static bool WouldTake(TriggerDef.BecomesTarget words, Player actor, ICard? spell, Permanent bearer, object chosen,
        Player you, int turn)
    {
        if (!Takes(words, you, actor, spell)) return false;
        if (words.FirstEachTurn && bearer.TargetsOnTurn(turn) is { } earlier
            && (words.Who != TriggerPlayer.You || earlier.Actors.Contains(actor.Id))) return false;
        if (words.PrintedReference is not null) return ReferenceEquals(chosen, bearer);
        if (words.EnchantedCreature) return ReferenceEquals(chosen, bearer.AttachedTo);
        if (chosen is Player player)
            return words.Players is { } among && (among != TriggerPlayer.You || ReferenceEquals(player, you));
        return chosen is Permanent { IsPresentOnBattlefield: true } permanent
            && new WatchedSubject(words.What, words.Whose, words.Another, null).Matches(permanent, bearer, you);
    }

    internal int Count(TargetsChosenEvent chosen, TriggeredAbility ability)
    {
        var you = Triggers.You(ability, builtFor);
        var actor = chosen.TargetingController;
        var spell = chosen.TargetingSpell;
        if (!Takes(words, you, actor, spell)) return 0;

        var bearer = (Permanent)ability.Source!;
        if (words.FirstEachTurn)
        {
            if (!chosen.FirstOfTurn(bearer, byTargetingController: words.Who == TriggerPlayer.You)) return 0;
            ability.SetTriggeringPlayer(actor);
            return 1;
        }
        var targets = chosen.Targets;
        if (words.PrintedReference is not null || words.EnchantedCreature)
        {
            var watched = words.EnchantedCreature ? bearer.AttachedTo : bearer;
            if (watched is null || words.EnchantedCreature && !watched.IsEffectivelyCreature()) return 0;
            for (var i = 0; i < targets.Count; i++)
                if (targets[i] is Target { TargetObject: Permanent permanent } && ReferenceEquals(permanent, watched))
                {
                    // CR 608.2h: "that creature" is the one that became the target, wherever the Aura is by then.
                    if (words.EnchantedCreature) ability.SetTriggeringObject(permanent);
                    ability.SetTriggeringPlayer(actor);
                    return 1;
                }
            return 0;
        }

        var subject = new WatchedSubject(words.What, words.Whose, words.Another, null);
        Permanent? first = null;
        List<TriggeringObject>? named = null;
        var matched = 0;
        for (var i = 0; i < targets.Count; i++)
        {
            var chosenObject = (targets[i] as Target)?.TargetObject;
            if (chosenObject is null || ChosenBefore(targets, i, chosenObject)) continue;
            Permanent? permanent = null;
            if (chosenObject is Player player)
            {
                if (words.Players is not { } among || among == TriggerPlayer.You && !ReferenceEquals(player, you)) continue;
            }
            else
            {
                permanent = chosenObject as Permanent;
                if (permanent is not { IsPresentOnBattlefield: true } || !subject.Matches(permanent, bearer, you)) continue;
            }

            matched++;
            if (words.Together) break;
            if (permanent is null || words.Players is not null) continue;
            if (first is null) first = permanent;
            else (named ??= [new(first, first.Ref)]).Add(new(permanent, permanent.Ref));
        }

        if (matched == 0) return 0;
        ability.SetTriggeringPlayer(actor);
        if (first is not null) ability.SetTriggeringObject(first);
        if (named is not null) ability.SetTriggeringObjects(named);
        return matched;
    }

    // CR 603.2c: an object named by two target slots of one spell became its target once.
    private static bool ChosenBefore(IReadOnlyList<ITarget> targets, int index, object chosen)
    {
        for (var i = 0; i < index; i++)
            if (ReferenceEquals((targets[i] as Target)?.TargetObject, chosen)) return true;
        return false;
    }
}
