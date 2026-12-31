using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The upkeep payment uses mana already in the controller’s pool when the trigger resolves.")]
public sealed class QuotedGrantLifecycleTests(ITestOutputHelper output)
{
    [Fact]
    public async Task AGrantedUpkeepChoiceSurvivesSaveAndCanBeAnsweredEitherWay()
    {
        const int seed = 3119;
        const string name = "Grizzly Bears";
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var choice = await Next(prompts);
        while (choice.YesNoView is null)
            choice = await Answer(live, prompts, choice, SnapshotReplayTests.NextCommand(live, choice));
        Assert.Contains(name, choice.YesNoView.Question, StringComparison.Ordinal);
        Assert.Equal(live.Alice.Id, choice.PlayerId);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var expected = await Finish(live, prompts, choice, pay: false);
        foreach (var pay in new[] { false, true })
        {
            var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => restoredPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Next(restoredPrompts);
            while (restoredPrompts.Reader.TryRead(out var later)) restored = later;
            Assert.Equal(choice.YesNoView.Question, restored.YesNoView?.Question);
            var actual = await Finish(replay, restoredPrompts, restored, pay);
            if (!pay) Assert.Equal(expected, actual);
        }

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Battlefield: [name, "Forest"]),
                new Seat(Battlefield: ["Pendrell Mists"]), new Seat(), new Seat()).Facade;
        }

        static async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, bool pay)
        {
            prompt = await Answer(game, queue, prompt, new ChooseYesNoCommand(pay));
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                prompt = await Answer(game, queue, prompt, new ChooseManaCommand([]));
            while (!game.LiveStack.IsEmpty)
                prompt = await Answer(game, queue, prompt, new PassPriorityCommand());

            Assert.Equal(pay, game.Alice.Zones.Battlefield.CardsView.Any(card => card.Name == name));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiesAndPhasingChangeTheCountAndSimultaneousDeathsLookBack(int seats)
    {
        using var seatFloor = Table.SeatAtLeast(seats);
        using var game = Table.New(commanders: QuotedLiveGrantGames.Commanders());
        var you = game.Alice;
        var commander = (Permanent)game.Place(you, Assert.Single(game.CommandersOf(you)));
        var first = (Permanent)game.Place(you, "Agent of the Iron Throne");
        var second = Majik.Core.Tokens.TokenFactory.CreateCopies(first, you, 1, game.Services.Zones).Single();
        // CR 903.3. The designation belongs to the card. A copy its own player owns isn't a commander.
        var proxy = Majik.Core.Tokens.TokenFactory.CreateCopies(commander, you, 1, game.Services.Zones).Single();

        Assert.Equal(2, commander.Abilities.OfType<ITriggeredAbility>().Count());
        Assert.Empty(proxy.Abilities.OfType<ITriggeredAbility>());
        game.Leave(proxy, ZoneType.Exile);
        using (game.Game.EnterScope()) PhaseGroups.Apply([first], []);
        Assert.Single(commander.Abilities.OfType<ITriggeredAbility>());
        using (game.Game.EnterScope()) PhaseGroups.Apply([], [first]);
        Assert.Equal(2, commander.Abilities.OfType<ITriggeredAbility>().Count());

        // CR 603.10a. Both granters, the commander and two other qualifying permanents leave together.
        var artifact = game.Place(you, "Darksteel Ingot");
        var creature = game.Place(you, "Grizzly Bears");
        game.Script(you).QueueYesNo(false);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(first, ZoneType.Graveyard), new(second, ZoneType.Graveyard),
                new(commander, ZoneType.Graveyard), new(artifact, ZoneType.Graveyard),
                new(creature, ZoneType.Graveyard)]);
        await game.ResolveAsync();
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(34, opponent.LifeTotal));
    }

    [Fact]
    public async Task OculusWhelpLooksBackWhenTheOnlyTransformedPermanentDiesWithIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var whelp = (Permanent)game.Place(game.Alice, "Oculus Whelp");
        var transformed = (Permanent)game.Place(game.Alice, "Delver of Secrets");
        var hand = game.Alice.Zones.Hand.Count;
        using (game.Game.EnterScope())
        {
            transformed.MdfcState!.Transform();
            game.Services.Zones.MoveCardsTo([new(whelp, ZoneType.Graveyard), new(transformed, ZoneType.Graveyard)]);
        }
        await game.ResolveAsync();
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task RelicVialLooksBackWhenItsOnlyClericIsSacrificedToActivateIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var vial = (Permanent)game.Place(you, "Relic Vial");
        var cleric = game.Place(you, "Soul Warden");
        game.Place(you, "Wastes");
        game.Place(you, "Wastes");
        game.Script(you).QueueChoice(options => [Assert.Single(options, option => ReferenceEquals(option, cleric))]);
        Assert.True(await game.ActivateAsync(you, Assert.Single(vial.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, cleric.Zone);
        Assert.Equal(21, you.LifeTotal);
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ThornbiteStaffFiresTwiceWhenItsBearerAndAnotherCreatureDieTogether()
    {
        using var game = Table.New();
        var staff = (Permanent)game.Place(game.Alice, "Thornbite Staff");
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = game.Place(game.Bob, "Grizzly Bears");
        staff.AttachTo(bearer);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(bearer, ZoneType.Graveyard), new(other, ZoneType.Graveyard)]);
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bearer.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenCommandersTriggerFollowsThePlayerLeavingRules(bool ownerLeaves)
    {
        using var seats = Table.SeatAtLeast(4);
        using var game = Table.New(commanders: QuotedLiveGrantGames.Commanders());
        var owner = game.Alice;
        var thief = game.Bob;
        var commander = (Permanent)game.Place(owner, Assert.Single(game.CommandersOf(owner)));
        var background = (Permanent)game.Place(owner, "Agent of the Iron Throne");
        var theft = game.Place(thief, "Malevolent Whispers", ZoneType.Hand);
        game.SetTurn(thief, turn: 2);
        game.AddMana(thief, "3R");
        Assert.True(await game.CastAsync(thief, theft, commander));
        await game.ResolveAsync();
        Assert.Same(thief, commander.Controller);

        game.Leave(game.Place(thief, "Darksteel Ingot"), ZoneType.Graveyard);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(thief);
        var trigger = Assert.Single(game.Services.Stack.GetAll());
        Assert.Same(thief, trigger.Controller);
        var leaving = ownerLeaves ? owner : thief;
        var remaining = game.Players.Where(player => player != leaving).ToArray();
        var life = remaining.ToDictionary(player => player, player => player.LifeTotal);

        game.Game.Leave(leaving, LeaveReason.Conceded);
        if (ownerLeaves)
        {
            Assert.True(commander.HasLeftTheGame);
            Assert.True(background.HasLeftTheGame);
            Assert.Same(trigger, Assert.Single(game.Services.Stack.GetAll()));
        }
        else
        {
            Assert.True(commander.IsPresentOnBattlefield);
            Assert.Same(owner, commander.Controller);
            Assert.Single(commander.Abilities.OfType<ITriggeredAbility>());
            Assert.Empty(game.Services.Stack.GetAll());
        }
        await game.ResolveAsync();
        Assert.Equal(3, game.Players.Count(player => !player.HasLost));
        Assert.All(remaining, player => Assert.Equal(life[player] - (ownerLeaves && player != thief ? 1 : 0), player.LifeTotal));
    }

    [Theory]
    [InlineData("Aura Flux", "Glorious Anthem", "CC")]
    [InlineData("Energy Flux", "Darksteel Ingot", "CC")]
    [InlineData("Magus of the Tabernacle", "Grizzly Bears", "C")]
    [InlineData("Pendrell Mists", "Grizzly Bears", "C")]
    public async Task GrantedUpkeepPaymentsCanUseManaAlreadyInThePool(string granter, string bearer, string mana)
    {
        using var game = Table.New();
        var recipient = (Permanent)game.Place(game.Alice, bearer);
        game.Place(game.Bob, granter);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(game.Alice, mana);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => true;

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(recipient.IsPresentOnBattlefield);
        Assert.Equal(0, game.Alice.ManaPool.Total);
    }

    /// <summary>CR 603.10a, 109.5. One spell destroys everything; each commander counts what its own controller lost.</summary>
    [Fact]
    public async Task ABoardWipeCountsForEachCommandersController()
    {
        var other = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(new(Commanders: ["Yoshimaru, Ever Faithful", "Rograkh, Son of Rohgahh"]), other, other,
            dave: other, format: GameFormat.Commander);
        var (owner, thief, caster) = (game.Alice, game.Bob, game.Carol);
        var commanders = game.CommandersOf(owner);
        game.Place(owner, commanders[0]);
        ((Permanent)game.Place(owner, commanders[1])).ChangeController(thief);
        foreach (var name in new[] { "Agent of the Iron Throne", "Sol Ring", "Hill Giant", "Glorious Anthem", "Darksteel Ingot" })
            game.Place(owner, name);
        game.Place(thief, "Sol Ring");
        game.Place(caster, "Hill Giant");
        foreach (var player in game.Players) game.Script(player).OtherOptionalAnswer = () => false;
        game.SetTurn(caster, turn: 2);
        var wipe = game.Place(caster, "Planar Cleansing", ZoneType.Hand);
        game.AddMana(caster, "3WWW");

        Assert.True(await game.CastAsync(caster, wipe));
        await game.ResolveAsync();

        // The owner lost a commander, an artifact and a creature, the thief a commander and an artifact.
        Assert.Equal(new[] { 38, 37, 35, 35 }, game.Players.Select(player => player.LifeTotal));
    }

    /// <summary>CR 301.7, 702.122a. A Vehicle commander is a commander creature only while it is crewed.</summary>
    [Fact]
    public async Task AVehicleCommanderHasTheAbilityOnlyWhileItIsACreature()
    {
        using var game = new TestGame(new(Commanders: ["Shorikai, Genesis Engine"]), new(Commanders: ["Isamaru, Hound of Konda"]),
            format: GameFormat.Commander);
        var vehicle = (Permanent)game.Place(game.Alice, Assert.Single(game.CommandersOf(game.Alice)));
        game.Place(game.Alice, "Agent of the Iron Throne");
        game.Place(game.Alice, "Craw Wurm");
        game.Place(game.Alice, "Craw Wurm");
        Assert.Empty(vehicle.Abilities.OfType<ITriggeredAbility>());

        var crew = Assert.Single(vehicle.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);
        Assert.True(await game.ActivateAsync(game.Alice, crew));
        await game.ResolveAsync();

        Assert.Single(vehicle.Abilities.OfType<ITriggeredAbility>());
    }

    /// <summary>CR 400.7, 701.21a. Neither an artifact that left nor one that changed its controller is sacrificed.</summary>
    [Fact]
    public async Task AnUpkeepTaxTakesOnlyWhatItsControllerStillHas()
    {
        using var seats = Table.SeatAtLeast(4);
        using var game = Table.New();
        var you = game.Alice;
        game.Place(game.Bob, "Energy Flux");
        var ring = game.Place(you, "Sol Ring");
        var left = game.Place(you, "Ornithopter");
        var taken = (Permanent)game.Place(you, "Bottle Gnomes");
        var script = game.Script(you);
        script.QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(left, ZoneType.Battlefield, ZoneType.Exile, you);
            taken.ChangeController(game.Players[3]);
            return PriorityAction.Pass;
        });
        script.OtherDeclarativeYesNoAnswer = question => question.Contains(ring.Name, StringComparison.Ordinal);
        // The ring is tapped for its own price.
        script.QueueManaFrom(ring);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Battlefield, ring.Zone);
        Assert.Equal(ZoneType.Exile, left.Zone);
        Assert.Equal(ZoneType.Battlefield, taken.Zone);
        Assert.Single(script.PaymentsAsked);
    }

    [Fact]
    public void LaterAbilityRemovalWinsUntilAnEvenLaterGrant()
    {
        using var game = Table.New(commanders: QuotedLiveGrantGames.Commanders());
        var commander = (Permanent)game.Place(game.Alice, Assert.Single(game.CommandersOf(game.Alice)));
        game.Place(game.Alice, "Agent of the Iron Throne");
        Assert.Single(commander.Abilities.OfType<ITriggeredAbility>());
        var removal = game.Place(game.Bob, "Dress Down");
        Assert.Empty(commander.Abilities.OfType<ITriggeredAbility>());
        game.Place(game.Alice, "Agent of the Iron Throne");
        Assert.Single(commander.Abilities.OfType<ITriggeredAbility>());
        game.Leave(removal, ZoneType.Graveyard);
        Assert.Equal(2, commander.Abilities.OfType<ITriggeredAbility>().Count());
    }

    [Fact]
    public void AGroupGrantQueuesOneTriggerPerBearerAtUpkeep()
    {
        Measure(0, installGrant: false);
        Measure(1, installGrant: true);
        Measure(10, installGrant: true);
        Measure(100, installGrant: false);
        Measure(100, installGrant: true);

        void Measure(int size, bool installGrant)
        {
            using var game = Table.New();
            using var scope = game.Game.EnterScope();
            for (var i = 0; i < size; i++) game.Place(game.Alice, "Grizzly Bears");
            if (installGrant) game.Place(game.Bob, "Pendrell Mists");
            var checks = AllocationMeasurement.MeasureBytes(() =>
            {
                for (var i = 0; i < 100; i++) game.CheckStateBasedActions();
            }).AtMost(512_000L + size * 110_000L, $"Checking state 100 times with {size} creatures.");
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            var upkeep = new StepStartedEvent(StepStateType.Upkeep, game.Alice);
            var eventBytes = AllocationMeasurement.MeasureBytes(() => game.Services.EventBus.Publish(upkeep),
                    () => game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(0)))
                .AtMost(installGrant ? 16_384L + 6_144L * size : 4_096L, $"Publishing upkeep for {size} creatures.");
            Assert.Equal(installGrant ? size : 0, game.Services.Triggers.PendingCount);
            output.WriteLine($"{size} creatures, grant {installGrant}: {checks:N0} bytes across 100 state checks, "
                + $"{eventBytes:N0} bytes to publish one upkeep");
        }
    }
}
