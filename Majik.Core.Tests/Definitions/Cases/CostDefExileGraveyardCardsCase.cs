using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CostDefExileGraveyardCardsCase : RecordCase<CostDef.ExileGraveyardCards>
{
    protected override CostDef.ExileGraveyardCards Make() => new(1, CardType.Creature);

    internal override IEnumerable<object> Different() => [new CostDef.ExileGraveyardCards(2, CardType.Creature)];
}
