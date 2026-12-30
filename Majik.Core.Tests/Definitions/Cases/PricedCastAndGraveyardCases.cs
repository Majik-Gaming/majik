using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class GraveyardToLibraryBottomCase : RecordCase<EffectDef.GraveyardToLibraryBottom>
{
    protected override EffectDef.GraveyardToLibraryBottom Make() => new(0);
    internal override IEnumerable<object> Different() => [Make() with { TargetSlot = 1 }];
}

internal sealed class ExileThenCastCopyCase : RecordCase<EffectDef.ExileThenCastCopy>
{
    protected override EffectDef.ExileThenCastCopy Make() => new(0);
    internal override IEnumerable<object> Different() => [Make() with { TargetSlot = 1 }];
}
