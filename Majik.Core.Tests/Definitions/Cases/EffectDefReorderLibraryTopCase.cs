using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReorderLibraryTopCase : RecordCase<EffectDef.ReorderLibraryTop>
{
    protected override EffectDef.ReorderLibraryTop Make() => new(3, MayShuffle: true);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.ReorderLibraryTop(5, MayShuffle: true), new EffectDef.ReorderLibraryTop(3)];
}
