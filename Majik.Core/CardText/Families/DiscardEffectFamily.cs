using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Discard a card" and "discard two cards" as one instruction of a line of several (CR 701.9a, 608.2c;
/// <see cref="OrderedSteps"/>): the ability's controller chooses that many cards of their own hand. A discard of another
/// player, at random, of the whole hand, of a kind or "unless" is no reading of this one.</summary>
public sealed class DiscardEffectFamily : INodeFamily<EffectDef.Discard>
{
    private const string Verb = "discard ";

    public string Id => "effect.discard";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Discard);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 701.9a", "CR 701.9b", "CR 608.2c", "CR 609.3", "CR 109.5"],
        Item = OrderedSteps.Item,
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Discard? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!phrase.AsStep || !text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        var cards = text.AsSpan(Verb.Length);
        if (cards is "a card") return new EffectDef.Discard(1);
        if (!cards.EndsWith(" cards", StringComparison.Ordinal)) return null;
        var count = LineText.NumberOf(cards[..^" cards".Length].ToString());
        return count > 1 ? new EffectDef.Discard(count) : null;
    }

    public string Render(EffectDef.Discard node, IRenderer renderer) =>
        // "Unless" is its spell row's to write; these words would drop it.
        node.UnlessKind is not null ? throw new InvalidOperationException($"{Id} does not write an \"unless\".")
        : node.Count == 1 ? Verb + "a card"
        : LineText.NumberWord(node.Count) is { } word ? Verb + word + " cards"
        : throw new InvalidOperationException($"{Id} does not write {node.Count.ToString(CultureInfo.InvariantCulture)} cards.");
}
