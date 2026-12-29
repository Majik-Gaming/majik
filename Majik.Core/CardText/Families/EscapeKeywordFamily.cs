using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>CR 702.138a: "Escape—{cost}, Exile N other cards from your graveyard." as a paragraph of a one-face card. The
/// parameters are the mana cost and the number of cards.</summary>
public sealed class EscapeKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "escape-keyword";

    public EscapeKeywordFamily() : base(FamilyName, "CR 702.138a", "CR 702.138b", "CR 601.2b", "CR 601.2h") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362016589",
            Form = ProofForm.Scenarios,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Escape—{", " other cards from your graveyard."];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || card.Faces.Count > 1) return null;
        var line = LineText.Bare(text);
        if (PrintedCastCostParser.Escape(line) is not { } read) return null;
        var cost = read.ManaCost.ToBraceString();
        return EscapeDef.PrintedText(cost, read.ExileCount) == line
            ? new LineReading(Name, $"{cost};{read.ExileCount.ToString(System.Globalization.CultureInfo.InvariantCulture)}")
            : null;
    }

    private static (string Cost, int Others)? Parts(LineReading reading) =>
        reading.Self is null && reading.Rest is null && reading.Parameters.Split(';') is [var cost, var count]
        && int.TryParse(count, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var others)
        && EscapeDef.IsEscape(cost, others) ? (cost, others) : null;

    protected override string? PrintLine(LineReading reading) =>
        Parts(reading) is var (cost, others) ? EscapeDef.PrintedText(cost, others) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Parts(reading) is var (cost, others) ? Seq.Of<AbilityDef>(new EscapeDef(cost, others)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is EscapeDef escape
            ? AbilitySourceCall.Needing($"WithAbility(new EscapeDef(\"{escape.Cost}\", "
                + $"{DefinitionLiterals.Number(escape.Others)}))")
            : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is EscapeDef escape ? EscapeDef.PrintedText(escape.Cost, escape.Others) : null;
}
