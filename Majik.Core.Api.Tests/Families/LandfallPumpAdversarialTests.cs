using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5962 — the cases of the landfall self-pump line that the per-card games cannot arrange, played on cards the family generated:
/// lands that enter together (CR 603.2c, 603.6a, 603.10), a bearer that changes hands, loses its abilities or leaves while its trigger
/// waits (CR 113.7a, 400.7, 603.3a, 611.2c), three seats and the players who leave (CR 101.4, 800.4a), copies of a boosted creature
/// (CR 707.2, 707.5), a stacked firing in the bot's copy and in a saved game (CR 603.3), and the cost of a batch of lands.
/// </summary>
[Trait("Category", "Guard")]
public sealed class LandfallPumpAdversarialTests(ITestOutputHelper output)
{
    private const string Both = "Canopy Baloth"; // 4/3, +2/+2
    private const string Power = "Remnant Elemental"; // 0/4, Reach, +2/+0
    private const string Land = "Forest";

    private static (int Power, int Toughness) Stats(Creature creature) => LandfallPumpInAGameTests.Stats(creature);

    private static (int Power, int Toughness) Plus(Creature creature, int times) =>
        (creature.PrintedPower() + times * LandfallPumpInAGameTests.Bonus(creature.Name).Power,
            creature.PrintedToughness() + times * LandfallPumpInAGameTests.Bonus(creature.Name).Toughness);

    private static void AtPriority(TestGame game, Action action) =>
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>();
            action();
            return PriorityAction.Pass;
        });

    private static void Batch(TestGame game, params (ICard Card, ZoneType To, Player Controller)[] moves)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. moves.Select(m => new ZoneMove(m.Card, m.To, m.Controller))]);
    }

    // ── Lands that enter together (CR 603.2c, 603.6a, 603.10) ───────────

    [Theory]
    [InlineData(Both, false)]
    [InlineData(Power, false)]
    [InlineData(Both, true)]
    [InlineData(Power, true)]
    public async Task LandsThatEnterTogether_GiveIndependentlyCounterableFirings(string name, bool counterOne)
    {
        using var game = new TestGame();
        var bearer = (Creature)game.Place(game.Alice, name);
        var first = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var second = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var nonland = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var triggers = LandfallPumpInAGameTests.Triggers(game, bearer);
        if (counterOne)
        {
            var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
            game.AddMana(game.Bob, "1U");
            game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                var stack = game.Services.Stack;
                stack.GetEntryIds().Should().HaveCount(2).And.OnlyHaveUniqueItems();
                game.Script(game.Bob).QueueTargets([new StackEntry(stack.Top!, stack.TopEntryId!.Value)]);
                return new PriorityAction.CastSpell(counter, []);
            });
        }

        Batch(game, (first, ZoneType.Battlefield, game.Alice), (second, ZoneType.Battlefield, game.Alice),
            (theirs, ZoneType.Battlefield, game.Bob), (nonland, ZoneType.Battlefield, game.Alice));
        await game.ResolveAsync();

        triggers.Should().HaveCount(2, "two lands of the controller's entered at once (CR 603.2c)");
        Stats(bearer).Should().Be(Plus(bearer, counterOne ? 1 : 2));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Stats(bearer).Should().Be(Plus(bearer, 0));
    }

    [Theory]
    [InlineData(Both)]
    [InlineData(Power)]
    public async Task ABearerThatEntersWithTwoLands_SeesBoth_AndOneThatLeavesWithThemSeesNeither(string name)
    {
        // CR 603.6a — everything on the battlefield after the event, the newcomers included, looks at what entered.
        using (var game = new TestGame())
        {
            var bearer = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
            var first = game.Place(game.Alice, "Forest", ZoneType.Hand);
            var second = game.Place(game.Alice, "Mountain", ZoneType.Hand);
            var triggers = LandfallPumpInAGameTests.Triggers(game, bearer);

            Batch(game, (bearer, ZoneType.Battlefield, game.Alice), (first, ZoneType.Battlefield, game.Alice),
                (second, ZoneType.Battlefield, game.Alice));
            await game.ResolveAsync();

            triggers.Should().HaveCount(2, "it enters with the two lands and sees both (CR 603.6a)");
            Stats(bearer).Should().Be(Plus(bearer, 2));
        }

        // CR 603.10a — an ability that looks back for a permanent that left is one that triggers on its leaving, not on an entry.
        using (var game = new TestGame())
        {
            var bearer = (Creature)game.Place(game.Alice, name);
            var first = game.Place(game.Alice, "Forest", ZoneType.Hand);
            var second = game.Place(game.Alice, "Mountain", ZoneType.Hand);
            var triggers = LandfallPumpInAGameTests.Triggers(game, bearer);

            Batch(game, (first, ZoneType.Battlefield, game.Alice), (second, ZoneType.Battlefield, game.Alice),
                (bearer, ZoneType.Graveyard, game.Alice));
            await game.ResolveAsync();

            triggers.Should().BeEmpty("it left as the lands entered, so it is no longer there to see them");
            bearer.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Fact]
    public async Task ALandThatIsAlsoACreature_IsALandByItsEffectiveTypes()
    {
        using var game = new TestGame();
        var bearer = (Creature)game.Place(game.Alice, Both);
        var triggers = LandfallPumpInAGameTests.Triggers(game, bearer);

        game.Enter(game.Alice, "Dryad Arbor");
        await game.ResolveAsync();

        triggers.Should().ContainSingle("a land creature is a land as it enters (CR 205.4)");
        Stats(bearer).Should().Be(Plus(bearer, 1));
    }

    // ── A bearer that changes hands or goes (CR 109.5, 113.7a, 400.7, 603.3a, 611.2c) ──

    [Theory]
    [InlineData(Both)]
    [InlineData(Power)]
    public async Task StolenBeforeTheLand_ThenStolenBackWhileTheTriggerWaits_TheFiringKeepsItsControllerAndPumpsTheSameObject(string name)
    {
        using var game = new TestGame();
        var bearer = (Creature)game.Place(game.Alice, name);
        game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Bob));
        var triggers = LandfallPumpInAGameTests.Triggers(game, bearer);
        // An ability that has resolved answers for its source's controller now: read it as it goes on the stack.
        var controllers = new List<Player>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is ITriggeredAbility trigger && ReferenceEquals(trigger.Source, bearer)) controllers.Add(trigger.Controller);
        });

        game.Enter(game.Alice, Land);
        await game.ResolveAsync();
        triggers.Should().BeEmpty("the land is not under its new controller's control (CR 109.5)");

        AtPriority(game, () => game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Alice)));
        game.Enter(game.Bob, Land);
        await game.ResolveAsync();

        controllers.Should().ContainSingle().Which.Should().BeSameAs(game.Bob, "an ability keeps its controller (CR 603.3a)");
        bearer.Controller.Should().BeSameAs(game.Alice);
        Stats(bearer).Should().Be(Plus(bearer, 1), "the same object gets the bonus (CR 400.7)");

        game.Enter(game.Alice, Land);
        await game.ResolveAsync();
        triggers.Should().HaveCount(2, "its lands now follow its new controller");
        Stats(bearer).Should().Be(Plus(bearer, 2));
    }

    [Theory]
    [InlineData(Both, "ability")]
    [InlineData(Power, "ability")]
    [InlineData(Both, "land")]
    [InlineData(Power, "land")]
    public async Task LosingItsAbilities_OrTheLandLeaving_DoesNotCancelTheFiring(string name, string what)
    {
        using var game = new TestGame();
        var bearer = (Creature)game.Place(game.Alice, name);
        var triggers = LandfallPumpInAGameTests.Triggers(game, bearer);
        Permanent? land = null;
        AtPriority(game, () =>
        {
            if (what == "land") game.Leave(land!, ZoneType.Graveyard);
            else game.Services.Effects.Register(AbilityEffects.LoseAll(bearer));
        });

        land = (Permanent)game.Enter(game.Alice, Land);
        await game.ResolveAsync();

        triggers.Should().ContainSingle();
        Stats(bearer).Should().Be(Plus(bearer, 1), "a firing exists independently of its source's abilities and of the land (CR 113.7a)");
        if (what == "land") land.Zone.Should().Be(ZoneType.Graveyard);
    }

    // ── Three seats (CR 101.4, 603.3b, 800.4a) ──────────────────────────

    [Theory]
    [InlineData(Both)]
    [InlineData(Power)]
    public async Task ThreeSeats_AnOwnersCreatureControlledByTheThird_FiresForTheThirdsLandsOnly(string name)
    {
        using var game = new TestGame(carol: new());
        var bearer = (Creature)game.Place(game.Alice, name);
        game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Carol));
        var triggers = LandfallPumpInAGameTests.Triggers(game, bearer);
        var before = Snapshot.Of(game);

        game.Enter(game.Alice, Land);
        game.Enter(game.Bob, Land);
        await game.ResolveAsync();
        triggers.Should().BeEmpty();

        game.Enter(game.Carol, Land);
        await game.ResolveAsync();
        triggers.Should().ContainSingle();
        triggers[0].Controller.Should().BeSameAs(game.Carol);
        Stats(bearer).Should().Be(Plus(bearer, 1));
        var after = Snapshot.Of(game);
        after[0].Hand.Should().Equal(before[0].Hand);
        after[1].Life.Should().Be(before[1].Life);
    }

    [Fact]
    public async Task ThreeSeats_AMixedBatch_GivesEachBearerItsOwnControllersLandsAndStacksThemInTurnOrder()
    {
        using var game = new TestGame(carol: new());
        var (alices, bobs, carols) = ((Creature)game.Place(game.Alice, Both), (Creature)game.Place(game.Bob, Power),
            (Creature)game.Place(game.Carol, Both));
        var order = new List<object>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is ITriggeredAbility trigger) order.Add(trigger.Source);
        });
        var (a, b, c, c2) = (game.Place(game.Alice, "Forest", ZoneType.Hand), game.Place(game.Bob, "Forest", ZoneType.Hand),
            game.Place(game.Carol, "Forest", ZoneType.Hand), game.Place(game.Carol, "Mountain", ZoneType.Hand));

        Batch(game, (a, ZoneType.Battlefield, game.Alice), (b, ZoneType.Battlefield, game.Bob), (c, ZoneType.Battlefield, game.Carol),
            (c2, ZoneType.Battlefield, game.Carol));
        await game.ResolveAsync();

        // CR 603.3b — put on the stack in turn order, the active player's first: the last in is the first to resolve.
        order.Should().Equal([alices, bobs, carols, carols]);
        Stats(alices).Should().Be(Plus(alices, 1));
        Stats(bobs).Should().Be(Plus(bobs, 1));
        Stats(carols).Should().Be(Plus(carols, 2));
    }

    [Theory]
    [InlineData("controller")]
    [InlineData("owner")]
    [InlineData("bystander")]
    public async Task ThreeSeats_APlayerLeavesWithTheFiringOnTheStack(string who)
    {
        using var game = new TestGame(carol: new());
        var bearer = (Creature)game.Place(game.Alice, Both);
        game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Carol));
        var leaving = who switch { "controller" => game.Carol, "owner" => game.Alice, _ => game.Bob };
        Task? concession = null;
        AtPriority(game, () => concession = game.Game.ConcedeWhenNextChecked(leaving));

        game.Enter(game.Carol, Land);
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);

        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(leaving);
        switch (who)
        {
            case "owner":
                bearer.Zone.Should().NotBe(ZoneType.Battlefield, "its owner left (CR 800.4a)");
                break;
            case "bystander":
                Stats(bearer).Should().Be(Plus(bearer, 1), "a bystander leaving changes nothing");
                break;
            default:
                // The firing was the leaver's: it is gone, so nothing pumps what is left of the bearer (CR 800.4a).
                if (bearer.Zone == ZoneType.Battlefield) Stats(bearer).Should().Be(Plus(bearer, 0));
                break;
        }
    }

    // ── Copies of a boosted creature (CR 707.2, 707.5, 712) ─────────────

    [Theory]
    [InlineData(Both, false)]
    [InlineData(Both, true)]
    [InlineData(Power, false)]
    [InlineData(Power, true)]
    public async Task ACopyOfABoostedCreature_StartsAtCopiableValues_AndWatchesItsOwnControllersLands(string name, bool sameController)
    {
        using var game = new TestGame();
        var original = (Creature)game.Place(game.Alice, name);
        var copyController = sameController ? game.Alice : game.Bob;
        game.Enter(game.Alice, Land);
        await game.ResolveAsync();
        Stats(original).Should().Be(Plus(original, 1));

        Creature copy;
        using (game.Game.EnterScope())
            copy = (Creature)TokenFactory.CreateCopies(original, copyController, 1, game.Services.Zones).Single();
        await game.ResolveAsync();
        Stats(copy).Should().Be(Plus(original, 0), "a copy takes the copiable values, not the bonus (CR 707.2)");
        var copied = LandfallPumpInAGameTests.Triggers(game, copy);
        var firsts = LandfallPumpInAGameTests.Triggers(game, original);

        game.Enter(game.Alice, Land);
        await game.ResolveAsync();
        firsts.Should().ContainSingle("each bearer watches its own controller's lands");
        copied.Should().HaveCount(sameController ? 1 : 0);
        Stats(original).Should().Be(Plus(original, 2));
        Stats(copy).Should().Be(Plus(original, sameController ? 1 : 0));

        game.Enter(game.Bob, Land);
        await game.ResolveAsync();
        firsts.Should().ContainSingle();
        copied.Should().ContainSingle();
        Stats(copy).Should().Be(Plus(original, 1));
    }

    [Fact]
    public async Task AClone_OfABoostedCreature_StartsAtPrintedValues_AndPumpsOnceForEachOfItsLands()
    {
        using var game = new TestGame();
        var original = (Creature)game.Place(game.Bob, Both);
        game.Enter(game.Bob, Land);
        await game.ResolveAsync();
        Stats(original).Should().Be(Plus(original, 1));
        game.Script(game.Alice).QueueFromPile(original);
        var clone = (Creature)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();
        var firings = LandfallPumpInAGameTests.Triggers(game, clone);

        clone.GetEffectiveName().Should().Be(Both);
        Stats(clone).Should().Be(Plus(original, 0));
        game.Enter(game.Alice, Land);
        await game.ResolveAsync();

        firings.Should().ContainSingle();
        Stats(clone).Should().Be(Plus(original, 1));
        Stats(original).Should().Be(Plus(original, 1), "the original saw no land of its own");
    }

    [Fact]
    public async Task TheFrontOfAModalCard_CopiedAsAToken_PumpsItselfOnItsControllersLands()
    {
        const string front = "Kazandu Mammoth // Kazandu Valley";
        using var game = new TestGame();
        var original = (Creature)game.Place(game.Alice, front);
        Creature token;
        using (game.Game.EnterScope())
            token = (Creature)TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones).Single();
        var firings = LandfallPumpInAGameTests.Triggers(game, token);

        game.Enter(game.Bob, Land);
        await game.ResolveAsync();

        firings.Should().ContainSingle();
        Stats(token).Should().Be((5, 5));
        Stats(original).Should().Be((3, 3));
    }

    // ── A stacked firing in the bot's copy and in a saved game (CR 603.3, 400.7) ──

    [Theory]
    [InlineData(Both, 4, 3, 2, 2)]
    [InlineData(Power, 0, 4, 2, 0)]
    public async Task AStackedFiring_IsInTheBotsCopyAndSurvivesSaveAndReplay(string name, int printedPower, int printedToughness, int power, int toughness)
    {
        const int seed = 5962;
        GameFacade Position() => LiveTable.Create(new Seat(Hand: ["Forest"], Battlefield: [name]), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var land = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Forest");
        var bearer = (Creature)live.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == name);
        var printed = Stats(bearer);
        printed.Should().Be((printedPower, printedToughness));
        var bonus = (printed.Power + power, printed.Toughness + toughness);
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
            Stats(bearer).Should().Be(printed);

            var copy = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: live.LiveStack);
            copy.State.Stack!.Count.Should().Be(1);
            using (copy.Driver.Open())
                await copy.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            var copied = (Creature)copy.State.Players[0].Zones.Battlefield.GetCards().Single(c => c.Name == name);
            Stats(copied).Should().Be(bonus);
            Stats(bearer).Should().Be(printed, "the copy shares nothing with the live game");
            var forked = StateFingerprint.Of(copy.State.Players, copy.State.Stack, 0);
            using (copy.Driver.Open()) await copy.Driver.RunTurnAsync(copy.State.Players[0], 1);
            Stats(copied).Should().Be(printed);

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
            forked.Should().Be(actual.Resolved);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        async Task<(string Resolved, string Cleaned)> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            facade.LiveStack.Count.Should().Be(1);
            while (facade.LiveStack.Count != 0)
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(reader);
            }
            var creature = (Creature)facade.Seats[0].Zones.Battlefield.GetCards().Single(c => c.Name == name);
            Stats(creature).Should().Be(bonus);
            facade.Triggers.PendingCount.Should().Be(0);
            var resolved = StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
            var turn = facade.CurrentTurn;
            while (facade.CurrentTurn == turn)
            {
                var answer = SnapshotReplayTests.NextCommand(facade, prompt);
                await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(reader);
            }
            Stats(creature).Should().Be(printed);
            return (resolved, StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount));
        }
    }

    // ── The cost of a batch of lands ────────────────────────────────────

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 8)]
    [InlineData(16, 0)]
    [InlineData(16, 1)]
    [InlineData(16, 8)]
    [InlineData(64, 0)]
    [InlineData(64, 1)]
    [InlineData(64, 8)]
    public async Task ABatchOfLands_GivesOneFiringForEachBearerAndEachFriendlyLand_AndNothingForTheRest(int bearers, int lands)
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, bearers).Select(_ => (Creature)game.Place(game.Alice, Both)).ToList();
        var friendly = Enumerable.Range(0, lands).Select(_ => game.Place(game.Alice, "Forest", ZoneType.Hand)).ToList();
        var opposing = Enumerable.Range(0, 8).Select(_ => game.Place(game.Bob, "Mountain", ZoneType.Hand)).ToList();
        var added = 0;
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e => added += e.StackObject is ITriggeredAbility ? 1 : 0);

        // The opposing lands alone give nothing, however many bearers watch.
        Batch(game, [.. opposing.Select(l => ((ICard)l, ZoneType.Battlefield, game.Bob))]);
        await game.ResolveAsync();
        added.Should().Be(0, "no land of the controller's entered");

        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var elapsed = TimeSpan.Zero;
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(5), async () =>
        {
            Batch(game, [.. friendly.Select(l => ((ICard)l, ZoneType.Battlefield, game.Alice))]);
            await game.ResolveAsync();
        }, took => elapsed = took);

        added.Should().Be(bearers * lands, "one firing for each bearer and each land (CR 603.2c)");
        creatures.Select(Stats).Should().OnlyContain(stats => stats.Power == 4 + 2 * lands && stats.Toughness == 3 + 2 * lands);
        output.WriteLine($"{bearers} bearers x {lands} lands: {added} firings, {elapsed.TotalMilliseconds:F1} ms, "
            + $"{GC.GetAllocatedBytesForCurrentThread() - allocated} bytes");
    }
}

internal static class LandfallPumpPrinted
{
    // The printed power and toughness of a creature the tests built by name (the pool row, not the layered value).
    internal static int PrintedPower(this Creature creature) =>
        int.Parse(Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName(creature.Name)!.Power!);

    internal static int PrintedToughness(this Creature creature) =>
        int.Parse(Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName(creature.Name)!.Toughness!);
}
