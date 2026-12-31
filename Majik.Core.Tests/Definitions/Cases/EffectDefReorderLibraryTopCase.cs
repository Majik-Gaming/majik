using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReorderLibraryTopCase : RecordCase<EffectDef.ReorderLibraryTop>
{
    protected override EffectDef.ReorderLibraryTop Make() => new(5, MayShuffle: true)
    {
        Owner = new Drawers.Target(0),
        LeaveOrder = true,
    };

    internal override IEnumerable<object> Different() =>
        [
            new EffectDef.ReorderLibraryTop(5, MayShuffle: true),
            new EffectDef.ReorderLibraryTop(3),
            new EffectDef.ReorderLibraryTop(1) { Owner = new Drawers.Target(0),
                Pick = new(EffectDef.LookDestination.Graveyard, May: true) },
            new EffectDef.ReorderLibraryTop(0) { Amount = QuantityDef.AnnouncedX },
        ];
}

internal sealed class EffectDefTopPickCase : RecordCase<EffectDef.TopPick>
{
    protected override EffectDef.TopPick Make() => new(EffectDef.LookDestination.Graveyard, May: true);

    internal override IEnumerable<object> Different() =>
        [
            Make() with { To = EffectDef.LookDestination.Exile },
            Make() with { Rest = EffectDef.LookRemainder.ChosenTop },
            Make() with { May = false },
            Make() with { SaysThatPlayers = true },
        ];
}
