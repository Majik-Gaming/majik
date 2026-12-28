using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Targeting;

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

    internal static bool ForecastsAttack(TriggeredAbilityDef frame) => frame is
    {
        If: null, When: TriggerDef.AttacksSelf { While: null },
        Effect: EffectDef.ReturnFromGraveyard { Who: Affected.Target, To: ReturnTo.Battlefield },
        Targets: [{ Filter: GraveyardManaValueSelector
            { Maximum: QuantityDef.SourcePower or QuantityDef.ModifiedCreatures } }],
    };

    /// <summary>The best public return an attack by this creature would offer at its current bound (CR 508.3a, 603.3d).</summary>
    public static int AttackGain(Permanent attacker)
    {
        if (attacker.Controller is not { Game: { } game } you) return 0;
        var triggers = game.Services.Triggers.CombatForecastTriggers;
        GameContext? context = null;
        var best = 0;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (!ReferenceEquals(trigger.Source, attacker) || trigger.Definition is not { } frame || !ForecastsAttack(frame)
                || !trigger.IsActiveFace() || !attacker.EffectiveAbilities.Contains(trigger)) continue;
            context ??= new GameContext(you, game.Players, you, game.TurnNumber, game.CurrentStep, game.Services.Stack);
            var targets = TargetEvaluator.Candidates(frame.Targets[0], context, new TargetChooser(you, attacker)
                { SourceObject = attacker.Ref });
            var effect = (EffectDef.ReturnFromGraveyard)frame.Effect;
            foreach (var target in targets)
                best = Math.Max(best, Value(effect, target, you));
        }
        return best;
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

    internal static bool CoversAttacker(Permanent attacker)
    {
        var gain = AttackGain(attacker);
        return gain > 0 && gain > CreatureSacrificeActivationPolicy.PointsPerCard + SacrificeTradePolicy.CardValue(attacker);
    }

    /// <summary>A card is useful even at mana value zero. A second legend on the battlefield will not stay (CR 704.5j), and
    /// one whose entry could only cost its controller buys nothing there (<see cref="EntryReturnPolicy"/>).</summary>
    public static int Value(EffectDef.ReturnFromGraveyard effect, object candidate, Player self) =>
        candidate is ICard card && (effect.To is not ReturnTo.Battlefield || !LegendRulePolicy.WouldBeASecond(card, self)
                && (self.Game is not { } game || EntryReturnPolicy.WorthEntry(card, self, game.Players)))
            ? CreatureSacrificeActivationPolicy.PointsPerCard + SacrificeTradePolicy.CardValue(card) : 0;
}
