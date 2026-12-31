using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>CR 508.1c-d, 509.1b. Value printed declaration rules by the actual combat choices they remove or require.</summary>
internal static class StaticDeclarationPolicy
{
    internal static bool ScoresAttachmentChange(RuleChange change) => change is
        RuleChange.CantAttack or RuleChange.CantBlock or RuleChange.CantBeBlocked
        or RuleChange.ForbidsBlock { Affected: BlockSide.Attacker }
        or RuleChange.AttacksAsThoughNoDefender or RuleChange.MustAttack
        or RuleChange.CantActivate or RuleChange.CantUntapDuringStep { When: null } or RuleChange.CantCrew;

    internal static int AttachmentValue(Permanent bearer, in LiveScope scope,
        IReadOnlyList<RuleEffects.StaticCombatRule> rules, int powerBonus, int toughnessBonus, bool alreadyAttached)
    {
        if (rules.Count == 0 || bearer.Controller is not { } controller || scope.You is not { } caster
            || scope.Effects is not { } effects) return 0;

        var power = Math.Max(bearer.GetEffectivePower() - (alreadyAttached ? powerBonus : 0), 0);
        var toughness = Math.Max(bearer.GetEffectiveToughness() - (alreadyAttached ? toughnessBonus : 0), 0);
        var canAttack = BlockLegality.CanAttackAfterUntap(bearer, effects, withHaste: true);
        var value = 0;
        foreach (var rule in rules)
        {
            if (!LiveDefinition.Picks(rule.Affects, scope, bearer)) continue;
            foreach (var change in rule.Changes)
                value += change switch
                {
                    RuleChange.CantAttack when canAttack || alreadyAttached && bearer.IsEffectivelyCreature()
                        && !CombatAbilities.HasDefender(bearer) => -(3 * power + toughness),
                    RuleChange.CantBlock when bearer.IsEffectivelyCreature()
                        && (alreadyAttached || !effects.HasRestriction(bearer, CombatRestriction.CannotBlock)) =>
                        -(2 + 2 * power + toughness),
                    RuleChange.CantActivate ban => -PermanentBanWorth.Activations(bearer, ban.ExcludesManaAbilities, alreadyAttached),
                    RuleChange.CantUntapDuringStep => -PermanentBanWorth.Untap(bearer, controller, effects, canAttack, power, alreadyAttached),
                    RuleChange.CantCrew when bearer.IsEffectivelyCreature()
                        && (alreadyAttached || !effects.CantCrew(bearer))
                        && controller.Zones.Battlefield.CardsView.OfType<Permanent>().Any(PermanentBanWorth.HasCrew) => -power,
                    RuleChange.CantBeBlocked or RuleChange.ForbidsBlock { Affected: BlockSide.Attacker } when canAttack => 2 + power,
                    RuleChange.AttacksAsThoughNoDefender when (alreadyAttached ? CombatAbilities.HasDefender(bearer)
                        : BlockLegality.DefenderStopsAttack(bearer, effects)) => 2 + 2 * power,
                    RuleChange.MustAttack when canAttack && (alreadyAttached || effects.UndirectedAttacksObeyed(bearer) == 0) =>
                        AvoidableDeath(bearer, controller, caster, effects, power + powerBonus,
                            alreadyAttached ? 0 : toughnessBonus) ? -18 - power : 0,
                    _ => 0,
                };
        }
        return value;
    }

    private static bool AvoidableDeath(Permanent creature, Player controller, Player caster,
        ContinuousEffectsService effects, int power, int toughnessBonus)
    {
        if (CombatAbilities.HasIndestructible(creature)) return false;
        var toughness = creature.GetEffectiveToughness() + toughnessBonus;
        var every = true;
        var canReachAny = false;
        foreach (var defender in controller.Game!.Players)
        {
            if (!OpponentThreat.CanAttackSeat(creature, defender, afterCleanup: true)) continue;
            canReachAny = true;
            var deadly = false;
            foreach (var card in defender.Zones.Battlefield.CardsView)
                if (card is Permanent blocker && BlockLegality.CanBlock(blocker, creature, effects)
                    && blocker.GetEffectivePower() >= toughness && blocker.GetEffectiveToughness() > power)
                {
                    deadly = true;
                    break;
                }
            if (defender == caster && deadly && controller != caster) return true;
            every &= deadly;
        }
        return controller == caster && canReachAny && every;
    }

    internal static bool HoldsPermanent(GameContext game, ICard card)
    {
        if (card is not Permanent { Definition.Faces: [var face, ..] } source) return false;
        for (var i = 0; i < face.Abilities.Count; i++)
        {
            if (face.Abilities[i] is not RuleEffects.StaticCombatRule { Affects: ZoneSelector selector, Changes: [RuleChange.CantAttack] })
                continue;
            var effects = game.Self.Game?.Services.Effects;
            var scope = new LiveScope(source, game.Self, effects) { AtDeclaration = true };
            var ours = 0;
            var theirs = 0;
            foreach (var player in game.AllPlayers)
            {
                if (player != game.Self && !ContextOpponents.AreOpposed(player, game.Self)) continue;
                foreach (var candidate in player.Zones.Battlefield.CardsView)
                {
                    if (candidate is not Permanent { IsPresentOnBattlefield: true } attacker
                        || !LiveDefinition.Picks(selector, scope, attacker)
                        || !BlockLegality.CanAttackAfterUntap(attacker, effects, withHaste: true)) continue;
                    var points = Math.Max(0, OpponentThreat.AttackDamage(attacker));
                    if (player == game.Self) ours += points;
                    else if (OpponentThreat.CanAttackSeat(attacker, game.Self, afterCleanup: true)) theirs += points;
                }
            }
            // Attackers that would take the bot's last life are worth stopping whatever its own bring (CR 704.5a).
            if (ours > theirs && !OpponentThreat.TakesTheLastLife(game.Self, theirs)) return true;
        }
        return false;
    }
}
