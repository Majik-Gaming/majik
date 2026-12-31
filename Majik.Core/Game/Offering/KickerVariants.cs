using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Rules;

namespace Majik.Core.Game.Offering;

/// <summary>CR 118.9d, 702.33b. The choices for two printed kickers are independent of the base cast way.</summary>
internal static class KickerVariants
{
    internal const string BothId = "kicked-both";

    internal static IEnumerable<CastOption> Expand(CastOption option)
    {
        var card = (Card)option.Card;
        var prices = card.PrintedKickers;
        var root = option.Id == CastOptions.NormalId ? "" : option.Id + "-";
        var haste = option.Id.EndsWith(PlayPermissions.TopHasteWaySuffix, StringComparison.Ordinal);
        if (haste) root = option.Id[..^PlayPermissions.TopHasteWaySuffix.Length] + "-";
        var tail = haste ? PlayPermissions.TopHasteWaySuffix : "";
        if (prices is [var only])
        {
            if (!only.Repeatable)
                yield return Add(CastOptions.KickedId, [PrintedCastCosts.Kicker(card) is { } legacy
                    ? legacy : new KickerPayment(card.Ref, 0, only)]);
        }
        else if (prices is [var first, var second] && !first.Repeatable && !second.Repeatable)
        {
            var a = new KickerPayment(card.Ref, 0, first);
            var b = new KickerPayment(card.Ref, 1, second);
            yield return Add("kicked-1", [a]);
            yield return Add("kicked-2", [b]);
            yield return Add(BothId, [a, b]);
        }

        CastOption Add(string id, IAdditionalCost[] costs) => option with
        {
            Id = root + id + tail,
            Kind = CastOptions.KickedKind,
            Label = costs is [KickerAdditionalCost]
                ? $"{option.Label}{(option.Id == CastOptions.NormalId ? " " : ", ")}kicked (kicker {prices[0].ManaText})"
                : option.Label + ", " + string.Join(" and ", costs.Select(cost => cost.Description)),
            Additional = [.. option.Additional ?? [], .. costs],
        };
    }
}
