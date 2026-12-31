using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed amounts of mill (CR 701.17). The shared instruction row handles named players, while
/// the existing activation and step readers keep their established self and each-player forms.</summary>
public sealed class MillEffectFamily : INodeFamily<EffectDef.Mill>
{
    internal static NamedPlayerWords Players { get; } = new("mill", "mills");

    public string Id => "effect.mill";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.Mill);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 701.17", "CR 701.17b", "CR 101.4", "CR 603.2c", "CR 800.4a", "CR 109.5"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462659",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Mill? Read(Phrase phrase, IGrammar grammar) =>
        phrase.AsStep && (phrase.Text.StartsWith("mill ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("each player mills ", StringComparison.Ordinal))
            && ReadNamed(phrase.Text, grammar) is { Count: QuantityDef.Fixed { Value: <= 5 } } legacy
            ? legacy : null;

    internal static EffectDef.Mill? ReadNamed(string text, IGrammar grammar, TriggerAmountKind eventAmount = TriggerAmountKind.None)
    {
        var explicitYou = text.StartsWith("you mill ", StringComparison.Ordinal);
        if (explicitYou) text = text["you ".Length..];
        if (Players.Read(text, grammar.Targets.Count) is not { } subject) return null;
        var words = text.AsSpan(subject.Offset);
        var count = CardCount.Read(words, extended: true) is { } printed ? QuantityDef.Of(printed)
            : subject.Who is Drawers.TriggeringPlayer && words.SequenceEqual("that many cards")
                ? QuantityDef.TriggeringEventAmount.DamageOf(eventAmount) : null;
        if (count is null) return null;
        if (subject.Target is { } target) grammar.DeclareTarget(target);
        return new EffectDef.Mill(subject.Who, count, explicitYou);
    }

    internal static string? CountWords(int count) => CardCount.Words(count, extended: true);

    internal static string? RenderWords(EffectDef.Mill mill, IRenderer renderer) =>
        Players.Render(mill.Who, renderer) is { } subject
        && (mill.Count is QuantityDef.Fixed count ? CountWords(count.Value)
            : QuantityDef.TriggeringEventAmount.IsDamage(mill.Count) ? "that many cards" : null) is { } cards
            ? (mill.ExplicitYou ? "you " : "") + subject + cards : null;

    public string Render(EffectDef.Mill node, IRenderer renderer) =>
        RenderWords(node, renderer) ?? throw new InvalidOperationException($"{Id} does not write {node}.");
}
