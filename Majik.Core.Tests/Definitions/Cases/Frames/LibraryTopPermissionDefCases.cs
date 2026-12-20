using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LibraryTopLookDefCase : FrameCase<LibraryTopLookDef>
{
    private static readonly CopyReading Permissions = new("its own private library look marker",
        (copy, _) => copy.Abilities.OfType<LibraryTopLookDef.Permission>().Select(_ => (object?)true));

    protected override LibraryTopLookDef Make() => new();

    protected override Shown<BuiltAbility> Built(LibraryTopLookDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<LibraryTopLookDef.Permission>());

    protected override Shown<CopySighting> OnACopy(LibraryTopLookDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Permissions, true));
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
