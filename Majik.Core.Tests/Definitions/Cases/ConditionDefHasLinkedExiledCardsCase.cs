using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefHasLinkedExiledCardsCase : RecordCase<ConditionDef.HasLinkedExiledCards>
{
    protected override ConditionDef.HasLinkedExiledCards Make() => new();
}