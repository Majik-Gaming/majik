using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class IncubateKeywordActionKindCase : RecordCase<KeywordActionKind.Incubate>
{
    protected override KeywordActionKind.Incubate Make() => new();
}
