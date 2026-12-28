using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Services;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots weigh the same cards when offering a return and when choosing its targets (CR 602.2b).
/// Only the legal graveyard candidates are known, even for a return to the library.</summary>
public static class GraveyardReturnPolicy
{
    /// <summary>Whether this is an activation that only returns targeted cards.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Source: Permanent, Definition: ActivatedAbilityDef
            { Effect: EffectDef.ReturnFromGraveyard { Who: Affected.Target }, Targets.Count: 1 } };

    /// <summary>Net value, or null for other abilities. An optional return with no useful target buys nothing.
    /// A sacrifice the player chooses is weighed separately by CreatureSacrificeActivationPolicy.</summary>
    public static int? Gain(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!Judges(ability)) return null;
        var activation = (ActivatedAbility)ability;
        var frame = (ActivatedAbilityDef)activation.Definition!;
        var effect = (EffectDef.ReturnFromGraveyard)frame.Effect;
        var request = ActivationTargetPreview.Single(activation, game, game.Self.Game?.Services.Effects)!;
        var gains = request.LegalCandidates.Select(c => Value(effect, c, game.Self)).OrderDescending()
            .Take(request.MaxTargets).Sum();
        return gains - frame.Costs.Sum(cost => cost.PointsGivenUp((Permanent)activation.Source));
    }

    /// <summary>Both bots hold a simple group return with no useful result for their side.</summary>
    public static bool HoldsSpell(SpellDefinition spell, ICard source, GameContext game)
    {
        if (spell.Effect is not EffectDef.ReturnFromGraveyard
            { Who: Affected.YourGraveyardCards or Affected.AllGraveyardCards } returns) return false;
        return GroupGain(returns, source, game) <= 0;
    }

    private static int GroupGain(EffectDef.ReturnFromGraveyard returns, ICard source, GameContext game)
    {
        var self = game.Self;
        var context = new EffectContext(ResolutionContext.For(self, null, game, null), source);
        var gain = 0;
        foreach (var candidate in returns.Who.Resolve(context))
        {
            if (candidate is not Card card) continue;
            var recipient = returns.To is ReturnTo.Battlefield { UnderOwnersControl: false } ? self : card.Owner!;
            if (returns.To is ReturnTo.Battlefield && ZoneService.EntryIsProhibited(card, recipient)) continue;
            var value = Value(returns, card, recipient);
            gain += self.Game?.AreOpponents(self.Id, recipient.Id) == true ? -value : value;
        }
        return gain;
    }

    /// <summary>Find the return that acts on this target, including one beside a targetless instruction.</summary>
    public static EffectDef.ReturnFromGraveyard? ForTarget(TargetRequest request)
    {
        if (request.Effect is EffectDef.ReturnFromGraveyard back) return back;
        if (request.Effect is EffectDef.Sequence sequence)
            for (var slot = 0; slot < sequence.Steps.Count; slot++)
                if (sequence.Steps[slot] is EffectDef.ReturnFromGraveyard { Who: Affected.Target target } step
                    && target.Slot == request.RequirementIndex) return step;
        return null;
    }

    /// <summary>A card is useful even at mana value zero. A second legend on the battlefield will not stay (CR 704.5j), and
    /// one whose entry could only cost its controller buys nothing there (<see cref="EntryReturnPolicy"/>).</summary>
    public static int Value(EffectDef.ReturnFromGraveyard effect, object candidate, Player self) =>
        candidate is ICard card && (effect.To is not ReturnTo.Battlefield || !LegendRulePolicy.WouldBeASecond(card, self)
                && (self.Game is not { } game || EntryReturnPolicy.WorthEntry(card, self, game.Players)))
            ? CreatureSacrificeActivationPolicy.PointsPerCard + SacrificeTradePolicy.CardValue(card) : 0;
}
