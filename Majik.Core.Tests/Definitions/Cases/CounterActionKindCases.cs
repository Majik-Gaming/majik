using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class BolsterKeywordActionKindCase : RecordCase<KeywordActionKind.Bolster>
{
    protected override KeywordActionKind.Bolster Make() => new();
}

internal sealed class EndureKeywordActionKindCase : RecordCase<KeywordActionKind.Endure>
{
    protected override KeywordActionKind.Endure Make() => new();
}

internal sealed class BlightKeywordActionKindCase : RecordCase<KeywordActionKind.Blight>
{
    protected override KeywordActionKind.Blight Make() => new(EachOpponent: true);
}

internal sealed class QuantityDefAllSourceCountersCase : RecordCase<QuantityDef.AllSourceCounters>
{
    protected override QuantityDef.AllSourceCounters Make() => new();
}
