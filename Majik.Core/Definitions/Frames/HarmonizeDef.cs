using Majik.Core.Abilities;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.180a. Harmonize, with its mana cost in braces ("{5}{U}").</summary>
internal sealed record HarmonizeDef(string Cost) : FrameDef
{
    public const string KeywordName = "Harmonize";

    public string Cost { get; } = IsCost(Cost) ? Cost
        : throw new ArgumentException($"\"{Cost}\" is not a harmonize cost in braces.", nameof(Cost));

    internal static bool IsCost(string? cost) => cost is not null
        && CardData.PrintedCastCostParser.Harmonize($"{KeywordName} {cost}") is { } mana && mana.ToBraceString() == cost;

    internal override void Materialize(FrameBuildContext context)
    {
        context.PrintedHarmonize(ManaCost.Parse(Cost));
        context.AddMarker(new KeywordAbility(KeywordName, context.Card, context.Owner) { Parameter = Cost });
    }
}
