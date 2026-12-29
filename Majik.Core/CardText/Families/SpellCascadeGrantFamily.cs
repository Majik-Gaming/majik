using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 601.2i, 604.1, 702.85. A static ability gives the named casts one or more instances of cascade.</summary>
public sealed partial class SpellCascadeGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "spell-cascade-grant";
    private const string EnchantmentLine = "Enchantment spells you cast from your hand have cascade.";
    private const string TreasureLine = "The first spell you cast each turn that mana from a Treasure was spent to cast has cascade.";
    private static readonly string[] PermanentTypes = ["Artifact", "Creature", "Enchantment", "Land", "Planeswalker", "Battle"];

    [GeneratedRegex("\\A(?:(?:[^—]+ — )?(?<own>During your turn), )?(?:(?<kind>.+) spells|[Ss]pells) you cast(?<from> from your hand| from exile)?(?: with mana value (?:(?<min>[0-9]+) or greater|(?<max>X) or less))? have (?:cascade|\x22(?<multi>Cascade(?:, cascade)+)\\.\x22)(?(max), where X is the total amount of life your opponents have lost this turn\\.|(?:(?<!\x22)\\.|(?<=\x22)))\\z")]
    private static partial Regex Every();

    [GeneratedRegex(@"\AThe first spell you cast(?<from> from your hand| from exile)? each turn(?<treasure> that mana from a Treasure was spent to cast)? has cascade\.\z")]
    private static partial Regex First();

    public SpellCascadeGrantFamily() : base(FamilyName, "CR 601.2i", "CR 604.1", "CR 702.85a", "CR 702.85c") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348707829" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" you cast", "cascade"];

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text) =>
        line.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card)
        && PermanentTypes.Any(type => LineText.IsA(card, type))
        && text is not (EnchantmentLine or TreasureLine) && Parse(text) is not null
            ? new LineReading(FamilyName, text.Replace(',', '+')) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
        && reading.Parameters.Replace('+', ',') is not (EnchantmentLine or TreasureLine) and var words
        && Parse(words) is not null ? words : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is { } text ? Seq.Of<AbilityDef>(Parse(text)!) : null;

    internal static StaticSpellKeywordGrantDef? Parse(string text)
    {
        if (First().Match(text) is { Success: true } first)
        {
            var from = Origin(first);
            var ordinal = first.Groups["treasure"].Success
                ? SpellGrantOrdinal.FirstPaidWithTreasureManaEachTurn : SpellGrantOrdinal.FirstEachTurn;
            return from == SpellOrigin.Hand || (ordinal == SpellGrantOrdinal.FirstPaidWithTreasureManaEachTurn && from != SpellOrigin.Any)
                ? null : new(new CostSpellFilter.Any(), from, GrantedSpellKeyword.Cascade, Ordinal: ordinal);
        }

        var match = Every().Match(text);
        if (!match.Success) return null;
        var kind = match.Groups["kind"].Value;
        var filter = kind switch
        {
            "" => new CostSpellFilter.Any(),
            "Commander" => new CostSpellFilter.Commander(),
            _ => CostModifierFamily.ReadFilterWords(kind, eachSpell: false)
                ?? CostModifierFamily.ReadCardWords(kind.ToLowerInvariant()),
        };
        if (filter is null || !StaticSpellKeywordGrantDef.ReadsTheSpellAlone(filter)) return null;
        var instances = match.Groups["multi"] is { Success: true } multi ? CascadeKeywordFamily.CountInstances(multi.Value) : 1;
        if (instances == 0) return null;
        int? minimum = null;
        if (match.Groups["min"] is { Success: true } threshold)
        {
            if (!int.TryParse(threshold.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
            minimum = value;
        }
        var maximum = match.Groups["max"].Success ? new QuantityDef.TurnCount(QuantityDef.TurnFact.OpponentLifeLost) : null;
        return new(filter, Origin(match), GrantedSpellKeyword.Cascade, instances, MinimumManaValue: minimum,
            MaximumManaValue: maximum, DuringYourTurn: match.Groups["own"].Success);
    }

    private static SpellOrigin Origin(Match match) => match.Groups["from"].Value switch
    {
        " from your hand" => SpellOrigin.Hand,
        " from exile" => SpellOrigin.Exile,
        _ => SpellOrigin.Any,
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not StaticSpellKeywordGrantDef def || def == Parse(EnchantmentLine) || def == Parse(TreasureLine)) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal) { "Majik.Core.Definitions" };
        var filter = def.Filter switch
        {
            CostSpellFilter.Any => "new CostSpellFilter.Any()",
            CostSpellFilter.Commander => "new CostSpellFilter.Commander()",
            _ => SpellCostReductionFamily.SourceOf(def.Filter, namespaces),
        };
        if (filter is null) return null;
        var terms = $"new StaticSpellKeywordGrantDef({filter}, SpellOrigin.{def.From}, GrantedSpellKeyword.Cascade";
        if (def.Instances != 1) terms += $", Instances: {DefinitionLiterals.Number(def.Instances)}";
        if (def.Ordinal != SpellGrantOrdinal.Every) terms += $", Ordinal: SpellGrantOrdinal.{def.Ordinal}";
        if (def.MinimumManaValue is { } min) terms += $", MinimumManaValue: {DefinitionLiterals.Number(min)}";
        if (def.MaximumManaValue is QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.OpponentLifeLost })
            terms += ", MaximumManaValue: new QuantityDef.TurnCount(QuantityDef.TurnFact.OpponentLifeLost)";
        if (def.DuringYourTurn) terms += ", DuringYourTurn: true";
        return AbilitySourceCall.Needing($"WithAbility({terms}))", [.. namespaces]);
    }
}
