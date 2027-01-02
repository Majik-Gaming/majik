using Majik.Core.Domain.DomainEvents;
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
        var first = game.Place(player, "Elvish Visionary");
        var second = game.Place(player, "Elvish Visionary");
        game.Place(game.Bob, "Hill Giant");
        game.SetTurn(game.Bob);
        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "CBB");
        game.AddMana(player, "CGCGCG");

        Assert.True(await game.CastAsync(game.Bob, murder, sabertooth));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, sabertooth.Zone);
        Assert.Single(new[] { first, second }, ally => ally.Zone == ZoneType.Hand);
        Assert.Single(new[] { first, second }, ally => ally.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, murder.Zone);
        Assert.Equal(4, player.ManaPool.Total);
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

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsOnlyPayForTheKrakenWhenThereIsABlocker(bool client, int seats)
    {
        foreach (var blocked in new[] { false, true })
        {
            using var game = BotGame(client, seats);
            var player = game.Alice;
            var kraken = (Permanent)game.Place(player, "Biblioplex Kraken");
            var ally = game.Place(player, "Memnite");
            if (blocked) game.Place(game.Bob, "Hill Giant");
            if (seats == 4) game.Place(game.Players[2], "Hill Giant");
            game.SetTurn(player, StepStateType.DeclareAttackers);
            LiveAttack.Declare(player, game.Bob, kraken);
            game.Services.EventBus.Publish(new CreatureAttacksEvent(kraken, game.Bob));
            await game.ResolveAsync();
            Assert.Equal(blocked, game.Services.Effects.HasRestriction(kraken, Majik.Core.Effects.CombatRestriction.CannotBeBlocked));
            Assert.Equal(blocked ? ZoneType.Hand : ZoneType.Battlefield, ally.Zone);
        }
    }

    private static TestGame BotGame(bool client, int seats)
    {
        var game = AtSeats(seats);
        var player = game.Alice;
        game.SetAgent(player, client ? BotSeat.Create(player, "Midrange", 88) : new HeuristicBotAgent());
        return game;
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsHoldAnUpkeepPriceWithoutTheLandItNeeds(bool client, int seats)
    {
        foreach (var name in new[] { "Waterspout Djinn", "Living Tsunami" })
        {
            using var game = BotGame(client, seats);
            var player = game.Alice;
            if (name == "Waterspout Djinn") game.Place(player, "Plains");
            game.Place(game.Bob, "Grizzly Bears");
            var source = game.Place(player, name, ZoneType.Hand);
            game.AddMana(player, "CCUU");
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Hand, source.Zone);
            var land = (Permanent)game.Place(player, "Island");
            Assert.True(await game.ActAsync(player, new PriorityAction.ActivateManaAbility(land,
                Assert.Single(land.Abilities.OfType<IManaAbility>()))));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, source.Zone);
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsReplayTheirLandInsteadOfPayingLifeEveryTurn(bool client, int seats)
    {
        using var game = BotGame(client, seats);
        var player = game.Alice;
        game.Place(game.Bob, seats == 4 ? "Blood Clock" : "Umbilicus");
        var land = game.Place(player, "Plains");
        var moves = game.Record<CardMovedEvent>();
        for (var turn = 2; turn < 12; turn++)
        {
            game.Place(player, "Craw Wurm", ZoneType.Library);
            await game.RunTurnAsync(player, turn);
        }
        Assert.Equal(20, player.LifeTotal);
        Assert.Equal(10, moves.Count(move => move.Card == land && move.ToZone == ZoneType.Hand));
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsUseTheManaBeforeReturningALandToALair(bool client, int seats)
    {
        using var game = BotGame(client, seats);
        var player = game.Alice;
        var plains = game.Place(player, "Plains");
        var lair = game.Place(player, "Crosis's Catacombs", ZoneType.Hand);
        var creature = game.Place(player, "Savannah Lions", ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(ZoneType.Battlefield, lair.Zone);
        Assert.Equal(ZoneType.Hand, plains.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsWaitForAnAttackBeforeUsingCurfew(bool client, int seats)
    {
        using var game = BotGame(client, seats);
        var player = game.Alice;
        var curfew = game.Place(player, "Curfew", ZoneType.Hand);
        var ally = game.Place(player, "Elvish Visionary");
        game.AddMana(player, "U");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, curfew.Zone);
        game.Leave(ally, ZoneType.Exile);
        var foe = (Permanent)game.Place(game.Bob, "Elvish Visionary");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, curfew.Zone);
        game.Leave(foe, ZoneType.Exile);
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, curfew.Zone);
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        LiveAttack.Declare(game.Bob, player, attacker);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, attacker.Zone);
        Assert.Equal(ZoneType.Graveyard, curfew.Zone);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsCastASharedReturnWhenAnOpponentWillLoseGround(bool client, int seats)
    {
        foreach (var (name, mana) in new[] { ("Sunken Hope", "CCCUU"), ("Mana Breach", "CCU"), ("Blood Clock", "CCCC") })
        {
            using var game = BotGame(client, seats);
            var player = game.Alice;
            var card = game.Place(player, name, ZoneType.Hand);
            game.Place(player, name == "Mana Breach" ? "Island" : "Grizzly Bears");
            game.AddMana(player, mana);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Hand, card.Zone);
            var opposing = (Permanent)game.Place(game.Bob, name == "Mana Breach" ? "Island" : "Hill Giant");
            opposing.MarkAsToken();
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, card.Zone);
        }
    }

    [Theory]
    [InlineData(19)]
    [InlineData(31)]
    [InlineData(44)]
    [InlineData(51)]
    [InlineData(58)]
    [InlineData(67)]
    [InlineData(73)]
    [InlineData(89)]
    [InlineData(97)]
    [InlineData(103)]
    public async Task FourSeatsFinishWithReturnsOnBothSides(int seed)
    {
        string[] pool = ["Crosis's Catacombs", "Karoo", "Quickling", "Bull Elephant", "Faerie Impostor",
            "Biblioplex Kraken", "Sunken Hope", "Waterspout Djinn", "Curfew", "Living Tsunami",
            "Blood Clock", "Temur Sabertooth", "Mana Breach", "Glint Hawk", "Drake Familiar"];
        var seat = new TestSeat(Deck: pool, Life: 10);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        using var faults = EngineDiagnostics.Collect();
        var moves = game.Record<CardMovedEvent>();
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (seed + i) % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Plains", "Forest", "Forest", "Island", "Island" })
                game.Place(player, land);
            game.Place(player, "Memnite");
            game.Place(player, pool[(seed + i) % pool.Length], ZoneType.Hand);
        }
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 70).WaitAsync(HangGuard.Bound);
        Assert.NotNull(result.Winner);
        Assert.Empty(faults.Faults);
        Assert.Contains(moves, move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Hand);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsKeepTheUntappedPlainsForKarooAndSpendTheOtherOne(bool client, int seats)
    {
        using var game = BotGame(client, seats);
        var player = game.Alice;
        var first = game.Place(player, "Plains");
        var second = game.Place(player, "Plains");
        var karoo = game.Place(player, "Karoo", ZoneType.Hand);
        var creature = game.Place(player, "Savannah Lions", ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(ZoneType.Battlefield, karoo.Zone);
        Assert.Single(new[] { first, second }, land => land.Zone == ZoneType.Hand);
        Assert.Single(new[] { first, second }, land => land is Permanent { IsPresentOnBattlefield: true, IsTapped: true });
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BotsFlashInACreatureToSaveAnAlly(bool client, int seats)
    {
        using var game = BotGame(client, seats);
        var player = game.Alice;
        var ally = game.Place(player, "Hill Giant");
        var quickling = game.Place(player, "Quickling", ZoneType.Hand);
        game.SetTurn(game.Bob);
        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "CBB");
        game.AddMana(player, "CU");
        Assert.True(await game.CastAsync(game.Bob, murder, ally));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, ally.Zone);
        Assert.Equal(ZoneType.Battlefield, quickling.Zone);
        Assert.Equal(ZoneType.Graveyard, murder.Zone);
    }

    private static TestGame BotTable(bool client, int life = 20)
    {
        const int seed = 88;
        var game = new TestGame(alice: new(Life: life), seed: seed);
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed) : new HeuristicBotAgent());
        return game;
    }
}
