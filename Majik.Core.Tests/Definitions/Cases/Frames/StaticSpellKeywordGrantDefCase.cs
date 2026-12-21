using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StaticSpellKeywordGrantDefCase : FrameCase<StaticSpellKeywordGrantDef>
{
    private static readonly CopyReading Grants = new("its own grants of a keyword to the spells its controller casts",
        (copy, _) => copy.Abilities.OfType<StaticSpellKeywordGrantDef.Grant>().Select(a => (object?)a.Definition));

    protected override StaticSpellKeywordGrantDef Make() =>
        new(new CostSpellFilter.Type(CardType.Enchantment), SpellOrigin.Hand, GrantedSpellKeyword.Cascade);

    protected override Shown<BuiltAbility> Built(StaticSpellKeywordGrantDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<StaticSpellKeywordGrantDef.Grant>(ability => ability.Definition, frame));

    protected override Shown<CopySighting> OnACopy(StaticSpellKeywordGrantDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Grants, frame));
}
