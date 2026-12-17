using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ManaOutputSetCouldProduceCase : RecordCase<ManaOutputSet.CouldProduce>
{
    protected override ManaOutputSet.CouldProduce Make() => new(ReflectedLands.OpponentControls, ColorsOnly: true);

    internal override IEnumerable<object> Different() =>
        [new ManaOutputSet.CouldProduce(ReflectedLands.YouControl, ColorsOnly: true),
            new ManaOutputSet.CouldProduce(ReflectedLands.OpponentControls, ColorsOnly: false)];
}
