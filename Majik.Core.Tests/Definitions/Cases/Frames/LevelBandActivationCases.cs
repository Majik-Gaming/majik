using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in LevelBandActivation (#6085, PR B).</summary>
internal static class LevelBandActivationCases
{
    internal sealed class LevelBandActivationCase : NoGeneratedCardYetFrameCase<LevelBandActivation>
    {
        protected override LevelBandActivation Make() => new LevelBandActivation(new PtEffects.Band(2, 4, 3, 3),
            Seq.Of(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default,
                EffectDef.Grant(new Affected.ThisObject(), "Flying"), TimingDef.AnyTime)));
    }
}
