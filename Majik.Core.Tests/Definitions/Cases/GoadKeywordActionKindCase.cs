using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GoadKeywordActionKindCase : RecordCase<KeywordActionKind.Goad>
{
    protected override KeywordActionKind.Goad Make() => new();

    internal override IEnumerable<object> Different() => [new KeywordActionKind.Goad(GoadBlockTiming.BlockThenGoad)];
}
