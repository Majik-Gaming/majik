using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SuspectKeywordActionKindCase : RecordCase<KeywordActionKind.Suspect>
{
    protected override KeywordActionKind.Suspect Make() => new();
}
