using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You gain 2 life" in a sentence of an ability (CR 119.3): the ability's controller gains that much, as the instruction
/// resolves (CR 109.5, 603.3a). A replacement or a prevention of the gain applies to it once, through the one life path
/// (CR 119.7, 614.1, 616.1). Fixed amounts and explicit player recipients share the same reader across hosts.
/// A counted amount is <see cref="CountedSentence"/>'s.
/// "You gain life equal to that creature's toughness" uses the creature named by the trigger (CR 208.3, 608.2h).
/// </summary>
public sealed class GainLifeEffectFamily : INodeFamily<EffectDef.GainLife>
{
    private const string Prefix = "you gain ";
    private const string Suffix = " life";
    internal static NamedPlayerWords Players { get; } = new("gain", "gains");
    internal const string CreatureToughness = "you gain life equal to that creature's toughness";
    internal const string ItsToughness = "you gain life equal to its toughness";
    internal const string ItsPower = "you gain life equal to its power";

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
        if (phrase.Referent == Referent.TriggeringPermanent)
        {
            if (text == CreatureToughness) return new EffectDef.GainLife(new QuantityDef.TriggeringCreatureToughness());
            if (text == ItsToughness) return new EffectDef.GainLife(new QuantityDef.TriggeringCreatureToughness(true));
            if (text == ItsPower) return new EffectDef.GainLife(new QuantityDef.TriggeringCreaturePower(true));
        }
        if (CountedSentence.Life(phrase, grammar) is var (head, counted))
            return head + " " == Prefix ? new EffectDef.GainLife(counted) : null;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal)
            || text.Length <= Prefix.Length + Suffix.Length) return null;
        var amount = text[Prefix.Length..^Suffix.Length];
        return grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = amount }) is { } read
            ? new EffectDef.GainLife(read)
            : null;
    }

    // A bare imperative is the controller's only after the trigger frame has taken off "you may".
    internal static EffectDef.GainLife? ReadFixed(string words, IGrammar grammar, bool optional, bool eventPlayer = false)
    {
        if (!words.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var subject = words.AsSpan(0, words.Length - Suffix.Length);
        if (!optional && subject.StartsWith(Prefix, StringComparison.Ordinal)) subject = subject["you ".Length..];
        if (Players.Read(subject, grammar.Targets.Count) is not { } named
            || (optional ? named.Who is not Drawers.You
                : named.Who is not (Drawers.Each or Drawers.Target)
                    && !(eventPlayer && named.Who is Drawers.ObjectController or Drawers.DefendingPlayer or Drawers.TriggeringPlayer)
                    && !words.StartsWith(Prefix, StringComparison.Ordinal))
            || CountQuantityFamily.Printing(subject[named.Offset..]) is not { } amount) return null;
        if (named.Target is { } target) grammar.DeclareTarget(target);
        return new EffectDef.GainLife(amount, named.Who is Drawers.You ? null : named.Who);
    }

    internal static string? RenderFixed(EffectDef.GainLife node, IRenderer renderer) =>
        node.Amount is QuantityDef.Fixed { Value: >= 1 and <= CountQuantityFamily.Largest } amount
            && PrefixOf(node, renderer) is { } prefix
            ? prefix + DefinitionLiterals.Number(amount.Value) + Suffix : null;

    private static string? PrefixOf(EffectDef.GainLife node, IRenderer renderer) =>
        node.Who is null or Drawers.You ? Prefix : Players.Render(node.Who, renderer);

    public string Render(EffectDef.GainLife node, IRenderer renderer) =>
        node.Amount is QuantityDef.TriggeringCreaturePower { SaysIts: true } ? ItsPower
            : node.Amount is QuantityDef.TriggeringCreatureToughness toughness
            ? toughness.SaysIts ? ItsToughness : CreatureToughness
            : CountQuantityFamily.IsCounted(node.Amount)
                ? CountedSentence.PrintLife(Prefix.TrimEnd(), node.Amount, renderer)
            : (PrefixOf(node, renderer) ?? throw new InvalidOperationException($"{Id} does not write {node}."))
                + renderer.Render(NodeKind.Quantity, node.Amount) + Suffix;
}
