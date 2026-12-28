using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.Exile"/> (#6518).</summary>
internal sealed class EffectDefExileCase : RecordCase<EffectDef.Exile>
{
    private static Affected.Each Group(CardType type) => new(Selector.Permanents(ObjectFilter.Is(type)));

    protected override EffectDef.Exile Make() => new(Group(CardType.Creature));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.Exile(Group(CardType.Land)),
        new EffectDef.Exile(new Affected.ThisObject()),
        new EffectDef.Exile(Group(CardType.Creature)) { ForLinked = true },
        new EffectDef.Exile(Group(CardType.Creature)) { ForLinked = true, UntilSourceLeaves = "this enchantment" },
    ];
}

/// <summary>The example of <see cref="ManaValueBound"/> (#6518).</summary>
internal sealed class ManaValueBoundCase : RecordCase<ManaValueBound>
{
    protected override ManaValueBound Make() => new(new QuantityDef.Fixed(3), AtLeast: false);

    internal override IEnumerable<object> Different() =>
    [
        new ManaValueBound(new QuantityDef.Fixed(2), AtLeast: false),
        new ManaValueBound(new QuantityDef.Fixed(3), AtLeast: true),
        new ManaValueBound(QuantityDef.AnnouncedX, AtLeast: false),
    ];
}
