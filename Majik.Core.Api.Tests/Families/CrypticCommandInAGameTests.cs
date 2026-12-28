using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CrypticCommandInAGameTests
{
    private const string Name = "Cryptic Command";

    public static IEnumerable<object[]> Pairs()
    {
        foreach (var seats in new[] { 2, 4 })
            for (var first = 0; first < 4; first++)
                for (var second = 0; second < 4; second++)
                    if (first != second) yield return [seats, first, second];
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task EveryPairResolvesInPrintedOrder(int seats, int first, int second)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bounced = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var opponents = game.Players.Skip(1).Select(p => (Permanent)game.Place(p, "Runeclaw Bear")).ToArray();
        var draw = game.Place(game.Alice, "Island", ZoneType.Library);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        Assert.True(await game.CastAsync(game.Bob, bolt, game.Alice));
        var waiting = game.Services.Stack.Top!;
        var command = PlaceCommand(game);
        var modes = new[] { first, second };
        var targets = new List<object>();
        if (modes.Contains(0)) targets.Add(waiting);
        if (modes.Contains(1)) targets.Add(bounced);
        var order = new List<int>();
        game.Services.EventBus.Subscribe<SpellCounteredEvent>(_ => order.Add(0));
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => { if (e.Card == draw) order.Add(3); });
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(e => { if (e.Permanent == opponents[0]) order.Add(2); });
        game.Services.EventBus.Subscribe<CardMovedEvent>(e => { if (e.Card == bounced && e.ToZone == ZoneType.Hand) order.Add(1); });
        game.AddMana(game.Alice, "1UUU");
        game.Script(game.Alice).QueueModes(modes);
        Assert.True(await game.CastAsync(game.Alice, command, [.. targets]));
        game.Script(game.Alice).TargetRequestsSeen.Should().HaveCount(targets.Count);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(modes.Contains(0) ? 20 : 17);
        bounced.Zone.Should().Be(modes.Contains(1) ? ZoneType.Hand : ZoneType.Battlefield);
        bounced.IsTapped.Should().Be(!modes.Contains(1) && modes.Contains(2));
        mine.IsTapped.Should().BeFalse();
        foreach (var opponent in opponents) opponent.IsTapped.Should().Be(modes.Contains(2));
        draw.Zone.Should().Be(modes.Contains(3) ? ZoneType.Hand : ZoneType.Library);
        order.Should().Equal(modes.Order());
    }

    [Fact]
    [ExpectsContainedFault]
    public async Task TheTwoAnnouncedModesMustBeDifferent()
    {
        using var game = new TestGame();
        var refused = new List<string>();
        game.Services.Decisions.Refused += answer => refused.Add(answer.ToString());
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var command = PlaceCommand(game);
        game.AddMana(game.Alice, "1UUU");
        game.Script(game.Alice).QueueModes(2, 2);
        game.Script(game.Alice).QueueModes(2, 3);
        Assert.True(await game.CastAsync(game.Alice, command, bear));

        Assert.Contains("chosen twice", Assert.Single(refused));
        var modes = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).Program!.Modes;
        Assert.Equal(2, modes.Distinct().Count());
    }

    [Fact]
    public async Task TapAndDrawReachesEveryOpponentWithoutTargets()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var allies = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opponents = game.Players.Skip(1).Select(p => (Permanent)game.Place(p, "Grizzly Bears")).ToArray();
        opponents[0].Tap();
        var draw = game.Place(game.Alice, "Island", ZoneType.Library);
        var command = PlaceCommand(game);

        game.AddMana(game.Alice, "1UUU");
        game.Script(game.Alice).QueueModes(3, 2);
        var taps = game.Record<PermanentTappedEvent>();
        var fullyTappedAtEachEvent = new List<bool>();
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(_ => fullyTappedAtEachEvent.Add(opponents.All(p => p.IsTapped)));
        (await game.CastAsync(game.Alice, command)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        await game.ResolveAsync();

        allies.IsTapped.Should().BeFalse();
        opponents.Should().OnlyContain(p => p.IsTapped);
        taps.Select(tap => tap.Permanent).Should().BeEquivalentTo(opponents.Skip(1));
        fullyTappedAtEachEvent.Should().Equal(true, true);
        draw.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneIllegalTargetStopsTheDraw(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var draw = game.Place(game.Alice, "Island", ZoneType.Library);
        var spell = PlaceCommand(game);
        game.AddMana(game.Alice, "1UUU");
        game.Script(game.Alice).QueueModes(1, 3);
        Assert.True(await game.CastAsync(game.Alice, spell, bear));
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Exile, game.Bob);
            game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Library, draw.Zone);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Fact]
    public async Task TheCopyKeepsTheModesAndTakesANewTarget()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var bear = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var newTarget = (Permanent)game.Place(game.Players[3], "Runeclaw Bear");
        var casterCreature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var copierCreature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = PlaceCommand(game);
        game.AddMana(game.Alice, "1UUU");
        game.Script(game.Alice).QueueModes(2, 1);
        Assert.True(await game.CastAsync(game.Alice, spell, bear));

        var original = game.Services.Stack.Top!;
        var copy = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        Assert.True(await game.CastAsync(game.Bob, copy, original));
        game.Script(game.Bob).QueueTargets([newTarget]);
        var taps = game.Record<PermanentTappedEvent>();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, bear.Zone);
        Assert.Equal(ZoneType.Hand, newTarget.Zone);
        Assert.True(casterCreature.IsTapped);
        Assert.True(copierCreature.IsTapped);
        Assert.Contains(taps, tap => tap.Permanent == casterCreature && tap.CausedBy == game.Bob);
        Assert.Contains(taps, tap => tap.Permanent == copierCreature && tap.CausedBy == game.Alice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithTheBounceTargetGoneTheCounterStillHasALegalSpell(bool uncounterable)
    {
        using var game = new TestGame(carol: new());
        var bear = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var permanent = game.Place(game.Bob, "Runeclaw Bear");
        var waiting = game.Place(game.Bob, uncounterable ? "Supreme Verdict" : "Divination", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, uncounterable ? "1WWU" : "2U");
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Island", ZoneType.Library);
        Assert.True(await game.CastAsync(game.Bob, waiting));
        var queued = game.Services.Stack.Top!;
        var command = PlaceCommand(game);
        game.AddMana(game.Alice, "1UUU");
        game.Script(game.Alice).QueueModes(1, 0);
        Assert.True(await game.CastAsync(game.Alice, command, queued, bear));
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Exile, game.Carol);
        var counters = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();

        Assert.Equal(uncounterable ? 0 : 1, counters.Count);
        Assert.Equal(uncounterable ? ZoneType.Graveyard : ZoneType.Battlefield, permanent.Zone);
        Assert.Equal(ZoneType.Exile, bear.Zone);
    }

    [Fact]
    public async Task TheForkRechecksItsOwnBattlefieldAfterTheModesAreChosen()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var draw = game.Place(game.Alice, "Island", ZoneType.Library);
        var command = PlaceCommand(game);
        game.AddMana(game.Alice, "1UUU");
        game.Script(game.Alice).QueueModes(3, 2);
        Assert.True(await game.CastAsync(game.Alice, command));
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var forkBear = (Permanent)fork.State.CardMap[bear.InstanceId];
        using (fork.Driver.Open())
        {
            forkBear.ChangeController(fork.State.CardMap[draw.InstanceId].Owner!);
            await fork.Driver.PriorityRoundAsync();
        }
        await game.ResolveAsync();

        Assert.True(bear.IsTapped);
        Assert.False(forkBear.IsTapped);
        Assert.Equal(ZoneType.Hand, fork.State.CardMap[draw.InstanceId].Zone);
        Assert.Equal(ZoneType.Hand, draw.Zone);
    }

    private static Card PlaceCommand(TestGame game) => game.Place(game.Alice, Name, ZoneType.Hand);
}
