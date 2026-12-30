using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Draw a card" and "draw two cards" in a sentence of an ability (CR 121.1): the ability's controller draws that many, one
/// at a time as the instruction resolves (CR 121.2, 109.5, 603.3a). Each draw is replaced on its own and an empty library is
/// tried and not drawn from (CR 121.2a, 121.2b, 614.11, 704.5b); the shared draw path decides, not this reader. "A" is one,
/// and "one", a player other than the controller, "may" and a draw that
/// is followed by another instruction are other readings, not this one's. The amount is a <see cref="NodeKind.Quantity"/>:
/// the words give a number, and the number is read as any other amount. A counted number is <see cref="CountedSentence"/>'s.
/// </summary>
public sealed partial class DrawEffectFamily : INodeFamily<EffectDef.Draw>
{
    [GeneratedRegex(@"^draw (?<n>a|two|three|four|five) card(?<s>s?)$")]
    private static partial Regex Printed();

    public string Id => "effect.draw";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Draw);

    // Played by the lines that hold it, in the triggered line's games: hand, library and life of every seat.
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 121.1", "CR 121.2", "CR 121.2a", "CR 121.2b", "CR 614.11", "CR 704.5b", "CR 603.3a"],
        Item = "Majik-Gaming/majik#6546",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Draw? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m)
            return CountedSentence.Cards(phrase, grammar) is { } counted ? new EffectDef.Draw(counted) : null;
        var number = m.Groups["n"].Value;
        var count = number == "a" ? 1 : LineText.NumberOf(number);
        // "a card", "two cards": the noun agrees with the number, so a node renders back to the words it was read from.
        if ((count == 1) != (m.Groups["s"].Length == 0)) return null;
        return grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = count.ToString(CultureInfo.InvariantCulture) }) is { } amount
            ? new EffectDef.Draw(amount)
            : null;
    }

    public string Render(EffectDef.Draw node, IRenderer renderer)
    {
        if (CountQuantityFamily.IsCounted(node.Count)) return CountedSentence.PrintCards(node.Count, renderer);
        // The subject is read by the triggered line's draw row, and written back here.
        if (node.NamesYou) return "you " + Render(node with { NamesYou = false }, renderer);
        var count = int.Parse(renderer.Render(NodeKind.Quantity, node.Count), CultureInfo.InvariantCulture);
        return count == 1 ? "draw a card"
            : LineText.NumberWord(count) is { } word && count > 1 ? $"draw {word} cards"
            : throw new InvalidOperationException($"{Id} does not write {node}.");
    }
}
