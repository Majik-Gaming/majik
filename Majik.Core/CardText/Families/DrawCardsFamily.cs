using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "Draw a card." / "Draw two cards." as a paragraph of an instant or sorcery with one face (CR 121.1). The parameter is
/// the number of cards, 1 to 5. The paragraph is read whatever the card's other paragraphs say: they are other instructions
/// of the same spell, done in printed order as it resolves (CR 608.2c), each with a proof of its own, so a card is proved only
/// when every paragraph is (<c>PlaysFamily</c>'s <c>Plays</c> decides which of these paragraphs the games play). Whoever
/// controls the spell draws, one card at a time, as it resolves (CR 109.5, 121.1, 121.2); the library, the draw limits and the
/// replacements are the shared draw path's (CR 121.2a, 121.2b, 121.6, 614). When the paragraph is the card's only one it is the
/// whole spell ability (CR 113.3a): its definition form is a targetless <see cref="SpellDef"/> that draws that many cards for
/// the spell's controller as it resolves (CR 608.2c, 121.2), and the family writes it itself (<see cref="IAbilitySourceWriter"/>,
/// #5990). A card with other paragraphs gets a definition only when every other paragraph has a definition form of its own
/// that composes with the spell (a second spell is refused with its line number); the generator names the paragraph that
/// blocks it, and until then the card is built from its text.
/// </summary>
/// <remarks>
/// The two partitions are a card that draws one card and a card that draws more than one (the second attempt and what limits it).
/// Split cards, adventures and prepared cards are not read: their paragraph belongs to one face of several (CR 712, 716).
/// When #5969 added the reader, no card in the pool with a draw paragraph and other paragraphs had a definition form for
/// every paragraph that composed with the draw spell.
/// </remarks>
public sealed class DrawCardsFamily : WholeLineFamily, IAbilitySourceWriter
{
    /// <summary>The partition of a paragraph that draws one card.</summary>
    public const string One = "1";

    /// <summary>The partition of a paragraph that draws more than one card (the second attempt and what limits it).</summary>
    public const string More = "more than 1";

    public DrawCardsFamily() : base("draw-cards", "CR 121.1", "CR 121.2", "CR 121.4", "CR 121.6", "CR 608.2c", "CR 109.5",
        "CR 113.3a", "CR 614.6", "CR 707.10") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5969",
        DependsOn = ["Majik-Gaming/majik#5989", "Majik-Gaming/majik#5998", "Majik-Gaming/majik#5990"],
        Form = ProofForm.Scenarios,
        Partitions = [One, More],
    };

    /// <summary>The partition of a reading: <see cref="One"/> card, or <see cref="More"/>.</summary>
    public static string PartitionOf(LineReading reading) => reading.Parameters == "1" ? One : More;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && IsOneFaceInstantOrSorcery(card)
        && FixedDraw.Read(text) is { } n
            ? new LineReading(Name, n.ToString(CultureInfo.InvariantCulture))
            : null;

    // The paragraph is read on a card of one face that is an instant or a sorcery, whatever its other paragraphs say: they
    // are other instructions of the same spell (CR 608.2c) with proofs of their own. A face of a card with several is another
    // card's face (CR 712, 716): its paragraph is no instruction of this one-face reading.
    private static bool IsOneFaceInstantOrSorcery(CardEntity card) =>
        LineText.HasOneFace(card) && (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"));

    protected override string? PrintLine(LineReading reading) =>
        CountOf(reading) is { } n ? FixedDraw.Print(n) : null;

    // The number of cards a citation's parameter stands for: the canonical invariant spelling of 1 to 5, the one
    // the reader writes, so a read, a print, a citation and the definition all accept and refuse the same values.
    private int? CountOf(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
        && int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        && FixedDraw.IsCount(n) && n.ToString(CultureInfo.InvariantCulture) == reading.Parameters
            ? n
            : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        CountOf(reading) is { } n
            ? new SpellDef(Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(n)))
            : null;

    // A targetless spell that draws a fixed 1 to 5 (CR 121.1): the counts the line reads, no other and no target.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell is { Targets.Count: 0, Effect: EffectDef.Draw { Count: QuantityDef.Fixed count } }
        && FixedDraw.IsCount(count.Value)
            ? new AbilitySourceCall("Spell(static _ => { }, new EffectDef.Draw("
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(count.Value)})))")
            : null;
}

/// <summary>The same fixed instruction on a spell and in an activated ability (CR 121.1).</summary>
internal static class FixedDraw
{
    private static readonly string[] Lines =
        ["Draw a card.", "Draw two cards.", "Draw three cards.", "Draw four cards.", "Draw five cards."];

    internal static int? Read(string text) => Array.IndexOf(Lines, text) is >= 0 and var i ? i + 1 : null;
    internal static bool IsCount(int count) => count > 0 && count <= Lines.Length;
    internal static string? Print(int count) => IsCount(count) ? Lines[count - 1] : null;
}
