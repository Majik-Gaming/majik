using System.Text.Json;
using FluentAssertions;
using Majik.Bot;
using Majik.Bot.Search;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.ChapterSagaGame;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Discard any number of cards, then draw that many cards" as a chapter, in real games.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ChapterDiscardInAGameTests
{
    internal const string Loot = "I — Discard any number of cards, then draw that many cards.";

    private static List<Card> Hand(TestGame game, Player player, params string[] names) =>
        [.. names.Select(n => game.Place(player, n, ZoneType.Hand))];

    private static void Library(TestGame game, Player player, int cards)
    {
        for (var i = 0; i < cards; i++) game.Place(player, "Forest", ZoneType.Library);
    }

    /// <summary>The player answers each pick with the next card named, and declines after the last.</summary>
    private static List<List<ICard>> Choose(TestGame game, Player player, params Card?[] picks)
    {
        var offered = new List<List<ICard>>();
        foreach (var pick in picks)
            game.Script(player).QueueFromHand(hand =>
            {
                offered.Add([.. hand]);
                return pick;
            });
        return offered;
    }

    private static async Task<Permanent> Run(TestGame game, Player player, string text = Loot)
    {
        var saga = Build(text, player);
        await game.EnterAsync(player, saga);
        await game.ResolveAsync();
        return saga;
    }

    // CR 608.2c: discard three, draw three; the choice is one card at a time from what is left.
    [Fact]
    public async Task ThreeDiscardedThenThreeDrawn()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 8);
        var hand = Hand(game, game.Alice, "Island", "Swamp", "Mountain", "Plains");
        var offered = Choose(game, game.Alice, hand[0], hand[1], hand[2], null);
        var draws = game.Record<CardDrawnEvent>();

        await Run(game, game.Alice);

        offered.Select(o => o.Count).Should().Equal(4, 3, 2, 1);
        hand.Take(3).Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
        draws.Should().HaveCount(3);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(4);
    }

    [Fact]
    public async Task NoneDiscardedDrawsNone()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 4);
        Hand(game, game.Alice, "Island", "Swamp");
        var offered = Choose(game, game.Alice, (Card?)null);
        var draws = game.Record<CardDrawnEvent>();

        await Run(game, game.Alice);

        offered.Should().ContainSingle();
        draws.Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(2);
    }

    [Fact]
    public async Task AnEmptyHandIsNotAsked()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 4);
        var offered = Choose(game, game.Alice, (Card?)null);
        var draws = game.Record<CardDrawnEvent>();

        await Run(game, game.Alice);

        offered.Should().BeEmpty();
        draws.Should().BeEmpty();
    }

    // CR 702.35a, 701.9c: a card with madness goes to exile and was still discarded.
    [Fact]
    public async Task ACardExiledByMadnessCounts()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 8);
        var hand = Hand(game, game.Alice, "Basking Rootwalla", "Island");
        game.Script(game.Alice).QueueMode(1);
        Choose(game, game.Alice, hand[0], hand[1]);
        var draws = game.Record<CardDrawnEvent>();

        await Run(game, game.Alice);

        hand[0].Zone.Should().NotBe(ZoneType.Hand);
        draws.Should().HaveCount(2);
    }

    // CR 614.6, 701.9: a discard that a replacement sends to another zone is still a discard.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Library)]
    public async Task ACardAReplacementSendsElsewhereCounts(ZoneType elsewhere)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 8);
        var hand = Hand(game, game.Alice, "Memnite", "Grizzly Bears", "Hill Giant");
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, hand[0]) && intent.ToZone == ZoneType.Graveyard,
            (intent, _) => intent with { ToZone = elsewhere }));
        Choose(game, game.Alice, hand[0], hand[1], null);
        var draws = game.Record<CardDrawnEvent>();

        await Run(game, game.Alice);

        hand[1].Zone.Should().Be(ZoneType.Graveyard);
        draws.Should().HaveCount(2);
    }

    // CR 614.6: a discard replaced by nothing did not happen, so no card is drawn for it.
    [Fact]
    public async Task ACardKeptByAReplacementDoesNotCount()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 8);
        var hand = Hand(game, game.Alice, "Memnite", "Grizzly Bears", "Hill Giant");
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, hand[0]) && intent.ToZone == ZoneType.Graveyard,
            (_, _) => null));
        Choose(game, game.Alice, hand[0], hand[1], null);
        var draws = game.Record<CardDrawnEvent>();

        await Run(game, game.Alice);

        hand[0].Zone.Should().Be(ZoneType.Hand);
        hand[1].Zone.Should().Be(ZoneType.Graveyard);
        draws.Should().HaveCount(1);
    }

    // CR 603.3: an ability that triggers on the discard is put on the stack after the whole chapter has resolved.
    [Fact]
    public async Task ADiscardTriggerWaitsUntilAfterTheDraws()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 8);
        var mako = (Permanent)game.Place(game.Alice, "Marauding Mako");
        var hand = Hand(game, game.Alice, "Island", "Swamp");
        Choose(game, game.Alice, hand[0], hand[1]);
        var countersAtDraw = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ =>
            countersAtDraw.Add(mako.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne)));

        await Run(game, game.Alice);

        countersAtDraw.Should().Equal(0, 0);
        mako.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne).Should().Be(2);
    }

    // CR 704.5b: a library too small for the draws: the player loses once the chapter has resolved.
    [Fact]
    public async Task ADrawFromAnEmptyLibraryLosesTheGame()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 1);
        var hand = Hand(game, game.Alice, "Island", "Swamp", "Mountain");
        Choose(game, game.Alice, hand[0], hand[1], hand[2]);
        var draws = game.Record<CardDrawnEvent>();

        await Run(game, game.Alice);

        draws.Should().HaveCount(1);
        game.Alice.HasLost.Should().BeTrue();
    }

    // CR 121.2, 614.11: one instruction, each draw replaced on its own.
    [Fact]
    public async Task ADrawReplacementAppliesToEachDraw()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 8);
        var hand = Hand(game, game.Alice, "Island", "Swamp", "Mountain");
        var replaced = 0;
        game.Services.Replacements.Register<DrawCardIntent>(new LambdaReplacement<DrawCardIntent>(
            (_, _) => true,
            (_, _) =>
            {
                replaced++;
                return null;
            }));
        Choose(game, game.Alice, hand[0], hand[1], null);

        await Run(game, game.Alice);

        replaced.Should().Be(2);
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
    }

    // CR 109.5, 603.3a: the player who controls the Saga when the chapter triggers discards from their own hand.
    [Fact]
    public async Task TheSagasControllerChoosesFromTheirOwnHand()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Bob);
        Library(game, game.Bob, 4);
        var mine = Hand(game, game.Bob, "Island");
        var others = Hand(game, game.Alice, "Swamp");
        var offered = Choose(game, game.Bob, mine[0]);
        var saga = await Run(game, game.Alice,
            Lines(("I", Soldiers), ("II", "discard any number of cards, then draw that many cards.")));
        offered.Should().BeEmpty();

        using (game.Game.EnterScope()) saga.ChangeController(game.Bob);
        Change(game, saga, 1);
        await game.ResolveAsync();

        offered.Should().ContainSingle().Which.Should().Equal(mine);
        others[0].Zone.Should().Be(ZoneType.Hand);
    }

    // CR 402.3: no card leaves a hand, and no other view shows a choice, before the last one is made.
    [Fact]
    public async Task TheChoiceIsHiddenUntilTheCardsAreDiscarded()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 4);
        var hand = Hand(game, game.Alice, "Island", "Swamp");
        game.Script(game.Alice).QueueFromHand(_ => hand[0]);
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            hand[0].Zone.Should().Be(ZoneType.Hand);
            game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
            return hand[1];
        });

        await Run(game, game.Alice);

        hand.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
    }

    // The client's prompt: one card at a time from the hand, none allowed, asked of the controller alone.
    [Fact]
    public async Task TheFacadeAsksTheControllerForACardOrNone_AndAReplayHoldsTheChoice()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(PlacedTable.Seed));
        using var table = new PlacedTable(Loot, seats: 2);
        await table.StartAsync();
        var live = table.Facade;
        var prompt = await table.Pass(until: p => p.ChoiceView is not null);

        prompt.PlayerId.Should().Be(live.Alice.Id);
        prompt.ChoiceView!.Min.Should().Be(0);
        prompt.ChoiceView.Max.Should().Be(1);
        prompt.Candidates!.Select(c => c.InstanceId).Should()
            .BeEquivalentTo(live.Alice.Zones.Hand.GetCards().Select(c => c.InstanceId));

        var first = prompt.Candidates![0].InstanceId;
        await live.SubmitAsync(new ChoiceCommand(prompt.ChoiceView.Kind, [first]) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);
        var second = await table.Read();
        second.Candidates!.Select(c => c.InstanceId).Should().NotContain(first);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(PlacedTable.Seed));
        using var replay = await GameFacade.FromSnapshot(saved,
            () => new PlacedTable(Loot, seats: 2).Facade, _ => { }, default).WaitAsync(HangGuard.Bound);

        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount).Should().Be(fingerprint);

        await live.SubmitAsync(new ChoiceCommand(second.ChoiceView!.Kind, []) { PlayerId = second.PlayerId })
            .WaitAsync(HangGuard.Bound);
        await table.Read();
        live.Alice.Zones.Graveyard.GetCards().Select(c => c.InstanceId).Should().Contain(first);
    }

    // The bot throws away what it would rather not hold (surplus lands, spells far beyond its lands), and stops.
    [Theory]
    [InlineData(0, new[] { "Forest", "Island", "Swamp", "Grizzly Bears" }, "")]
    [InlineData(6, new[] { "Forest", "Island", "Grizzly Bears" }, "Forest,Island")]
    [InlineData(2, new[] { "Craw Wurm", "Grizzly Bears", "Forest" }, "Craw Wurm")]
    [InlineData(1, new[] { "Forest", "Island", "Swamp", "Plains", "Mountain", "Forest" }, "Forest,Island")]
    public async Task EveryBotDiscardsOnlyWhatItCannotUse(int landsInPlay, string[] held, string expected)
    {
        using var game = new TestGame();
        for (var i = 0; i < landsInPlay; i++) game.Place(game.Alice, "Forest");
        var cards = Hand(game, game.Alice, held);
        IPlayerAgent[] bots =
        [
            new HeuristicBotAgent(),
            new BotPlayerAgent(game.Alice, new BotConfig("Burn", PrioritySearchEnabled: false)),
            new SearchAgent(game.Alice),
        ];

        foreach (var bot in bots)
        {
            var left = cards.Cast<ICard>().ToList();
            var thrown = new List<string>();
            while (left.Count > 0 && await bot.ChooseFromHandAsync(
                       game.Alice, left, true, BotIntent.Discard | BotIntent.Draw) is { } pick)
            {
                thrown.Add(pick.Name);
                left.Remove(pick).Should().BeTrue("the bot answers with a card it was offered");
            }

            string.Join(',', thrown).Should().Be(expected, bot.GetType().Name);
        }
    }

    // The question tells a bot that each card is replaced: in a game it keeps the hand it can use.
    [Fact]
    public async Task ABotInAGameKeepsTheCardsItCanUse()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Library(game, game.Alice, 8);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Forest");
        var hand = Hand(game, game.Alice, "Craw Wurm", "Grizzly Bears", "Forest");
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        var draws = game.Record<CardDrawnEvent>();

        var saga = await Run(game, game.Alice);

        game.Alice.Zones.Graveyard.GetCards().Should().BeEquivalentTo(new ICard[] { hand[0], saga });
        draws.Should().ContainSingle();
    }

    // The chapter effects have games in a chapter only: a triggered line with one is not read.
    [Theory]
    [InlineData("At the beginning of your upkeep, ~ deals 1 damage to each creature and each opponent.")]
    [InlineData("At the beginning of your upkeep, discard any number of cards, then draw that many cards.")]
    public void ATriggeredLineWithAChapterEffectIsNotRead(string line)
    {
        static TriggeredAbilityDef? Read(string text) => Grammar.Engine.ReadLine<TriggeredAbilityDef>(text, new CardEntity
        {
            Name = "Test Beast", TypeLine = "Creature — Beast", Power = "2", Toughness = "2", OracleText = text,
        }, out _);

        Read(line).Should().BeNull();
        Read("At the beginning of your upkeep, draw a card.").Should().NotBeNull("the trigger itself is read");
    }
}
