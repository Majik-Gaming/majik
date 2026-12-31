using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TakeInitiativeKeywordActionCase : RecordCase<KeywordActionKind.TakeInitiative>
{
    protected override KeywordActionKind.TakeInitiative Make() => new();
}
