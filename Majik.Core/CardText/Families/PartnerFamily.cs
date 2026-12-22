using Majik.Core.CardData;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly "Partner" on a legendary creature or planeswalker card with one face (CR 702.124a, 702.124h: two
/// cards that both have partner may be a deck's two commanders). The parameter is "this". The definition is the keyword
/// marker. Partner does nothing during a game: the deck check reads it from the card's text
/// (<c>DeckValidator.Commander</c>, which also judges cards that are still refused), and this family adds no second rule.
/// "Partner with", "Partner—[text]", Doctor's companion, friends forever and Choose a Background are other abilities
/// (CR 702.124) and are not read.
/// </summary>
public sealed class PartnerFamily : WholeLineFamily
{
    private const string Keyword = "Partner";

    public PartnerFamily() : base("partner", "CR 702.124a", "CR 702.124h", "CR 903.3", "CR 207.2") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348740073",
            Form = ProofForm.Scenarios,
            Exclusions =
            [
                new(Scenario.LastKnownInformation,
                    "CR 702.124a: partner modifies deck construction, so nothing in a game reads it from an object that has left"),
                new(Scenario.Replacement,
                    "CR 702.124a, 614.1: choosing commanders before the game is no event, so nothing replaces it"),
            ],
        };

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.IsA(card, "Legendary")
        && (LineText.IsA(card, "Creature") || LineText.IsA(card, "Planeswalker")) && LineText.Bare(text) == Keyword
            ? new LineReading(Name, "this")
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: "this", Self: null, Rest: null } ? Keyword : null;

    public override Definitions.Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && TryRender(reading) is not null
            ? Definitions.Seq.Of<AbilityDef>(new AbilityDef.Keyword(Keyword))
            : null;
}
