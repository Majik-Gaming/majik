using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One required sacrifice paid when the spell is cast (CR 118.8, 601.2h, 701.21a).</summary>
public sealed class PrintedSacrificeCostFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "printed-sacrifice-cost";
    private const string Prefix = "As an additional cost to cast this spell, sacrifice ";

    public PrintedSacrificeCostFamily() : base(FamilyName, "CR 118.8", "CR 601.2h", "CR 701.21a") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348766585",
            Form = ProofForm.Scenarios,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Prefix];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || card.Faces.Count != 0
            || !text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var noun = text[Prefix.Length..^1];
        // The existing payment parser finds one required sentence. Do not claim a different occurrence.
        return AdditionalCostSentence.Find(card.OracleText) == "sacrifice " + noun && CostOf(noun) is not null
            ? new LineReading(Name, noun) : null;
    }

    internal static CostDef.Sacrifice? CostOf(string noun) => noun switch
    {
        "a permanent" => Costs.Permanent,
        "a nonland permanent" => Costs.Nonland,
        "an artifact or creature" => Costs.ArtifactOrCreature,
        _ => null,
    };

    // Compile only the closed set of wordings the line proof plays. The legacy payment route
    // must charge the same operation and must pick the same objects.
    private static class Costs
    {
        internal static readonly CostDef.Sacrifice? Permanent = Checked(new CostDef.Sacrifice(ObjectFilter.Any, 1, "a permanent"));
        internal static readonly CostDef.Sacrifice? Nonland = Read("a nonland permanent");
        internal static readonly CostDef.Sacrifice? ArtifactOrCreature = Read("an artifact or creature");

        private static CostDef.Sacrifice? Read(string noun) => Checked(Grammar.Engine.Start()
            .Read<CostDef.Sacrifice>(NodeKind.Cost, new Phrase("Sacrifice " + noun)));

        private static CostDef.Sacrifice? Checked(CostDef.Sacrifice? cost) =>
            cost is not null && AdditionalCostSentence.Parse("sacrifice " + cost.Noun, null) is [IObjectSelectionCost paid]
                && paid.Selection.Action == ObjectCostAction.Sacrifice
                && paid.Selection.Matches(cost.Filter, cost.Count, source: null, cost.Group)
                ? cost : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && CostOf(reading.Parameters) is not null
            ? Prefix + reading.Parameters + "." : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } && CostOf(reading.Parameters) is { } cost
            ? Seq.Of<AbilityDef>(new PrintedSacrificeDef(cost))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not PrintedSacrificeDef sacrifice) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        return ActivationCostSource.Write(sacrifice.Cost, cardName, namespaces) is { } cost
            ? AbilitySourceCall.Needing($"WithAbility(new PrintedSacrificeDef({cost}))", [.. namespaces])
            : null;
    }
}
