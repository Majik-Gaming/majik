using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.Destroy"/> (#6427).</summary>
internal sealed class EffectDefDestroyCase : RecordCase<EffectDef.Destroy>
{
    protected override EffectDef.Destroy Make() => new(new Affected.Target(0));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.Destroy(new Affected.Target(1)),
        new EffectDef.Destroy(new Affected.ThisObject()),
        new EffectDef.Destroy(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature)))),
        new EffectDef.Destroy(new Affected.Target(0)) { CantBeRegenerated = true },
    ];
}
