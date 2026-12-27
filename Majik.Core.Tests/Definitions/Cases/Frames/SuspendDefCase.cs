using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Simulation;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SuspendDefCase : FrameCase<SuspendDef>
{
    protected override SuspendDef Make() => new(2, "{1}{U}");

    protected override Shown<BuiltAbility> Built(SuspendDef frame) =>
        Shown<BuiltAbility>.Of(
            BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Arg, marker.Parameter),
                (SuspendAbility.Keyword, (int?)frame.TimeCounters, SuspendOracleParser.Parameters(frame.TimeCounters, frame.Mana))),
            BuiltAbility.Of<TriggeredAbility>(ability => Kind(ability), SuspendTrigger.Upkeep),
            BuiltAbility.Of<TriggeredAbility>(ability => Kind(ability), SuspendTrigger.LastCounter));

    protected override Shown<CopySighting> OnACopy(SuspendDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnTriggeredAbilities,
            SuspendAbility.FrameOf(SuspendTrigger.Upkeep), SuspendAbility.FrameOf(SuspendTrigger.LastCounter)));

    private static SuspendTrigger? Kind(TriggeredAbility ability) =>
        (ability.Program as TriggerProgram.SuspendProgram)?.Kind;
}
