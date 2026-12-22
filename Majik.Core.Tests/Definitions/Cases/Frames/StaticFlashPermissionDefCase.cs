using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticFlashPermissionDefCase : FrameCase<StaticFlashPermissionDef>
{
    private static readonly CopyReading Permissions = new("its own permissions to cast spells at instant timing",
        (copy, _) => copy.Abilities.OfType<StaticFlashPermissionDef.Permission>().Select(a => (object?)a.Spells));

    protected override StaticFlashPermissionDef Make() => new(new CostSpellFilter.Type(CardType.Sorcery));

    protected override Shown<BuiltAbility> Built(StaticFlashPermissionDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<StaticFlashPermissionDef.Permission>());

    protected override Shown<CopySighting> OnACopy(StaticFlashPermissionDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Permissions, frame.Spells));
}
