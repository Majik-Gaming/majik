using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.157. A permanent's printed repeatable mana cost and its linked entry trigger.</summary>
public sealed class PrintedSquadFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "printed-squad";
    private const string Prefix = PrintedSquadDef.NameOfKeyword + " ";

    public PrintedSquadFamily() : base(FamilyName, "CR 702.157", "CR 603.4", "CR 607.2i", "CR 701.7")
    {
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348944770",
            Form = ProofForm.Scenarios,
        };
    }

    protected override IReadOnlyList<string> RequiredWords { get; } = [Prefix];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var bare = LineText.Bare(text);
        if (!bare.StartsWith(Prefix, StringComparison.Ordinal) || printed.Face is not null
            || card.Faces.Count != 0 || card.Layout is not (null or "normal") || !LineText.HasOneFace(card)
            || !IsPermanentSpell(card))
            return null;

        var price = bare[Prefix.Length..];
        return PrintedSquadDef.ReadPrice(price) is not null ? new(Name, price) : null;
    }

    private static bool IsPermanentSpell(CardEntity card) =>
        LineText.IsA(card, "Artifact") || LineText.IsA(card, "Battle") || LineText.IsA(card, "Creature")
        || LineText.IsA(card, "Enchantment") || LineText.IsA(card, "Planeswalker");

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && PrintedSquadDef.ReadPrice(reading.Parameters) is not null
            ? Prefix + reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => TryRender(reading) is null ? null
        : Seq.Of<AbilityDef>(new PrintedSquadDef(new CostDef.Mana(reading.Parameters)));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not PrintedSquadDef squad || PrintedSquadDef.ReadPrice(squad.Price.Cost) is null) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var price = ActivationCostSource.Write(squad.Price, cardName, namespaces);
        return price is null ? null
            : AbilitySourceCall.Needing($"WithAbility(new PrintedSquadDef({price}))", [.. namespaces]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is PrintedSquadDef squad ? TryRender(new(Name, squad.Price.Cost)) : null;
}
