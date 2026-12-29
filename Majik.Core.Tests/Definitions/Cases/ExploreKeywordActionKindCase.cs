using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ExploreKeywordActionKindCase : RecordCase<KeywordActionKind.Explore>
{
    protected override KeywordActionKind.Explore Make() => new();
}
