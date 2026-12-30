using Majik.Core.Abilities;
using Majik.Core.CardData;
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
    /// <summary>Whether this is an activation that only returns cards from a graveyard.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Source: Permanent, Definition: ActivatedAbilityDef frame }
        && frame.Effect is EffectDef.ReturnFromGraveyard returns
        && (returns.Who is Affected.Target ? frame.Targets.Count == 1 : IsGroup(returns) && frame.Targets.Count == 0);

    /// <summary>Net value, or null for other abilities. An optional return with no useful target buys nothing.
    /// A sacrifice the player chooses is weighed separately by CreatureSacrificeActivationPolicy.</summary>
    public static int? Gain(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!Judges(ability)) return null;
        var activation = (ActivatedAbility)ability;
        var frame = (ActivatedAbilityDef)activation.Definition!;
        var effect = (EffectDef.ReturnFromGraveyard)frame.Effect;
        var gains = IsGroup(effect) ? GroupGain(effect, (Permanent)activation.Source, game) : TargetGain(activation, effect, game);
        return gains - frame.Costs.Sum(cost => cost.PointsGivenUp((Permanent)activation.Source));
    }

    /// <summary>The useful public returns this attack currently offers (CR 508.3a, 603.3d).</summary>
    public static IReadOnlyList<(ICard Card, int Value)> AttackOffers(Permanent attacker)
    {
        if (attacker.Controller is not { Game: { } game } you) return [];
        var triggers = game.Services.Triggers.CombatForecastTriggers;
        GameContext? context = null;
        List<(ICard Card, int Value)>? offers = null;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (!ReferenceEquals(trigger.Source, attacker) || trigger.Definition is not { HasLiveAttackReturn: true } frame
                || !trigger.IsActiveFace() || !attacker.EffectiveAbilities.Contains(trigger)) continue;
            context ??= new GameContext(you, game.Players, you, game.TurnNumber, game.CurrentStep, game.Services.Stack);
            var targets = TargetEvaluator.Candidates(frame.Targets[0], context, new TargetChooser(you, attacker)
                { SourceObject = attacker.Ref });
            var effect = (EffectDef.ReturnFromGraveyard)frame.Effect;
            foreach (var target in targets)
                if (target is ICard card && Value(effect, card, you) is > 0 and var value)
                    (offers ??= []).Add((card, value));
        }
        return offers ?? (IReadOnlyList<(ICard Card, int Value)>)[];
    }

    /// <summary>Credit the strongest eligible card still available to this attack plan once.</summary>
    public static int ReserveBest(IReadOnlyList<(ICard Card, int Value)> offers, ref HashSet<ICard>? reserved,
        int mustBeat = 0)
    {
        ICard? card = null;
        var score = mustBeat;
        for (var i = 0; i < offers.Count; i++)
        {
            var offer = offers[i];
            if (offer.Value <= score || reserved?.Contains(offer.Card) == true) continue;
            (card, score) = offer;
        }
        if (card is null) return 0;
        (reserved ??= new HashSet<ICard>(ReferenceEqualityComparer.Instance)).Add(card);
        return score;
    }

    private static readonly EffectDef.ReturnFromGraveyard ReanimationTarget =
        new(new Affected.Target(0), new ReturnTo.Battlefield());

    /// <summary>Find the return that acts on this target, including one beside a targetless instruction.</summary>
    public static EffectDef.ReturnFromGraveyard? ForTarget(TargetRequest request)
    {
        if (request.Effect is EffectDef.ReturnFromGraveyard back) return back;
        if (request.Effect is EffectDef.ReanimateAndAttach reanimate
            && request.RequirementIndex == (reanimate.TargetSlot ?? 0)) return ReanimationTarget;
        if (request.Effect is EffectDef.Sequence sequence)
            for (var slot = 0; slot < sequence.Steps.Count; slot++)
                if (sequence.Steps[slot] is EffectDef.ReturnFromGraveyard { Who: Affected.Target target } step
                    && target.Slot == request.RequirementIndex) return step;
        return null;
    }

    internal static bool AllowAttack(Permanent attacker, bool losing, ref HashSet<ICard>? reserved)
    {
        var offers = AttackOffers(attacker);
        if (offers.Count == 0) return !losing;
        var cost = losing ? CreatureSacrificeActivationPolicy.PointsPerCard + SacrificeTradePolicy.CardValue(attacker) : 0;
        return ReserveBest(offers, ref reserved, cost) > 0 || !losing;
    }

    /// <summary>A card is useful even at mana value zero. A second legend on the battlefield will not stay (CR 704.5j), and
    /// one whose entry could only cost its controller buys nothing there (<see cref="EntryReturnPolicy"/>).</summary>
    public static int Value(EffectDef.ReturnFromGraveyard effect, object candidate, Player self) =>
        candidate is ICard card && (effect.To is not ReturnTo.Battlefield || !LegendRulePolicy.WouldBeASecond(card, self)
                && (self.Game is not { } game || EntryReturnPolicy.WorthEntry(card, self, game.Players)))
            ? CreatureSacrificeActivationPolicy.PointsPerCard + SacrificeTradePolicy.CardValue(card) : 0;

    /// <summary>The value of the legal target for the side that will actually receive it (CR 400.3, 110.2a).</summary>
    public static int TargetValue(EffectDef.ReturnFromGraveyard effect, object candidate, Player self)
    {
        if (candidate is not ICard { Owner: { } owner } card) return 0;
        var recipient = effect.To is ReturnTo.Battlefield { UnderOwnersControl: false } ? self : owner;
        if (effect.To is ReturnTo.Battlefield && Services.ZoneService.EntryIsProhibited(card, recipient)) return 0;
        var value = Value(effect, card, recipient);
        return ContextOpponents.AreOpposed(self, recipient) ? -value : value;
    }

    /// <summary>Both bots hold a simple group return with no useful result for their side, and an "up to" return with
    /// nothing to name whose other instructions are worth nothing alone ("then discard a card").</summary>
    public static bool HoldsSpell(SpellDefinition spell, ICard source, GameContext game)
    {
        return spell.Effect is EffectDef.ReturnFromGraveyard returns && IsGroup(returns)
            && GroupGain(returns, source, game) <= 0
            || spell is { Effect: EffectDef.Instructions { Steps: [EffectDef.ReturnFromGraveyard { Who: Affected.Target } first, ..] } joined,
                    TargetRequests: [{ MinTargets: 0 } request], Modes.Count: 0 }
                && SequenceWorth.Supports(joined)
                && !TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(game.Self, source, SourceIsSpell: true))
                    .Any(card => TargetValue(first, card, game.Self) > 0)
                && SequenceWorth.Of(joined, game, source, null) <= 0;
    }

    private static bool IsGroup(EffectDef.ReturnFromGraveyard returns) =>
        returns.Who is Affected.YourGraveyardCards or Affected.AllGraveyardCards;

    private static int TargetGain(ActivatedAbility activation, EffectDef.ReturnFromGraveyard returns, GameContext game)
    {
        var request = ActivationTargetPreview.Single(activation, game, game.Self.Game?.Services.Effects)!;
        if (request.MaxTargets == 1)
            return request.LegalCandidates.Select(c => TargetValue(returns, c, game.Self)).DefaultIfEmpty().Max();
        return request.LegalCandidates.Select(c => TargetValue(returns, c, game.Self)).OrderDescending()
            .Take(request.MaxTargets).Sum();
    }

    private static int GroupGain(EffectDef.ReturnFromGraveyard returns, ICard source, GameContext game)
    {
        var self = game.Self;
        var context = new EffectContext(ResolutionContext.For(self, null, game, null), source);
        var gain = 0;
        foreach (var candidate in returns.Who.Resolve(context))
        {
            gain += TargetValue(returns, candidate, self);
        }
        return gain;
    }
}
