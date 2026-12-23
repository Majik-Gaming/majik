using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// CR 702.34a: "Flashback {cost}" and "Flashback—{cost}, [part]." as a paragraph of a one-face instant or sorcery. The
/// mana is the alternative cost's; every other part is a row of <see cref="Families.FlashbackCostRows"/>, and a part with
/// no row leaves the line unread. The parameter is the cost as printed.
/// </summary>
public sealed class FlashbackKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "flashback-keyword";

    /// <summary>The partition of a cost that is mana alone.</summary>
    public const string ManaOnly = "mana";

    /// <summary>The partition of a cost with a part that is not mana.</summary>
    public const string ManaAndMore = "mana-and-more";

    private const string Spaced = "Flashback ";
    private const string Dashed = "Flashback—";

    public FlashbackKeywordFamily() : base(FamilyName, "CR 702.34a", "CR 118.9", "CR 601.2b", "CR 601.2f", "CR 601.2h") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984579",
            Form = ProofForm.Scenarios,
            Partitions = [ManaOnly, ManaAndMore],
        };

    public static string PartitionOf(LineReading reading) =>
        ManaCostFamily.IsCost(reading.Parameters) ? ManaOnly : ManaAndMore;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || card.Faces.Count > 1
            || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))) return null;
        var line = LineText.Bare(text);
        string cost;
        if (line.StartsWith(Spaced, StringComparison.Ordinal)) cost = line[Spaced.Length..];
        else if (line.StartsWith(Dashed, StringComparison.Ordinal) && line.EndsWith('.')) cost = line[Dashed.Length..^1];
        else return null;
        return ReadCosts(cost, card) is { } costs && Line(costs) == line ? new LineReading(Name, cost) : null;
    }

    /// <summary>The parts of the printed cost <paramref name="cost"/>, or null when a part has no row.</summary>
    internal static Seq<CostDef>? ReadCosts(string cost, CardEntity card)
    {
        var costs = new List<CostDef>();
        foreach (var part in cost.Split(", "))
        {
            CostDef? read = costs.Count == 0 && ManaCostFamily.IsCost(part) ? new CostDef.Mana(part)
                : Families.FlashbackCostRows.Read(part, card);
            if (read is null) return null;
            costs.Add(read);
        }

        var parsed = new Seq<CostDef>(costs);
        return Print(parsed) == cost ? parsed : null;
    }

    /// <summary>The cost as printed, or null when these are not the costs of a flashback.</summary>
    internal static string? Print(Seq<CostDef> costs)
    {
        if (costs.Count == 0) return null;
        var parts = new List<string>(costs.Count);
        foreach (var cost in costs)
        {
            var part = cost is CostDef.Mana mana
                ? parts.Count == 0 && ManaCostFamily.IsCost(mana.Cost) ? mana.Cost : null
                : Families.FlashbackCostRows.Print(cost);
            if (part is null) return null;
            parts.Add(part);
        }

        return string.Join(", ", parts);
    }

    private static string Line(Seq<CostDef> costs) =>
        costs.Count == 1 && costs[0] is CostDef.Mana mana ? Spaced + mana.Cost : Dashed + Print(costs) + ".";

    private static CardEntity Sorcery { get; } = new() { Name = "Flashback", TypeLine = "Sorcery", Layout = "normal" };

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && reading.Rest is null && ReadCosts(reading.Parameters, Sorcery) is { } costs
            ? Line(costs)
            : null;

    // A citation holds no comma (the parts of a record are separated by them).
    public override string Cite(LineReading node) => base.Cite(node).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null && ReadCosts(reading.Parameters, Sorcery) is { } costs
            ? Seq.Of<AbilityDef>(new FlashbackDef(costs))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not FlashbackDef flashback) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var costs = new List<string>();
        foreach (var cost in flashback.Costs)
        {
            string? source;
            if (cost is CostDef.Sacrifice { Count: > 1 } several)
            {
                namespaces.Add("Majik.Core.Costs");
                source = $"new CostDef.Sacrifice(PermanentNoun.Parse({DefinitionLiterals.Literal(NounOf(several))})!.ToFilter(), "
                    + $"{DefinitionLiterals.Number(several.Count)}, {DefinitionLiterals.Literal(several.Noun)})";
            }
            else source = Families.ActivationCostSource.Write(cost, cardName, namespaces);
            if (source is null) return null;
            costs.Add(source);
        }

        return AbilitySourceCall.Needing(
            $"WithAbility(new FlashbackDef(Seq.Of<CostDef>({string.Join(", ", costs)})))", [.. namespaces]);

        static string NounOf(CostDef.Sacrifice sacrifice) => sacrifice.Noun[(sacrifice.Noun.IndexOf(' ') + 1)..];
    }
}
