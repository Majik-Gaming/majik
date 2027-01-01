using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class RingKeywordActionCase : RecordCase<KeywordActionKind.Tempt>
{
    protected override KeywordActionKind.Tempt Make() => new();
}
