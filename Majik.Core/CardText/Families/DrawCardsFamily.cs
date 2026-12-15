using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "Draw a card." / "Draw two cards." as the one line of an instant or sorcery (CR 121.1). The parameter is the
/// number of cards, 1 to 5. The line is the whole spell ability (CR 113.3a): its definition form is a targetless
/// <see cref="SpellDef"/> that draws that many cards for the spell's controller as it resolves (CR 608.2c, 121.2), and the
/// family writes it itself (<see cref="IAbilitySourceWriter"/>, #5990).
/// </summary>
public sealed class DrawCardsFamily() : WholeLineFamily("draw-cards", "CR 121.1"), IAbilitySourceWriter
{
    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.IsInstantOrSorcery(card)
        && FixedDraw.Read(text) is { } n
            ? new LineReading(Name, n.ToString(CultureInfo.InvariantCulture))
            : null;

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
