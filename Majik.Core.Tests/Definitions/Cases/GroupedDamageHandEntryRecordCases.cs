using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefYourCreatureSubtypeGroupHitsAPlayerCase : RecordCase<TriggerDef.YourCreatureSubtypeGroupHitsAPlayer>
{
    protected override TriggerDef.YourCreatureSubtypeGroupHitsAPlayer Make() => new(CardSubtype.Dragon);
}

internal sealed class EffectDefMayPutPermanentFromHandWithinDamageCase : RecordCase<EffectDef.MayPutPermanentFromHandWithinDamage>
{
    protected override EffectDef.MayPutPermanentFromHandWithinDamage Make() => new();
}
