using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The spell's own static copy prohibition (CR 101.2, 113.6g, 707.10).</summary>
public sealed class SpellCannotBeCopiedFamily : WholeLineFamily
{
    public const string FamilyName = "this-spell-cant-be-copied";
    private const string Wording = "This spell can't be copied.";
    private static readonly LineReading Reading = new(FamilyName, "this spell");

    public SpellCannotBeCopiedFamily() : base(FamilyName, "CR 101.2", "CR 113.6g", "CR 707.10") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984977" };

    // The three cards with this line still have other instructions to implement and prove.
    public override bool ClaimsNoCardYet => true;

    protected override IReadOnlyList<string> RequiredWords { get; } = ["This spell ", " be copied."];

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text) =>
        text == Wording && LineText.HasOneFace(card) && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Wording : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(KeywordMarkers.Uncopiable)) : null;
}
