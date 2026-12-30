using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 122.1, 605.1a, 611.3a. A creature needs a counter of any kind to have this granted mana ability.</summary>
public sealed class CounteredCreatureManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "countered-creature-mana";
    private const string Begins = "Each creature you control with a counter on it has \"{T}: Add ";
    private const string Ends = ".\"";
    private static readonly ObjectFilter Recipients =
        ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.HasCounters();

    private static StaticTapManaGrant Grant(CostSymbol symbol) => new(Recipients, new TapManaDef(Seq.Of(symbol.ToString())));

    public CounteredCreatureManaFamily() : base(FamilyName, "CR 122.1", "CR 302.6", "CR 605.1a", "CR 611.3a", "CR 613.1f") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349037919" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        var line = LineText.Bare(text);
        if (!line.StartsWith(Begins, StringComparison.Ordinal) || !line.EndsWith(Ends, StringComparison.Ordinal)) return null;
        var symbol = line[Begins.Length..^Ends.Length];
        return Takes(symbol, out _) ? new LineReading(Name, symbol) : null;
    }

    private static bool Takes(string symbol, out CostSymbol cost) =>
        CostSymbol.TryParse(symbol, out cost) && cost.Kind is CostSymbolKind.Colored or CostSymbolKind.Colorless;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } && Takes(reading.Parameters, out _)
            ? Begins + reading.Parameters + Ends : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => PrintLine(reading) is not null
        && Takes(reading.Parameters, out var cost) ? Seq.Of<AbilityDef>(Grant(cost)) : null;

    internal static bool Owns(StaticTapManaGrant grant) =>
        grant.Granted.Outputs is [var symbol] && Takes(symbol, out var cost) && grant == Grant(cost);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not StaticTapManaGrant { Granted.Outputs: [var symbol] } grant || !Owns(grant)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return writer.Filter(grant.Affected) is not { } filter ? null : AbilitySourceCall.Needing(
            $"WithAbility(new StaticTapManaGrant({filter}, new TapManaDef(Seq.Of({DefinitionLiterals.Literal(symbol)}))))",
            ["Majik.Core.Cards.Types", .. writer.Namespaces]);
    }
}
