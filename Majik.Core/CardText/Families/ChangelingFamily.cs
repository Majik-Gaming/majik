using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// The line that is wholly the characteristic-defining ability "this object is every creature type" on a card of one
/// face (CR 702.73a, 604.3): the keyword line <c>Changeling</c> (reading <see cref="Printed"/>), or the same ability
/// in words, "&lt;its name&gt; is every creature type" (reading <see cref="EveryType"/>). It works in every zone, so
/// the card is built with every creature type (<see cref="Changeling"/>). Reminder text is not rules text (CR 207.2).
/// A line in a mode or another section, a keyword list, a grant to another object, a token "with changeling" and a
/// copy's "except it has changeling" are not this family's (CR 604.3a).
/// </summary>
public sealed class ChangelingFamily : WholeLineFamily
{
    /// <summary>The reading of the keyword line.</summary>
    public const string Printed = "changeling";

    /// <summary>The reading of the ability written out.</summary>
    public const string EveryType = "every-type";

    private const string Sentence = " is every creature type.";

    // As the pool prints it: the line splitter takes the reminder text out and keeps the space before it, as in
    // "you get {E} .", so the printed line of the ability written out ends so (Majik-Gaming/majik#6046).
    private const string AsPrinted = " is every creature type .";

    public ChangelingFamily() : base("changeling", "CR 702.73a", "CR 604.3", "CR 604.3a", "CR 613.3") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5994",
        Form = ProofForm.Scenarios,
        Exclusions = [new(Scenario.Replacement, "CR 702.73a, 604.3, 614.1: a characteristic is not an event")],
    };

    /// <summary>Whether the card prints the ability, so it is built as every creature type.</summary>
    internal static bool Matches(CardEntity card) =>
        LineText.HasOneFace(card) && Cards.Changeling.IsPrintedOn(card.Name, card.OracleText);

    protected override LineReading? ReadLine(string text, CardEntity? card) => Reading(text, card);

    private static LineReading? Reading(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card)) return null;
        var line = Joined(text);
        LineReading? reading =
            line == Cards.Changeling.Keyword ? new LineReading("changeling", Printed)
            : line.EndsWith(Sentence, StringComparison.Ordinal) && Normalised(line, card) == OwnName + Sentence
                ? new LineReading("changeling", EveryType, line[..^Sentence.Length])
                : null;
        if (reading is null) return null;

        // A line printed only inside a section is conditional (CR 711.2).
        var printed = PrintedLines.Of(card).Where(p => Joined(p.Text) == line).ToList();
        return printed.Count > 0 && printed.All(p => p.Section.Kind != SectionKind.None) ? null : reading;
    }

    private static string Joined(string text) => LineText.Bare(text).Replace(AsPrinted, Sentence, StringComparison.Ordinal);

    protected override string? PrintLine(LineReading reading) => reading switch
    {
        { Rest: not null } => null,
        { Parameters: Printed, Self: null } => Cards.Changeling.Keyword,
        { Parameters: EveryType, Self: { } self } => self + AsPrinted,
        _ => null,
    };

    protected override string? SelfOf(CardEntity? card) => card is null ? null
        : PrintedLines.Of(card).Select(line => Reading(line.Text, card)).FirstOrDefault(r => r is not null)?.Self;

    /// <summary>One marker for either reading: the build reads it as the card's creature types.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : new Seq<AbilityDef>([new AbilityDef.Keyword(Cards.Changeling.Keyword)]);
}
