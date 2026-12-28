using System.Diagnostics;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class SelfOrAnotherEntrantInAGameTests(ITestOutputHelper output)
{
    private const string McCoy = "McCoy, Not a Bricklayer";
    private const string Spot = "Spot, Felis catus";
    private static readonly CounterType Charge = CounterType.Charge;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HisOwnEntryStrengthensTheWholeTeamExactlyOnce(int seats)
    {
        using var game = Table(seats);
        var friend = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var foe = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var noncreature = (Permanent)game.Place(game.Alice, "Forest");
        CountersService.Add(friend, Charge);
        Assert.False(HasLifelink(friend));

        var mccoy = (Permanent)game.Enter(game.Alice, McCoy);
        Assert.True(HasLifelink(friend));
        CountersService.Remove(friend, Charge);
        Assert.False(HasLifelink(friend));
        await game.ResolveAsync();

        Assert.Equal(1, Counters(mccoy));
        Assert.Equal(1, Counters(friend));
        Assert.Equal(0, Counters(foe));
        Assert.Equal(0, Counters(noncreature));
        Assert.True(HasLifelink(mccoy));
        Assert.True(HasLifelink(friend));
        Assert.False(HasLifelink(foe));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SimultaneousDoctorsIncludingTheSourceEachTriggerExactlyOnce(int seats)
    {
        using var game = Table(seats);
        var mccoy = (Permanent)game.Place(game.Alice, McCoy, ZoneType.Hand);
        var first = Doctor(game, game.Alice, ZoneType.Hand);
        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(mccoy, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            game.Services.Zones.MoveCard(first, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        }
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        // A token copy is a Doctor as it enters (CR 707.2). Each is an entrant of its own.
        var doctors = TokenFactory.CreateCopies(first, game.Alice, 2, game.Services.Zones);
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(4, Counters(mccoy));
        Assert.Equal(4, Counters(first));
        Assert.All(doctors, doctor => Assert.Equal(2, Counters(doctor)));

        var opponent = Doctor(game, game.Bob, ZoneType.Hand);
        game.Services.Zones.MoveCard(opponent, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        opponent.ChangeController(game.Alice);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheGroupIsLiveAtResolutionAndEveryCounterIsVisibleAtTheFirstAnnouncement(int seats)
    {
        using var game = Table(seats);
        var leaving = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var mccoy = (Permanent)game.Enter(game.Alice, McCoy);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var arrived = (Permanent)game.Enter(game.Alice, "Hill Giant");
        var second = (Permanent)game.Enter(game.Alice, "Silvercoat Lion");
        game.Leave(leaving, ZoneType.Graveyard);
        mccoy.ChangeController(game.Bob);

        var firstSeen = new List<(int First, int Second)>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(_ => firstSeen.Add((Counters(arrived), Counters(second))));
        var placements = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();

        Assert.Equal(new[] { (2, 2), (2, 2) }, firstSeen);
        Assert.Equal(2, placements.Count);
        Assert.All(placements, placement => Assert.Equal(2, placement.Amount));
        Assert.Equal(0, Counters(leaving));
        Assert.Equal(0, Counters(mccoy));
        Assert.False(HasLifelink(arrived));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SpotMakesFoodForItselfAndForNontokenLegendsAndCanSpendOneToDestroyAnArtifact(int seats)
    {
        using var game = Table(seats);
        var spot = (Permanent)game.Enter(game.Alice, Spot);
        await game.ResolveAsync();
        Assert.Single(Foods(game.Alice));

        var monument = (Permanent)game.Enter(game.Alice, "Oketra's Monument");
        await game.ResolveAsync();
        Assert.Equal(2, Foods(game.Alice).Length);
        game.Enter(game.Bob, "Oketra's Monument");
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        // The token is a legendary noncreature permanent; it misses only "nontoken" (CR 111.1).
        TokenFactory.CreateCopies(monument, game.Alice, 1, game.Services.Zones);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync(); // CR 704.5j

        var artifact = game.Place(game.Bob, "Darksteel Citadel");
        var destroyable = game.Place(game.Bob, "Ornithopter");
        var food = Foods(game.Alice)[1];
        game.Script(game.Alice).QueueChoice(_ => [food]);
        game.AddMana(game.Alice, "4");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(spot.Abilities.OfType<ActivatedAbility>()), destroyable));
        Assert.DoesNotContain(food, Foods(game.Alice));
        game.Leave(spot, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, destroyable.Zone);
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
        Assert.Single(Foods(game.Alice));
    }

    [Fact]
    public async Task ItHoldsEachEntrantAndOnlyHoldsTheSourceWhenItEnters()
    {
        using var game = Table(4);
        var you = game.Alice;
        var frame = TriggerProductGame.Frame(WatchedEntryEventGame.SelfOrAnother, HoldUntapInstructionGame.HoldIt);
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 4).WithAbility(frame).Build();
        var source = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(definition, you));

        var first = (Permanent)game.Enter(you, "Grizzly Bears");
        var second = (Permanent)game.Enter(you, "Hill Giant");
        var opponent = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();

        Assert.True(UntapStepRestrictions.ShouldSkipUntap(first, you));
        Assert.True(UntapStepRestrictions.ShouldSkipUntap(second, you));
        Assert.False(UntapStepRestrictions.ShouldSkipUntap(opponent, game.Bob));
        Assert.False(UntapStepRestrictions.ShouldSkipUntap(source, you));

        game.Leave(source, ZoneType.Hand);
        game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
        await game.ResolveAsync();

        Assert.True(UntapStepRestrictions.ShouldSkipUntap(source, you));
    }

    [Fact]
    public async Task AFaceDownDoctorDoesNotFireTheTriggerButACopyOfMcCoyDoes()
    {
        using var game = new TestGame(new TestSeat(Deck: ["The Tenth Doctor", "Forest", "Forest"]));
        var original = (Permanent)game.Place(game.Alice, McCoy);
        var target = game.Place(game.Alice, "Memnite");
        await ScenarioKit.Cast(game, game.Alice, "Reality Shift", "1U", target);
        await game.ResolveAsync();
        var faceDown = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), permanent => permanent.IsFaceDown);
        Assert.Equal(0, Counters(original));
        Assert.Equal(0, Counters(faceDown));

        // An opposing copy is an independent source with its own "you" (CR 201.5, 707.2).
        var friend = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones));
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(1, Counters(copy));
        Assert.Equal(1, Counters(friend));
        Assert.Equal(0, Counters(original));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCanUseSpotsFoodToRemoveAnOpposingArtifact(bool externalBot)
    {
        using var game = Table(2);
        game.Enter(game.Alice, Spot);
        await game.ResolveAsync();
        var threat = game.Place(game.Bob, "Platinum Angel");
        game.AddMana(game.Alice, "4");
        IPlayerAgent bot = externalBot ? Majik.Bot.BotSeat.Create(game.Alice, "Default", 327) : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        var activation = Assert.IsType<PriorityAction.ActivateAbility>(action);
        Assert.True(await game.ActAsync(game.Alice, activation));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, threat.Zone);
        Assert.Empty(Foods(game.Alice));
    }

    [Fact]
    public async Task TheAbilityOnTheStackLeavesWithItsController()
    {
        using var game = Table(4);
        var survivor = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var mccoy = (Permanent)game.Place(game.Alice, McCoy);
        mccoy.ChangeController(game.Bob);
        var entered = Doctor(game, game.Bob, ZoneType.Hand);
        game.Services.Zones.MoveCard(entered, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Equal(1, game.Services.Stack.Count);

        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.Equal(0, game.Services.Stack.Count);
        Assert.Equal(0, Counters(survivor));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OneResolutionPlacesCountersOnTheEntireBoard(int creatures)
    {
        using var process = Process.GetCurrentProcess();
        var first = await Play();
        var measured = await Play();
        Assert.Equal(first.Fingerprint, measured.Fingerprint);
        output.WriteLine($"{creatures} other creatures: {measured.Bytes:N0} bytes, {measured.Cpu.TotalMilliseconds:F0} ms CPU.");

        async Task<(string Fingerprint, long Bytes, TimeSpan Cpu)> Play()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(327));
            using var game = Table(2);
            await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
            var team = Enumerable.Range(0, creatures).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
            var mccoy = (Permanent)game.Enter(game.Alice, McCoy);
            var placements = game.Record<CounterAddedEvent>();
            var start = process.TotalProcessorTime;
            var before = GC.GetTotalAllocatedBytes(precise: true);
            await game.ResolveAsync();
            var bytes = GC.GetTotalAllocatedBytes(precise: true) - before;
            var cpu = process.TotalProcessorTime - start;

            Assert.Equal(creatures + 1, placements.Count);
            Assert.All(team.Append(mccoy), creature => Assert.Equal(2, Counters(creature)));
            return (StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount), bytes, cpu);
        }
    }

    private static TestGame Table(int seats) =>
        new(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);

    private static Permanent Doctor(TestGame game, Player owner, ZoneType zone) =>
        (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Doctor", "", 1, 4).WithSubtype(CardSubtype.Doctor).Build(), owner), zone);

    private static int Counters(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);

    private static bool HasLifelink(Permanent permanent) => CombatAbilities.HasKeyword(permanent, "Lifelink");

    private static Permanent[] Foods(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == "Food Token")];
}
