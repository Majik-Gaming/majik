using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.24a. Reads the whole keyword, including each part of its repeated price.</summary>
public sealed class CumulativeUpkeepKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "cumulative-upkeep";
    private const string Keyword = CumulativeUpkeepFactory.Keyword;

    public CumulativeUpkeepKeywordFamily() : base(FamilyName, "CR 702.24a", "CR 702.24b", "CR 603.4") =>
        Info = Info with { Item = "Majik-Gaming/majik#5556" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Keyword];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var line = LineText.Bare(text);
        return ReadPrice(line) is null ? null : new LineReading(Name, line[Keyword.Length..]);
    }

    protected override string? PrintLine(LineReading reading) =>
        Read(reading) is null ? null : Keyword + reading.Parameters;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Read(reading) is { } effect ? Seq.Of<AbilityDef>(CumulativeUpkeepFactory.Frame(effect)) : null;

    private EffectDef.CumulativeUpkeep? Read(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
            ? ReadPrice(Keyword + reading.Parameters) : null;

    private static EffectDef.CumulativeUpkeep? ReadPrice(string line)
    {
        if (line.StartsWith(Keyword + " ", StringComparison.Ordinal))
        {
            var text = line[(Keyword.Length + 1)..];
            if (ManaCostFamily.IsFixedCost(text))
                return new(Seq.Of<CostDef>(new CostDef.Mana(text)));
            var choices = text.Split(" or ", StringSplitOptions.None);
            return choices is [var first, var second] && first != second
                && EffectDef.CumulativeUpkeep.IsSingleColor(first) && EffectDef.CumulativeUpkeep.IsSingleColor(second)
                ? new(Seq.Of<CostDef>(new CostDef.Mana(first)), new CostDef.Mana(second)) : null;
        }

        if (!line.StartsWith(Keyword + "—", StringComparison.Ordinal) || !line.EndsWith('.')) return null;
        var action = line[(Keyword.Length + 1)..^1];
        var phrase = new Phrase(action);
        var grammar = Grammar.Engine.Start();
        var price = action.StartsWith("Discard ", StringComparison.Ordinal)
            ? grammar.Read<CostDef.Discard>(NodeKind.Cost, phrase)
            : ResolutionCostWords.Read(action, phrase, grammar);
        if (price is CostDef.Life or CostDef.Discard { Group: null } or CostDef.Sacrifice { Group: null })
            return new(Seq.Of(price));
        if (action.StartsWith("Pay ", StringComparison.Ordinal)
            && action[4..].Split(" and ", StringSplitOptions.None) is [var mana, var life]
            && ManaCostFamily.IsFixedCost(mana)
            && LifeCostFamily.ReadPrice("Pay " + life, "Pay ") is { } amount)
            return new(Seq.Of<CostDef>(new CostDef.Mana(mana), amount));
        return null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef { Effect: EffectDef.CumulativeUpkeep } frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
