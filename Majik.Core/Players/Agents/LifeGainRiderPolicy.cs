using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>CR 614.6, 704.5a. Judge the recipient of a life gain using the standing replacements.
/// Apply the same forecast at cast, activation, target and resolution decisions.</summary>
internal static class LifeGainRiderPolicy
{
    internal static bool JudgesProhibition(IActivatedAbility ability) =>
        ability is ActivatedAbility
        {
            Definition: ActivatedAbilityDef
            {
                Effect: EffectDef.TurnProhibition { Action: ProhibitedAction.GainLife, Scope: ProhibitionScope.Opponents },
            },
        };

    // CR 117.4, 119.7. An activation resolves before the pending gain; only a public, mandatory
    // fixed gain by opponents is worth stopping, whoever controls it. Respect existing prohibitions and replacements.
    internal static int? GainPreventedBy(IActivatedAbility ability, GameContext game)
    {
        if (!JudgesProhibition(ability)) return null;

        return game.Stack.Top switch
        {
            TriggeredAbility { Definition: { Optional: false, If: null, Effect: EffectDef.GainLife { Amount: QuantityDef.Fixed } gain }, Source: ICard source } trigger =>
                Prevented(gain, new LibraryTakeProbe(trigger.Controller, source, X: 0, game,
                    [.. trigger.ChosenTargets.SelectMany(slot => slot).OfType<Player>()]) { TriggeringPlayer = trigger.TriggeringPlayer }),
            Majik.Core.Spells.Spell { Program.Origin.Face.Spell.Effect: EffectDef.GainLife { Amount: QuantityDef.Fixed } gain } spell =>
                Prevented(gain, new LibraryTakeProbe(spell.Controller, spell.Card, X: 0, game, [.. spell.ChosenTargets.OfType<Player>()])),
            _ => 0,
        };

        int Prevented(EffectDef.GainLife gain, LibraryTakeProbe probe) => game.AllPlayers
            .Where(player => ContextOpponents.AreOpposed(game.Self, player))
            .Sum(player => Math.Max(0, gain.LifeChange(probe, player)));
    }

    internal static OptionalTriggerPrompt? Offer(EffectDef.GainLife gain, EffectContext context, OptionalTriggerPrompt prompt)
    {
        var amount = Math.Max(0, gain.Amount.Evaluate(context));
        var recipient = context.Controller;
        if (!LifePayment.CanGain(recipient, amount)) return null;
        return recipient.PreviewLifeGain(amount) < 0 ? prompt with { Intent = BotIntent.BenefitsOpponent } : prompt;
    }

    internal static bool Includes(Drawers.Each group, Player controller, Player player) =>
        group.Group == DamagedPlayers.Each || ContextOpponents.AreOpposed(controller, player);

    internal static int Worth(Player self, Player recipient, int amount)
    {
        var change = recipient.PreviewLifeGain(amount);
        if (change < 0) return LifeLossWorth.For(self, recipient, -change);
        return ContextOpponents.AreOpposed(self, recipient) ? -change : change;
    }

    internal static int GroupWorth(GameContext game, Player self, Drawers.Each group, int amount)
    {
        var worth = 0;
        foreach (var player in game.AllPlayers)
            if (Includes(group, self, player)) worth += Worth(self, player, amount);
        return worth;
    }

    internal static int ManaPrice(EffectDef effect, IActivatedAbility ability, Player self) =>
        effect is EffectDef.GainLife { Who: Drawers.Target or Drawers.Each } && !LifeLossRule.IsLow(self)
            ? ability.Costs.OfType<ManaCostCost>().Sum(cost => cost.CostFor(self).CheapestTotal)
            : 0;

    internal static EffectDef.GainLife? InstructionFor(EffectDef? effect, int slot)
    {
        if (effect is EffectDef.GainLife { Who: Drawers.Target target } gain && target.Slot == slot) return gain;
        if (effect is EffectDef.Sequence sequence)
            foreach (var step in sequence.Steps)
                if (InstructionFor(step, slot) is { } found) return found;
        return null;
    }

    internal static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (request.MinTargets != 1 || request.MaxTargets != 1 || request.LegalCandidates is not [Permanent, ..]) return null;
        var (instruction, slot) = TargetEffect.PlayerInstruction(game, request);
        // CR 608.2h: the target supplies the amount, while the caster gains the life.
        if (instruction is EffectDef.GainLife { Who: null or Drawers.You, Amount: QuantityDef.TargetPower body }
            && body.Slot == slot)
        {
            // Any creature will do, its own too: one whose ward would counter the spell gives nothing (CR 702.21a).
            var best = WardPricePolicy.WithinReach(game, request.LegalCandidates).OfType<Permanent>()
                .MaxBy(target => game.Self.PreviewLifeGain(Math.Max(0, body.ForecastOnTarget(target) ?? 0)));
            return best is null ? null : [best];
        }
        if (game.Self.Replacements?.Has<LifeGainIntent>() != true) return null;
        return TargetGain(instruction, slot) is { } gain
            && WinningTarget(game.Self, request.LegalCandidates, gain) is { } winner ? [winner] : null;
    }

    internal static bool HasWinningTarget(EffectDef effect, int slot, TargetSpec spec, TargetChooser chooser, GameContext game) =>
        spec is { Min: 1, Max: 1 } && game.Self.Replacements?.Has<LifeGainIntent>() == true
        && TargetGain(effect, slot) is { } gain
        && WinningTarget(game.Self, TargetEvaluator.Candidates(spec, game, chooser), gain) is not null;

    private static QuantityDef? TargetGain(EffectDef? effect, int slot) =>
        effect is EffectDef.ThenForTargetController { ForCaster: false, Rider: EffectDef.GainLife { Who: null or Drawers.You } gain } rider
        && rider.Slot == slot ? gain.Amount : null;

    private static Permanent? WinningTarget(Player self, IEnumerable<object> candidates, QuantityDef gain)
    {
        foreach (var candidate in candidates)
        {
            if (candidate is not Permanent { IsPresentOnBattlefield: true, Controller: { LifeTotal: > 0 } other } target
                || !ContextOpponents.AreOpposed(self, other)
                || (gain.Printed ?? gain.ForecastOnTarget(target)) is not int amount || amount <= 0
                || other.PreviewLifeGain(amount) > -other.LifeTotal) continue;
            // CR 608.2c. The first instruction might remove the very source used in this forecast.
            if (other.Replacements?.Registered<LifeGainIntent>().Any(effect =>
                    effect is IReplacementSource source && ReferenceEquals(source.Source, target)) == true) continue;
            return target;
        }
        return null;
    }
}
