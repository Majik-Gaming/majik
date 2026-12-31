using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReorderLibraryTopCase : RecordCase<EffectDef.ReorderLibraryTop>
{
    protected override EffectDef.ReorderLibraryTop Make() => new(5, MayShuffle: true)
    {
        Owner = new Drawers.Target(0),
        LeaveOrder = true,
        ThenShuffle = true,
    };

    internal override IEnumerable<object> Different() =>
        [
            new EffectDef.ReorderLibraryTop(5, MayShuffle: true),
            new EffectDef.ReorderLibraryTop(3),
            new EffectDef.ReorderLibraryTop(1) { LeaveOrder = true, Owner = new Drawers.Target(0),
                Placement = EffectDef.TopCardPlacement.MayToGraveyard },
            new EffectDef.ReorderLibraryTop(0) { Amount = QuantityDef.AnnouncedX },
        ];
}
