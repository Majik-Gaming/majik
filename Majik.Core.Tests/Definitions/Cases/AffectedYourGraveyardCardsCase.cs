using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedYourGraveyardCardsCase : RecordCase<Affected.YourGraveyardCards>
{
    protected override Affected.YourGraveyardCards Make() =>
        new(ObjectFilter.Is(CardType.Creature), ExceptSacrificed: true);
}
