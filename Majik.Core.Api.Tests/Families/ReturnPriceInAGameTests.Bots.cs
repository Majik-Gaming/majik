using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ReturnPriceInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsPlayALairWithASpentLandAndHoldKarooWithoutAnUntappedPlains(bool client)
    {
        using var game = BotTable(client);
        var player = game.Alice;
        var plains = (Permanent)game.Place(player, "Plains");
        var karoo = game.Place(player, "Karoo", ZoneType.Hand);
        Assert.True(await game.ActAsync(player,
            new PriorityAction.ActivateManaAbility(plains, Assert.Single(plains.Abilities.OfType<IManaAbility>()))));

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, karoo.Zone);

        var lair = game.Place(player, "Crosis's Catacombs", ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, lair.Zone);
        Assert.Equal(ZoneType.Hand, plains.Zone);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task BotsUseCurfewAgainstATokenWithoutTradingTheirOnlyBlocker(bool client, bool removable)
    {
        using var game = BotTable(client);
        var player = game.Alice;
        var creature = (Permanent)game.Place(game.Bob, removable ? "Hill Giant" : "Elvish Visionary");
        if (removable) creature.MarkAsToken();
        else game.Place(player, "Hill Giant");
        var curfew = game.Place(player, "Curfew", ZoneType.Hand);
        game.AddMana(player, "U");

        await game.ResolveAsync();

        Assert.Equal(removable ? ZoneType.Graveyard : ZoneType.Hand, curfew.Zone);
        Assert.Equal(!removable, creature.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 20)]
    [InlineData(true, 20)]
    public async Task BotsKeepAValuableTokenOnlyWhenTheyCanAffordTheLife(bool client, int life)
    {
        using var game = BotTable(client, life);
        var player = game.Alice;
        game.Place(game.Bob, "Blood Clock");
        var permanent = (Permanent)game.Place(player, life == 2 ? "Plains" : "Hill Giant");
        if (life != 2) permanent.MarkAsToken();
        game.SetTurn(player);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.False(player.HasLost);
        Assert.Equal(life == 2 ? 2 : 18, player.LifeTotal);
        Assert.Equal(life == 2 ? ZoneType.Hand : ZoneType.Battlefield, permanent.Zone);
    }

    private static TestGame BotTable(bool client, int life = 20)
    {
        const int seed = 88;
        var game = new TestGame(alice: new(Life: life), seed: seed);
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed) : new HeuristicBotAgent());
        return game;
    }
}
