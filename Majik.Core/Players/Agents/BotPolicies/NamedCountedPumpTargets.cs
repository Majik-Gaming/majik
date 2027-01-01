using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Compare the remaining combat with and without each possible named-count pump (CR 509.4, 510).</summary>
internal sealed class NamedCountedPumpTargets() : TargetChoice(86, 69, 69)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (game.CurrentPhase != StepStateType.DeclareBlockers || game.Combat is not { } combat
            || request.MaxTargets != 1 || request.SourceIsSpell == false
            || (request.CopyRetarget?.Card as Card ?? request.DamageForecastSource) is not { } source) return null;

        if (request.Effect is not EffectDef.WhereX
            {
                Amount: QuantityDef.InView { CountsNamedGraveyardCards: true } amount,
                Then: EffectDef.ModifyPt { Who: Affected.Target target } pump,
            } || target.Slot != request.RequirementIndex
            || pump.Power.XMultiplier is not int power || power < 0
            || pump.Toughness.XMultiplier is not int toughness || toughness < 0
            || AmountForecast.For(amount, self, spell: source) is not int size || size <= 0) return null;

        var attackers = combat.AttackingCreatures();
        if (attackers.Count == 0) return null;
        var blocks = new BlockPlan([.. attackers.SelectMany(attacker =>
            combat.BlockersOf(attacker).Select(blocker => new BlockerDeclaration(blocker, attacker)))]);
        var boost = new AttackChange(size * power, size * toughness);
        var best = Score(CombatExchangeForecast.Play(self, attackers, blocks), self);
        Permanent? choice = null;
        foreach (var candidate in request.LegalCandidates)
        {
            if (candidate is not Permanent creature || creature.Controller != self
                || !attackers.Contains(creature) && !blocks.Blockers.Any(block => block.Blocker == creature)) continue;
            var proposed = CombatExchangeForecast.Play(self, attackers, blocks, attackChange: boost, changedCreature: creature);
            var score = Score(proposed, self);
            if (score > best) (choice, best) = (creature, score);
        }
        return choice is null ? null : [choice];
    }

    private static int Score(CombatExchangeForecast.Outcome combat, Player self)
    {
        var worth = 0;
        foreach (var creature in combat.Departures)
            worth += (creature.Controller is { } side && ContextOpponents.AreOpposed(self, side) ? 1 : -1)
                * SacrificeTradePolicy.GiveUpValue(creature);
        foreach (var hit in combat.Hits)
            if (hit.Recipient is Player seat)
                worth += (ContextOpponents.AreOpposed(self, seat) ? 1 : -1) * hit.Amount;
        return worth;
    }
}
