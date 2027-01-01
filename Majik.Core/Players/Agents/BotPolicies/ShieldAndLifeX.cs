using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 107.3, 601.2b, 602.2b: size protection from the same payment search used by the game, then
/// spend only the points a shield needs, or take the full positive life gain.</summary>
internal sealed class ShieldAndLifeX() : XChoice(11, 11)
{
    internal static bool Applies(SpellDefinition definition) =>
        definition.XInManaCost && (ReadsX(definition.Effect)
            || definition.Effect is EffectDef.Modal { Min: 1, Max: 1 } modal && modal.Modes.All(mode => ReadsX(mode.Effect)));

    internal static bool Applies(ActivatedAbility ability) =>
        ability.Definition is ActivatedAbilityDef { Effect: EffectDef.PreventDamage
            { Recipient: Affected.Target, Amount: QuantityDef.X } }
        && ability.TargetRequests is [_];

    private static bool ReadsX(EffectDef? effect) =>
        effect is EffectDef.PreventDamage { Recipient: Affected.Target, Amount: QuantityDef.X }
            or EffectDef.GainLife { Who: Drawers.Target, Amount: QuantityDef.X };

    internal static int Largest(GameContext game, ICard source, SpellDefinition definition,
        IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost>? additional = null, int? fixedX = null) =>
        AimedByXPolicy.FindX(game, source, definition, alternative, additional, fixedX, static x => x > 0) ?? 0;

    internal static (int Value, object? Aim, int X) ForActivation(GameContext game, ActivatedAbility ability,
        Func<Permanent, bool>? givesUp = null)
    {
        if (!DamageShieldWorth.DamageIsComing(game)
            || ability.Definition is not ActivatedAbilityDef { Effect: EffectDef.PreventDamage shield }) return default;
        var layers = game.Self.Game?.Services.Effects;
        var largest = game.SuggestedActivationX ?? ActivationTargetPreview.LargestX(ability, game, layers) ?? 0;
        if (largest <= 0 || ActivationTargetPreview.Single(ability, game, layers) is not { } target) return default;
        var candidates = givesUp is null ? target.LegalCandidates
            : target.LegalCandidates.Where(candidate => candidate is not Permanent permanent || !givesUp(permanent)).ToArray();
        return DamageShieldWorth.BestX(game, shield, candidates, largest);
    }

    internal override int? Choose(in XQuestion question)
    {
        if (question.Activation is { } ability)
            return Applies(ability) ? ForActivation(question.Game, ability).X : null;
        if (question.Definition is not { } definition || !Applies(definition)) return null;

        var game = question.Game;
        var card = question.Source;
        var cast = game.Stack.FindCast(card);
        definition = cast?.Definition ?? definition;
        var largest = Largest(game, card, definition, question.Alternative);
        if (largest <= 0) return 0;

        var chosen = definition.Effect is EffectDef.Modal && cast?.Modes is [var mode]
            ? definition.OfMode(mode) : definition;
        if (chosen.Effect is EffectDef.GainLife)
            return BenefitsSelf(game, card, chosen, largest) ? largest : 0;
        if (chosen.Effect is not EffectDef.PreventDamage shield || chosen.TargetRequests is not [var request])
            return largest;
        if (!DamageShieldWorth.DamageIsComing(game)) return 0;

        var candidates = TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(game.Self, card, SourceIsSpell: true));
        var useful = DamageShieldWorth.BestX(game, shield, candidates, largest).X;
        if (useful == 0 || useful == largest) return useful;
        // An effect can restrict this cast's announcement even when the mana would pay it (CR 601.2e).
        return AimedByXPolicy.FindX(game, card, definition, question.Alternative, null, null,
            static _ => true, highest: largest, startingAt: useful) ?? largest;
    }

    internal static bool BenefitsSelf(GameContext game, ICard source, SpellDefinition definition, int x, int minimumGain = 1) =>
        x > 0 && game.Self.PreviewLifeGain(x) >= minimumGain && definition.TargetRequests is [var request]
        && TargetEvaluator.StillLegal(request.Spec, game.Self, game, new TargetChooser(game.Self, source, SourceIsSpell: true, X: x));
}
