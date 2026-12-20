using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefYourCreatureSubtypeHitsAPlayerCase : RecordCase<TriggerDef.YourCreatureSubtypeHitsAPlayer>
{
    protected override TriggerDef.YourCreatureSubtypeHitsAPlayer Make() => new(CardSubtype.Dinosaur);
}
