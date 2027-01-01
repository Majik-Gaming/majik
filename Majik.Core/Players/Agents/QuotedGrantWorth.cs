using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Whether a quoted ability given until end of turn does something for the bot on one of its own creatures before it is
/// gone (CR 514.2), read from the given ability alone, for every bot.
/// <list type="bullet">
///   <item>One that triggers on the creature's death is kept for a creature that is about to die (CR 603.10a). One that
///   returns it is for a card of the bot's own: a token stays gone (CR 111.7), a borrowed creature goes to its owner.</item>
///   <item>One that triggers on its combat damage is for an attacker nothing blocks; one that triggers on its attack is
///   given before the attack.</item>
///   <item>An activated ability that costs only the tap is for a creature that can pay it now (CR 302.6), when what it
///   does is known to hurt and something of another player's can be its target.</item>
///   <item>A mana ability is not given: the bots do not plan mana from a spell they have yet to cast. Nor is "tap target
///   creature": the desktop bot uses no such ability, so the spell would be spent for nothing.</item>
/// </list>
/// What is not read is no reason to give one.
/// </summary>
internal static class QuotedGrantWorth
{
    internal static bool Serves(Permanent creature, AbilityDef given, GameContext game)
    {
        if (creature.Controller != game.Self || !creature.IsEffectivelyCreature()) return false;
        return given switch
        {
            TriggeredAbilityDef { When: TriggerDef.DiesSelf } death => HasItsTargets(creature, death.Targets, game)
                && (!ReturnsTheDead(death.Effect) || CanReturn(creature)) && AboutToDie(creature, game),
            TriggeredAbilityDef { When: TriggerDef.CombatDamageSelf } => Connects(creature, game),
            TriggeredAbilityDef { When: TriggerDef.AttacksSelf } => CanStillAttack(creature, game),
            ActivatedAbilityDef { Effect: not EffectDef.Tap, Targets: [var target] } ability =>
                ability.Costs.All(static cost => cost is CostDef.TapSelf) && CanPay(creature, ability)
                && ability.Effect.DescribeRecipientChange() is { Helps: false } && HasAnOpposingTarget(creature, target, game),
            _ => false,
        };
    }

    /// <summary>The step of a spell of several instructions that lends a quoted ability: the rest ("You gain 2 life.") is no
    /// reason to cast it before the ability would do something. Null for any other effect.</summary>
    internal static EffectDef? Lending(EffectDef? effect) => effect is EffectDef.Instructions joined
        ? joined.Steps.FirstOrDefault(static step => TurnChangeRows.Of(step) is { Quoted: not null }) : null;

    /// <summary>Whether <paramref name="given"/> is one its bearer's controller is glad of, as far as it is read.</summary>
    internal static bool IsAGift(AbilityDef given) => given switch
    {
        TriggeredAbilityDef { When: TriggerDef.DiesSelf or TriggerDef.CombatDamageSelf or TriggerDef.AttacksSelf } trigger =>
            trigger.Effect.DescribeRecipientChange() is not { Helps: false, Who: Affected.ThisObject },
        ActivatedAbilityDef or TapManaDef => true,
        _ => false,
    };

    // CR 111.7, 400.7: no token comes back, a borrowed card comes back to its owner, and a second return finds nothing.
    private static bool CanReturn(Permanent creature) => !creature.IsToken && creature.Owner == creature.Controller
        && !creature.Abilities.Any(static ability =>
            ability is TriggeredAbility { Definition: { When: TriggerDef.DiesSelf } death } && ReturnsTheDead(death.Effect));

    private static bool ReturnsTheDead(EffectDef effect) =>
        effect is EffectDef.ReturnFromGraveyard { Who: Affected.DepartedSource } || effect.InnerEffects.Any(ReturnsTheDead);

    // CR 113.8. A group that holds another player's creatures gives them the ability too.
    internal static bool OtherSideGainsMore(Affected who, AbilityDef given, IEnumerable<Permanent> reached, Player self)
    {
        if (who is not Affected.Each || given is not ActivatedAbilityDef ability) return false;
        var balance = 0;
        foreach (var permanent in reached)
            if (permanent.IsEffectivelyCreature() && CanPay(permanent, ability))
                balance += permanent.Controller == self ? 1 : -1;
        return balance <= 0;
    }

    private static bool CanPay(Permanent creature, ActivatedAbilityDef ability) =>
        !ability.Costs.Any(static cost => cost is CostDef.TapSelf)
        || !creature.IsTapped && SummoningSicknessTapGate.CanTapForAbility(creature);

    // CR 603.3d: without its targets the trigger does nothing.
    private static bool HasItsTargets(Permanent creature, IReadOnlyList<TargetSpec> targets, GameContext game) =>
        targets.All(target => target.Min == 0 || HasAnOpposingTarget(creature, target, game));

    private static bool HasAnOpposingTarget(Permanent creature, TargetSpec target, GameContext game)
    {
        foreach (var candidate in TargetEvaluator.Candidates(target, game, new TargetChooser(game.Self, creature)))
            if (candidate is Permanent permanent ? permanent.Controller != game.Self : candidate is Player player && player != game.Self)
                return true;
        return false;
    }

    // A spell or ability of another player on the stack kills it, or it dies in this combat (CR 704.5f-h).
    private static bool AboutToDie(Permanent creature, GameContext game)
    {
        // The bot's own spell on top may be the answer already: a second one is not spent beside it.
        if (ReferenceEquals(game.Stack.Top?.Controller, game.Self)) return false;
        foreach (var entry in game.Stack.ObjectsTopFirst)
            if (!ReferenceEquals(entry.Controller, game.Self)
                && ChosenSourceShieldWorth.EffectOf(entry, game) is { } effect && Kills(entry, effect, creature)) return true;
        return game.Combat is { BlockersDeclared: true, CombatDamageDealt: false } combat
            && !creature.HasRegenerationShield && !CombatAbilities.HasIndestructible(creature)
            && SacrificeSituation.DiesOf(
                SacrificeSituation.CombatHits(creature, SacrificeSituation.Fighting(combat, creature)), creature);
    }

    private static bool Kills(IStackObject entry, EffectDef effect, Permanent creature)
    {
        if (effect is EffectDef.Sequence sequence) return sequence.Steps.Any(step => Kills(entry, step, creature));
        var indestructible = CombatAbilities.HasIndestructible(creature);
        if (effect is EffectDef.DealDamage { Recipient: { } hit, Dealer: null } damage)
        {
            if (indestructible || creature.HasRegenerationShield || !RegenerationWorth.Hits(entry, hit, creature)) return false;
            var source = DamageSourceScope.SourceOf(entry) as Card;
            var amount = SacrificeSituation.DamageFrom(entry, creature, ChosenSourceShieldWorth.AmountOf(entry, damage, source) ?? 0);
            return amount > 0 && SacrificeSituation.DiesOf(
                (amount, source is Permanent dealer && CombatAbilities.HasDeathtouch(dealer)), creature);
        }
        if (effect.DescribeRecipientChange() is not { Helps: false } change
            || !RegenerationWorth.Hits(entry, change.Who, creature)) return false;
        return change.Shrink > 0 ? TurnChangePolicy.Dies(creature, -change.Shrink)
            : change.Destroys && !indestructible
                && (!creature.HasRegenerationShield || effect is EffectDef.Destroy { CantBeRegenerated: true });
    }

    private static bool Connects(Permanent creature, GameContext game) =>
        game.CurrentPhase == StepStateType.DeclareBlockers && creature.GetEffectivePower() > 0
        && CombatStatus.Of(game.Self) is { CombatDamageDealt: false } combat && combat.IsUnblocked(creature);

    private static bool CanStillAttack(Permanent creature, GameContext game) =>
        game.Self == game.ActivePlayer && game.CanPrepareForCombat
        && CombatDeclarationRules.AttackerReason(creature, game.Self, game.Self.Game?.Services.Effects) is null;
}
