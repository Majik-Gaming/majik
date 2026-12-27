using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCastLesserSharedTypeFromHandCase : RecordCase<EffectDef.CastLesserSharedTypeFromHand>
{
    protected override EffectDef.CastLesserSharedTypeFromHand Make() =>
        new(new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 2, 1, ManaColor.Red, Seq.Of(CardSubtype.Pirate), default));
}
