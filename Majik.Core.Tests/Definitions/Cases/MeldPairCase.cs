using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class MeldPairCase : RecordCase<MeldPair>
{
    internal override IEnumerable<object> Different() =>
    [
        new MeldPair("Bruna", "Gisela", "Hanweir"),
        new MeldPair("Gisela", "Gisela", "Brisela"),
    ];

    protected override MeldPair Make() => new MeldPair("Bruna", "Gisela", "Brisela");
}
