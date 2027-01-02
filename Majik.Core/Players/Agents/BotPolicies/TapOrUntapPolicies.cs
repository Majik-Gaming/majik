using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TapOrUntapCast() : CastHold(330, 330)
{
    internal override bool Holds(ref CastHoldQuestion cast) => Worth(ref cast) is <= 0;

    internal static int? Worth(ref CastHoldQuestion cast)
    {
        var game = cast.Game;
        var card = cast.Card;
        if (cast.Definition is { Effect: { } effect } spell && TapOrUntapWorth.Affects(effect, 0))
        {
            if (effect is EffectDef.Sequence { Steps: [EffectDef.TapOrUntap, EffectDef.Draw { Count: QuantityDef.Fixed count }] })
            {
                if (count.Value > CastManaDrawPolicy.DrawsLeft(game, game.Self)) return 0;
                if (game.IsOwnMainPhase(game.Self)) return 1;
            }
            var best = 0;
            var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
            foreach (var request in spell.TargetRequests)
                best = Math.Max(best, Best(game, request.Spec, chooser));
            return best;
        }
        return null;
    }

    internal static int Best(GameContext game, TargetSpec spec, TargetChooser chooser)
    {
        var best = 0;
        foreach (var candidate in TargetEvaluator.Candidates(spec, game, chooser))
            if (candidate is Permanent target && !TapOrUntapWorth.Pending(game, target))
                best = Math.Max(best, TapOrUntapWorth.Value(game, target));
        return best;
    }
}

internal sealed class TapOrUntapBeforeAttackers() : CastHold(0, beforeAttackers: 40)
{
    internal static bool MayAct(GameContext game)
    {
        var hand = game.Self.Zones.Hand.CardsView;
        for (var i = 0; i < hand.Count; i++)
            if (IsCombatCast(hand[i])) return true;
        var battlefield = game.Self.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
        {
            if (battlefield[i] is not Permanent { Definition.Faces: [var face] }) continue;
            for (var j = 0; j < face.Abilities.Count; j++)
                if (face.Abilities[j] is ActivatedAbilityDef activation
                    && TapOrUntapWorth.Affects(activation.Effect, 0)) return true;
        }
        return false;
    }

    internal static bool IsCombatCast(ICard card)
    {
        if (card is not Card { Definition.Faces: [var face] }) return false;
        if (TapOrUntapWorth.Affects(face.Spell?.Effect, 0)) return true;
        for (var i = 0; i < face.Abilities.Count; i++)
            if (EntryChoice(face.Abilities[i])) return true;
        return false;
    }

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (TapOrUntapCast.Worth(ref cast) is { } worth) return worth <= 0;
        if (cast.Card is not Permanent { Definition: { } definition } entrant) return true;
        foreach (var ability in (definition.AnnouncedFace(entrant) ?? definition.Faces[0]).Abilities)
            if (EntryChoice(ability) && ability is TriggeredAbilityDef { Targets: [var target] }
                && TapOrUntapCast.Best(cast.Game, target, new TargetChooser(cast.Self, entrant)) > 0) return false;
        return true;
    }

    private static bool EntryChoice(AbilityDef ability) => ability is TriggeredAbilityDef
    {
        When: TriggerDef.EntersSelf or TriggerDef.EntersOrLeavesSelf, If: null,
        Effect: EffectDef.TapOrUntap, Targets.Count: 1,
    };
}

internal sealed class TapOrUntapActivation() : ActivationCheck(350, 350)
{
    internal static bool NamesChoice(IActivatedAbility ability) => Frame(ability) is not null;

    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        Worth(game, ability) is null or > 0;

    internal override bool Urgent(GameContext game, IActivatedAbility ability) =>
        Worth(game, ability) is > 0;

    internal static int? Worth(GameContext game, IActivatedAbility ability) =>
        Frame(ability) is { } frame ? Best(game, (ActivatedAbility)ability, frame) : null;

    private static ActivatedAbilityDef? Frame(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent }
            && TapOrUntapWorth.Affects(frame.Effect, 0) ? frame : null;

    private static int Best(GameContext game, ActivatedAbility ability, ActivatedAbilityDef frame)
    {
        if (ActivationTargetPreview.Single(ability, game, game.Self.Game?.Services.Effects) is not { } request) return 0;
        var source = (Permanent)ability.Source;
        var sacrifices = frame.Costs.Any(cost => cost is CostDef.SacrificeSelf);
        var spent = sacrifices || frame.Costs.Any(cost => cost is CostDef.TapSelf) ? source : null;
        var payment = sacrifices ? SacrificeTradePolicy.CostOfGivingUp(source)
            : frame.Costs.Any(cost => cost is CostDef.Discard) ? 2 : 0;
        // A source that pays by tapping or sacrifice is unavailable to block. Keep it if it is the only ready blocker.
        if (spent is { IsTapped: false } && game.Combat is { BlockersDeclared: false }
            && !game.Self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(other => other != source && !other.IsTapped
                && other.IsEffectivelyCreature()))
            payment = Math.Max(payment, UntapWorth.AttackersItCouldBlock(game, source)
                .Select(attacker => TapOrUntapWorth.BlockingValue(source, attacker)).DefaultIfEmpty().Max());
        var best = 0;
        foreach (var candidate in request.LegalCandidates)
            if (candidate is Permanent target && !TapOrUntapWorth.Pending(game, target))
                best = Math.Max(best, TapOrUntapWorth.Aim(game, frame.Effect, target, 0, spent, ability.Costs) - payment);
        return best;
    }
}

internal sealed class TapOrUntapTargets() : TargetChoice(88, 70, 70, 70)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.MaxTargets != 1 || request.LegalCandidates is not [Permanent, ..]) return null;
        var instruction = request.Effect;
        if (instruction is null && request.SourceIsSpell != false && game.Stack.LatestCastBy(self) is { } casting)
            instruction = TargetEffect.PrintedEffect(casting.Card);
        var (effect, slot) = TargetEffect.InstructionOf(instruction, request, request.PrintedSlot ?? request.RequirementIndex);
        if (!TapOrUntapWorth.Affects(effect, slot)) return null;
        Permanent? best = null;
        var score = int.MinValue;
        foreach (var candidate in request.LegalCandidates.OfType<Permanent>())
        {
            var value = TapOrUntapWorth.Pending(game, candidate) ? 0 : TapOrUntapWorth.Aim(game, effect!, candidate, slot);
            if (value > score)
            {
                best = candidate;
                score = value;
            }
        }
        return best is null || request.MinTargets == 0 && score <= 0 ? [] : [best];
    }
}
