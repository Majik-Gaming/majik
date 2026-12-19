using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5964 — "whenever a land you control enters" watches the controller the ability has as the land
/// enters (CR 109.5, 603.3a), not the player the card was built for, and "this creature gets +N/+N"
/// is the object that triggered, never the card that came back (CR 400.7).
/// </summary>
public sealed class LandfallControllerInAGameTests
{
    /// <summary>Name, printed power, printed toughness, the landfall bonus.</summary>
    public static IEnumerable<object[]> SelfPumps =>
    [
        ["Akoum Hellhound", 0, 1, 2],
        ["Plated Geopede", 1, 1, 2],
        ["Snapping Gnarlid", 2, 2, 1],
        ["Steppe Lynx", 0, 1, 2],
        ["Kazandu Mammoth", 3, 3, 2],
    ];

    [Theory]
    [MemberData(nameof(SelfPumps))]
    public async Task OneFiringForTheCurrentControllersLand_NoneForTheOwners(string name, int power, int toughness, int bonus)
    {
        using var game = new TestGame();
        var creature = (Creature)game.Place(game.Alice, name);
        game.Services.Effects.Register(ControlEffects.Gain(creature, game.Bob));
        var stacked = Stacked(game);

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        stacked.Should().BeEmpty("Alice no longer controls it (CR 109.5)");
        Stats(creature).Should().Be((power, toughness));

        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        stacked.Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Bob);
        Stats(creature).Should().Be((power + bonus, toughness + bonus));

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Stats(creature).Should().Be((power, toughness), "the bonus ends in cleanup (CR 514.2)");
    }

    [Theory]
    [MemberData(nameof(SelfPumps))]
    public async Task ControlChangesWithTheFiringOnTheStack_ItKeepsItsControllerAndPumpsTheSameObject(
        string name, int power, int toughness, int bonus)
    {
        using var game = new TestGame();
        var creature = (Creature)game.Place(game.Alice, name);
        var stacked = Stacked(game);
        AtPriority(game, () => game.Services.Effects.Register(ControlEffects.Gain(creature, game.Bob)));

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        creature.Controller.Should().BeSameAs(game.Bob);
        stacked.Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Alice, "CR 603.3a");
        Stats(creature).Should().Be((power + bonus, toughness + bonus));
    }

    [Theory]
    [MemberData(nameof(SelfPumps))]
    public async Task ExiledAndReturnedBeforeResolution_TheNewObjectGetsNothing(string name, int power, int toughness, int bonus)
    {
        _ = bonus;
        using var game = new TestGame();
        var creature = (Creature)game.Place(game.Alice, name);
        var first = creature.Ref;
        AtPriority(game, () =>
        {
            game.Leave(creature, ZoneType.Exile);
            game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        });

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Battlefield);
        creature.Ref.Should().NotBe(first);
        Stats(creature).Should().Be((power, toughness), "CR 400.7");
    }

    [Theory]
    [MemberData(nameof(SelfPumps))]
    public async Task ATokenCopy_PumpsItselfOnItsOwnControllersLands(string name, int power, int toughness, int bonus)
    {
        using var game = new TestGame();
        var original = (Creature)game.Place(game.Alice, name);
        Creature token;
        using (game.Game.EnterScope())
            token = (Creature)TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones).Single();
        var stacked = Stacked(game);

        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        stacked.Should().ContainSingle().Which.Ability.Source.Should().BeSameAs(token);
        Stats(token).Should().Be((power + bonus, toughness + bonus), "CR 707.2");
        Stats(original).Should().Be((power, toughness));

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        stacked.Should().HaveCount(2);
        Stats(original).Should().Be((power + bonus, toughness + bonus));
        Stats(token).Should().Be((power + bonus, toughness + bonus), "it saw no second land of its own");
    }

    [Fact]
    public async Task AClone_WatchesItsOwnControllersLands()
    {
        using var game = new TestGame();
        var original = (Creature)game.Place(game.Alice, "Steppe Lynx");
        game.Script(game.Bob).QueueFromPile(original);
        game.SetTurn(game.Bob);
        var clone = (Creature)game.Place(game.Bob, "Clone", ZoneType.Hand);
        game.AddMana(game.Bob, "3U");
        (await game.CastAsync(game.Bob, clone)).Should().BeTrue();
        await game.ResolveAsync();
        clone.GetEffectiveName().Should().Be("Steppe Lynx");

        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();

        Stats(clone).Should().Be((2, 3));
        Stats(original).Should().Be((0, 1));
    }

    [Fact]
    public async Task LandsMovedTogether_FireOnceForEachOfTheControllersLands()
    {
        using var game = new TestGame();
        var hellhound = (Creature)game.Place(game.Alice, "Akoum Hellhound");
        var mine = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var other = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var nonland = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var stacked = Stacked(game);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([
                new(mine, ZoneType.Battlefield, game.Alice), new(other, ZoneType.Battlefield, game.Alice),
                new(nonland, ZoneType.Battlefield, game.Alice), new(theirs, ZoneType.Battlefield, game.Bob)]);
        await game.ResolveAsync();

        stacked.Should().HaveCount(2, "CR 603.2c");
        Stats(hellhound).Should().Be((4, 5));
    }

    [Fact]
    public async Task ALandAnotherPlayerOwns_CountsForTheOneWhoControlsItAsItEnters()
    {
        using var game = new TestGame();
        var hellhound = (Creature)game.Place(game.Alice, "Akoum Hellhound");
        var bobsLand = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var alicesLand = game.Place(game.Alice, "Forest", ZoneType.Hand);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(alicesLand, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        await game.ResolveAsync();
        Stats(hellhound).Should().Be((0, 1));

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(bobsLand, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();
        Stats(hellhound).Should().Be((2, 3), "CR 109.5");
    }

    [Fact]
    public async Task ThreeSeats_OnlyTheThiefsLandCounts()
    {
        using var game = new TestGame(carol: new());
        var hellhound = (Creature)game.Place(game.Alice, "Akoum Hellhound");
        game.Services.Effects.Register(ControlEffects.Gain(hellhound, game.Carol));
        var stacked = Stacked(game);

        game.Enter(game.Alice, "Forest");
        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        stacked.Should().BeEmpty();

        game.Enter(game.Carol, "Forest");
        await game.ResolveAsync();
        stacked.Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Carol);
        Stats(hellhound).Should().Be((2, 3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThreeSeats_APlayerLeavesWithTheFiringOnTheStack(bool ownerLeaves)
    {
        using var game = new TestGame(carol: new());
        var hellhound = (Creature)game.Place(game.Alice, "Akoum Hellhound");
        var leaving = ownerLeaves ? game.Alice : game.Bob;
        Task? concession = null;
        AtPriority(game, () => concession = game.Game.ConcedeWhenNextChecked(leaving));

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);

        game.Services.Stack.GetAll().Should().BeEmpty();
        if (ownerLeaves) hellhound.Zone.Should().NotBe(ZoneType.Battlefield, "CR 800.4a");
        else Stats(hellhound).Should().Be((2, 3), "a bystander leaving changes nothing");
    }

    [Fact]
    [Validates("Rampaging Baloths", 2)]
    public async Task RampagingBaloths_CreatesOneBeastForEachOfItsControllersLands()
    {
        using var game = new TestGame();
        var baloths = (Creature)game.Place(game.Alice, "Rampaging Baloths");
        game.Services.Effects.Register(ControlEffects.Gain(baloths, game.Bob));
        baloths.Owner.Should().BeSameAs(game.Alice);
        baloths.Controller.Should().BeSameAs(game.Bob);
        var stacked = Stacked(game);

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        stacked.Should().BeEmpty("the land entered under Alice's control (CR 109.5, 603.6a)");
        Tokens(game.Alice).Should().BeEmpty();
        Tokens(game.Bob).Should().BeEmpty();

        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        stacked.Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Bob, "CR 603.3a");
        Tokens(game.Bob).Should().ContainSingle();

        game.Enter(game.Bob, "Mountain");
        await game.ResolveAsync();
        stacked.Should().HaveCount(2);
        stacked.Should().OnlyContain(trigger => trigger.Controller == game.Bob);
        Tokens(game.Bob).Should().HaveCount(2).And.AllSatisfy(token =>
        {
            var beast = token.Should().BeOfType<Creature>().Which;
            beast.GetEffectiveSubtypes().Should().Equal(CardSubtype.Beast);
            beast.GetEffectiveColors().Should().Equal(ManaColor.Green);
            Stats(beast).Should().Be((4, 4), "CR 111.3");
            beast.Owner.Should().BeSameAs(game.Bob, "CR 111.2");
            beast.Controller.Should().BeSameAs(game.Bob, "CR 111.2");
        });
        Tokens(game.Alice).Should().BeEmpty();
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        game.Script(game.Bob).YesNoAsked.Should().BeEmpty("the current Oracle text makes token creation mandatory");

        static IEnumerable<Permanent> Tokens(Player player) => player.Zones.Battlefield.GetCards()
            .OfType<Permanent>().Where(card => card.IsToken);
    }

    [Fact]
    public async Task AStackedFiring_IsInTheBotsCopyAndSurvivesSaveAndReplay()
    {
        const int seed = 5964;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Forest"], Battlefield: ["Akoum Hellhound"]), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var land = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Forest");
        var hound = (Creature)live.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Akoum Hellhound");
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not ITriggeredAbility)
            {
                GameCommand command = prompt.PlayerId == live.Alice.Id && prompt.LegalActions is { } legal
                    && legal.PlayableLandIds.Contains(land.InstanceId)
                    ? new PlayLandCommand(land.InstanceId)
                    : SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }
            Stats(hound).Should().Be((0, 1));

            var copy = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: live.LiveStack);
            using (copy.Driver.Open())
                await copy.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            var copied = (Creature)copy.State.Players[0].Zones.Battlefield.GetCards().Single(c => c.Name == "Akoum Hellhound");
            Stats(copied).Should().Be((2, 3));
            Stats(hound).Should().Be((0, 1), "the copy shares nothing with the live game");
            var forked = StateFingerprint.Of(copy.State.Players, copy.State.Stack, 0);

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            replay.LiveStack.Top.Should().BeAssignableTo<ITriggeredAbility>();
            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;

            var actual = await Finish(live, prompts.Reader, prompt);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
            forked.Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0)
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(reader);
            }
            Stats((Creature)facade.Seats[0].Zones.Battlefield.GetCards().Single(c => c.Name == "Akoum Hellhound"))
                .Should().Be((2, 3));
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }

    private static (int Power, int Toughness) Stats(Creature creature) => (creature.GetPower(), creature.GetToughness());

    /// <summary>Each triggered ability put on the stack, with its controller then (an ability that
    /// has resolved answers for the source's controller now).</summary>
    private static List<(ITriggeredAbility Ability, Player Controller)> Stacked(TestGame game)
    {
        var seen = new List<(ITriggeredAbility, Player)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is ITriggeredAbility trigger) seen.Add((trigger, trigger.Controller));
        });
        return seen;
    }

    private static void AtPriority(TestGame game, Action action) =>
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>();
            action();
            return PriorityAction.Pass;
        });
}
