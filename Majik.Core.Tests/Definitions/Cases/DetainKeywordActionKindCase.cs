using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DetainKeywordActionKindCase : RecordCase<KeywordActionKind.Detain>
{
    protected override KeywordActionKind.Detain Make() => new();
}
