using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ExileTargetThenByTypeCase : RecordCase<EffectDef.ExileTargetThenByType>
{
    protected override EffectDef.ExileTargetThenByType Make() => new(0, CardType.Land,
        new EffectDef.AddFixedMana("{G}"), new EffectDef.GainLife(QuantityDef.Of(2)));

    internal override IEnumerable<object> Different() =>
        [Make() with { Slot = 1 }, Make() with { Type = CardType.Artifact }, Make() with { IfType = Make().Otherwise! },
            Make() with { Otherwise = null }];
}
