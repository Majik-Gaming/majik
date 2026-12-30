using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>#348769603 slice A — "Whenever you, an opponent or a player draws a card", and the nth card each turn (CR 121.1,
/// 121.2, 603.2). The product's pairs are played by <c>TriggerProductInAGameTests</c>; here are the rules around them.</summary>
[OwnCardRows("each new card at four seats, which WholeCardInAGame does not play")]
[Trait("NotAGuard", "plays named cards and fixtures")]
public sealed partial class PlayerDrawTriggerRulesTests
{
    private const string Counter = "put a +1/+1 counter on this creature";
    private const string Draws = "Whenever you draw a card";
    private const string Second = "Whenever you draw your second card each turn";
    private const string TheirSecond = "Whenever an opponent draws their second card each turn";
    private const string Theirs = "Whenever an opponent draws a card";
    private const string Anyones = "Whenever a player draws a card";

    private static TestGame New(int seats = 4, System.Collections.Immutable.ImmutableDictionary<int, int>? teams = null) =>
        seats switch
        {
            2 => new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library)),
            3 => new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: new(Deck: ScenarioKit.Library)),
            _ => new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library), seatTeams: teams),
        };

    private static Card Built(Player owner, string head, string words, string name = "Fixture Listener") =>
        (Card)DefinitionBuild.Build(CardDefinition.Creature(name, "", 2, 8)
            .WithAbility(TriggerProductGame.Frame(head, words)).Build(), owner);

    private static Permanent Listener(TestGame game, Player owner, string head, string words = Counter) =>
        (Permanent)game.Place(owner, Built(owner, head, words));

    private static int Counters(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);

    private static void Draw(TestGame game, Player player, int count)
    {
        using var scope = game.Game.EnterScope();
        Fx.DrawCardsForTests(player, count);
    }

    [Theory]
    [InlineData(Draws)]
    [InlineData(Theirs)]
    [InlineData(Anyones)]
    [InlineData(Second)]
    [InlineData(TheirSecond)]
    [InlineData("Whenever a player draws their third card each turn")]
    [InlineData("Whenever you draw a card except the first one you draw in each of your draw steps")]
    public void TheHead_IsRead(string head) =>
        TriggerProductGame.TryFrame(head, Counter).Should().NotBeNull();

    // The near misses stay unread.
    [Theory]
    [InlineData("When you draw a card")]
    [InlineData("Whenever you draw your first card each turn")]
    [InlineData("Whenever you draw a card during your turn")]
    [InlineData("Whenever you draw a card except the first one you draw each turn")]
    [InlineData("Whenever you draw a card except the first one you draw in each of their draw steps")]
    [InlineData("Whenever you draw two cards")]
    [InlineData("Whenever you draw your sixth card each turn")]
    [InlineData("Whenever an opponent draws your second card each turn")]
    public void ANearMiss_IsNotRead(string head) =>
        TriggerProductGame.TryFrame(head, Counter).Should().BeNull();

    [Theory]
    [InlineData(Draws, "that player")]
    [InlineData(Draws, "draw")]
    [InlineData(Anyones, "draw")]
    [InlineData(Draws, "loot")]
    public void WhatTheDrawCannotGive_IsNotRead(string head, string what)
    {
        var words = what switch
        {
            "draw" => "draw a card",
            "loot" => "draw a card, then discard a card",
            _ => "this creature deals 1 damage to that player",
        };
        TriggerProductGame.Allowed(head, words).Should().BeFalse();
    }

    // CR 102.3: with a team, a teammate is no opponent.
    [Theory]
    [InlineData(Draws, 2, false, 1)]
    [InlineData(Theirs, 2, false, 1)]
    [InlineData(Anyones, 2, false, 2)]
    [InlineData(Draws, 4, false, 1)]
    [InlineData(Theirs, 4, false, 3)]
    [InlineData(Anyones, 4, false, 4)]
    [InlineData(Draws, 4, true, 1)]
    [InlineData(Theirs, 4, true, 2)]
    [InlineData(Anyones, 4, true, 4)]
    public async Task OnlyTheNamedPlayers_AreSeen(string head, int seats, bool team, int expected)
    {
        using var game = New(seats, team ? new Dictionary<int, int> { [0] = 0, [1] = 1, [2] = 0, [3] = 1 }
            .ToImmutableDictionary() : null);
        var source = Listener(game, game.Alice, head);
        game.SetTurn(game.Alice);
        foreach (var player in game.Players) Draw(game, player, 1);
        await game.ResolveAsync();

        Counters(source).Should().Be(expected);
    }

    // CR 121.2: three cards drawn at once are three draws, one of them the second.
    [Fact]
    public async Task EachCardDrawn_IsItsOwnDraw()
    {
        using var game = New();
        var every = Listener(game, game.Alice, Draws);
        var second = Listener(game, game.Alice, Second);
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 3);
        await game.ResolveAsync();

        Counters(every).Should().Be(3);
        Counters(second).Should().Be(1);
    }

    // CR 603.2: a draw before the source entered counts for "second", and is not seen by "a card".
    [Fact]
    public async Task ADrawBeforeTheSourceEntered_CountsForTheNumber()
    {
        using var game = New();
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 1);
        var every = Listener(game, game.Alice, Draws);
        var second = Listener(game, game.Alice, Second);
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();

        Counters(every).Should().Be(1);
        Counters(second).Should().Be(1);
    }

    // CR 500.7, 603.2: every player's count starts again with each turn, the extra one too.
    [Fact]
    public async Task TheCount_StartsAgainInAnExtraTurn()
    {
        using var game = New(2);
        var yours = Listener(game, game.Alice, Second);
        var theirs = Listener(game, game.Alice, TheirSecond);
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 1);
        Draw(game, game.Bob, 1);
        using (game.Game.EnterScope()) game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);
        var looked = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Draw(game, game.Bob, 1);
            looked = true;
            return PriorityAction.Pass;
        });
        await game.PlayOnAsync(game.Alice, 1, 2);

        looked.Should().BeTrue("the extra turn is played");
        Counters(yours).Should().Be(0, "the draw step of the extra turn is that turn's first draw");
        Counters(theirs).Should().Be(0, "so is the opponent's draw");
    }

    // CR 603.2, 121.2a: a draw that does not happen is no draw; a replacement that draws more is each of its cards.
    [Theory]
    [InlineData(true, 1, 0)]
    [InlineData(false, 6, 1)]
    public async Task AReplacedDraw_IsSeenAsItHappens(bool limited, int drawn, int seconds)
    {
        using var game = New();
        var every = Listener(game, game.Alice, Draws);
        var second = Listener(game, game.Alice, Second);
        if (limited) game.Place(game.Alice, "Spirit of the Labyrinth");
        else
            game.Services.Replacements.Register(new LambdaReplacement<DrawCountIntent>(
                (intent, _) => intent.Player == game.Alice, (intent, _) => intent with { Count = intent.Count * 2 }, oneShot: true));
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 3);
        await game.ResolveAsync();

        Counters(every).Should().Be(drawn);
        Counters(second).Should().Be(seconds);
    }

    [Fact]
    public async Task ASkippedDraw_AndAnEmptyLibrary_AreNoDraw()
    {
        using var game = New();
        var source = Listener(game, game.Alice, Draws);
        game.SetTurn(game.Alice);
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Alice, (_, _) => null, oneShot: true));
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();
        Counters(source).Should().Be(0);

        using (game.Game.EnterScope())
            foreach (var card in game.Alice.Zones.Library.GetCards().ToArray())
                game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Exile);
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();
        Counters(source).Should().Be(0);
    }

    // CR 903.9b: a commander that goes to the command zone instead was not drawn.
    [Fact]
    public async Task ACommanderPutIntoTheCommandZoneInstead_IsNoDraw()
    {
        var commander = "Isamaru, Hound of Konda";
        using var game = new TestGame(new TestSeat(Commanders: [commander]), new TestSeat(Commanders: [commander]),
            format: GameFormat.Commander);
        var source = Listener(game, game.Alice, Draws);
        game.SetTurn(game.Alice);
        var card = game.CommandersOf(game.Alice).Single();
        game.Script(game.Alice).QueueYesNo(false); // into the library it goes
        game.Script(game.Alice).QueueYesNo(true); // and, as it would be drawn, to the command zone
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Command, ZoneType.Library);
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Command);
        Counters(source).Should().Be(0);
    }

    // CR 800.4a: a drawer who left is dealt nothing; a redirect moves the damage.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThatPlayer_IsTheDrawer(bool concedes)
    {
        using var game = New();
        Listener(game, game.Alice, Theirs, "this creature deals 1 damage to that player");
        game.SetTurn(game.Alice);
        if (!concedes)
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (intent, _) => intent.TargetPlayer == game.Bob, (intent, _) => intent with { TargetPlayer = game.Carol }));
        Draw(game, game.Bob, 1);
        if (concedes) _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();

        game.Players.Where(p => p != game.Bob).Select(p => p.LifeTotal)
            .Should().Equal(concedes ? [20, 20, 20] : [20, 19, 20]);
        game.Bob.LifeTotal.Should().Be(20);
    }

    // CR 800.4a: the controller leaves, and their waiting ability with them.
    [Fact]
    public async Task AControllerWhoLeft_HasNoTrigger()
    {
        using var game = New();
        Listener(game, game.Bob, Theirs, "you gain 1 life");
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 1);
        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();

        game.Bob.HasLost.Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    // CR 603.2: matching held back while a "for as long as" effect is in force still sees each draw's own number.
    [Fact]
    public async Task ThreeDrawsAsOneChange_HaveOneSecondCard()
    {
        using var game = New();
        var second = Listener(game, game.Alice, Second);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var keeper = game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(bear, game.Alice, keeper));
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope())
        using (game.Services.Effects.ChangeTogether())
        {
            Fx.DrawCardsForTests(game.Alice, 3);
            game.Services.Triggers.PendingCount.Should().Be(0, "matching waits for the change to end");
        }
        await game.ResolveAsync();

        Counters(second).Should().Be(1);
    }

    // CR 603.3a, 707.2: the controller as it triggered keeps the ability; the next one is the new controller's. A copy
    // triggers for itself, and a source that left still resolves (CR 113.7a) though no counter can go on it.
    [Fact]
    public async Task ControlChange_AndTheSourceLeaving()
    {
        using var game = New();
        var source = Listener(game, game.Alice, Draws, "you gain 1 life");
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 1);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        Draw(game, game.Alice, 1);
        Draw(game, game.Bob, 1);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
        game.Bob.LifeTotal.Should().Be(21);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenCopyOfTheSource_TriggersForItself(int seats)
    {
        using var game = Table.New(Variant.Copy, ScenarioKit.Library, atLeast: seats);
        var table = Table.Of(game);
        table.TakeNow(Listener(game, table.Owner, Draws, "you gain 1 life"));
        game.SetTurn(table.You);
        Draw(game, table.You, 1);
        await game.ResolveAsync();

        table.You.LifeTotal.Should().Be(21);
    }

    // CR 603.2, 119.3, 604.3: Psychosis Crawler's size is the hand after each draw, and each draw drains every opponent.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PsychosisCrawler_DrainsForEachCard(int seats)
    {
        using var game = New(seats);
        var crawler = (Creature)game.Place(game.Alice, "Psychosis Crawler");
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 3);
        await game.ResolveAsync();

        game.Players.Skip(1).Should().OnlyContain(seat => seat.LifeTotal == 17);
        crawler.GetEffectivePower().Should().Be(game.Alice.Zones.Hand.GetCards().Count());
    }

    // CR 120.1: one trigger for each card the opponent draws, the draw step's and another, damage to the drawer.
    [Fact]
    public async Task UnderworldDreams_DamagesTheDrawerForEachCard()
    {
        using var game = New(2);
        game.Place(game.Alice, "Underworld Dreams");
        game.Place(game.Alice, "Howling Mine");
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Draw(game, game.Bob, 1);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Bob);

        game.Bob.LifeTotal.Should().Be(17, "two cards in the draw step and one more");
        game.Alice.LifeTotal.Should().Be(20);
    }

    // CR 603.2: the second card in any turn, whether or not Thopter Fabricator saw the first; the third makes none.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThopterFabricator_MakesOneThopterForTheSecondCard(bool yourTurn)
    {
        using var game = New(2);
        game.SetTurn(yourTurn ? game.Alice : game.Bob);
        Draw(game, game.Alice, 1);
        game.Place(game.Alice, "Thopter Fabricator");
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();
        Draw(game, game.Alice, 1);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.IsToken).Should().Be(1);
    }

    // CR 603.2, 707.2: two Hordes copy once each; a copy entering after the draw does not see it.
    [Fact]
    public async Task TwoHomunculusHordes_MakeTwoCopies()
    {
        using var game = New(2);
        game.Place(game.Alice, "Homunculus Horde");
        game.Place(game.Alice, "Homunculus Horde");
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 2);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.IsToken).Should().Be(2);
    }

    // CR 603.5, 405: a "you may" is asked once for each trigger; a human answers through the facade.
    [Fact]
    public async Task AHumanSeat_IsAskedOnceForEachTrigger_AndSaysYesThenNo()
    {
        var table = LiveTable.Create(new Seat(Library: ["Wastes", "Wastes", "Wastes"]),
            new Seat(Library: ["Wastes", "Wastes"]));
        table.PlaceBuilt(table.Alice, Built(table.Alice, Theirs, "you may draw a card"));
        var asked = 0;
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)) || prompt.ChoiceView?.Kind == "YesNo")
                table.YesNoAnswer = Interlocked.Increment(ref asked) == 1;
        };
        var drawn = 0;
        table.Facade.Services.EventBus.Subscribe<Majik.Core.Events.CardDrawnEvent>(e =>
        {
            if (e.Player == table.Alice) drawn++;
        });

        await table.RunAsync(_ => new PassPriorityCommand(), _ => new PassPriorityCommand(), maxTurns: 4);

        table.Problems.Should().BeEmpty();
        asked.Should().Be(2, "Bob draws one card in each of his two turns");
        drawn.Should().Be(2, "Alice draws for her own second turn and for the one yes");
    }

    // A bot seat answers the same question, and a game of bots with a draw payoff ends.
    [Fact]
    public async Task BotSeats_PlayADrawPayoffToTheEnd()
    {
        using var game = New(2);
        Listener(game, game.Alice, Theirs, "you may draw a card");
        game.Place(game.Alice, "Underworld Dreams");
        game.Place(game.Bob, "Psychosis Crawler");
        game.Place(game.Bob, "Howling Mine");
        foreach (var player in game.Players)
            game.SetAgent(player, BotSeat.Create(player, "boros-energy", seed: 1));

        var result = await game.PlayOnAsync(game.Alice, 1, 8).WaitAsync(HangGuard.Bound);

        result.Should().NotBeNull();
    }

    // The search's copy of the game, and a copy of it, carry the waiting and the stacked ability with its player.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGame_CarriesTheDrawer(bool stacked)
    {
        using var game = New();
        Listener(game, game.Alice, Theirs, "this creature deals 1 damage to that player");
        game.SetTurn(game.Alice);
        Draw(game, game.Carol, 1);
        if (stacked)
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, liveStack: game.Services.Stack,
            liveTurnState: game.Services.TurnState, cardRepo: Majik.Core.CardData.EmbeddedCardRepository.Shared);
        var nested = Majik.Core.Simulation.SandboxGame.From(fork.State.Players, new GameRandom(2),
            _ => new ScriptedAgent { PlainAnswers = true }, fork.Game.Services.Stack, fork.Game.Services.TurnState,
            fork.Game.Services.Cards);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        nested.State.Players[2].LifeTotal.Should().Be(19);
        fork.State.Players[2].LifeTotal.Should().Be(20, "the copy it was made from is left as it was");

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        fork.State.Players[2].LifeTotal.Should().Be(19);
        game.Carol.LifeTotal.Should().Be(20);
    }

    // CR 101.4, 603.3b: two players' triggers from the same two draws, saved on the stack and replayed.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ASavedGame_ReplaysBothPlayersTriggers(int seats)
    {
        var table = Position(seats);
        using var game = table.Facade;
        var divination = table.In(table.Alice, ZoneType.Hand, "Divination");
        GameSnapshot? waiting = null;
        List<(int, int)> stacked = [];
        string shownToBob = "";
        var cast = false;
        await table.RunAsync(prompt =>
        {
            if (waiting is null && game.LiveStack.Count == 4 && game.LiveStack.Top is TriggeredAbility)
            {
                stacked = Stacked(game);
                waiting = game.SaveSnapshot();
                shownToBob = JsonSerializer.Serialize(game.GetStateFor(table.Bob.Id));
            }
            if (cast || prompt.LegalActions?.CastableCardIds.Contains(divination.InstanceId) != true) return null;
            cast = true;
            return LiveTable.Cast(divination);
        });

        table.Problems.Should().BeEmpty();
        waiting.Should().NotBeNull();
        stacked.Should().Equal([(0, 0), (0, 0), (1, 0), (1, 0)], "the active player's go on the stack first, bottom upwards");
        shownToBob.Should().NotContain("Grizzly Bears", "which cards were drawn is hidden from the others (CR 400.2)");
        // With more than two players the first player draws in the first turn as well.
        var drawn = seats == 2 ? 2 : 3;
        table.Alice.LifeTotal.Should().Be(20 - drawn);
        Counters((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Lorescale Coatl")).Should().Be(drawn);

        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(waiting))!,
            () => Position(seats).Facade).WaitAsync(HangGuard.Bound);

        Stacked(replay).Should().Equal(stacked);
        replay.Alice.LifeTotal.Should().Be(20 - (drawn - 2));
        table.Alice.LifeTotal.Should().Be(20 - drawn, "the live game is left as it was");

        // The controller and the drawer of each, by seat.
        static List<(int, int)> Stacked(GameFacade game)
        {
            var seats = game.Seats.ToList();
            return game.LiveStack.GetAll().OfType<TriggeredAbility>()
                .Select(a => (seats.IndexOf(a.Controller), seats.IndexOf(a.TriggeringPlayer!))).ToList();
        }

        static LiveTable Position(int seats)
        {
            var alice = new Seat(Hand: ["Divination"], Battlefield: ["Island", "Island", "Island", "Lorescale Coatl"],
                Library: ["Grizzly Bears", "Grizzly Bears", "Grizzly Bears"]);
            var bob = new Seat(Battlefield: ["Underworld Dreams"]);
            var table = seats switch
            {
                2 => LiveTable.Create(alice, bob),
                3 => LiveTable.Create(alice, bob, new Seat()),
                _ => LiveTable.Create(alice, bob, new Seat(), new Seat()),
            };
            table.KeepOpeningHands = true;
            return table;
        }
    }

    // The scale case: 40 watchers and a draw of 20 end, and a watcher that refuses a draw allocates nothing.
    [Fact]
    public async Task FortyWatchers_AndADrawOfTwenty()
    {
        using var game = New(2);
        var watchers = Enumerable.Range(0, 40).Select(_ => Listener(game, game.Alice, Draws)).ToList();
        var refusing = Listener(game, game.Alice, TheirSecond);
        game.SetTurn(game.Alice);
        Draw(game, game.Alice, 20);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        watchers.Should().AllSatisfy(watcher => Counters(watcher).Should().Be(20));

        var ability = refusing.Abilities.OfType<TriggeredAbility>().Single();
        var card = (ICard)game.Alice.Zones.Hand.GetCards().First();
        var drawn = new Majik.Core.Events.CardDrawnEvent(card, game.Alice, 1);
        using var scope = game.Game.EnterScope();
        for (var i = 0; i < 512; i++) ability.Condition.Matches(drawn, ability);
        var matched = false;
        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 512; i++) matched |= ability.Condition.Matches(drawn, ability);
        }).AtMost(0);
        matched.Should().BeFalse();
    }

    public static TheoryData<string, int> WholeCardsAtBothTables()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in NewCards)
        foreach (var seats in new[] { 2, 4 })
            data.Add(card, seats);
        return data;
    }

    private static readonly string[] NewCards =
    [
        "Atlantean Cavalry",
        "Baxter, Fly in the Ointment",
        "Bloodhaze Wolverine",
        "Burlfist Oak",
        "Clinquant Skymage",
        "Data, New Life",
        "Data, Professor of Humanities",
        "Daughter of the Deep",
        "Dr. Pulaski, Cynical Clinician",
        "Erudite Wizard",
        "Faerie Vandal",
        "Fate Unraveler",
        "Gixian Puppeteer",
        "Homunculus Horde",
        "Horizon Chimera",
        "Improbable Alliance",
        "Irencrag Pyromancer",
        "Knights of Dol Amroth",
        "Lakeshore Apothecary",
        "Lat-Nam Adept",
        "Lorescale Coatl",
        "Mad Ratter",
        "Morska, Undersea Sleuth",
        "Mystic Skyfish",
        "Niv-Mizzet, the Firemind",
        "Oneirophage",
        "Prince Imrahil the Fair",
        "Psychosis Crawler",
        "Ravenhill Flock",
        "Rom and Leeta, Unlikely Pair",
        "Steelgaze Griffin",
        "Thopter Fabricator",
        "Thopter Mechanic",
        "Underworld Dreams",
        "Worf, Son of Mogh",
        "Knowledge Seeker",
        "Loxodon Eavesdropper",
        "Mischievous Mystic",
        "Ro Laren, Double Agent",
        "Temmet, Naktamun's Will",
        "Tom Paris, Risk-Taker"
    ];

    // CR 113.1: every printed line of each card that became playable, at two and at four seats.
    [Theory]
    [MemberData(nameof(WholeCardsAtBothTables))]
    [ExpectsContainedFault]
    public async Task EachNewCard_DoesEveryLine(string card, int seats)
    {
        if (seats == 2) await WholeCards.WholeCards.Play(card);
        else await WholeCards.WholeCards.PlayAtFourSeats(card);
    }
}
