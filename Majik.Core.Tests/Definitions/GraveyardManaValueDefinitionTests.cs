using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Definitions;

public sealed class GraveyardManaValueDefinitionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGraveyardTargetRoundTripsWithItsQuantityAndPrintedForm(bool inline)
    {
        var zone = new ZoneSelector(ZoneType.Graveyard, ObjectFilter.OwnedByYou & ObjectFilter.Is(CardType.Creature));
        var target = new TargetSpec(new GraveyardManaValueSelector(zone, new QuantityDef.SourcePower("this creature"), inline),
            0, 1, TargetRules.None);
        var bytes = DefinitionText.WriteValue(typeof(TargetSpec), target);

        Assert.Equal(target, DefinitionText.ReadValue(bytes, typeof(TargetSpec)));
    }
}
