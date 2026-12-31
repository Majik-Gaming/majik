using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Dungeons;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using AttackerDeclaration = Majik.Core.Players.Agents.AttackerDeclaration;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The dungeon cards with control changes, several copies, combat and a recorded bot (CR 309, 701.49, 727).</summary>
public sealed class DungeonCardsInPlayTests
{
    /// <summary>CR 113.6m, 603.2: each copy in the graveyard triggers for each completion of its owner's, a stolen one that
    /// died is its owner's again, and the one on the battlefield does nothing.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryCrawlerInTheGraveyardAnswersEachOfItsOwnersCompletions(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var other = game.Players[^1];
        var stolen = (Permanent)game.Place(you, "Dungeon Crawler");
        using (game.Game.EnterScope()) stolen.ChangeController(other);
        game.Leave(stolen, ZoneType.Graveyard);
        var second = game.Place(you, "Dungeon Crawler", ZoneType.Graveyard);
        var onBattlefield = game.Place(you, "Dungeon Crawler");
        var theirs = game.Place(other, "Dungeon Crawler", ZoneType.Graveyard);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(you).OtherOptionalAnswer = () => false;

        await DungeonGameBoard.Finish(game, you);
        Assert.Equal(new[] { stolen, second }.ToHashSet(), Crawlers(fired));
        Assert.Equal(2, game.Script(you).YesNoAsked.Count);
        Assert.Equal(ZoneType.Graveyard, stolen.Zone);

        fired.Clear();
        game.Script(you).OtherOptionalAnswer = () => true;
        await DungeonGameBoard.Finish(game, you);

        Assert.Equal(new[] { stolen, second }.ToHashSet(), Crawlers(fired));
        Assert.Equal([ZoneType.Hand, ZoneType.Hand], new[] { stolen.Zone, second.Zone });
        Assert.Equal(ZoneType.Battlefield, onBattlefield.Zone);
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.Equal(2, you.Venture.Completed.Count);

        static HashSet<Card> Crawlers(IEnumerable<TriggeredAbilityTriggeredEvent> all) =>
            [.. all.Select(e => e.Ability.Source).OfType<Card>().Where(c => c.Name == "Dungeon Crawler")];
    }

    /// <summary>CR 400.7: a card that left the graveyard and came back while its trigger waited is another object.</summary>
    [Fact]
    public async Task ACrawlerThatLeftTheGraveyardAndReturnedStaysThere()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var crawler = game.Place(you, "Dungeon Crawler", ZoneType.Graveyard);
        game.Script(you).OtherOptionalAnswer = () => true;
        you.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false, 1)]);
        using (game.Game.EnterScope())
        {
            await game.Game.VentureAsync(you, VentureQuality.AnyDungeon, default);
            // The dungeon entered next has a second room, so only the first one is completed.
            you.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false, 2)]);
            await game.Game.VentureAsync(you, VentureQuality.AnyDungeon, default);
            game.Services.Zones.MoveCard(crawler, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(crawler, ZoneType.Exile, ZoneType.Graveyard);
        }
        await game.ResolveAsync();

        Assert.Single(you.Venture.Completed);
        Assert.Equal(ZoneType.Graveyard, crawler.Zone);
    }

    /// <summary>CR 611.3a, 510.4: a dungeon completed after blocks gives double strike in time for both damage steps, and
    /// the bonus is there in a copy of the game too.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADungeonCompletedInCombatCountsForThatCombat(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains", "Plains"]));
        var you = game.Alice;
        var foe = game.Players[^1];
        var stalker = (Permanent)game.Place(you, "Gloom Stalker");
        game.Place(you, "Nadaar, Selfless Paladin");
        game.Script(you).QueueAttackers(eligible => new CombatPlan([new AttackerDeclaration(
            eligible.Single(p => p == stalker), foe)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            you.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false, 1)]);
            game.PushSpell(you, new Instant("Venture", "0"), new Effect("Venture", async context =>
            {
                await context.Controller.Game!.VentureAsync(context.Controller, VentureQuality.AnyDungeon, context.Ct);
            }));
            return PriorityAction.Pass;
        });
        var life = foe.LifeTotal;
        Assert.Equal(2, stalker.GetEffectivePower());

        await game.RunTurnAsync(you);

        // Nadaar's +1/+1 and double strike: 3 + 3.
        Assert.Equal(life - 6, foe.LifeTotal);
        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true });
        var copy = fork.State.PlayerFor(you).Zones.Battlefield.GetCards().OfType<Permanent>()
            .Single(p => p.Name == "Gloom Stalker");
        Assert.True(CombatAbilities.HasDoubleStrike(copy));
        Assert.Equal(3, copy.GetEffectivePower());
    }

    /// <summary>CR 603.2c, 727.2: two creatures that hit the holder take the initiative once; a creature under a new
    /// controller ventures for them, and an Aura's quoted ability for the creature's controller.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CombatMovesTheInitiativeOnceAndTheCreaturesControllerVentures(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains", "Plains"]));
        DungeonGameBoard.Arrange(game);
        var you = game.Alice;
        var foe = game.Players[^1];
        using (game.Game.EnterScope()) Assert.True(game.Game.TakeInitiative(foe));
        await game.ResolveAsync();
        Assert.Equal(0, foe.Venture.Current!.Room);

        var seeker = (Permanent)game.Place(foe, "Shortcut Seeker");
        var bears = (Permanent)game.Place(you, "Grizzly Bears");
        var fly = (Permanent)game.Place(foe, "Fly", ZoneType.Hand);
        game.AddMana(foe, fly.ManaCost);
        game.SetTurn(foe);
        Assert.True(await game.CastAsync(foe, fly, bears));
        await game.ResolveAsync();
        using (game.Game.EnterScope()) seeker.ChangeController(you);
        var moves = game.Record<VentureMarkerMovedEvent>();
        var takes = game.Record<InitiativeTakenEvent>();
        game.SetTurn(you);
        game.Script(you).QueueAttackers(_ => new CombatPlan([new(seeker, foe), new(bears, foe)]));
        seeker.ClearSummoningSickness();
        bears.ClearSummoningSickness();

        await game.RunTurnAsync(you);

        Assert.Same(you, Assert.Single(takes).Taker);
        // Seeker, Fly's quote and the initiative: three ventures of one player.
        Assert.Equal([you, you, you], moves.Select(m => m.Player));
        Assert.Equal(0, foe.Venture.Current!.Room);
    }

    /// <summary>CR 603.2c: one firing for each player hit, however many creatures hit them.</summary>
    [Fact]
    public async Task PathlighterVenturesOnceForEachPlayerItsControllersCreaturesHit()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains", "Plains"]));
        DungeonGameBoard.Arrange(game);
        var you = game.Alice;
        var lighter = (Permanent)game.Place(you, "Midnight Pathlighter");
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Grizzly Bears");
        var plain = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var legend = (Permanent)game.Place(game.Bob, "Yargle, Glutton of Urborg");
        var moves = game.Record<VentureMarkerMovedEvent>();
        game.Script(you).QueueAttackers(_ => new CombatPlan([new(first, game.Bob), new(second, game.Bob), new(lighter, game.Carol)]));

        await game.RunTurnAsync(you);

        Assert.Equal([you, you], moves.Select(m => m.Player));
        LiveAttack.Declare(you, game.Bob, first);
        Assert.False(BlockLegality.CanBlock(plain, first, game.Services.Effects));
        Assert.True(BlockLegality.CanBlock(legend, first, game.Services.Effects));
    }

    /// <summary>CR 603.2c, 510.2: damage dealt at once by two blockers is one event for the creature.</summary>
    [Fact]
    public async Task ZaltoBlockedByTwoVenturesOnce()
    {
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains", "Plains"]));
        DungeonGameBoard.Arrange(game);
        var zalto = (Permanent)game.Place(game.Alice, "Zalto, Fire Giant Duke");
        var one = (Permanent)game.Place(game.Bob, "Memnite");
        var two = (Permanent)game.Place(game.Bob, "Memnite");
        var moves = game.Record<VentureMarkerMovedEvent>();
        game.Script(game.Alice).QueueAttackers(_ => new CombatPlan([new(zalto, game.Bob)]));
        game.Script(game.Alice).QueueCombatDamage(1, 1, 5);
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(one, zalto), new(two, zalto)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Same(game.Alice, Assert.Single(moves).Player);
        Assert.Equal(ZoneType.Battlefield, zalto.Zone);
    }

    /// <summary>The recording of a bot's answers and their replay take the questions of a dungeon too.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordedBotWalksADungeonAndTheReplayWalksTheSame(bool client)
    {
        var script = new List<BotDecisionRecord>();
        var walked = await Walk(player => new RecordingPlayerAgent(Bot(player), record =>
        {
            script.Add(record);
            return Task.CompletedTask;
        }));
        Assert.Contains(script, record => record.Kind == BotDecisionKind.Entry);
        ScriptedPlayerAgent? reader = null;
        var again = await Walk(_ => reader = new ScriptedPlayerAgent(script));

        Assert.Equal(walked, again);
        Assert.Equal(script.Count, reader!.Consumed);

        IPlayerAgent Bot(Player player) => client
            ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 309)) : new HeuristicBotAgent();

        static async Task<string> Walk(Func<Player, IPlayerAgent> agent)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(309));
            using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Island", 20)]));
            game.SetTurn(game.Alice);
            game.SetAgent(game.Alice, agent(game.Alice));
            var moves = game.Record<VentureMarkerMovedEvent>();
            for (var i = 0; i < 5; i++)
            {
                using (game.Game.EnterScope())
                    await game.Game.VentureAsync(game.Alice, VentureQuality.AnyDungeon, default);
                await game.ResolveAsync();
            }
            return string.Join(";", moves.Select(m => $"{m.Dungeon.Definition.Name}:{m.Room}"));
        }
    }

    /// <summary>Either bot walks each dungeon from entrance to last room at a table of four, and every question a room
    /// asks is answered: none falls back to a default.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotWalksEveryDungeonWithoutAFallback(bool client)
    {
        foreach (var dungeon in DungeonCatalog.All)
        {
            TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Plains", 15), .. Enumerable.Repeat("Grizzly Bears", 15)]);
            using var game = new TestGame(Seat(), Seat(), Seat(), 309, dave: Seat());
            foreach (var player in game.Players)
            {
                player.Venture.SetOutsideTheGame([dungeon]);
                game.SetAgent(player, client ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 3)) : new HeuristicBotAgent());
                game.Place(player, "Grizzly Bears");
                game.Place(player, "Plains");
                game.Place(player, "Grizzly Bears", ZoneType.Hand);
            }
            game.SetTurn(game.Alice);
            for (var i = 0; i < dungeon.Rooms.Count && game.Alice.Venture.Completed.Count == 0; i++)
            {
                using (game.Game.EnterScope())
                    await game.Game.VentureAsync(game.Alice, dungeon.IsUndercity ? VentureQuality.Undercity : VentureQuality.AnyDungeon, default);
                await game.ResolveAsync();
            }
            Assert.Equal([dungeon.Name], game.Alice.Venture.Completed);
            Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
        }
    }
}
