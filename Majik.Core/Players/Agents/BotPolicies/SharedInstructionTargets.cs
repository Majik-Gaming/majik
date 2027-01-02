using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SharedInstructionTargets() : TargetChoice(85, 65, 65)
{
    // More than a change is worth on any one permanent.
    private const int MattersNow = 1000;

    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.Intent.HasAny(BotIntent.Bounce) && request.CopyRetarget is null
            && (request.Effect ?? (request.DamageForecastSource is { } announced ? TargetEffect.PrintedEffect(announced) : null))
                is not EffectDef.ReturnToOwnersHand { ReturnsOneTarget: true }
            && TargetEffect.PlayerInstruction(game, request).Effect is EffectDef.ReturnToOwnersHand returned)
        {
            if (returned.Who is Affected.TargetGroup)
            {
                if (request.LaterRelated is { } later && BounceWorth.Pair(game, request.LegalCandidates,
                        later.LegalCandidates).Target is { } first) return [first];
                if (request.EarlierPicks is [var earlier] && request.LegalCandidates.OfType<Permanent>()
                        .MaxBy(card => ReferenceEquals(card, earlier) ? 0 : BounceWorth.Card(card, game)) is { } second)
                    return [second];
            }
            if (returned.YourHand || returned.WithAuras is not null || returned.Who is Affected.ControlledByTarget
                || returned.Who is Affected.Target { JoinedSource: not null } || request.MaxTargets > 1 && !request.ReadsAnnouncedX)
            {
                var candidates = request.LegalCandidates;
                if (request.MaxTargets == int.MaxValue && request.DamageForecastSource is { } casting
                    && ReturnSacrificeTrade.Fodder(casting, game) is { } fodder)
                    candidates = [.. candidates.Where(candidate => !ReferenceEquals(candidate, fodder))];
                return BounceWorth.Pick(returned, game, candidates, request.MinTargets, request.MaxTargets,
                    request.DamageForecastSource as Permanent).Picks;
            }
        }
        if (request is { MaxTargets: 1, SourceIsSpell: true, CopyRetarget: null, LegalCandidates: [Permanent, ..],
                DamageForecastSource: Permanent { Definition.Faces: [var aura] } source }
            && ReturnAuraTargets.Of(aura) is { } hosted)
            return BounceWorth.Pick(hosted, game, request.LegalCandidates, request.MinTargets, 1, source).Picks;
        if (request.RequirementCount == 2 && JoinedTargetWorth.Pick(game, request) is { } picks) return picks;
        if (request.MaxTargets > 1 && request.LegalCandidates is [Permanent, ..]
            && TargetEffect.PlayerInstruction(game, request).Effect is EffectDef.Instructions spread
            && spread.Steps.Any(step => step is EffectDef.CreateRole { Host: Affected.Target { Distributive: true } }))
            return [.. request.LegalCandidates.OfType<Permanent>()
                .Select(candidate => (Candidate: candidate, Worth: spread.InstructionTargetValue(game, candidate) ?? 0))
                .OrderByDescending(pick => pick.Worth).Take(request.MaxTargets)
                .Where((pick, position) => position < request.MinTargets || pick.Worth > 0).Select(pick => pick.Candidate)];
        if (request is { MinTargets: 0, MaxTargets: > 1, LegalCandidates: [Permanent, ..] }
            && TargetEffect.PlayerInstruction(game, request).Effect is { } printedTap
            && SequenceWorth.TapParagraph(printedTap, out var tap, out _))
            return [.. request.LegalCandidates.OfType<Permanent>()
                .Select(candidate => (Candidate: candidate, Worth: SequenceWorth.TapValue(tap, game, candidate)))
                .Where(pick => pick.Worth > 0).OrderByDescending(pick => pick.Worth).Take(request.MaxTargets)
                .Select(pick => pick.Candidate)];
        // A spell's request doesn't carry its effect, so a changed color is read from the card being cast.
        if (request.LegalCandidates.Count > 0
            && TargetEffect.PlayerInstruction(game, request).Effect is EffectDef.ChangeColors recolor)
        {
            var (targets, _) = ColorChangeWorth.BestTargets(game, recolor, request.LegalCandidates, request.MaxTargets);
            if (targets.Count >= request.MinTargets) return targets;
        }
        if (request.MaxTargets != 1) return null;
        if (request.MinTargets == 0 && request.CopyRetarget is null
            && PickOptionalCounterBesideHandReveal(game, self, request) is { } counters) return counters;
        var (effect, _) = TargetEffect.InstructionOf(request.Effect, request, request.RequirementIndex);
        if (request.Effect is EffectDef.Instructions { HasInstructionValue: true } joined) effect = joined;
        else if (request.Effect is null && request.LegalCandidates is [Permanent, ..]
            && TargetEffect.PlayerInstruction(game, request).Effect is { } printedEffect
            && (printedEffect is EffectDef.CreateRole
                || printedEffect is EffectDef.Instructions bound && InstructionWorth.JudgesBoundTarget(bound)))
            effect = printedEffect;
        else if (RoleOfItsOwn(game, request) is { } role) effect = role;
        else if (request.LegalCandidates is [Player, ..] && effect is null or EffectDef.Sequence)
        {
            var (printed, slot) = TargetEffect.PlayerInstruction(game, request);
            effect = request.RequirementCount == 1 && printed is EffectDef.Instructions
                { HasNamedDiscard: true, HasInstructionValue: true }
                || printed is EffectDef.PlayerSacrifices { Who: Drawers.Target sacrificing } && sacrificing.Slot == slot
                || printed is EffectDef.Instructions { HasInstructionValue: true } sacrifice
                    && HoldLosingSacrifice.HasEdict(sacrifice)
                ? printed : LifeGainRiderPolicy.InstructionFor(printed, slot) ?? effect;
        }
        // CR 205.1b, 613.4b: a noncreature artifact gains a body without replacing a larger one.
        if (effect is EffectDef.BecomeForm { ArtifactCreature: true, SaysBaseSize: true, Who: Affected.Target }
            && request.LegalCandidates.OfType<Permanent>().FirstOrDefault(p => p.Controller == self
                && !p.IsEffectivelyCreature()) is { } artifact) return [artifact];
        if (effect is EffectDef.BecomeForm { SizeTargetSlot: 0, Subject: null }
            && request.LegalCandidates.OfType<Permanent>().MaxBy(p => p.GetEffectivePower()) is { } largest)
            return [largest];
        if (effect is EffectDef.GainLife { Who: Drawers.Target, Amount: QuantityDef.X }
            && request.LegalCandidates.Contains(self)) return [self];
        if (effect is not (EffectDef.LoseLife { Who: LifeLosers.Target } or EffectDef.Regenerate
                or EffectDef.PlayersDiscard { Who: Drawers.Target, UnlessKind: null }
                or EffectDef.PlayerSacrifices { Who: Drawers.Target }
                or EffectDef.Mill { Who: Drawers.Target }
                or EffectDef.GainLife { Who: Drawers.Target }
                or EffectDef.RestrictCombat { HasInstructionValue: true } or EffectDef.PutIntoLibrary
                or EffectDef.GraveyardToLibraryBottom or EffectDef.ReorderLibraryTop { Owner: Drawers.Target }
                or EffectDef.CounterSpell { HasInstructionValue: true }
                or EffectDef.CreateRole
                or EffectDef.ChangeColors
                or EffectDef.Instructions { HasInstructionValue: true }))
            return null;

        // CR 514.2: for what ends at cleanup, prefer a creature the change helps now or one the shrink kills.
        var brief = OrderedSteps.TurnChangeOf(effect);
        object? best = null;
        var bestValue = int.MinValue;
        foreach (var candidate in request.LegalCandidates)
        {
            if (effect.InstructionTargetValue(game, candidate) is not { } value) continue;
            if (brief is not null && value > 0 && candidate is Permanent permanent
                && TurnChangePolicy.ServesNow(brief, permanent, game)) value += MattersNow;
            if (!InstructionWorth.Prefers(candidate, value, best, bestValue, effect)) continue;
            best = candidate;
            bestValue = value;
        }
        if (request.MinTargets == 0 && bestValue <= (effect is EffectDef.Instructions optional
                ? SequenceWorth.Of(optional, game, null, null) : 0)) return [];
        return best is null || bestValue == 0 && effect is EffectDef.Regenerate or EffectDef.RestrictCombat ? null : [best];
    }

    // A target that only the Role names is chosen for the Role, whatever the other instructions do (CR 601.2c).
    private static EffectDef.CreateRole? RoleOfItsOwn(GameContext game, TargetRequest request)
    {
        if (request.LegalCandidates is not [Permanent, ..]) return null;
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is not EffectDef.Instructions joined) return null;
        EffectDef.CreateRole? found = null;
        foreach (var step in joined.Steps)
        {
            if (step is EffectDef.CreateRole { Host: Affected.Target { Distributive: false } target } role && target.Slot == slot)
                found = role;
            else if (JoinedTargets.Slot(step) == slot) return null;
        }
        return found;
    }

    private static IReadOnlyList<object>? PickOptionalCounterBesideHandReveal(GameContext game, Player self, TargetRequest request)
    {
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is not EffectDef.Sequence sequence || !sequence.Steps.Any(step => step is EffectDef.ChooseFromRevealedHand)
            || sequence.Steps.OfType<EffectDef.PutCounters>().FirstOrDefault(step =>
                step.Who is Affected.Target { JoinedSource: null } target && target.Slot == slot) is not { } counters)
            return null;

        Permanent? best = null;
        var worth = 0;
        foreach (var permanent in request.LegalCandidates.OfType<Permanent>())
        {
            var value = CounterPlacementWorth.Project(permanent, self, counters);
            if (value <= worth) continue;
            worth = value;
            best = permanent;
        }
        return best is null ? [] : [best];
    }
}
