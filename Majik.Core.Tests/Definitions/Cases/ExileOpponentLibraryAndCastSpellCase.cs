using Majik.Core.CardText;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ExileOpponentLibraryAndCastSpellCase : RecordCase<EffectDef.ExileOpponentLibraryAndCastSpell>
{
    protected override EffectDef.ExileOpponentLibraryAndCastSpell Make() => new(0, new QuantityDef.Fixed(2));
}
