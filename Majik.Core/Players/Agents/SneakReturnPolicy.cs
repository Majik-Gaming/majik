using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>CR 702.190. Compare what is given up with the spell and the chance to reuse an entry ability.</summary>
internal static class SneakReturnPolicy
{
    internal static IReadOnlyList<ICard> Order(IEnumerable<Permanent> creatures) =>
        creatures.OrderBy(Loss).ToList<ICard>();

    internal static bool Improves(ICard spell, SpellDefinition? definition, PrintedAlternativeCost price, GameContext game)
    {
        var caster = game.Self;
        if (price.Eligible(0, spell, caster).FirstOrDefault() is not Permanent returned) return false;
        if (definition is not null && OnlyReaches(returned, definition, spell, game)) return false;
        var incoming = spell is Permanent creature ? Body(creature) : 0;
        var replacementDamage = spell is Permanent attacker ? CombatDamageAssignment.EstimateUnblockedDamage(attacker) : 0;
        if (CombatStatus.Of(caster) is { } combat && GivesUpTheKill(combat, returned, spell as Permanent)) return false;
        return Loss(returned) <= incoming + replacementDamage + ReplayValue(spell)
            + (spell is Permanent ? 0 : Majik.Core.Rules.SpellManaValue.Of(spell));
    }

    // CR 601.2c, 601.2h. Targets are chosen before the attacker goes back, so a spell aimed only at it does nothing.
    private static bool OnlyReaches(Permanent returned, SpellDefinition definition, ICard spell, GameContext game)
    {
        var requests = definition.TargetRequests;
        if (requests.Count == 0) return false;
        if (definition.Modes.Count > 0 && requests.Select(request => request.ModeIndex).Distinct().Count() < definition.Modes.Count)
            return false; // a mode that has no target
        var chooser = new TargetChooser(game.Self, spell, SourceIsSpell: true);
        return requests.Select(request => request.AsChosenMode()).All(request => request.MinTargets > 0
            && TargetEvaluator.Candidates(request.Spec, game, chooser).All(candidate => ReferenceEquals(candidate, returned)));
    }

    // CR 704.5a, 704.5c, 704.5i, 704.5v, 704.6c. What the unblocked attackers finish without the spell, and no longer with it.
    private static bool GivesUpTheKill(CombatState combat, Permanent returned, Permanent? arriving)
    {
        var attacked = combat.DefenderOf(returned);
        List<Permanent> now = [.. combat.AttackingCreatures()
            .Where(attacker => combat.IsUnblocked(attacker) && ReferenceEquals(combat.DefenderOf(attacker), attacked))];
        List<Permanent> then = [.. now.Where(attacker => !ReferenceEquals(attacker, returned))];
        if (arriving is not null) then.Add(arriving);
        return Finish(now) && !Finish(then);

        bool Finish(List<Permanent> attackers) => attacked switch
        {
            Player player => attackers.Aggregate(default(OpponentThreat.Harm), (sum, attacker) =>
                    sum + OpponentThreat.HarmOf(attacker, OpponentThreat.AttackDamage(attacker))).Kills(player)
                || attackers.Any(attacker => OpponentThreat.CommanderKills(player, attacker, OpponentThreat.AttackDamage(attacker))),
            Permanent permanent => attackers.Sum(OpponentThreat.AttackDamage) >= permanent.Counters.Count(
                CurrentCharacteristics.HasType(permanent, CardType.Battle) ? CounterType.Defense : CounterType.Loyalty),
            _ => false,
        };
    }

    private static int Loss(Permanent creature) =>
        Body(creature) + CombatDamageAssignment.EstimateUnblockedDamage(creature)
        - ReplayValue(creature) + (creature.IsToken || creature.Owner != creature.Controller ? 2 : 0);

    private static int Body(Permanent creature) =>
        Math.Max(0, creature.GetEffectivePower()) + Math.Max(0, creature.GetEffectiveToughness());

    private static int ReplayValue(ICard card) =>
        card is Permanent { IsToken: false, Definition.Faces: [{ } face, ..] }
            && face.Abilities.Any(ability => ability is TriggeredAbilityDef { When: TriggerDef.EntersSelf }) ? 2 : 0;
}
