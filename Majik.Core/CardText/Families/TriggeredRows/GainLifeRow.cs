using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Gain a fixed amount of life (CR 119.3).</summary>
internal sealed class GainLifeRow : TriggerInstructionRow
{
    internal override string Id => "gain-life";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["gain ", "you gain "];
    internal override bool Records(EffectDef effect) => effect is EffectDef.GainLife;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } };
}
