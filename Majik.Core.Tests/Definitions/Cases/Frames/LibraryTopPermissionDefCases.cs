using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LibraryTopLookDefCase : FrameCase<LibraryTopLookDef>
{
    private static readonly CopyReading Permissions = new("its own private library look marker",
        (copy, _) => copy.Abilities.OfType<LibraryTopLookDef.Permission>().Select(a => (object?)a.Public));

    protected override LibraryTopLookDef Make() => new();
    internal override IEnumerable<object> Different() => [new LibraryTopLookDef(Public: true)];

    protected override Shown<BuiltAbility> Built(LibraryTopLookDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<LibraryTopLookDef.Permission>(a => a.Public, frame.Public));

    protected override Shown<CopySighting> OnACopy(LibraryTopLookDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Permissions, frame.Public));
}

internal sealed class StandingZonePlayDefCase : FrameCase<StandingZonePlayDef>
{
    private static readonly CopyReading Permissions = new("its own standing permission",
        (copy, _) => copy.Abilities.OfType<StandingZonePlayDef.Permission>().Select(a => (object?)a.Definition));

    protected override StandingZonePlayDef Make() => new(ZoneType.Graveyard, StandingZoneAction.PlayLand);
    internal override IEnumerable<object> Different() =>
        [new StandingZonePlayDef(ZoneType.Library, StandingZoneAction.Cast, CardType.Creature, StandingZoneCondition.Coven)];

    protected override Shown<BuiltAbility> Built(StandingZonePlayDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<StandingZonePlayDef.Permission>(a => a.Definition, frame));

    protected override Shown<CopySighting> OnACopy(StandingZonePlayDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Permissions, frame));
}

internal sealed class LibraryTopCreatureHasteDefCase : FrameCase<LibraryTopCreatureHasteDef>
{
    private static readonly CopyReading Permissions = new("its own power-qualified library cast marker",
        (copy, _) => copy.Abilities.OfType<LibraryTopCreatureHasteDef.Permission>().Select(a => (object?)a.MinimumPower));

    protected override LibraryTopCreatureHasteDef Make() => new(4);
    internal override IEnumerable<object> Different() => [new LibraryTopCreatureHasteDef(5)];

    protected override Shown<BuiltAbility> Built(LibraryTopCreatureHasteDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<LibraryTopCreatureHasteDef.Permission>(a => a.MinimumPower, frame.MinimumPower));

    protected override Shown<CopySighting> OnACopy(LibraryTopCreatureHasteDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Permissions, frame.MinimumPower));
}
