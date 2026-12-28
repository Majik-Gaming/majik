using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DrawReplacementDefCase : NoGeneratedCardYetFrameCase<DrawReplacementDef>
{
    protected override DrawReplacementDef Make() =>
        new(TriggerPlayer.You, new EffectDef.Draw(QuantityDef.Of(2)), "Draw two cards instead?");
}
