using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class VentureKeywordActionCase : RecordCase<KeywordActionKind.Venture>
{
    protected override KeywordActionKind.Venture Make() => new();
}
