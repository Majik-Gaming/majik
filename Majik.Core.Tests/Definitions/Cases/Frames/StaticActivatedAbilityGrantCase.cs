using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticActivatedAbilityGrantCase : FrameCase<StaticActivatedAbilityGrant>
{
    protected override StaticActivatedAbilityGrant Make() => new(ObjectFilter.Is(CardType.Artifact),
        new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default,
            new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Food), TimingDef.AnyTime),
        "{T}: Create a Food token.");

    protected override Shown<BuiltAbility> Built(StaticActivatedAbilityGrant frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(StaticActivatedAbilityGrant frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveAbilityGrants, new AbilityDef.Activated(frame.QuotedText)));
}
