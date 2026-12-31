using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.33a–c: kicker, two independent kicker prices, and multikicker.</summary>
public sealed class KickerKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "kicker-keyword";
    private const string Head = "Kicker ";
    private const string Dash = "Kicker—";
    private const string Multi = "Multikicker ";
    private const string Both = " and/or ";

    public KickerKeywordFamily() : base(FamilyName, "CR 702.33a", "CR 702.33b", "CR 702.33c") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348858329",
    };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.RecordText is ['K' or 'M', ..] && printed.Face is null && card.Faces.Count == 0
            && card.Layout is null or "normal" && LineText.HasOneFace(card)
            ? ReadLine(printed.RecordText, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Cost(text) is { } cost ? new LineReading(Name, cost)
            : ReadKickers(text).Count > 0 ? new LineReading(Name, text.Replace(',', '^')) : null;

    // Kept for callers that need to distinguish the previously supported single mana form.
    internal static string? Cost(string line) =>
        line.StartsWith(Head, StringComparison.Ordinal) && ManaCostFamily.IsFixedCost(line[Head.Length..])
            ? line[Head.Length..] : null;

    internal static Seq<KickerDef> ReadKickers(string line)
    {
        if (Cost(line) is { } mana) return Seq.Of(new KickerDef(mana));
        if (line.StartsWith(Multi, StringComparison.Ordinal)
            && KickerDef.ReadPrice(line[Multi.Length..], repeatable: true).Count > 0)
            return Seq.Of(new KickerDef(line[Multi.Length..], Repeatable: true));
        if (line.StartsWith(Dash, StringComparison.Ordinal) && line.EndsWith('.')
            && KickerDef.ReadPrice(line[Dash.Length..^1], repeatable: false).Count > 0)
            return Seq.Of(new KickerDef(line[Dash.Length..^1]));
        if (line.StartsWith(Head, StringComparison.Ordinal)
            && line[Head.Length..].Split(Both, StringSplitOptions.None) is [var first, var second]
            && ManaCostFamily.IsFixedCost(first) && ManaCostFamily.IsFixedCost(second))
            return Seq.Of(new KickerDef(first), new KickerDef(second));
        return default;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null) return null;
        var text = reading.Parameters.Replace('^', ',');
        if (ManaCostFamily.IsFixedCost(text)) return Head + text;
        return ReadKickers(text).Count > 0 ? text : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } text ? new Seq<AbilityDef>(ReadKickers(text)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is KickerDef kicker
            ? AbilitySourceCall.Needing($"WithAbility(new KickerDef({DefinitionLiterals.Literal(kicker.ManaText)}"
                + (kicker.Repeatable ? ", Repeatable: true))" : "))"))
            : null;
}
