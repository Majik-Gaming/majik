using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AdaptKeywordActionKindCase : RecordCase<KeywordActionKind.Adapt>
{
    protected override KeywordActionKind.Adapt Make() => new();
}
