using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Standalone printed instances of cascade (CR 702.85a, 702.85c).</summary>
public sealed class CascadeKeywordFamily : WholeLineFamily
{
    public const string FamilyName = "cascade";

    public CascadeKeywordFamily() : base(FamilyName, "CR 702.85a", "CR 702.85c") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348707829" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [CascadeHelper.Keyword];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && LineText.HasOneFace(card) && !LineText.IsA(card, "Land")
            && CountInstances(LineText.Bare(text)) is > 0 and var count
            ? new(FamilyName, count.ToString(CultureInfo.InvariantCulture))
            : null;

    protected override string? PrintLine(LineReading reading) => Count(reading) is > 0 and var count
        ? string.Join(", ", Enumerable.Range(0, count).Select(i => i == 0 ? CascadeHelper.Keyword : "cascade"))
        : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => Count(reading) is > 0 and var count
        ? Seq.Of<AbilityDef>(Enumerable.Repeat(new AbilityDef.Keyword(CascadeHelper.Keyword), count).ToArray())
        : null;

    internal static int CountInstances(string text)
    {
        var parts = text.Split(", ", StringSplitOptions.None);
        return parts.All(part => part.Equals(CascadeHelper.Keyword, StringComparison.OrdinalIgnoreCase)) ? parts.Length : 0;
    }

    private static int Count(LineReading reading) => reading is { Family: FamilyName, Rest: null, Self: null }
        && int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0;
}
