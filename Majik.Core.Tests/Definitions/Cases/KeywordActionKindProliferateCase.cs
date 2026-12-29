using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class KeywordActionKindProliferateCase : RecordCase<KeywordActionKind.Proliferate>
{
    protected override KeywordActionKind.Proliferate Make() => new();
}
