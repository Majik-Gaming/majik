using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>A loyalty ability (CR 606): the card and a copy of it (CR 707.2) each hold one that changes loyalty by the
/// frame's number and does the frame's effect, with the copy as its source.</summary>
internal sealed class LoyaltyAbilityDefCase : FrameCase<LoyaltyAbilityDef>
{
    private static readonly CopyReading OwnLoyaltyAbilities = new("its own loyalty abilities",
        (copy, _) => copy.Abilities.OfType<LoyaltyAbility>()
            .Where(a => ReferenceEquals(a.Source, copy)).Select(a => (object?)Read(a)));

    protected override LoyaltyAbilityDef Make() => new(-2, Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(1)));

    internal override IEnumerable<object> Different() =>
    [
        new LoyaltyAbilityDef(1, Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(1))),
        new LoyaltyAbilityDef(-2, Seq.Of(TargetSpec.Target("target creature")), new EffectDef.Draw(new QuantityDef.Fixed(1))),
        new LoyaltyAbilityDef(-2, Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(2))),
    ];

    protected override Shown<BuiltAbility> Built(LoyaltyAbilityDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<LoyaltyAbility>(a => Read(a), Said(frame)));

    protected override Shown<CopySighting> OnACopy(LoyaltyAbilityDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(OwnLoyaltyAbilities, Said(frame)));

    private static (int, int, EffectDef) Said(LoyaltyAbilityDef frame) => (frame.Change, frame.Targets.Count, frame.Effect);

    private static (int, int, EffectDef) Read(LoyaltyAbility ability) =>
        (ability.LoyaltyChange, ability.TargetRequests.Count,
            ((ActivatedAbilityDef.BoundEffect)ability.Effects.Single()).Node);
}
