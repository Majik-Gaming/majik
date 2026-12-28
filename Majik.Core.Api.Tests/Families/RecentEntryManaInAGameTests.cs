using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(RecentEntryManaFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class RecentEntryManaInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>
    {
        ["Mirrex"] = "#350972447: Its legacy factory tests summoning sickness. The token's toxic and blocking rules still need a complete definition.",
    };

    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await Play(name, 2);
        await Play(name, 4);
    });

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task ARecentEntryAlonePaysForTheColoredMana(int seats) => Play("Hidden Lair", seats);

    private static async Task Play(string name, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var land = EnteredThisTurnInAGameTests.Build(game, name);
        var mana = land.Abilities.OfType<ManaAbility>().First(ability => ability.ManaGenerated != ManaCost.Parse("C"));
        game.Place(you, land);
        game.Place(game.Players[^1], "Forest");
        Assert.False(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, mana)));

        // A different object of this land entered through an ordinary move.
        game.Leave(land, ZoneType.Hand);
        game.MoveOntoBattlefield(you, land);
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, mana)));
        Assert.True(land.IsTapped);
        Assert.Equal(1, you.ManaPool.Total);

        game.Place(you, "Forest", ZoneType.Library);
        await game.RunTurnAsync(you);
        Assert.False(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, mana)));
        game.Place(you, "Forest");
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, mana)));
    }
}
