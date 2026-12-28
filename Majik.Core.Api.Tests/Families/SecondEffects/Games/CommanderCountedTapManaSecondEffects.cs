using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CommanderCountedTapManaSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("Controller", "borrowed", 5),
        Case("ManaCost", "copied", 6),
        Case("copy", "copied", 6),
    ];

    private static SecondEffectGame Case(string property, string form, int expected) =>
        new(new("tap-for-mana", "operand/count", property, ReadTime.Mana), CommanderCountedTapManaInAGameTests.Chair,
            $"family:tap-for-mana({CommanderCountedTapManaInAGameTests.CountWords})", "ability[2].Counted",
            new CountedTapManaDef(new QuantityDef.InView(Quantity.GreatestManaValue(
                Selector.Permanents(new ObjectFilter.IsCommander() & ObjectFilter.YouControl)))),
            typeof(CommanderCountedTapManaInAGameTests),
            nameof(CommanderCountedTapManaInAGameTests.CurrentControllerDesignationAndManaValueDetermineTheMaximum),
            [2, form, expected], ["Serra Angel", "Craw Wurm", "Colossal Dreadmaw", "Hill Giant", "Grizzly Bears"]);
}
