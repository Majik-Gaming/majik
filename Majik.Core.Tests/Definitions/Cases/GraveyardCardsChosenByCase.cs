using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardCardsChosenByCase : RecordCase<GraveyardCards.ChosenBy>
{
    protected override GraveyardCards.ChosenBy Make() => new(0);

    internal override IEnumerable<object> Different() => [new GraveyardCards.ChosenBy(1)];
}
