using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The controller discards a fixed number with the existing discard instruction (CR 701.9a).</summary>
internal sealed class ControllerDiscardStepRow : TriggerInstructionRow
{
    internal override string Id => "discard-step";
    internal override bool HasTriggerRoute => false;
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["discard ", "you discard "];
    internal override bool Records(EffectDef effect) => effect is EffectDef.Discard;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.Discard;
}
