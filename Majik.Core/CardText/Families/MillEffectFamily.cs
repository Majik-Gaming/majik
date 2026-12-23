using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Mill two cards" and "each player mills a card" as the instruction of an activated ability (CR 701.17): the
/// ability's controller, or every player. A triggered ability or a whole line of these words is
/// <see cref="KeywordActionLineFamily"/>'s, so it is read only as a step, which no other frame takes: mill is no step of
/// several instructions.</summary>
public sealed class MillEffectFamily : INodeFamily<EffectDef.Mill>
{
    private const string You = "mill ";
    private const string EachPlayer = "each player mills ";

    public string Id => "effect.mill";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Mill);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 701.17", "CR 701.17b", "CR 101.4", "CR 603.2c", "CR 800.4a", "CR 109.5"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462659",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Mill? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.AsStep) return null;
        var text = phrase.Text;
        var (who, at) = text.StartsWith(You, StringComparison.Ordinal) ? (Millers.You, You.Length)
            : text.StartsWith(EachPlayer, StringComparison.Ordinal) ? (Millers.EachPlayer, EachPlayer.Length)
            : (Millers.You, 0);
        if (at == 0 || Printed(text.AsSpan(at)) is not { } count) return null;
        return grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = count.ToString(CultureInfo.InvariantCulture) }) is { } amount
            ? new EffectDef.Mill(who, amount)
            : null;
    }

    // "a card", "two cards": the noun agrees with the number, so a node renders back to the words it was read from.
    private static int? Printed(ReadOnlySpan<char> words)
    {
        if (words is "a card") return 1;
        if (!words.EndsWith(" cards", StringComparison.Ordinal)) return null;
        var count = LineText.NumberOf(words[..^" cards".Length].ToString());
        return count > 1 ? count : null;
    }

    public string Render(EffectDef.Mill node, IRenderer renderer)
    {
        var count = int.Parse(renderer.Render(NodeKind.Quantity, node.Count), CultureInfo.InvariantCulture);
        var cards = count == 1 ? "a card"
            : LineText.NumberWord(count) is { } word && count > 1 ? $"{word} cards"
            : throw new InvalidOperationException($"{Id} does not write {node}.");
        return (node.Who == Millers.You ? You : EachPlayer) + cards;
    }
}
