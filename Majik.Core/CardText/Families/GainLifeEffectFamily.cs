using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You gain 2 life" in a sentence of an ability (CR 119.3): the ability's controller gains that much, as the instruction
/// resolves (CR 109.5, 603.3a). A replacement or a prevention of the gain applies to it once, through the one life path
/// (CR 119.7, 614.1, 616.1); this reader only says how much. The amount is a <see cref="NodeKind.Quantity"/>. Another player's
/// life ("target player gains", "each opponent gains") and "that much" are other readings. A counted amount is
/// <see cref="CountedSentence"/>'s.
/// "You gain life equal to that creature's toughness" uses the creature named by the trigger (CR 208.3, 608.2h).
/// </summary>
public sealed class GainLifeEffectFamily : INodeFamily<EffectDef.GainLife>
{
    private const string Prefix = "you gain ";
    private const string Suffix = " life";
    private const string CreatureToughness = "you gain life equal to that creature's toughness";

    public string Id => "effect.gain-life";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.GainLife);

    // Played by the lines that hold it, in the triggered line's games: hand, library and life of every seat.
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 119.3", "CR 119.7", "CR 614.1", "CR 603.3a", "CR 208.3", "CR 608.2h"],
        Item = "Majik-Gaming/majik#6546",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.GainLife? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == CreatureToughness && phrase.Referent == Referent.TriggeringPermanent)
            return new EffectDef.GainLife(new QuantityDef.TriggeringCreatureToughness());
        if (CountedSentence.Life(phrase, grammar) is var (head, counted))
            return head + " " == Prefix ? new EffectDef.GainLife(counted) : null;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal)
            || text.Length <= Prefix.Length + Suffix.Length) return null;
        var amount = text[Prefix.Length..^Suffix.Length];
        return grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = amount }) is { } read
            ? new EffectDef.GainLife(read)
            : null;
    }

    public string Render(EffectDef.GainLife node, IRenderer renderer) =>
        node.Amount is QuantityDef.TriggeringCreatureToughness
            ? CreatureToughness
            : CountQuantityFamily.IsCounted(node.Amount)
                ? CountedSentence.PrintLife(Prefix.TrimEnd(), node.Amount, renderer)
            : Prefix + renderer.Render(NodeKind.Quantity, node.Amount) + Suffix;
}
