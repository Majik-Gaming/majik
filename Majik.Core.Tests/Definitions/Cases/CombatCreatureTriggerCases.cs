using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class BlocksCreatureSelfCase : RecordCase<TriggerDef.BlocksCreatureSelf>
{
    protected override TriggerDef.BlocksCreatureSelf Make() => new();
}

internal sealed class HitsCreatureSelfCase : RecordCase<TriggerDef.HitsCreatureSelf>
{
    protected override TriggerDef.HitsCreatureSelf Make() => new("this land");
}
