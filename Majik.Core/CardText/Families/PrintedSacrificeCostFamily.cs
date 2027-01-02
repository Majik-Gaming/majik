using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Mandatory cast payments in the order printed on the face (CR 118.8, 601.2h).</summary>
public sealed class PrintedSacrificeCostFamily : WholeLineFamily, IAbilitySourceWriter
{
    // Keep existing line citations and their sacrifice-noun parameters.
    public const string FamilyName = "printed-sacrifice-cost";
    private const string Prefix = "As an additional cost to cast this spell, ";
    private const string Sacrifice = "sacrifice ";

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
        var clause = text[Prefix.Length..^1];
        if (AdditionalCostSentence.Find(card.OracleText) != clause) return null;
        var costs = CastCostRows.ReadRequired(clause);
        return costs.Count > 0 && Render(costs) == clause
            ? new LineReading(Name, ParametersOf(clause, costs)) : null;
    }

    internal static CostDef.Sacrifice? CostOf(string noun) => CastCostRows.ReadSacrifice(noun);

    internal static Seq<CostDef> CostsOf(string parameters) =>
        CostOf(parameters) is { } sacrifice ? Seq.Of<CostDef>(sacrifice) : CastCostRows.ReadRequired(parameters.Replace("^", ",", StringComparison.Ordinal));

    private static string ParametersOf(string clause, Seq<CostDef> costs) =>
        costs is [CostDef.Sacrifice] ? clause[Sacrifice.Length..] : clause.Replace(',', '^');

    private static string Render(Seq<CostDef> costs) => string.Join(" and ", costs.Select(CastCostRows.Print));

    protected override string? PrintLine(LineReading reading)
    {
        if (reading is not { Self: null, Rest: null } || CostsOf(reading.Parameters) is not { Count: > 0 } costs)
            return null;
        var clause = Render(costs);
        return ParametersOf(clause, costs) == reading.Parameters ? Prefix + clause + "." : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == FamilyName && PrintLine(reading) is not null
            ? Seq.Of<AbilityDef>(new CastWayDef(CostsOf(reading.Parameters))) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not CastWayDef cast) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var parts = cast.Costs.Select(cost => Write(cost, cardName, namespaces)).ToArray();
        if (cast.From is not null) namespaces.Add("Majik.Core.Zones");
        var zone = cast.From is { } from ? $", ZoneType.{from}" : "";
        var exit = (cast.ExileOnExit ? ", ExileOnExit: true" : "")
            + (cast.CastKeyword is { } keyword ? $", CastKeyword: \"{keyword}\"" : "");
        return parts.Any(part => part is null) ? null
            : AbilitySourceCall.Needing($"WithAbility(new CastWayDef(Seq.Of<CostDef>({string.Join(", ", parts)}){zone}{exit}))", [.. namespaces]);
    }

    internal static string? Write(CostDef cost, string cardName, SortedSet<string> namespaces)
    {
        if (cost is CostDef.CastChoice choice)
        {
            var options = choice.Options.Select(option => Write(option, cardName, namespaces)).ToArray();
            return options.Any(option => option is null) ? null
                : $"new CostDef.CastChoice(Seq.Of<CostDef>({string.Join(", ", options)}))";
        }
        if (cost is CostDef.RevealCastCard reveal)
        {
            if (reveal.Subtype is not { } subtype)
                return reveal.Colorless ? "new CostDef.RevealCastCard(Colorless: true)" : "new CostDef.RevealCastCard()";
            namespaces.Add("Majik.Core.Cards.Types");
            return $"new CostDef.RevealCastCard(CardSubtype.{subtype})";
        }
        if (cost is CostDef.BeholdCastCard behold)
        {
            namespaces.Add("Majik.Core.Cards.Types");
            return $"new CostDef.BeholdCastCard(CardSubtype.{behold.Subtype})";
        }
        if (cost is CostDef.Forage) return "new CostDef.Forage()";
        if (cost is CostDef.ExileGraveyardCards exile)
        {
            var count = DefinitionLiterals.Number(exile.Count);
            var otherWord = exile.Other ? ", Other: true" : "";
            if (exile.Type is not { } type) return $"new CostDef.ExileGraveyardCards({count}{otherWord})";
            namespaces.Add("Majik.Core.Cards.Types");
            var or = exile.OrType is { } other ? $", CardType.{other}" : "";
            return $"new CostDef.ExileGraveyardCards({count}, CardType.{type}{or}{otherWord})";
        }
        if (cost is CostDef.TapTotalPower { Crews: false } tap)
            return $"new CostDef.TapTotalPower({DefinitionLiterals.Number(tap.Power)})";
        if (cost is CostDef.PutCounters { Blights: true } blight)
            return $"CostDef.PutCounters.Blight({DefinitionLiterals.Number(blight.Count)})";
        if (cost is CostDef.PutCounters put)
        {
            namespaces.Add("Majik.Core.Counters");
            return $"CostDef.PutCounters.OnControlledCreature({PutCountersEffectFamily.SourceOf(put.Counter)}, "
                + $"{DefinitionLiterals.Number(put.Count)})";
        }
        return ActivationCostSource.Write(cost, cardName, namespaces);
    }
}
