using Majik.Core.CardData;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly "Flash" on a permanent card (not a land) with one face (CR 702.8a: the card may be cast any time
/// its controller could cast an instant). The parameter is "this". The definition is the keyword marker, written by
/// the one writer of the markers (<see cref="CombatKeywordFamily"/>); the cast timing reads it from there
/// (<c>KeywordMarkers</c>).
/// </summary>
public sealed class FlashFamily : WholeLineFamily
{
    private const string Keyword = "Flash";

    public FlashFamily() : base("flash", "CR 702.8a", "CR 207.2") =>
        Info = Info with
        {
            Item = "Majik-Gaming/majik#6097",
            Form = ProofForm.Scenarios,
            Exclusions =
            [
                new(Scenario.LastKnownInformation,
                    "CR 702.8a, 601.2a, 400.7: the permission is used as the card moves to the stack and nothing reads the keyword once it is a spell"),
                new(Scenario.Replacement,
                    "CR 702.8a, 601.2a, 614.1: a permission to cast at instant timing is no event, so nothing replaces it"),
            ],
        };

    protected override bool ReadsInsetFaces => true;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")
        && !LineText.IsA(card, "Land") && LineText.Bare(text) == Keyword
            ? new LineReading(Name, "this")
            : null;

    protected override string? PrintLine(LineReading reading) => reading.Parameters == "this" ? Keyword : null;

    /// <summary>The keyword marker, named as the keyword markers name it.</summary>
    public override Definitions.Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && TryRender(reading) is not null && reading.Self is null && reading.Rest is null
            ? Definitions.Seq.Of<AbilityDef>(new AbilityDef.Keyword(Keyword))
            : null;
}
