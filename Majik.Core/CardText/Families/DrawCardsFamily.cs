using System.Globalization;
using System.Text.RegularExpressions;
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
    private static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>
    {
        ["a card"] = 1, ["two cards"] = 2, ["three cards"] = 3, ["four cards"] = 4, ["five cards"] = 5,
    };

    private const int Fewest = 1;
    private const int Most = 5;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.IsInstantOrSorcery(card)
        && Regex.Match(text, @"^Draw ([a-z ]+)\.$", RegexOptions.CultureInvariant) is { Success: true } m
        && Counts.TryGetValue(m.Groups[1].Value, out var n)
            ? new LineReading(Name, n.ToString(CultureInfo.InvariantCulture))
            : null;

    protected override string? PrintLine(LineReading reading) =>
        CountOf(reading) is { } n ? $"Draw {Counts.First(c => c.Value == n).Key}." : null;

    // The number of cards a citation's parameter stands for: the canonical invariant spelling of 1 to 5, the one
    // the reader writes, so a read, a print, a citation and the definition all accept and refuse the same values.
    private int? CountOf(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
        && int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        && n is >= Fewest and <= Most && n.ToString(CultureInfo.InvariantCulture) == reading.Parameters
            ? n
            : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        CountOf(reading) is { } n
            ? new SpellDef(Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(n)))
            : null;

    // A targetless spell that draws a fixed 1 to 5 (CR 121.1): the counts the line reads, no other and no target.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell is { Targets.Count: 0, Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: >= Fewest and <= Most } count } }
            ? new AbilitySourceCall("Spell(static _ => { }, new EffectDef.Draw("
                + $"new QuantityDef.Fixed({DefinitionLiterals.Number(count.Value)})))")
            : null;
}
