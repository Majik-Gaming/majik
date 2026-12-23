using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// Replaced cards as objects of the game, one card for each kind of ability the replacements have (static, enters
/// trigger, activated, entry replacement): copied, gone and back, two at once, their source gone, beside another
/// replacement effect, and in a copy and a replay of the game. No replaced card has a "dies" trigger, so two enters
/// triggers stand for two that happen at once.
/// </summary>
public sealed class ReplacedFactoryCardsAsObjectsInAGameTests
{
    private const string Pool = "{W}{W}{B}{B}{G}{G}{R}{R}{U}{U}";

    private static (int Power, int Toughness) Size(Permanent creature) =>
        (((Creature)creature).Power, ((Creature)creature).Toughness);

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    // CR 707.2 — a token copy has the copied abilities as its own.
    [Fact]
    public async Task ATokenCopy_HasTheAbilitiesAsItsOwn_AfterTheOriginalLeaves()
    {
        using var game = new TestGame();
        var original = Ready(game, game.Alice, "Expedition Map");
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateCopies(original, game.Bob, zones: game.Services.Zones).Single();
        game.Leave(original, ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Forest", ZoneType.Library);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, Pool);
        var ability = token.Abilities.OfType<ActivatedAbility>().Single();
        ability.Source.Should().BeSameAs(token);

        (await game.ActivateAsync(game.Bob, ability)).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Hand);
        forest.Zone.Should().Be(ZoneType.Library);
        token.Zone.Should().NotBe(ZoneType.Battlefield, "it sacrificed itself");
    }

    // CR 613.7, 707.2 — a copy effect's abilities are the copying permanent's, with that effect's timestamp.
    [Fact]
    public void ACopyOfAGroupBonus_KeepsGivingItAfterTheOriginalLeaves()
    {
        using var game = new TestGame();
        var effects = game.Services.Effects;
        var original = Ready(game, game.Alice, "Empyrean Eagle");
        var host = Ready(game, game.Alice, "Grizzly Bears");
        var flyer = Ready(game, game.Alice, "Ornithopter");
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(effects, host, (Permanent)game.Game.CreateCard(game.Alice, "Empyrean Eagle"));
        effects.SyncAbilityGrants();
        Size(flyer).Should().Be((2, 4), "the Eagle and its copy each give +1/+1");

        game.Leave(original, ZoneType.Graveyard);

        Size(flyer).Should().Be((1, 3), "the copy still does");
        Size(host).Should().Be((2, 3), "it gives itself nothing");
    }

    // CR 613.7 — the earlier copy's bonus returns with its timestamp when a later one ends.
    [Fact]
    public void ACopiedAnthemUnderACopyThatEndsWithTheTurn_HasTheSameTimestampAndBonusAfterwards()
    {
        using var game = new TestGame();
        var effects = game.Services.Effects;
        var host = Ready(game, game.Alice, "Hill Giant");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var anthem = (Permanent)game.Game.CreateCard(game.Alice, "Anthem of Champions");
        var bear = (Permanent)game.Game.CreateCard(game.Alice, "Runeclaw Bear");
        var copy = CopyEffects.RegisterCopy(effects, host, anthem);
        var bonus = effects.RegisteredEffects.Single(e => ReferenceEquals(e.StaticAbilityOf, host));
        Size(bears).Should().Be((3, 3));

        CopyEffects.RegisterCopy(effects, host, bear, expiresAtEndOfTurn: true);
        Size(bears).Should().Be((2, 2), "the host is a Runeclaw Bear this turn");
        effects.ExpireEndOfTurn();
        effects.SyncAbilityGrants();

        effects.RegisteredEffects.Single(e => ReferenceEquals(e.StaticAbilityOf, host)).Timestamp
            .Should().Be(bonus.Timestamp).And.Be(copy.Timestamp);
        Size(bears).Should().Be((3, 3));
    }

    // CR 400.7 — what returns is a new object.
    [Fact]
    public async Task ACreatureThatDiesAndReturns_KeepsNoCounter()
    {
        using var game = new TestGame();
        var overseer = Ready(game, game.Alice, "Steel Overseer");
        (await game.ActivateAsync(game.Alice, overseer.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        overseer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);

        game.Leave(overseer, ZoneType.Graveyard);
        game.MoveOntoBattlefield(game.Alice, overseer);
        overseer.ClearSummoningSickness();

        overseer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        Size(overseer).Should().Be((1, 1));
    }

    // CR 603.6a, 603.3b — two that happen at once both trigger.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoEnteringAtOnce_BothTrigger(int seats)
    {
        using var scope = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var fountain = game.Place(game.Alice, "Radiant Fountain", ZoneType.Hand);
        var barrens = game.Place(game.Alice, "Scoured Barrens", ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, fountain);
        game.MoveOntoBattlefield(game.Alice, barrens);

        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(23, "2 and 1");
        game.Players.Skip(1).Should().OnlyContain(p => p.LifeTotal == 20);
    }

    // CR 113.7a, 608.2h — the ability on the stack does not need its source.
    [Fact]
    public async Task ATriggerResolvesAfterItsSourceHasLeft()
    {
        using var game = new TestGame();
        var fountain = game.Place(game.Alice, "Radiant Fountain", ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, fountain);
        await PutTriggersOnStack(game);

        game.Leave(fountain, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22);
    }

    // CR 614.1c, 616.1 — the creature's controller orders the replacement effects, and nothing triggers.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task BloodthirstCountersBesideAnotherReplacement_AreOrderedByTheirController(int order)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Hardened Scales");
        game.Place(game.Alice, "Doubling Season");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, Pool);
        (await game.CastAsync(game.Alice, shock, [game.Bob])).Should().BeTrue();
        await game.ResolveAsync();
        game.Script(game.Alice).QueueReplacementOrder(order);
        var minotaurs = game.Place(game.Alice, "Gorehorn Minotaurs", ZoneType.Hand);

        game.MoveOntoBattlefield(game.Alice, minotaurs);

        game.Script(game.Alice).ReplacementOrdersAsked.Should().ContainSingle();
        // Bloodthirst 2: (2 + 1) x 2 with Scales first, 2 x 2 + 1 with Season first.
        ((Permanent)minotaurs).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(order == 0 ? 6 : 5);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // A copy of the game with a replaced card's trigger on the stack plays it as the game does.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheGameWithAReplacedTriggerOnTheStack_ResolvesItAlike(int seats)
    {
        using var scope = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var fountain = game.Place(game.Alice, "Radiant Fountain", ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, fountain);
        await PutTriggersOnStack(game);

        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
        await game.ResolveAsync();

        copy.State.PlayerFor(game.Alice).LifeTotal.Should().Be(22).And.Be(game.Alice.LifeTotal);
    }

    // A save holds card names and the answers given, so it names no class of a card.
    [Fact]
    public async Task ASavedGameNamesTheCard_AndReplaysToTheSamePosition()
    {
        const int Seed = 1709;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Radiant Fountain"], Library: ["Plains", "Plains", "Plains"]),
            new Seat(Library: ["Plains", "Plains", "Plains"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var land = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Radiant Fountain");
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (live.Alice.LifeTotal == 20)
        {
            GameCommand command = prompt.LegalActions?.PlayableLandIds.Contains(land.InstanceId) == true
                ? new PlayLandCommand(land.InstanceId)
                : SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        var saved = JsonSerializer.Serialize(live.SaveSnapshot());

        saved.Should().NotContain("Factory");
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(saved)!, Position)
            .WaitAsync(HangGuard.Bound);
        replay.Alice.LifeTotal.Should().Be(22);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
    }

    // CR 601.2f — each of two reductions applies, and neither to another player's spell.
    [Fact]
    public async Task TwoCostReducers_BothApply_AndOnlyToTheirControllersSpells()
    {
        using var game = new TestGame();
        Ready(game, game.Alice, "Dragonlord's Servant");
        Ready(game, game.Alice, "Dragonlord's Servant");
        var mine = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Shivan Dragon", ZoneType.Hand);

        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "{R}{R}{C}{C}");
        (await game.CastAsync(game.Bob, theirs)).Should().BeFalse("they cost {4}{R}{R}");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}{R}{C}{C}");
        (await game.CastAsync(game.Alice, mine)).Should().BeTrue("they cost {2}{R}{R}");
    }

    private static async Task PutTriggersOnStack(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
    }
}
