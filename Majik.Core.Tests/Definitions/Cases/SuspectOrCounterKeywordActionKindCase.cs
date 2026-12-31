using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SuspectOrCounterKeywordActionKindCase : RecordCase<KeywordActionKind.SuspectOrCounter>
{
    protected override KeywordActionKind.SuspectOrCounter Make() => new();
}
