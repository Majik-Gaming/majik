using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsUseTheSabertoothToSurviveDestruction(bool client)
    {
        using var game = BotTable(client);
        var player = game.Alice;
        var sabertooth = game.Place(player, "Temur Sabertooth");
        var replayable = game.Place(player, "Elvish Visionary");
        game.Place(game.Bob, "Hill Giant");
        game.SetTurn(game.Bob);
        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "CBB");
        game.AddMana(player, "CG");

        Assert.True(await game.CastAsync(game.Bob, murder, sabertooth));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, sabertooth.Zone);
        Assert.Equal(ZoneType.Hand, replayable.Zone);
        Assert.Equal(ZoneType.Graveyard, murder.Zone);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Karoo", 83)]
    [InlineData("Crosis's Catacombs", 89)]
    [InlineData("Blood Clock", 97)]
    public async Task FourBotsUseTheNewCardsInASeededGame(string name, int seed)
    {
        var seat = new TestSeat(Deck: ["Plains", "Forest", "Swamp"], Life: 8);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            game.Place(player, "Plains");
            game.Place(player, "Swamp");
            game.Place(player, "Forest");
            game.Place(player, "Mountain");
        }
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        Assert.True(CardImplementation.IsPlayable(card, out var refusal), refusal);
        var moves = game.Record<CardMovedEvent>();
        using var faults = EngineDiagnostics.Collect();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 25).WaitAsync(HangGuard.Bound);

        Assert.Contains(moves, move => move.Card.Name == name && move.ToZone == ZoneType.Battlefield);
        Assert.Contains(moves, move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Hand);
        Assert.NotNull(result.Winner);
        Assert.Empty(faults.Faults);
    }

    private static TestGame BotTable(bool client, int life = 20)
    {
        const int seed = 88;
        var game = new TestGame(alice: new(Life: life), seed: seed);
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed) : new HeuristicBotAgent());
        return game;
    }
}
