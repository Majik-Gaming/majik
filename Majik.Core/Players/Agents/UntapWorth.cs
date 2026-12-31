using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>Values a self-untap from the public board. A repeat on the stack cannot improve an imminent untap,
/// and untapping to produce the same mana is not itself a payoff.</summary>
internal static class UntapWorth
{
    internal static int For(GameContext game, Permanent source, IReadOnlyList<ICost> costs, Func<Permanent, bool>? givesUp,
        Permanent? attachment = null)
    {
        if (!source.IsPresentOnBattlefield || !source.IsTapped || source.Controller != game.Self) return 0;
        foreach (var entry in game.Stack.ObjectsTopFirst)
            if (entry is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.Untap { Who: var who } } } waiting
                && (who is Affected.ThisObject && waiting.Source == source
                    || who is Affected.AttachedHost && Affected.AttachedHost.Of(waiting) == source))
                return 0;

        if (SummoningSicknessTapGate.CanTapForAbility(source)
            && source.Abilities.OfType<ActivatedAbility>().Any(ProfitableAfterUntap))
            return 2;

        if (!source.IsEffectivelyCreature()) return 0;
        var effects = game.Self.Game?.Services.Effects;
        if (game.ActivePlayer == game.Self)
            return game.CanPrepareForCombat && source.CombatDamagePower() > 0
                && BlockLegality.CanAttackAfterUntap(source, effects) ? 1 : 0;

        return AttackersItCouldBlock(game, source).Any() ? 1 : 0;

        bool ProfitableAfterUntap(ActivatedAbility ability)
        {
            if (ability.Definition is not ActivatedAbilityDef
                    { Effect: EffectDef.Draw or EffectDef.DealDamage or EffectDef.CreateCreatureTokens } frame
                || !ability.CanActivateNow(game) || ability.IsUsedUpOnTurn(game.TurnNumber)) return false;
            var followUp = ability.Costs;
            if (!followUp.Any(IsTap)) return false;
            if (frame.Effect is EffectDef.Draw { Count: QuantityDef.Fixed draws }
                && draws.Value > game.Self.Zones.Library.Count && game.Self.Replacements?.SavesFromEmptyLibrary(game.Self) != true)
                return false;
            if (frame.Effect is EffectDef.DealDamage damage
                && (!TargetedDamageActivationPolicy.WorthActivating(ability, game)
                    || damage.HasInstructionValue && damage.ActivationInstructionValue(game, source, ability, givesUp) <= 0))
                return false;
            var spend = ManaSpendContext.ForAbilityCost(source);
            var total = ManaCost.Zero;
            var activationSpend = attachment is null ? spend : ManaSpendContext.ForAbilityCost(attachment);
            foreach (var cost in costs.OfType<ManaCostCost>())
                total = total.Combine(cost.CostFor(game.Self, activationSpend));
            foreach (var cost in followUp.OfType<ManaCostCost>())
                total = total.Combine(cost.CostFor(game.Self, spend));
            if (!game.Self.CanPayManaUnderSpendContext(total, spend)) return false;

            var sacrifices = followUp.OfType<ISacrificeChoiceCost>().ToArray();
            if (!followUp.All(cost => IsTap(cost) || cost is ManaCostCost or ISacrificeChoiceCost || cost.CanPay(game.Self)))
                return false;
            if (sacrifices.Length == 0) return true;
            if (sacrifices is not [var sacrifice] || frame.Effect is not EffectDef.CreateCreatureTokens
                { Count: QuantityDef.Fixed amount, BodySize: null } token) return false;
            var payment = SacrificeTradePolicy.LeastValuableFirst(sacrifice.EligiblePermanents(game.Self)
                    .Where(card => card != source && givesUp?.Invoke(card) != true))
                .Take(sacrifice.SacrificeCount).ToArray();
            return payment.Length == sacrifice.SacrificeCount
                && payment.Sum(SacrificeTradePolicy.CostOfGivingUp)
                    < (long)amount.Value * (token.Power + token.Toughness + token.Keywords.Count);
        }

        static bool IsTap(ICost cost) => cost is AdditionalCost { CostType: AdditionalCostType.Tap };
    }

    /// <summary>The creatures attacking the bot that <paramref name="blocker"/> could block if it were untapped before blocks
    /// are declared (CR 509.1a).</summary>
    internal static IEnumerable<Permanent> AttackersItCouldBlock(GameContext game, Permanent blocker)
    {
        if (game.CurrentPhase != StepStateType.DeclareAttackers || game.Combat is not { BlockersDeclared: false } combat) return [];
        var effects = game.Self.Game?.Services.Effects;
        return combat.AttackingCreatures().Where(attacker => combat.AttackOf(attacker)?.Target.DefendingPlayer == game.Self.Id
            && BlockLegality.CanBlockAfterUntap(blocker, attacker, effects));
    }
}
