using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in ActivatedAbilityDef (#6085, PR B).</summary>
internal static class ActivatedAbilityDefCases
{
    internal sealed class ActivatedAbilityDefCase : FrameCase<ActivatedAbilityDef>
    {
        protected override ActivatedAbilityDef Make() => new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.Mana("{R}"), new CostDef.TapSelf()), Seq.Of(TargetSpec.Target("target creature")),
            EffectDef.Pump(new Affected.Target(0), QuantityDef.Of(1), QuantityDef.Of(1)), TimingDef.AnyTime);

        protected override Shown<BuiltAbility> Built(ActivatedAbilityDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame));

        protected override Shown<CopySighting> OnACopy(ActivatedAbilityDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnActivatedAbilities, frame));
    }
}
