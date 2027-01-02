using System.Collections.Immutable;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Game.Casting;

/// <summary>CR 601.2b–h: the target requirements and the price must both admit the same announced X.</summary>
internal static class ComparisonCastX
{
    internal static bool Applies(SpellDefinition definition) =>
        definition.HasVariableX && (definition.TargetRequests.Any(request => request.XComparison.HasValue)
            || definition.Modes.Count == 0 && definition.TargetRequests is [var request] && CountsX(request));

    internal static bool CountsX(TargetRequest request) =>
        request.CountIsX || request.MaximumQuantity == Definitions.QuantityDef.AnnouncedX;

    internal static ImmutableArray<TargetXOptions.Range> Payable(
        CastProposal proposal, CastDryContext context, int? fixedX = null, bool skipMana = false,
        Func<object, bool>? worthwhile = null, bool forBot = false)
    {
        var (card, caster, definition, alternative) =
            (proposal.Card, proposal.Caster, proposal.Definition, proposal.Alternative);
        var game = context.Game;
        var requests = ModalTargetLayout.ChosenRequirements(definition.Modes.Count, definition.TargetRequests,
            proposal.Modes).Requests;
        var chooser = new TargetChooser(caster, card, SourceIsSpell: true);
        var single = requests is [{ DistinctFromRequest: null, ControlledByRequest: null } slot]
            && (slot.XComparison.HasValue || CountsX(slot))
            && (definition.Modes.Count == 0 || proposal.Modes.Count > 0) ? slot : null;

        bool Legal(int x) => CheckLegality.WhyCantCast(proposal with { X = x }) is null;
        bool CanPay(int x)
        {
            var trial = proposal with { X = x };
            Func<Player, bool>? helper = forBot && Assist.Has(card)
                ? seat => AssistPolicy.CanCountOn(seat, trial, game) : null;
            if (!PaysForAWorthwhileTarget(trial, x, helper)) return false;
            if (!trial.Additional.Any(cost => cost is IChooseCostOption option && option.ChosenOption is null))
                return ActivateManaAbilities.CanPayOption(trial, context, skipMana, helper);
            var choices = trial.Additional.OfType<IChooseCostOption>().ToArray();
            return SacrificeCostPrompt.PayableOptions(choices, 0, caster, card,
                () => ActivateManaAbilities.CanPayOption(trial, context, skipMana, helper)).Any();
        }

        // CR 601.2c, 601.2f: a target can change the price, so the cheapest one may not be one the player wants.
        bool PaysForAWorthwhileTarget(CastProposal trial, int x, Func<Player, bool>? helper)
        {
            if (single is null || worthwhile is null || x == 0 && CountsX(single) || card is not Cards.Card priced
                || !TargetPricedCost.AnyReadsTargets(priced, caster, game)) return true;
            var slot = single.CountIsX ? single.BindExact(x) : single;
            var wanted = TargetEvaluator.Candidates(slot.Spec, game, chooser with { X = x }).Where(worthwhile).ToArray();
            return TargetPricedCost.For(trial, game, [slot], () => DetermineTotalCost.TotalOf(trial, game, context.Face),
                    total => ActivateManaAbilities.CanPay(trial, context, total, useHelper: helper))
                is not { } prices || prices.Offered([], slot, wanted).Count > 0;
        }

        var price = CostReduction.TotalCost(card, caster, game.AllPlayers, alternative, proposal.Additional,
            activePlayer: game.ActivePlayer);
        fixedX ??= proposal.FixedX ?? (alternative as IAlternativeCostWithX)?.X;
        if (!SpellX.IsAnnounced(definition, price)) fixedX ??= SpellX.Unannounced(definition, card, alternative) ?? 0;
        if (fixedX is { } fixedValue)
            return HasTargets(fixedValue) && Legal(fixedValue) && CanPay(fixedValue) ? [new(fixedValue, fixedValue)] : [];

        var ranges = single is null ? AllBreaks()
            : TargetXOptions.ForSlot(single, game, chooser, minimum: worthwhile is not null && CountsX(single) ? 1 : 0,
                use: worthwhile);
        var discounts = CostReduction.DiscountThresholds(card, caster, game).ToArray();
        var rules = Rules.CastingRestrictions.HighestRestrictedManaValue;
        var result = ImmutableArray.CreateBuilder<TargetXOptions.Range>();
        foreach (var range in ranges)
        {
            // Leave headroom for each X symbol and the fixed price when quoting a high threshold.
            var high = Math.Min(range.Max, (int.MaxValue - price.CheapestTotal) / Math.Max(1, price.XSymbols));
            if (range.Min > high) continue;
            var end = (long)high + 1;
            var cuts = discounts.Where(x => x > range.Min && x <= high).Select(x => (long)x)
                .Append(end).Order();
            var start = range.Min;
            foreach (var next in cuts)
            {
                for (; start < next && start <= rules; start++)
                    if ((single is not null || HasTargets(start)) && Legal(start) && CanPay(start))
                        result.Add(new(start, start));

                if (start < next && (single is not null || HasTargets(start)))
                {
                    var last = (int)(next - 1);
                    var firstLegal = Legal(start);
                    var secondLegal = start < last && Legal(start + 1);
                    if (firstLegal)
                        AddPayable(new(start, last, firstLegal == secondLegal ? 1 : 2));
                    else if (secondLegal)
                        AddPayable(new(start + 1, last, 2));
                }
                if (next == end) break;
                start = (int)next;
            }
        }
        return result.ToImmutable();

        void AddPayable(TargetXOptions.Range range)
        {
            if (TargetXOptions.PayablePrefix(range, CanPay) is { } payable) result.Add(payable);
        }

        bool HasTargets(int x)
        {
            if (single is not null && worthwhile is not null)
                return CountsX(single) ? x > 0 && TargetXOptions.ForSlot(single, game, chooser, use: worthwhile)
                    .Any(range => range.Contains(x))
                    : TargetEvaluator.Candidates(single.Spec, game, chooser with { X = x }).Any(worthwhile);
            if (definition.Modes.Count > 0 && proposal.Modes.Count == 0)
                return Enumerable.Range(0, definition.Modes.Count).Count(mode => Fits(
                    ModalTargetLayout.ChosenRequirements(definition.Modes.Count, definition.TargetRequests, [mode]).Requests))
                    >= Math.Max(1, definition.MinModes);
            return Fits(requests);

            bool Fits(IReadOnlyList<TargetRequest?> layout) => TargetFeasibility.HasLegalTargets(
                layout, game, card, sourceIsSpell: true, announcedX: x);
        }

        IReadOnlyList<TargetXOptions.Range> AllBreaks()
        {
            var boundaries = new SortedSet<long> { 0, (long)int.MaxValue + 1 };
            foreach (var request in requests.OfType<TargetRequest>())
            {
                if (request.XComparison is not { } comparison) continue;
                foreach (var target in TargetXOptions.Candidates(request, game, chooser))
                    if (comparison.MeasureOf(target) is int value)
                    {
                        var (min, max) = comparison.Bounds(value);
                        if (min >= 0 && min <= int.MaxValue) boundaries.Add(min);
                        if (max >= 0) boundaries.Add(max + 1);
                    }
            }
            var points = boundaries.ToArray();
            return Enumerable.Range(0, points.Length - 1)
                .Select(i => new TargetXOptions.Range((int)points[i], (int)(points[i + 1] - 1))).ToArray();
        }
    }
}
