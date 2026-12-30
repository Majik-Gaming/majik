using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class MillThenTakeCase : RecordCase<EffectDef.MillThenTake>
{
    protected override EffectDef.MillThenTake Make() => new(4, new CostSpellFilter.Type(CardType.Land));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.MillThenTake(3, new CostSpellFilter.Type(CardType.Land)),
        new EffectDef.MillThenTake(4, new CostSpellFilter.Type(CardType.Creature)),
        new EffectDef.MillThenTake(4, new CostSpellFilter.Type(CardType.Land)) { Called = EffectDef.MilledName.TheMilledCards },
        new EffectDef.MillThenTake(4, new CostSpellFilter.Type(CardType.Land)) { SameSentence = true },
    ];
}
