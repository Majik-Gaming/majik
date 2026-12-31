using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The corners of "Whenever [permanent] dies" (CR 603.2, 603.3a, 603.10a, 700.4), on real cards and on hand-built
/// frames for the other departures and the "one or more" form.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class WatchedDeathCornersInAGameTests(ITestOutputHelper output)
{
    private const string Bear = "Grizzly Bears";
    private const string Wake = "Moonlit Wake"; // Whenever a creature dies, you gain 1 life.

    private static TestGame Seats(int seats = 2) => new(
        bob: new(), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);

    private static Permanent Put(TestGame game, Player owner, string name = Bear) => (Permanent)game.Place(owner, name);

    private static void Kill(TestGame game, params Permanent[] cards) => DiesDrawProof.Kill(game, cards);

    private static int Waiting(TestGame game) => game.Services.Triggers.PendingCount;

    private static void Steal(TestGame game, Permanent card, Player by) => game.Services.Effects.Register(ControlEffects.Gain(card, by));

    private static Permanent Copy(TestGame game, Permanent original, Player by)
    {
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateCopies(original, by, 1, game.Services.Zones).Single();
    }

    private static int Counters(Permanent card) => card.Counters.Count(CounterType.PlusOnePlusOne);

    [Fact]
    public void AnotherLeavesOutTheSourceAndOnlyTheSource()
    {
        using var game = Seats();
        var knot = Put(game, game.Alice, "Havengul Vampire"); // Whenever another creature dies
        Kill(game, knot);
        Waiting(game).Should().Be(0);

        var (first, second) = (Put(game, game.Alice, "Havengul Vampire"), Put(game, game.Alice, "Havengul Vampire"));
        Kill(game, first, second);
        Waiting(game).Should().Be(2, "each is another creature to the other");
    }

    [Theory]
    [InlineData("Gristle Grinner", 4)] // a creature: its own death is one of them
    [InlineData(Wake, 3)] // an enchantment: it stays
    public void AWipeTriggersOnceForEachCreatureWithTheSourceAmongThem(string name, int firings)
    {
        using var game = Seats();
        var source = Put(game, game.Alice, name);
        var others = new[] { Put(game, game.Alice), Put(game, game.Bob), Put(game, game.Bob) };
        Kill(game, name == Wake ? others : [source, .. others]);
        Waiting(game).Should().Be(firings);
    }

    [Fact]
    public async Task EachPlayersListenerSeesEveryDeathOfTheSameWipe()
    {
        using var game = Seats();
        Put(game, game.Alice, Wake);
        Put(game, game.Bob, Wake);
        Kill(game, Put(game, game.Alice), Put(game, game.Bob), Put(game, game.Bob));
        Waiting(game).Should().Be(6);
        await game.ResolveAsync();
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((23, 23));
    }

    [Fact]
    public void TokensAreCreaturesAndNontokenLeavesThemOut()
    {
        using var game = Seats();
        var original = Put(game, game.Bob);
        Put(game, game.Alice, "Harvester of Souls"); // Whenever another nontoken creature dies, you may draw a card.
        Kill(game, Copy(game, original, game.Alice));
        Waiting(game).Should().Be(0);
        Kill(game, original);
        Waiting(game).Should().Be(1);
    }

    [Fact]
    public void ALandCreatureDiesAndANoncreaturePermanentDoesNot()
    {
        using var game = Seats();
        Put(game, game.Alice, Wake);
        Kill(game, Put(game, game.Alice, "Forest"), Put(game, game.Alice, "Sol Ring"));
        Waiting(game).Should().Be(0);
        Kill(game, Put(game, game.Alice, "Dryad Arbor"));
        Waiting(game).Should().Be(1);
    }

    [Fact]
    public void AStolenCreatureIsItsControllers()
    {
        using var game = Seats();
        var mob = Put(game, game.Alice, "Unruly Mob"); // Whenever another creature you control dies
        var theirs = Put(game, game.Bob, "Thraben Inspector");
        var mine = Put(game, game.Alice, "Thraben Inspector");
        Steal(game, theirs, game.Alice);
        Steal(game, mine, game.Bob);
        Kill(game, mine);
        Waiting(game).Should().Be(0);
        Kill(game, theirs);
        Waiting(game).Should().Be(1);
        mob.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    public void ADepartureToAnotherZoneIsNoDeath(ZoneType to)
    {
        using var game = Seats();
        Put(game, game.Alice, Wake);
        game.Leave(Put(game, game.Alice), to);
        Waiting(game).Should().Be(0);
    }

    [Fact]
    public async Task AGraveyardReplacedByExileIsNoDeath()
    {
        using var game = Seats();
        Put(game, game.Alice, Wake);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        Kill(game, Put(game, game.Alice));
        Waiting(game).Should().Be(0);
    }

    // CR 603.10a: the abilities an object had immediately before the event decide, also when what took them away leaves with it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceThatHadLostItsAbilitiesSeesNoDeath(bool theRemoverLeavesInTheSameMove)
    {
        using var game = new TestGame(bob: new(Deck: ["Island"]));
        var source = Put(game, game.Alice, "Gristle Grinner");
        var other = Put(game, game.Alice);
        var dressDown = (Permanent)game.Enter(game.Bob, "Dress Down");
        await game.ResolveAsync();
        Kill(game, theRemoverLeavesInTheSameMove ? [dressDown, source, other] : [source, other]);
        Waiting(game).Should().Be(0);
    }

    [Fact]
    public void AtFourSeatsEveryOpponentsCreatureIsAnOpponents()
    {
        using var game = Seats(4);
        Put(game, game.Alice, "Malakir Cullblade"); // Whenever a creature an opponent controls dies
        Kill(game, [.. game.Players.Select(player => Put(game, player))]);
        Waiting(game).Should().Be(3);
    }

    [Fact]
    public void ACopyOfTheSourceWatchesForItself()
    {
        using var game = Seats();
        var knot = Put(game, game.Alice, "Havengul Vampire");
        var copy = Copy(game, knot, game.Bob);
        Kill(game, Put(game, game.Alice));
        Waiting(game).Should().Be(2);
        Kill(game, copy);
        Waiting(game).Should().Be(3, "the original sees its copy die, and the copy is not another creature to itself");
    }

    [Fact]
    public void APlayerWhoLeavesTakesTheirCreaturesWithNoDeath()
    {
        using var game = Seats(3);
        Put(game, game.Alice, Wake);
        Put(game, game.Bob);
        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        Waiting(game).Should().Be(0);
    }

    // CR 603.3a: each firing is the controller's the source had when that creature died.
    [Fact]
    public async Task ASourceStolenWithAFiringOnTheStackLeavesThatFiringWhereItWas()
    {
        using var game = Seats();
        var wake = Put(game, game.Alice, Wake);
        Kill(game, Put(game, game.Alice));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Steal(game, wake, game.Bob);
        Kill(game, Put(game, game.Alice));
        await game.ResolveAsync();
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((21, 21));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceGoneBeforeItsTriggerResolvesGetsNoCounter(bool comesBack)
    {
        using var game = Seats();
        var knot = Put(game, game.Alice, "Lumberknot");
        Kill(game, Put(game, game.Alice));
        game.Leave(knot, ZoneType.Exile);
        if (comesBack)
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(knot, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();
        game.Services.Stack.Count.Should().Be(0);
        Counters(knot).Should().Be(0, "it is a new object (CR 400.7)");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACopyOfTheGameCarriesTheFirings(bool stacked, bool supplied)
    {
        using var game = Seats(3);
        Put(game, game.Alice, Wake);
        var stolen = Put(game, game.Carol, Wake);
        Steal(game, stolen, game.Bob);
        Kill(game, Put(game, game.Alice), Put(game, game.Carol));
        if (stacked)
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        SandboxGame Fork(IReadOnlyList<Player> players, Majik.Core.Stack.Stack stack, TurnState? turn) =>
            SandboxGame.From(players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: supplied ? stack : null, liveTurnState: turn, cardRepo: EmbeddedCardRepository.Shared);

        var fork = Fork(game.Players, game.Services.Stack, game.Services.TurnState);
        var again = Fork(fork.State.Players, fork.Game.Services.Stack, fork.State.TurnState);
        foreach (var copy in new[] { fork, again })
        {
            copy.State.StackCopyIssues.Should().BeEmpty();
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            copy.State.Players.Select(p => p.LifeTotal).Should().Equal(22, 22, 20);
        }

        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 20);
        await game.ResolveAsync();
        game.Players.Select(p => p.LifeTotal).Should().Equal(22, 22, 20);
    }

    private static Permanent Listener(TestGame game, Player owner, DepartureEvent to, bool oneOrMore) =>
        (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Watcher", "")
            .WithAbility(new TriggeredAbilityDef(
                new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, ObjectFilter.Is(Cards.Types.CardType.Creature), to,
                    OneOrMore: oneOrMore),
                new EffectDef.GainLife(new QuantityDef.Fixed(1)))).Build(), owner));

    [Fact]
    public async Task OneOrMoreFiresOnceForAWipeAndAgainForALaterDeath()
    {
        using var game = Seats();
        Listener(game, game.Alice, DepartureEvent.Dies, oneOrMore: true);
        Kill(game, [.. Enumerable.Range(0, 10).Select(_ => Put(game, game.Bob))]);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(21);
        Kill(game, Put(game, game.Bob));
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Theory]
    [InlineData(DepartureEvent.PutIntoGraveyard, ZoneType.Graveyard, 1)]
    [InlineData(DepartureEvent.PutIntoGraveyard, ZoneType.Exile, 0)]
    [InlineData(DepartureEvent.Leaves, ZoneType.Exile, 1)]
    [InlineData(DepartureEvent.Leaves, ZoneType.Hand, 1)]
    public void TheDepartureDecidesTheZones(DepartureEvent to, ZoneType zone, int firings)
    {
        using var game = Seats();
        Listener(game, game.Alice, to, oneOrMore: false);
        game.Leave(Put(game, game.Bob), zone);
        Waiting(game).Should().Be(firings);
    }

    // CR 603.2: a word the records do not carry refuses the whole line.
    [Theory]
    [InlineData("Whenever another creature you control dies, put a +1/+1 counter on ~.", true)]
    [InlineData("Whenever a creature you control with toughness 4 or greater dies, draw a card.", true)]
    [InlineData("Whenever another creature you control dies, put a +1/+1 counter on it.", false)]
    [InlineData("Whenever another creature you control dies, return it to its owner's hand.", true)]
    [InlineData("Whenever one or more creatures you control die, return it to its owner's hand.", false)]
    [InlineData("Whenever another creature you control dies, put a +1/+1 counter on ~. This ability triggers only once each turn.", true)]
    [InlineData("Whenever another creature you control dies, you may put a +1/+1 counter on ~.", true)]
    [InlineData("Whenever another creature you control dies, you may put a +1/+1 counter on ~. Do this only once each turn.", false)]
    [InlineData("Whenever another creature you control dies, you may pay {X}. If you do, draw a card.", false)]
    [InlineData("Whenever another creature you control dies, if you control an artifact, draw a card.", false)]
    [InlineData("Whenever another creature you control dies during your turn, draw a card.", false)]
    [InlineData("Whenever another nonartifact creature you control dies, draw a card.", true)]
    [InlineData("Whenever another attacking creature you control dies, draw a card.", true)]
    [InlineData("Whenever a creature you control with a -1/-1 counter on it dies, draw a card.", false)]
    [InlineData("Whenever a creature you control with base toughness 4 or greater dies, draw a card.", false)]
    [InlineData("Whenever a creature or enchantment you control dies, draw a card.", false)]
    [InlineData("When another creature you control dies, draw a card.", false)]
    [InlineData("Whenever another creature you control dies, draw a card for each creature you control.", true)]
    [InlineData("Whenever another creature you control dies, draw a card for each creature you control this turn.", false)]
    public void ALineWithAWordTheTriggerDoesNotCarryIsRefusedWhole(string line, bool read)
    {
        var card = new CardEntity { Name = "Fixture Watcher", TypeLine = "Creature", OracleText = line };
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out _);
        (frame is not null).Should().Be(read, line);
    }

    // A death the words do not name allocates nothing for the listener (plan section 6).
    [Fact]
    public void AMissAllocatesNothingForEachListener()
    {
        // The second listener sees 100 additional misses. A 24-byte allocation per miss exceeds the cap.
        var one = Bytes(1).ForGrowthBaseline("100 misses with one listener.");
        var two = Bytes(2).AtMost(one + 1_599, $"100 misses with two listeners against {one:N0} bytes for one.");
        output.WriteLine($"100 misses: {one:N0} bytes with one listener, {two:N0} with two");

        static AllocationMeasurement.Samples Bytes(int listeners)
        {
            TestGame? game = null;
            Permanent[] creatures = [];
            try
            {
                var bytes = AllocationMeasurement.MeasureBytes(() => Kill(game!, creatures), beforeEachPass: () =>
                {
                    game?.Dispose();
                    game = Seats();
                    for (var i = 0; i < listeners; i++) Put(game, game.Alice, "Malakir Cullblade");
                    creatures = Enumerable.Range(0, 100).Select(_ => Put(game, game.Alice)).ToArray();
                });
                Waiting(game!).Should().Be(0);
                return bytes;
            }
            finally
            {
                game?.Dispose();
            }
        }
    }

    // Plan section 6: M deaths and L listeners are M x L filter tests. The numbers are printed, not asserted on the clock.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(50)]
    public void AHundredDeathsAreAskedOnceForEachListener(int listeners)
    {
        using var game = Seats();
        for (var i = 0; i < listeners; i++) Put(game, game.Alice, Wake);
        var creatures = Enumerable.Range(0, 100).Select(_ => Put(game, game.Bob)).ToArray();
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        Kill(game, creatures);
        output.WriteLine($"{listeners} listeners: {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KiB");
        Waiting(game).Should().Be(100 * listeners);
    }
}
