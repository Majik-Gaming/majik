using Majik.Core.Keywords;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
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

        // CR 702.122a: a crew line is a keyword line, so a card with its frame carries the "Crew N" keyword beside the ability
        // (CR 707.2: copiable).
        private static readonly CopyReading CrewKeyword = new("the Crew keyword",
            (copy, _) => copy.HasEffectiveKeyword("Crew") ? ["Crew"] : [], eachOnce: true);

        protected override Shown<BuiltAbility> Built(ActivatedAbilityDef frame) =>
            CrewPower(frame) is { } power
                ? Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(k => (k.Keyword, k.Arg), ("Crew", (int?)power)), Activation(frame))
                : Station.Is(frame)
                    // CR 702.184a: a station line is a keyword line too.
                    ? Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(k => k.Keyword, Station.Keyword), Activation(frame))
                    : LevelUpFamily.IsLevelUp(frame)
                        ? Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(k => k.Keyword, LevelUpFamily.Keyword),
                            Activation(frame))
                        : Shown<BuiltAbility>.Of(Activation(frame));

        protected override Shown<CopySighting> OnACopy(ActivatedAbilityDef frame) =>
            CrewPower(frame) is null
                ? Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnActivatedAbilities, frame))
                : Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnActivatedAbilities, frame), new CopySighting(CrewKeyword, "Crew"));

        private static BuiltAbility Activation(ActivatedAbilityDef frame) =>
            BuiltAbility.Of<ActivatedAbility>(ability => ability.Definition, frame);

        private static int? CrewPower(ActivatedAbilityDef frame) =>
            frame is { Effect: EffectDef.BecomeCrewed, Costs: [CostDef.TapTotalPower { Crews: true } crew] } ? crew.Power : null;
    }
}
