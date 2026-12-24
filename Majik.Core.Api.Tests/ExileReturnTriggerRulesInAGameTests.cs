using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Exile and return as a trigger's instruction: what returns is a new object (CR 400.7), a token never comes back
/// (CR 111.7), a delayed return is the ability's, not its source's (CR 603.7, 113.7a), and what left exile does not
/// return (CR 603.7c).
/// </summary>
public sealed class ExileReturnTriggerRulesInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name, ZoneType.Battlefield);
        card.ClearSummoningSickness();
        return card;
    }

    // Puts the permanent onto the battlefield and resolves its entry ability with the target and answer given.
    private static async Task<Permanent> Enters(TestGame game, string name, object target, bool? may = null)
    {
        game.Script(game.Alice).QueueTargets([target]);
        if (may is { } answer) game.Script(game.Alice).QueueYesNo(answer);
        var card = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        return card;
    }

    private static async Task ToTheEndStep(TestGame game)
    {
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    private static Permanent[] Named(Player player, string name) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.Name == name).ToArray();

    // CR 111.7: an exiled token ceases to exist, now or later.
    [Theory]
    [InlineData("Flickerwisp")]
    [InlineData("Felidar Guardian")]
    public async Task AnExiledTokenNeverReturns(string name)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var spell = game.Place(alice, "Raise the Alarm", ZoneType.Hand);
        game.AddMana(alice, "1W");
        (await game.CastAsync(alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        var token = alice.Zones.Battlefield.CardsView.OfType<Permanent>().First(card => card.IsToken);

        await Enters(game, name, token, may: name == "Felidar Guardian" ? true : null);
        await ToTheEndStep(game);

        alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken)
            .Should().ContainSingle().Which.Should().NotBeSameAs(token);
        alice.Zones.Exile.CardsView.Should().BeEmpty();
    }

    // CR 903.9a: returned at once it is back before the question; returned later its owner may take it first.
    [Theory]
    [InlineData("Felidar Guardian", null)]
    [InlineData("Flickerwisp", true)]
    [InlineData("Flickerwisp", false)]
    public async Task ACommander(string name, bool? toCommandZone)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(), Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, format: GameFormat.Commander);
        var alice = game.Alice;
        var commander = (Permanent)game.CommandersOf(alice)[0];
        game.Place(alice, commander);
        if (toCommandZone is { } answer) game.Script(alice).QueueYesNo(answer);

        await Enters(game, name, commander, may: name == "Felidar Guardian" ? true : null);
        await ToTheEndStep(game);

        commander.Zone.Should().Be(toCommandZone == true ? ZoneType.Command : ZoneType.Battlefield);
    }

    // CR 400.7, 704.5m: counters and the Aura do not follow.
    [Fact]
    public async Task TheReturnedCreatureHasNoCounterAndNoAura()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bear = Put(game, alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(alice, "Holy Strength", ZoneType.Hand);
        game.AddMana(alice, "W");
        (await game.CastAsync(alice, aura, bear)).Should().BeTrue();
        await game.ResolveAsync();
        using (game.Game.EnterScope()) CountersService.Add(bear, CounterType.PlusOnePlusOne, 1);

        await Enters(game, "Felidar Guardian", bear, may: true);

        bear.Zone.Should().Be(ZoneType.Battlefield);
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        aura.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 603.7, 113.7a: the waiting return does not care that its source left.
    [Fact]
    public async Task TheSourceGoneBeforeTheEndStep_TheCardStillReturns()
    {
        using var game = new TestGame();
        var bear = Put(game, game.Bob, "Grizzly Bears");
        var wisp = await Enters(game, "Flickerwisp", bear);
        game.Leave(wisp, ZoneType.Graveyard);

        await ToTheEndStep(game);

        bear.Zone.Should().Be(ZoneType.Battlefield);
        bear.Controller.Should().BeSameAs(game.Bob);
    }

    // CR 113.7a: the source gone with its ability still on the stack, the ability resolves.
    [Fact]
    public async Task TheSourceGoneBeforeTheAbilityResolves_StillExilesAndReturns()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bear = Put(game, alice, "Grizzly Bears");
        var before = bear.Ref;
        game.Script(alice).QueueTargets([bear]);
        game.Script(alice).QueueYesNo(true);
        var cat = (Permanent)await game.EnterAsync(alice, "Felidar Guardian");
        game.Leave(cat, ZoneType.Graveyard);

        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Battlefield);
        bear.Ref.Should().NotBe(before);
    }

    // CR 603.7c: a card that left exile, and even came back to it, is not the exiled object.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardThatLeftExileBeforeTheEndStepDoesNotReturn(bool backInExile)
    {
        using var game = new TestGame();
        var bear = Put(game, game.Alice, "Grizzly Bears");
        await Enters(game, "Flickerwisp", bear);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Graveyard);
            if (backInExile) game.Services.Zones.MoveCard(bear, ZoneType.Graveyard, ZoneType.Exile);
        }

        await ToTheEndStep(game);

        bear.Zone.Should().Be(backInExile ? ZoneType.Exile : ZoneType.Graveyard);
    }

    // CR 603.7a: a return made during an end step waits for the next one.
    [Fact]
    public async Task ALandfallDuringAnEndStep_ReturnsAtTheNextTurnsEndStep()
    {
        using var game = new TestGame(alice: new(), bob: new(Deck: ["Forest", "Forest"]));
        var alice = game.Alice;
        Put(game, alice, "Chief Kyle, Transporter Tech");
        var bear = Put(game, alice, "Grizzly Bears");
        await game.BeginStepAsync(StepStateType.End);

        game.Script(alice).QueueTargets([bear]);
        game.Enter(alice, "Plains");
        await game.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Exile);

        await game.RunTurnAsync(game.Bob);

        bear.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 603.3b: at each end step only that player's own Closet and Circle trigger, and one player's two are both theirs.
    [Fact]
    public async Task FourSeats_EachEndStepIsItsOwnPlayers()
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray());
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var bears = new Dictionary<Player, Permanent>();
        var stones = new Dictionary<Player, Permanent>();
        foreach (var player in game.Players)
        {
            Put(game, player, "Conjurer's Closet");
            Put(game, player, "Teleportation Circle");
            bears[player] = Put(game, player, "Grizzly Bears");
            stones[player] = Put(game, player, "Mind Stone");
        }

        foreach (var active in game.Players)
        {
            var before = game.Players.ToDictionary(player => player, player => (bears[player].Ref, stones[player].Ref));
            // In the order they entered: the Closet, then the Circle.
            game.Script(active).QueueTargets([bears[active]]);
            game.Script(active).QueueTargets([stones[active]]);
            game.Script(active).QueueYesNo(true);
            game.SetTurn(active, turn: game.Players.ToList().IndexOf(active) + 1);

            await ToTheEndStep(game);

            foreach (var player in game.Players)
            {
                (bears[player].Ref != before[player].Item1).Should().Be(player == active);
                (stones[player].Ref != before[player].Item2).Should().Be(player == active);
            }
        }
    }

    // CR 603.7a: a Flickerwisp that comes back during an end step exiles until the next one.
    [Fact]
    public async Task AFlickerwispReturnedInTheEndStep_ExilesUntilTheNextOne()
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray());
        using var game = new TestGame(seat, seat);
        var alice = game.Alice;
        Put(game, alice, "Conjurer's Closet");
        var wisp = Put(game, alice, "Flickerwisp");
        var theirs = Put(game, game.Bob, "Hill Giant");
        game.Script(alice).QueueTargets([wisp]);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([theirs]);
        game.SetTurn(alice);

        await ToTheEndStep(game);
        theirs.Zone.Should().Be(ZoneType.Exile);

        await game.RunTurnAsync(game.Bob);
        theirs.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Controller.Should().BeSameAs(game.Bob);
    }

    // Soulherder is still a factory: its return is the shared one, a new object and never a token.
    [Theory]
    [InlineData("card")]
    [InlineData("token")]
    [InlineData("stolen")]
    public async Task Soulherder(string what)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var herder = Put(game, alice, "Soulherder");
        Permanent target;
        if (what == "token")
        {
            game.AddMana(alice, "1W");
            (await game.CastAsync(alice, game.Place(alice, "Raise the Alarm", ZoneType.Hand))).Should().BeTrue();
            await game.ResolveAsync();
            target = alice.Zones.Battlefield.CardsView.OfType<Permanent>().First(card => card.IsToken);
        }
        else target = what == "stolen" ? Families.ScenarioKit.Steal(game, game.Bob, alice, "Hill Giant") : Put(game, alice, "Hill Giant");
        target.Tap();
        using (game.Game.EnterScope())
        {
            CountersService.Add(target, CounterType.PlusOnePlusOne, 1);
            ((Creature)target).MarkDamage(1);
        }
        var before = target.Ref;
        game.Script(alice).QueueTargets([target]);
        game.Script(alice).QueueYesNo(true);
        game.SetTurn(alice);

        await ToTheEndStep(game);

        herder.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1, "a creature was exiled from the battlefield");
        if (what == "token")
        {
            target.Zone.Should().NotBe(ZoneType.Battlefield);
            return;
        }
        target.Zone.Should().Be(ZoneType.Battlefield);
        target.Ref.Should().NotBe(before);
        target.IsTapped.Should().BeFalse();
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        ((Creature)target).MarkedDamage.Should().Be(0);
        target.HasSummoningSickness.Should().BeTrue();
        target.Controller.Should().BeSameAs(what == "stolen" ? game.Bob : alice);
        (what == "stolen" ? game.Bob : alice).Zones.Battlefield.CardsView.Should().Contain(target);
    }

    // The bot takes a "may" return that gains something and declines nothing it chose a target for.
    [Fact]
    public async Task TheBotReturnsItsOwnCreatureForTheEntryAbility()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]));
        var alice = game.Alice;
        Put(game, alice, "Conjurer's Closet");
        var visionary = Put(game, alice, "Elvish Visionary");
        var giant = Put(game, alice, "Hill Giant");
        var (visionaryWas, giantWas) = (visionary.Ref, giant.Ref);
        game.SetAgent(alice, new BotPlayerAgent(alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1)));
        game.SetTurn(alice);

        await ToTheEndStep(game);

        visionary.Ref.Should().NotBe(visionaryWas);
        giant.Ref.Should().Be(giantWas);
        alice.Zones.Hand.CardsView.Should().ContainSingle();
    }

    // CR 603.7: the waiting ability is data, so a fork has its own copy and returns its own card.
    [Fact]
    public async Task AForkWithTheReturnWaiting_ReturnsItsOwnCard()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        var alice = game.Alice;
        var bear = Put(game, alice, "Grizzly Bears");
        await Enters(game, "Flickerwisp", bear);

        var fork = SandboxGame.From(game.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forked = fork.State.PlayerFor(alice);
        using (fork.Driver.Open())
            await fork.ResumeAsync(PhaseStateType.PostCombatMain, forked, turnNumber: 1, maxTurns: 1);

        Named(forked, "Grizzly Bears").Should().ContainSingle();
        bear.Zone.Should().Be(ZoneType.Exile, "the live game has not reached its end step");
        await ToTheEndStep(game);
        bear.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 603.7: a game saved with the return waiting goes on as the game it was saved from does.
    [Fact]
    public async Task ASavedGameWithTheReturnPending_ReturnsTheCard()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Flickerwisp"], Battlefield: ["Plains", "Plains", "Plains", "Grizzly Bears"]), new Seat()).Facade;
        static Card Bear(GameFacade game) => (Card)game.Alice.Zones.Battlefield.GetCards()
            .Concat(game.Alice.Zones.Exile.GetCards()).Single(card => card.Name == "Grizzly Bears");
        static string Print(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

        PromptDto? waiting = null;
        async Task Play(GameFacade game, ChannelReader<PromptDto> prompts, Func<PromptDto, bool> until)
        {
            while (true)
            {
                var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (until(prompt))
                {
                    waiting = prompt;
                    return;
                }
                var spell = game.Alice.Zones.Hand.GetCards().FirstOrDefault(card => card.Name == "Flickerwisp");
                GameCommand answer = prompt.ExpectedKinds.Contains(nameof(MulliganCommand)) ? new MulliganCommand(true)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([Bear(game).InstanceId])
                    : prompt.ManaPayment is not null ? new ChooseManaCommand([])
                    : spell is not null && prompt.PlayerId == game.Alice.Id
                        && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true ? LiveTable.Cast(spell)
                    : new PassPriorityCommand();
                await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(32));
        using var original = Position();
        var asked = Channel.CreateUnbounded<PromptDto>();
        using var listening = original.SubscribePrompts(p => asked.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(32)).WaitAsync(HangGuard.Bound);
        await Play(original, asked.Reader, prompt => prompt.LegalActions is not null && Bear(original).Zone == ZoneType.Exile
            && original.LiveStack.Count == 0);
        var saved = original.SaveSnapshot();
        var before = Print(original);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(32));
        var askedAgain = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(p => askedAgain.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Print(restored).Should().Be(before);

        PromptDto? pending = null;
        while (askedAgain.Reader.TryRead(out var next)) pending = next;
        askedAgain.Writer.TryWrite(pending!);
        await Play(restored, askedAgain.Reader, prompt => prompt.LegalActions is not null && Bear(restored).Zone == ZoneType.Battlefield);
        asked.Writer.TryWrite(waiting!);
        await Play(original, asked.Reader, prompt => prompt.LegalActions is not null && Bear(original).Zone == ZoneType.Battlefield);
        Print(restored).Should().Be(Print(original));
    }
}
