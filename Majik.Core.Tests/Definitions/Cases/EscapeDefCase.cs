using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EscapeDefCase : RecordCase<EscapeDef>
{
    protected override EscapeDef Make() => new("{3}{B}", 5);

    internal override IEnumerable<object> Different() => [new EscapeDef("{B}", 5), new EscapeDef("{3}{B}", 4)];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new EscapeDef("{3}{B}", 1))];
}
