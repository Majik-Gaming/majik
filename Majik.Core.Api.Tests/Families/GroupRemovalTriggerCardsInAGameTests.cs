using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupRemovalTriggerCardsInAGameTests
{
    private const string Enterprise = "U.S.S. Enterprise-E, Sovereign";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Enterprise, 1)]
    public async Task EnterpriseDestroysTheCreaturesTappedAtResolution(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players[^1];
        var toUntap = Put(game, game.Alice, "Grizzly Bears", tapped: true);
        var toTap = Put(game, opponent, "Gladecover Scout");
        var shielded = Put(game, game.Bob, "Grizzly Bears", tapped: true);
        shielded.AddRegenerationShield();
        var indestructible = Put(game, opponent, "Darksteel Myr", tapped: true);
        var phased = Put(game, opponent, "Grizzly Bears", tapped: true);
        phased.SetPhasedStatus(new(opponent.Id));

        var ship = await game.EnterAsync(game.Alice, Enterprise);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        toUntap.Untap();
        toTap.Tap();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, toUntap.Zone);
        Assert.Equal(ZoneType.Graveyard, toTap.Zone);
        Assert.Equal(ZoneType.Battlefield, shielded.Zone);
        Assert.False(shielded.HasRegenerationShield);
        Assert.Equal(ZoneType.Battlefield, indestructible.Zone);
        phased.SetPhasedStatus(null);
        Assert.True(phased.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Battlefield, ship.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StationActivatesAtEightAndTheNextEnterpriseFindsTheTappedCrew(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var ship = (Permanent)await game.EnterAsync(you, Enterprise);
        await game.ResolveAsync();
        var station = Assert.Single(ship.Abilities.OfType<ActivatedAbility>());
        var seven = Put(game, you, "Scaled Wurm");
        Assert.True(await game.ActivateAsync(you, station));
        await game.ResolveAsync();
        Assert.True(seven.IsTapped);
        Assert.Equal(7, ship.Counters.Count(CounterType.Charge));
        Assert.False(ship.IsEffectivelyCreature());
        Assert.False(CombatAbilities.HasKeyword(ship, "Flying"));
        Assert.False(CombatAbilities.HasKeyword(ship, "Vigilance"));

        var one = Put(game, you, "Memnite");
        Assert.True(await game.ActivateAsync(you, station));
        await game.ResolveAsync();
        Assert.True(one.IsTapped);
        Assert.Equal(8, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.IsEffectivelyCreature());
        Assert.Equal((7, 7), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        Assert.True(CombatAbilities.HasKeyword(ship, "Flying"));
        Assert.True(CombatAbilities.HasKeyword(ship, "Vigilance"));

        var second = (Permanent)await game.EnterAsync(game.Bob, Enterprise);
        second.Tap();
        ship.Tap();
        await game.ResolveAsync();
        Assert.All(new[] { ship, seven, one }, victim => Assert.Equal(ZoneType.Graveyard, victim.Zone));
        Assert.True(second.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADoubleEntryTriggerStillDestroysOnlyTheSnapshotAndCanIncludeItsOwnSource(int seats)
    {
        using var game = Table(seats);
        var opponent = game.Players[^1];
        Put(game, game.Alice, "Panharmonicon");
        var victim = Put(game, opponent, "Runeclaw Bear", tapped: true);
        var ship = (Permanent)await game.EnterAsync(game.Alice, Enterprise);
        ship.Counters.Add(CounterType.Charge, 8);
        ship.Tap();

        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, ship.Zone);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task NovablastExcludesOnlyTheAttackingObject(int seats, bool blink)
    {
        using var game = Table(seats);
        var wurm = Put(game, game.Alice, "Novablast Wurm");
        var victim = Put(game, game.Players[^1], "Runeclaw Bear");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(wurm, game.Bob)]));
        if (blink)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
                game.Leave(wurm, ZoneType.Exile);
                game.MoveOntoBattlefield(game.Alice, wurm);
                return PriorityAction.Pass;
            });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(blink ? ZoneType.Graveyard : ZoneType.Battlefield, wurm.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChildOfAlaraDestroysThroughRegenerationAndDeathWatchersSeeTheBatch(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var child = Put(game, you, "Child of Alara");
        var first = Put(game, you, "Zulaport Cutthroat");
        var second = Put(game, you, "Zulaport Cutthroat");
        var shielded = Put(game, foe, "Grizzly Bears");
        shielded.AddRegenerationShield();
        var land = Put(game, you, "Forest");
        var lives = foe.LifeTotal;

        game.Leave(child, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.All(new[] { first, second, shielded }, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.True(land.IsPresentOnBattlefield);
        // Each Cutthroat sees the two Cutthroats die with the sweep, in addition to the Child that caused it.
        Assert.Equal(lives - 6, foe.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WorldgorgerReturnsItsOwnLinkedGroupUnderEachOwner(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var stolen = Put(game, foe, "Grizzly Bears");
        stolen.ChangeController(you);
        var land = Put(game, you, "Forest");
        var theirs = Put(game, foe, "Sol Ring");
        var dragon = (Permanent)await game.EnterAsync(you, "Worldgorger Dragon");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, land.Zone);
        Assert.Equal(ZoneType.Exile, stolen.Zone);
        Assert.True(dragon.IsPresentOnBattlefield);
        Assert.True(theirs.IsPresentOnBattlefield);

        game.Leave(dragon, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.True(land.IsPresentOnBattlefield);
        Assert.True(stolen.IsPresentOnBattlefield);
        Assert.Same(foe, stolen.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WorldgorgerAsksTheReturningSagasOwnerForAChapter(int seats)
    {
        using var game = Table(seats);
        var saga = Put(game, game.Bob, "The Elder Dragon War");
        saga.ChangeController(game.Alice);
        var dragon = (Permanent)await game.EnterAsync(game.Alice, "Worldgorger Dragon");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, saga.Zone);

        game.Script(game.Bob).QueueMode(1);
        game.Leave(dragon, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.True(saga.IsPresentOnBattlefield);
        Assert.Same(game.Bob, saga.Controller);
        Assert.Equal(2, saga.Counters.Count(CounterType.Lore));
    }

    private static TestGame Table(int seats)
    {
        var stock = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 8)]);
        return new TestGame(stock, stock, carol: seats == 4 ? stock : null, dave: seats == 4 ? stock : null,
            playersGame: true);
    }

    private static Permanent Put(TestGame game, Player seat, string card, bool tapped = false)
    {
        var permanent = (Permanent)game.Place(seat, card);
        if (tapped) permanent.Tap();
        return permanent;
    }
}
