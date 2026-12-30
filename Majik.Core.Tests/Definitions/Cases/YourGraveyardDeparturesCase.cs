using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class YourGraveyardDeparturesCase : RecordCase<TriggerDef.YourGraveyardDepartures>
{
    protected override TriggerDef.YourGraveyardDepartures Make() => new(Seq.Of(CardType.Artifact, CardType.Creature));

    internal override IEnumerable<object> Different() =>
        [new TriggerDef.YourGraveyardDepartures(Seq.Of(CardType.Creature))];
}
