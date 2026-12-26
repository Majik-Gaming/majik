using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>The Elder Dragon War in copies of the game, with other lore counters than the turn's, and without its
/// abilities (CR 113.7a, 603.3, 702.155a, 715).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ElderDragonWarForksAndLoreInAGameTests
{
    private const string War = "The Elder Dragon War";

    private static TestGame Game(bool threeSeats = false)
    {
        var game = threeSeats ? new TestGame(carol: new()) : new TestGame();
        foreach (var player in game.Players)
            for (var i = 0; i < 8; i++) game.Place(player, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task<Permanent> Enter(TestGame game, int chapter)
    {
        var war = (Permanent)game.Place(game.Alice, War, ZoneType.Hand);
        game.Script(game.Alice).QueueMode(chapter - 1);
        await game.EnterAsync(game.Alice, war);
        return war;
    }

    private static void Stack(TestGame game)
    {
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
    }

    private static void AddLore(Majik.Core.Game.Game game, Permanent war, int amount)
    {
        using (game.EnterScope()) CountersService.Add(war, CounterType.Lore, amount);
    }

    private static int Lore(Permanent war) => war.Counters.Count(CounterType.Lore);

    private static int Dragons(Player player) => player.Zones.Battlefield.GetCards().OfType<Permanent>()
        .Count(p => p.IsToken && CurrentCharacteristics.HasSubtype(p, CardSubtype.Dragon));

    /// <summary>A copy of the game whose players discard their first card at chapter II, then stop.</summary>
    private static SandboxGame Fork(Majik.Core.Game.Game game)
    {
        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueueFromHand(hand => hand[0]);
            agent.QueueFromHand((ICard?)null);
            return agent;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        return fork;
    }

    private static async Task Play(SandboxGame fork)
    {
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
    }

    private static TriggeredAbility Firing(Majik.Core.Game.Game game, bool onStack) => (TriggeredAbility)(onStack
        ? game.Services.Stack.Top! : game.Services.Triggers.WaitingOrDelayed.Single());

    // CR 603.3, 715.4: a copy, and a copy of it, hold the same firing, and its Saga is not sacrificed before it resolves.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyHoldsTheSameFiringAndSacrificesTheSagaOnlyAfterIt(bool onStack)
    {
        using var game = Game();
        var war = await Enter(game, 3);
        if (onStack) Stack(game);
        var live = Firing(game.Game, onStack);
        var first = Fork(game.Game);
        var nested = Fork(first.Game);
        var firstWar = (Permanent)first.State.CardMap[war.InstanceId];
        var nestedWar = (Permanent)nested.State.CardMap[firstWar.InstanceId];

        foreach (var (fork, copy) in new[] { (nested, nestedWar), (first, firstWar) })
        {
            var restored = Firing(fork.Game, onStack);
            (restored.Id, restored.Timestamp, restored.ReplayTriggerSlot, restored.SourceObject)
                .Should().Be((live.Id, live.Timestamp, live.ReplayTriggerSlot, live.SourceObject));
            restored.Source.Should().BeSameAs(copy);
            copy.SagaState!.FinalChapter.Should().Be(3);
            var moves = new List<string>();
            fork.Bus.Subscribe<CardMovedEvent>(e =>
            {
                if (ReferenceEquals(e.Card, copy)) moves.Add("Saga");
                else if (e.Card is Permanent { IsToken: true }) moves.Add("Dragon");
            });

            await Play(fork);

            moves.Should().Equal("Dragon", "Saga");
        }

        war.Zone.Should().Be(ZoneType.Battlefield, "the live game is untouched");
    }

    // CR 113.7a, 603.3a: chapter II is still its first controller's when the Saga has left or changed control.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyKeepsTheChapterOfASagaThatLeftOrChangedControl(bool leaves)
    {
        using var game = Game(threeSeats: true);
        var war = await Enter(game, 2);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Place(game.Bob, "Swamp", ZoneType.Hand);
        Stack(game);
        if (leaves) ScenarioKit.Leave(game, war);
        else using (game.Game.EnterScope()) war.ChangeController(game.Bob);

        var fork = Fork(game.Game);
        await Play(fork);

        fork.Game.PlayersAsSetUp[0].Zones.Graveyard.GetCards().Should().Contain(c => c.Name == "Island");
        fork.Game.PlayersAsSetUp[1].Zones.Graveyard.GetCards().Should().BeEmpty();
    }

    // CR 707.2: the chapters of a token copy are in a copy of the game as well.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ACopyResolvesAChapterOfATokenCopy(int chapter)
    {
        using var game = Game(threeSeats: true);
        var war = await Enter(game, 1);
        await game.ResolveAsync();
        var life = game.Bob.LifeTotal;
        game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Script(game.Alice).QueueMode(chapter - 1);
        using (game.Game.EnterScope())
            await TokenFactory.CreateCopiesAsync(war, game.Alice,
                new ResolutionContext(game.Alice, null, game.Context(game.Alice), []), 1, game.Services.Zones);
        Stack(game);

        var fork = Fork(game.Game);
        await Play(fork);

        var players = fork.Game.PlayersAsSetUp;
        players.Skip(1).Should().OnlyContain(p => p.LifeTotal == (chapter == 1 ? life - 2 : life));
        players[0].Zones.Graveyard.GetCards().Count(c => c.Name == "Island").Should().Be(chapter == 2 ? 1 : 0);
        Dragons(players[0]).Should().Be(chapter == 3 ? 1 : 0);
        fork.State.CardMap[war.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 702.155a: in the turn it entered, a chapter triggers only at exactly its number, in a copy of the game too.
    [Fact]
    public async Task ACopyKeepsTheReadAheadRestrictionOfTheEntryTurn()
    {
        using var game = Game();
        game.Place(game.Alice, "Island", ZoneType.Hand);
        var war = await Enter(game, 1);
        await game.ResolveAsync();
        var fork = Fork(game.Game);
        var copy = (Permanent)fork.State.CardMap[war.InstanceId];
        var player = fork.Game.PlayersAsSetUp[0];

        AddLore(fork.Game, copy, 1);
        await Play(fork);
        player.Zones.Graveyard.GetCards().Should().ContainSingle("chapter II triggers at two");

        AddLore(fork.Game, copy, 2);
        await Play(fork);

        Dragons(player).Should().Be(0, "it has four counters, not three");
        copy.Zone.Should().Be(ZoneType.Graveyard);
        Lore(war).Should().Be(1);
    }

    // CR 614.12, 702.155a: the doubled number decides which chapter triggers, if any.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(3, 6)]
    public async Task DoubledCountersSkipTheChosenChapter(int chosen, int counters)
    {
        using var game = Game();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Place(game.Alice, "Island", ZoneType.Hand);
        var life = game.Bob.LifeTotal;
        game.Script(game.Alice).QueueFromHand(hand => hand[0]);
        game.Script(game.Alice).QueueFromHand((ICard?)null);
        var placed = game.Record<CounterAddedEvent>();
        var discards = game.Record<DiscardedEvent>();

        var war = await Enter(game, chosen);
        await game.ResolveAsync();

        placed.Should().ContainSingle().Which.Amount.Should().Be(counters);
        game.Bob.LifeTotal.Should().Be(life);
        discards.Should().HaveCount(chosen == 1 ? 1 : 0);
        Dragons(game.Alice).Should().Be(0);
        war.Zone.Should().Be(chosen == 1 ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    // CR 715.3c, 715.4: with no chapter ability it gets no counter and is not sacrificed, until it has them again.
    [Fact]
    public async Task WithoutItsAbilitiesItNeitherAdvancesNorIsSacrificed()
    {
        using var game = Game();
        var war = await Enter(game, 1);
        await game.ResolveAsync();
        var lose = AbilityEffects.LoseAll(war);
        using (game.Game.EnterScope()) game.Services.Effects.Register(lose);

        await game.RunTurnAsync(game.Alice, turn: 2);
        Lore(war).Should().Be(1);
        AddLore(game.Game, war, 4);
        await game.ResolveAsync();
        war.Zone.Should().Be(ZoneType.Battlefield);

        using (game.Game.EnterScope()) game.Services.Effects.Unregister(lose);
        await game.ResolveAsync();

        war.Zone.Should().Be(ZoneType.Graveyard);
        Dragons(game.Alice).Should().Be(0, "no counter was put on it since");
    }

    // CR 113.7a: the chapter resolves without its Saga's abilities, and that Saga then stays.
    [Fact]
    public async Task AChapterResolvesAfterItsSagaLostItsAbilities()
    {
        using var game = Game();
        var war = await Enter(game, 3);
        Stack(game);
        using (game.Game.EnterScope()) game.Services.Effects.Register(AbilityEffects.LoseAll(war));
        var fork = Fork(game.Game);

        await Play(fork);
        await game.ResolveAsync();

        Dragons(fork.Game.PlayersAsSetUp[0]).Should().Be(1);
        fork.State.CardMap[war.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        Dragons(game.Alice).Should().Be(1);
        war.Zone.Should().Be(ZoneType.Battlefield);
    }
}
