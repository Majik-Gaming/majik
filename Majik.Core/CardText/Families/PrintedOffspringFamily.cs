using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.175. A creature's standalone printed Offspring cost and its linked entry trigger.</summary>
public sealed class PrintedOffspringFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "printed-offspring";
    private const string Prefix = OffspringAbility.Keyword + " ";

    public PrintedOffspringFamily() : base(FamilyName, "CR 702.175", "CR 603.4", "CR 607.2i", "CR 707.9")
    {
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348737859",
            Form = ProofForm.Scenarios,
        };
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var bare = LineText.Bare(text);
        if (!bare.StartsWith(Prefix, StringComparison.Ordinal) || ReadMana(bare[Prefix.Length..]) is null
            || printed.Face is not null || card.Faces.Count != 0 || card.Layout is not (null or "normal")
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature"))
            return null;

        // CR 607.2i: this form represents one printed instance with one linked cost.
        return PrintedLines.Of(card).Where(LineText.IsUnconditional)
                .SelectMany(line => PrintedKeywordLines.Parse(line.RecordText))
                .Count(keyword => keyword.Name == OffspringAbility.Keyword) == 1
            ? new(Name, bare[Prefix.Length..]) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && ReadMana(reading.Parameters) is not null
            ? Prefix + reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => TryRender(reading) is null ? null
        : Seq.Of<AbilityDef>(new PrintedOffspringDef(new CostDef.Mana(reading.Parameters)));

    internal static ManaCost? ReadMana(string text)
    {
        try
        {
            var mana = PrintedCastCostParser.Offspring(text);
            return mana is not null && mana.TotalValue >= 0 && mana.ToBraceString() == text ? mana : null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not PrintedOffspringDef offspring || ReadMana(offspring.Price.Cost) is null) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var price = ActivationCostSource.Write(offspring.Price, cardName, namespaces);
        return price is null ? null
            : AbilitySourceCall.Needing($"WithAbility(new PrintedOffspringDef({price}))", [.. namespaces]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is PrintedOffspringDef offspring ? TryRender(new(Name, offspring.Price.Cost)) : null;
}
