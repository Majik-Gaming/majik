using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 707.12. Copy the targeted card that this same instruction exiles, then offer to cast the copy for its costs.</summary>
internal sealed class ExileThenCastCopyRow : TriggerInstructionRow
{
    private const string Start = "exile ";
    private const string Suffix = ". Copy it. You may cast the copy";
    private const string Required = "target instant or sorcery card from your graveyard";
    private static readonly TargetSpec Card = GraveyardTargetPhrase.Read(Required)!;
    private static readonly TargetSpec OptionalCard = GraveyardTargetPhrase.Read("up to one " + Required)!;

    internal override string Id => "exile-then-cast-copy";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ExileThenCastCopy),
        InstructionHost.Trigger, [Start + Required + Suffix, Start + "up to one " + Required + Suffix], RequiredText: Suffix);

    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileThenCastCopy;

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && (target == Card || target == OptionalCard);

    internal override int? TargetSlot(EffectDef effect) => (effect as EffectDef.ExileThenCastCopy)?.TargetSlot;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase.Text switch
    {
        Start + Required + Suffix => new EffectDef.ExileThenCastCopy(session.DeclareTarget(Card)),
        Start + "up to one " + Required + Suffix => new EffectDef.ExileThenCastCopy(session.DeclareTarget(OptionalCard)),
        _ => null,
    };

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ExileThenCastCopy copy && renderer.Target(copy.TargetSlot) is { } target
            && (target == Card || target == OptionalCard)
            ? Start + (target.Min == 0 ? "up to one " : "") + Required + Suffix : null;
}
