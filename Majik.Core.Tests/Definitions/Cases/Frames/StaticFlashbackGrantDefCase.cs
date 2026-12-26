using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticFlashbackGrantDefCase : FrameCase<StaticFlashbackGrantDef>
{
    private static readonly CopyReading Grants = new("grants flashback to the controller's graveyard",
        (copy, _) => copy.Abilities.OfType<StaticFlashbackGrantDef.Grant>().Select(ability => (object?)ability.Definition));

    protected override StaticFlashbackGrantDef Make() => new(DuringYourTurn: true);

    protected override Shown<BuiltAbility> Built(StaticFlashbackGrantDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<StaticFlashbackGrantDef.Grant>(ability => ability.Definition, frame));

    protected override Shown<CopySighting> OnACopy(StaticFlashbackGrantDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Grants, frame));
}
