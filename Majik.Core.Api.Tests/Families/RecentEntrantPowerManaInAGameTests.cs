using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(RecentEntrantPowerManaFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class RecentEntrantPowerManaInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await Play(name, 2);
        await Play(name, 4);
    });

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task ReadsTheGreatestCurrentPowerOfRecentCreatures(int seats) => Play("Alena, Kessig Trapper", seats);

    private static async Task Play(string name, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, name));
        source.ClearSummoningSickness();
        var mana = Assert.Single(source.Abilities.OfType<ManaAbility>());
        game.Place(you, "Colossal Dreadmaw");
        Assert.True(ManaAbility.TapsForNothing(mana));

        var small = (Permanent)await game.EnterAsync(foe, "Grizzly Bears");
        await game.EnterAsync(foe, "Colossal Dreadmaw");
        await game.EnterAsync(you, "Ornithopter");
        game.Services.Effects.Register(ControlEffects.Gain(small, you));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(small, 3, 0));

        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, mana)));
        Assert.Equal(5, you.ManaPool.Red);
    }
}
