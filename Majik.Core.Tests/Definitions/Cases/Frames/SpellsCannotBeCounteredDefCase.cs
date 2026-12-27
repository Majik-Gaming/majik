using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Rules;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SpellsCannotBeCounteredDefCase : FrameCase<SpellsCannotBeCounteredDef>
{
    private static readonly CopyReading Protects = new("its own protections of spells from counters",
        (copy, _) => copy.Abilities.OfType<SpellsCannotBeCounteredAbility>().Select(a => (object?)a.Definition));

    protected override SpellsCannotBeCounteredDef Make() => new(new CostSpellFilter.Type(CardType.Creature), YoursOnly: true);

    internal override IEnumerable<object> Different() =>
        [Make() with { Filter = new CostSpellFilter.Any() }, Make() with { YoursOnly = false }, Make() with { IncludesAbilities = true }];

    protected override Shown<BuiltAbility> Built(SpellsCannotBeCounteredDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<SpellsCannotBeCounteredAbility>(ability => ability.Definition, frame));

    protected override Shown<CopySighting> OnACopy(SpellsCannotBeCounteredDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Protects, frame));
}
