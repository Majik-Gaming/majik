using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefControlledByNamedPlayerCase : RecordCase<QuantityDef.ControlledByNamedPlayer>
{
    protected override QuantityDef.ControlledByNamedPlayer Make() => new(
        Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.YouControl)),
        QuantityDef.CountedPlayer.ThatPlayer);
}
