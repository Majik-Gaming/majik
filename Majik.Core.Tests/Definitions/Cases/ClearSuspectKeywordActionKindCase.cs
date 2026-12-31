using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ClearSuspectKeywordActionKindCase : RecordCase<KeywordActionKind.ClearSuspect>
{
    protected override KeywordActionKind.ClearSuspect Make() => new();
}
