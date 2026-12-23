using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Effects;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Scry, surveil and mill from an activated ability in real games, with the printed cards
/// (CR 701.17, 701.22, 701.25, 602.2b, 113.7a).</summary>
[Trait("Category", "Guard")]
public sealed class LibraryActivationRulesTests
{
    private const string Seer = "Viscera Seer";
    private const string Ball = "Crystal Ball";
    private const string Campus = "Lorehold Campus";
    private const string Watcher = "Watchful Automaton";
    private const string Bell = "Ghoulcaller's Bell";

    private static TestGame Game(int seats = 2)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        return new TestGame(Seat(), Seat(), seats >= 3 ? Seat() : null, dave: seats >= 4 ? Seat() : null);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static ActivatedAbility Ability(Permanent source) => source.Abilities.OfType<ActivatedAbility>().First();

    private static List<ICard> Library(Player player) => player.Zones.Library.GetCards().ToList();

    private static void Shorten(Player player, int to)
    {
        foreach (var card in Library(player).Skip(to)) player.Zones.Library.RemoveCard(card);
    }

    private static async Task<bool> Activate(TestGame game, Player player, Permanent source, params Permanent[] sacrificed)
    {
        foreach (var one in sacrificed) game.Script(player).QueueChoice(_ => [one]);
        return await game.ActivateAsync(player, Ability(source));
    }

    /// <summary>CR 701.22b, 701.25c: a short or empty library is looked at as far as it goes, the event still
    /// happens, and nobody loses for it (CR 704.5b needs a draw).</summary>
    [Theory]
    [InlineData(2, Seer, 0)]
    [InlineData(4, Seer, 0)]
    [InlineData(2, Watcher, 1)]
    [InlineData(4, Watcher, 1)]
    [InlineData(2, Watcher, 0)]
    [InlineData(4, Campus, 0)]
    public async Task AShortOrEmptyLibraryStillLooksAndNobodyLoses(int seats, string name, int left)
    {
        using var game = Game(seats);
        var source = Put(game, game.Alice, name);
        if (name == Seer) Put(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "{4}{R}{W}{U}");
        Shorten(game.Alice, left);
        var looked = game.Record<KeywordActionEvent>();

        (await Activate(game, game.Alice, source)).Should().BeTrue();
        await game.ResolveAsync();
        await game.ResolveAsync();

        looked.Where(e => ReferenceEquals(e.Player, game.Alice)).Should().ContainSingle();
        game.Alice.HasLost.Should().BeFalse();
        Library(game.Alice).Should().HaveCountLessThanOrEqualTo(left);
    }

    /// <summary>CR 701.22b, 701.25c, 701.17: a number of zero does nothing at all.</summary>
    [Theory]
    [InlineData(LibraryOperation.Scry)]
    [InlineData(LibraryOperation.Surveil)]
    public async Task ZeroIsNoEventAndNoQuestion(LibraryOperation operation)
    {
        using var game = Game();
        var definition = CardDefinition.Artifact("Zero Look Fixture", "{0}").WithAbility(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), Seq<TargetSpec>.Empty,
            new EffectDef.LibraryLook(operation, new QuantityDef.Fixed(0)), TimingDef.AnyTime)).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var looked = game.Record<KeywordActionEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        var library = Library(game.Alice);

        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        looked.Should().BeEmpty();
        revealed.Should().BeEmpty();
        Library(game.Alice).Should().Equal(library);
    }

    /// <summary>CR 701.22a: the cards go on top and on the bottom in the order chosen.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScryKeepsTheChosenOrder(int seats)
    {
        using var game = Game(seats);
        var watcher = Put(game, game.Alice, Watcher);
        game.AddMana(game.Alice, "{2}{U}");
        var library = Library(game.Alice);
        var others = game.Players.Where(p => p != game.Alice).ToDictionary(p => p, Library);
        // Scry 1 has one card; a second card makes the order visible with Crystal Ball's scry 2 below.
        game.Script(game.Alice).QueueScryDecision(new ScryAction.ScryDecision([library[0]], []));

        (await Activate(game, game.Alice, watcher)).Should().BeTrue();
        await game.ResolveAsync();

        Library(game.Alice).Should().Equal(library.Skip(1).Append(library[0]));
        foreach (var (player, before) in others) Library(player).Should().Equal(before);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScryTwoPutsBothBackInTheChosenOrder(int seats)
    {
        using var game = Game(seats);
        var ball = Put(game, game.Alice, Ball);
        game.AddMana(game.Alice, "{1}");
        var library = Library(game.Alice);
        game.Script(game.Alice).QueueScryDecision(new ScryAction.ScryDecision([], [library[1], library[0]]));

        (await Activate(game, game.Alice, ball)).Should().BeTrue();
        await game.ResolveAsync();

        Library(game.Alice).Should().Equal(new[] { library[1], library[0] }.Concat(library.Skip(2)));
    }

    /// <summary>CR 701.17b: a library shorter than the number is milled whole, and the player loses only when
    /// they would next draw.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MillingMoreThanTheLibraryLosesNothingUntilADraw(int seats)
    {
        using var game = Game(seats);
        var bell = Put(game, game.Alice, Bell);
        foreach (var player in game.Players) Shorten(player, 0);
        var moved = game.Record<CardMovedEvent>();

        (await Activate(game, game.Alice, bell)).Should().BeTrue();
        await game.ResolveAsync();

        moved.Where(e => e.FromZone == ZoneType.Library).Should().BeEmpty();
        game.Players.Should().OnlyContain(p => !p.HasLost);
    }

    /// <summary>"Each player mills": every player's card moves in one event (CR 603.2c, 701.17a); a player with
    /// an empty library mills nothing and is no problem.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachPlayerMillsTheirOwnTopCard(int seats)
    {
        using var game = Game(seats);
        var bell = Put(game, game.Alice, Bell);
        var empty = game.Players[^1];
        Shorten(empty, 0);
        var tops = game.Players.Where(p => p != empty).ToDictionary(p => p, p => Library(p)[0]);
        var looked = game.Record<KeywordActionEvent>();

        (await Activate(game, game.Alice, bell)).Should().BeTrue();
        await game.ResolveAsync();

        foreach (var (player, top) in tops)
        {
            top.Zone.Should().Be(ZoneType.Graveyard);
            player.Zones.Graveyard.GetCards().Should().ContainSingle().Which.Should().BeSameAs(top);
        }
        // CR 701.17b: each player is told to mill; the empty library yields no card.
        var mills = looked.Where(e => e.Action == KeywordActionFamilies.Mill).ToList();
        mills.Select(e => e.Player).Should().OnlyHaveUniqueItems().And.HaveCount(seats);
        mills.Single(e => ReferenceEquals(e.Player, empty)).Objects.Should().BeEmpty();
        game.Players.Should().OnlyContain(p => !p.HasLost);
    }

    /// <summary>CR 101.4, 603.2c, 800.4a: at four seats, one gone, the cards of the three who remain move in one event,
    /// which is what fires a "one or more cards" ability once.</summary>
    [Fact]
    public async Task EachPlayerMillsInOneEventWithoutThePlayerWhoLeft()
    {
        using var game = Game(4);
        var whetstone = Put(game, game.Alice, "Whetstone");
        game.AddMana(game.Alice, "{3}");
        (await Activate(game, game.Alice, whetstone)).Should().BeTrue();
        game.Carol.LoseLife(20);
        game.CheckStateBasedActions();
        game.Carol.HasLost.Should().BeTrue();
        var staying = game.Players.Where(p => p != game.Carol).ToList();
        var expected = staying.SelectMany(p => Library(p).Take(2)).ToList();
        var together = game.Record<CardsMovedTogetherEvent>();
        var mills = game.Record<KeywordActionEvent>();

        await game.ResolveAsync();

        together.Should().ContainSingle().Which.Moves.Moves.Select(m => m.Card).Should().BeEquivalentTo(expected);
        expected.Should().HaveCount(6).And.OnlyContain(card => card.Zone == ZoneType.Graveyard);
        mills.Where(e => e.Action == KeywordActionFamilies.Mill).Select(e => e.Player).Should().BeEquivalentTo(staying);
    }

    /// <summary>CR 113.7a: the ability resolves without its source, which was the sacrificed creature or left in
    /// response.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VisceraSeerMayBeItsOwnCostAndStillScries(int seats)
    {
        using var game = Game(seats);
        var seer = Put(game, game.Alice, Seer);
        var library = Library(game.Alice);
        game.Script(game.Alice).QueueScryDecision(new ScryAction.ScryDecision([library[0]], []));

        (await Activate(game, game.Alice, seer, seer)).Should().BeTrue();
        seer.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        Library(game.Alice)[^1].Should().BeSameAs(library[0]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAbilityResolvesWhenItsSourceLeftInResponse(int seats)
    {
        using var game = Game(seats);
        var ball = Put(game, game.Alice, Ball);
        game.AddMana(game.Alice, "{1}");
        var looked = game.Record<KeywordActionEvent>();

        (await Activate(game, game.Alice, ball)).Should().BeTrue();
        game.Leave(ball, ZoneType.Graveyard);
        await game.ResolveAsync();

        looked.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
    }

    /// <summary>CR 405.5: two activations wait on the stack together and resolve one after the other.</summary>
    [Fact]
    public async Task ASecondActivationInResponseScriesAgain()
    {
        using var game = Game();
        var seer = Put(game, game.Alice, Seer);
        var first = Put(game, game.Alice, "Grizzly Bears");
        var second = Put(game, game.Alice, "Hill Giant");
        var looked = game.Record<KeywordActionEvent>();

        (await Activate(game, game.Alice, seer, first)).Should().BeTrue();
        (await Activate(game, game.Alice, seer, second)).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(2);
        await game.ResolveAsync();
        await game.ResolveAsync();

        looked.Should().HaveCount(2);
    }

    /// <summary>A stolen source scries for its new controller (CR 602.2a).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheControllerOfTheSourceLooksAtTheirOwnLibrary(int seats)
    {
        using var game = Game(seats);
        var watcher = ScenarioKit.Steal(game, game.Alice, game.Bob, Watcher);
        watcher.ClearSummoningSickness();
        game.AddMana(game.Bob, "{2}{U}");
        var theirs = Library(game.Bob);
        var mine = Library(game.Alice);
        game.Script(game.Bob).QueueScryDecision(new ScryAction.ScryDecision([theirs[0]], []));

        (await Activate(game, game.Bob, watcher)).Should().BeTrue();
        await game.ResolveAsync();

        Library(game.Bob)[^1].Should().BeSameAs(theirs[0]);
        Library(game.Alice).Should().Equal(mine);
    }

    /// <summary>CR 401.7: what was looked at is told to its looker alone; the other seats see only that it
    /// happened.</summary>
    [Theory]
    [InlineData(2, Ball, "{1}")]
    [InlineData(4, Ball, "{1}")]
    [InlineData(2, Campus, "{4}{R}{W}")]
    [InlineData(4, Campus, "{4}{R}{W}")]
    public async Task OtherSeatsLearnNoCardName(int seats, string name, string mana)
    {
        using var game = Game(seats);
        var source = Put(game, game.Alice, name);
        game.AddMana(game.Alice, mana);
        var reveals = game.Record<CardRevealedEvent>();
        var looks = game.Record<KeywordActionEvent>();
        var surveils = game.Record<SurveilEvent>();
        var moves = game.Record<CardMovedEvent>();
        var top = Library(game.Alice).Take(2).ToList();

        (await Activate(game, game.Alice, source)).Should().BeTrue();
        await game.ResolveAsync();

        reveals.Should().NotBeEmpty("the looker is told what they see");
        var payloads = reveals.Cast<GameEvent>().Concat(looks).Concat(surveils).Concat(moves).ToList();
        foreach (var other in game.Players.Where(p => p != game.Alice))
        {
            var told = payloads.Select(e => Majik.Core.Api.EventPayloadBuilder.Build(e, other, null).GetRawText());
            // A surveilled card that reached the graveyard is public; one still in the library is not.
            var hidden = top.Where(c => c.Zone == ZoneType.Library).Select(c => c.InstanceId.ToString()).ToList();
            told.Should().NotContain(json => hidden.Any(id => json.Contains(id, StringComparison.Ordinal)));
        }
    }

    /// <summary>A fork made before the activation, and a fork of that fork, each pay and resolve on their own.</summary>
    [Fact]
    public async Task ForksMadeBeforeTheActivationStaySeparate()
    {
        using var live = Game();
        var seer = Put(live, live.Alice, Seer);
        var bear = Put(live, live.Alice, "Grizzly Bears");
        var library = Library(live.Alice);

        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var forked = fork.State.PlayerFor(live.Alice);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var inner = nested.State.PlayerFor(forked);

        foreach (var (sandbox, player) in new[] { (fork, forked), (nested, inner) })
        {
            using (sandbox.Driver.Open())
            {
                var copy = player.Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.Name == Seer);
                (await sandbox.Driver.ActAsync(player, new PriorityAction.ActivateAbility(Ability(copy), []))).Should().BeTrue();
                await sandbox.Driver.PriorityRoundAsync();
            }
            player.Zones.Graveyard.GetCards().Should().ContainSingle();
        }

        Library(live.Alice).Should().Equal(library);
        bear.Zone.Should().Be(ZoneType.Battlefield);
        (await Activate(live, live.Alice, seer, bear)).Should().BeTrue();
        await live.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>A game saved with the ability on the stack replays to the same position and resolves it.</summary>
    [Fact]
    public async Task ASavedGameReplaysTheScry()
    {
        const int seed = 4631;
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: [Seer, "Grizzly Bears"]), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var seer = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Seer);
        GameSnapshot? saved = null;
        string? fingerprint = null;
        table.Observe = prompt =>
        {
            if (saved is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || table.StackCount != 1)
                return;
            saved = live.SaveSnapshot();
            fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(seer.InstanceId, Ability(seer).Id)));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount).Should().Be(fingerprint);
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        while (restored.LiveStack.Count > 0)
        {
            var command = SnapshotReplayTests.NextCommand(restored, current);
            await restored.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }

        restored.LiveStack.Count.Should().Be(0);
    }

    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=337494299 "
        + "(a fork cannot copy an activated ability on the stack)")]
    public async Task ForksMadeWithTheScryOnTheStackResolveIt()
    {
        using var live = Game();
        var seer = Put(live, live.Alice, Seer);
        (await Activate(live, live.Alice, seer, seer)).Should().BeTrue();

        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.StackCopyIssues.Should().BeEmpty();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        fork.State.PlayerFor(live.Alice).Zones.Graveyard.GetCards().Should().ContainSingle();
    }

    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=351187082 "
        + "(an activated ability on the stack cannot be copied)")]
    public async Task ACopyOfTheScryScriesAgainForOneCost()
    {
        using var game = Game();
        var seer = Put(game, game.Alice, Seer);
        Put(game, game.Alice, "Rings of Brighthearth");
        Put(game, game.Alice, "Wastes");
        Put(game, game.Alice, "Wastes");
        var looked = game.Record<KeywordActionEvent>();

        (await Activate(game, game.Alice, seer, seer)).Should().BeTrue();
        await game.ResolveAsync();
        await game.ResolveAsync();

        looked.Should().HaveCount(2);
    }
}
