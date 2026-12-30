using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class RevealedHandRow : TriggerInstructionRow
{
    internal override string Id => "revealed-hand";
    internal override bool Records(EffectDef effect) => effect is EffectDef.ChooseFromRevealedHand;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.ChooseFromRevealedHand { Slot: 0 };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && (target == TargetSpec.Player() || target == TargetSpec.Opponent());

    internal override EffectDef? Read(Phrase words, Grammar.Session session) =>
        RevealedHandWords.Read(words.Text) is var (quality, target, to)
            ? new EffectDef.ChooseFromRevealedHand(session.DeclareTarget(target), quality, to) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ChooseFromRevealedHand choice ? RevealedHandWords.Write(choice, renderer.Target(choice.Slot)) : null;
}
