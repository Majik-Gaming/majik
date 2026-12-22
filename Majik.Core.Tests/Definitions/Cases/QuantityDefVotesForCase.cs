using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefVotesForCase : RecordCase<QuantityDef.VotesFor>
{
    protected override QuantityDef.VotesFor Make() => new("wild");

    internal override IEnumerable<object> Different() => [new QuantityDef.VotesFor("free")];

    internal override IEnumerable<Action> Refused() =>
    [
        () => _ = new QuantityDef.VotesFor(" "),
        () => _ = new QuantityDef.VotesFor(null!),
    ];
}
