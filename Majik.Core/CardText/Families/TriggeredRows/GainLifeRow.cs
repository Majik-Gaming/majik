using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed gain for the resolving controller, target or group (CR 109.5, 115.1, 119.3).
/// The trigger frame supplies the choice for "you may gain" (CR 603.5).</summary>
internal sealed class GainLifeRow : TriggerInstructionRow
{
    internal override string Id => "gain-life";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["gain ", "you gain "];
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.GainLife),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger,
        ["you gain ", .. GainLifeEffectFamily.Players.Prefixes], RequiredText: " life");

    internal override bool Records(EffectDef effect) => effect is EffectDef.GainLife;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.GainLife
        { Who: null or Drawers.You, Amount: QuantityDef.Fixed { Value: > 0 } };
    internal override bool MatchesExposed(EffectDef effect) => Matches(effect) || effect is EffectDef.GainLife
        { Who: Drawers.Target or Drawers.Each, Amount: QuantityDef.Fixed { Value: > 0 } };

    internal override bool MayBeOptional(EffectDef effect) => Matches(effect);
    internal override string OptionalWords(string words) => words["you ".Length..];

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is not null ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target) : base.Takes(effect, targets);
    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.GainLife { Who: Drawers.Target target } ? target.Slot : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        GainLifeEffectFamily.ReadFixed(SliceInfo.Lower(phrase.Text), session, optional: false);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        MatchesExposed(effect) ? GainLifeEffectFamily.RenderFixed((EffectDef.GainLife)effect, renderer) : null;
}
