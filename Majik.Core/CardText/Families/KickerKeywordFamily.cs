using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// CR 702.33a: "Kicker {cost}" as a line of a one-face card of any type, where the cost is mana alone. The parameter is
/// the cost as printed. Multikicker, "and/or", a cost that is not mana and {X} stay unread.
/// </summary>
public sealed class KickerKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "kicker-keyword";
    private const string Head = "Kicker ";

    public KickerKeywordFamily() : base(FamilyName, "CR 702.33a") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984695",
    };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.RecordText.StartsWith(Head, StringComparison.Ordinal) && printed.Face is null && card.Faces.Count == 0 && card.Layout is null or "normal" && LineText.HasOneFace(card)
            ? ReadLine(printed.RecordText, card)
            : null;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Cost(text) is { } cost ? new LineReading(Name, cost) : null;

    /// <summary>The mana of a kicker line, or null when the line is not one mana kicker.</summary>
    internal static string? Cost(string line) =>
        line.StartsWith(Head, StringComparison.Ordinal) && ManaCostFamily.IsFixedCost(line[Head.Length..])
            ? line[Head.Length..]
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && reading.Rest is null && ManaCostFamily.IsFixedCost(reading.Parameters)
            ? Head + reading.Parameters
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(new KickerDef(reading.Parameters));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is KickerDef kicker
            ? AbilitySourceCall.Needing($"WithAbility(new KickerDef({DefinitionLiterals.Literal(kicker.ManaText)}))")
            : null;
}
