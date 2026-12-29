using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PopulateKeywordActionKindCase : RecordCase<KeywordActionKind.Populate>
{
    protected override KeywordActionKind.Populate Make() => new();
}
