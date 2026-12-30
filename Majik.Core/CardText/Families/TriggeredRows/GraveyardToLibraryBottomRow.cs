using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 401.4. A targeted player puts their whole graveyard on the bottom, in random order.</summary>
internal sealed class GraveyardToLibraryBottomRow : TriggerInstructionRow
{
    private const string Suffix = " puts all the cards from their graveyard on the bottom of their library in a random order";
    private static readonly TargetSpec Player = TargetSpec.Player();
    private static readonly TargetSpec OptionalPlayer = TargetSpec.UpToOnePlayer();

    internal override string Id => "graveyard-to-library-bottom";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.GraveyardToLibraryBottom),
        InstructionHost.Trigger, ["target player" + Suffix, "up to one target player" + Suffix], RequiredText: Suffix);

    internal override bool Records(EffectDef effect) => effect is EffectDef.GraveyardToLibraryBottom;

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && (target == Player || target == OptionalPlayer);

    internal override int? TargetSlot(EffectDef effect) => (effect as EffectDef.GraveyardToLibraryBottom)?.TargetSlot;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase.Text switch
    {
        "target player" + Suffix => new EffectDef.GraveyardToLibraryBottom(session.DeclareTarget(Player)),
        "up to one target player" + Suffix => new EffectDef.GraveyardToLibraryBottom(session.DeclareTarget(OptionalPlayer)),
        _ => null,
    };

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.GraveyardToLibraryBottom bottom && renderer.Target(bottom.TargetSlot) is { } target
            && (target == Player || target == OptionalPlayer) ? target.Description + Suffix : null;
}
