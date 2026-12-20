using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticCreatureFlashPermissionDefCase : FrameCase<StaticCreatureFlashPermissionDef>
{
    private static readonly CopyReading Permissions = new("its own permissions to cast creatures at instant timing",
        (copy, _) => copy.Abilities.OfType<StaticCreatureFlashPermissionDef.Permission>().Select(a => (object?)a.Color));

    protected override StaticCreatureFlashPermissionDef Make() => new(ManaColor.Green);

    protected override Shown<BuiltAbility> Built(StaticCreatureFlashPermissionDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<StaticCreatureFlashPermissionDef.Permission>());

    protected override Shown<CopySighting> OnACopy(StaticCreatureFlashPermissionDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Permissions, frame.Color));
}
