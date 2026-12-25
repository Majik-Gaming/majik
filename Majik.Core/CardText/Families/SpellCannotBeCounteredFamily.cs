using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The complete line "This spell can't be countered." on a card of one face (CR 101.2, 113.6g, 701.6a): the spell's own
/// static ability, which works on the stack. It is the marker the cast reads, so a copy of the spell has it too (CR 707.2).
/// A line with a condition, in a mode or another section, or "by" a kind of spell is not this family's.
/// </summary>
public sealed class SpellCannotBeCounteredFamily : WholeLineFamily
{
    public const string FamilyName = "this-spell-cant-be-countered";

    /// <summary>The one reading.</summary>
    public const string This = "this spell";

    private static readonly LineReading Reading = new(FamilyName, This);

    public SpellCannotBeCounteredFamily() : base(FamilyName, "CR 101.2", "CR 113.6g", "CR 701.6a", "CR 707.10") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985395",
            Form = ProofForm.Scenarios,
            Exclusions =
            [
                new(Scenario.ControlChange,
                    "CR 101.2, 113.6g: the ability names no player: it holds for the spell whoever casts it and whoever owns it"),
                new(Scenario.LastKnownInformation,
                    "CR 113.6g: the ability is the spell's own and works while it is on the stack, so no source can leave before it does"),
                new(Scenario.Replacement, "CR 101.2, 614.1: that a spell can't be countered is not an event a replacement changes"),
            ],
        };

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text) =>
        PrintedUncounterable.IsWording(text) && LineText.HasOneFace(card) && !LineText.IsA(card, "Land") ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? "This spell can't be countered." : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(KeywordMarkers.Uncounterable)) : null;
}
