using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ManaRiderDefScryWhenCreatureSharesTypeCase : RecordCase<ManaRiderDef.ScryWhenCreatureSharesType>
{
    protected override ManaRiderDef.ScryWhenCreatureSharesType Make() => new(1);

    internal override IEnumerable<object> Different() => [new ManaRiderDef.ScryWhenCreatureSharesType(2)];
}
