using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SwitchPowerAndToughnessInAGameTests
{
    [Fact]
    public async Task ACopySwitchesItsNewTargetAndDrawsForItsController()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        game.SetTurn(game.Bob);
        var first = (Permanent)game.Place(game.Bob, "Storm Crow");
        var second = (Permanent)game.Place(game.Carol, "Horned Turtle");
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Twisted Image", ZoneType.Hand), "U", first);
        await ScenarioKit.Cast(game, game.Alice, "Twincast", "UU", original);
        game.Script(game.Alice).QueueTargets([second]);
        var draws = game.Record<CardDrawnEvent>();

        await game.ResolveAsync();

        Assert.Equal(new[] { game.Alice, game.Bob }, draws.Select(draw => draw.Player));
        Assert.Equal((2, 1), Pair(first));
        Assert.Equal((4, 1), Pair(second));
    }

    [Fact]
    public async Task ATargetLeavingWithItsSeatPreventsTheSwitchAndDraw()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Twisted Image"], Battlefield: ["Island"]),
            new Seat(Battlefield: ["Storm Crow"]), new Seat(), new Seat());
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Twisted Image");
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, "Storm Crow").InstanceId);
        table.KeepOpeningHands = true;
        var draws = new List<CardDrawnEvent>();
        live.EventBus.Subscribe<CardDrawnEvent>(draws.Add);
        Task? departure = null;
        var drawsBeforeDeparture = 0;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.PlayerId != table.Bob.Id
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || live.LiveStack.Top is not Majik.Core.Spells.Spell pending || pending.Card != spell) return false;
            drawsBeforeDeparture = draws.Count;
            departure = live.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 1).WaitAsync(HangGuard.Bound);
        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);

        Assert.Empty(table.Problems);
        Assert.False(table.Bob.IsInGame);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(drawsBeforeDeparture, draws.Count);
    }

    [Fact]
    public async Task ForkAndReplayKeepTheSwitchedPair()
    {
        const int seed = 7663;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Twisted Image");
        var creature = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Storm Crow");
        table.PreferTargets.Add(creature.InstanceId);
        table.KeepOpeningHands = true;

        GameSnapshot? after = null;
        string? fingerprint = null;
        SandboxGame? fork = null;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (fork is null && live.LiveStack.Top is Majik.Core.Spells.Spell { Card: var card } && card == spell)
                fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                    liveStack: live.LiveStack);
            if (after is not null || Pair(creature) != (2, 1)) return;
            after = live.SaveSnapshot();
            fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.NotNull(after);
        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        var branched = Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[creature.InstanceId]);
        Assert.Equal((1, 2), Pair(branched));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal((2, 1), Pair(branched));
        Assert.Equal((1, 2), Pair(creature));

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(after))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var replayTarget = Assert.IsAssignableFrom<Permanent>(
            Assert.Single(restored.Bob.Zones.Battlefield.CardsView, card => card.Name == "Storm Crow"));
        Assert.Equal((2, 1), Pair(replayTarget));
        Assert.Equal(fingerprint, StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount));

        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Twisted Image"], Battlefield: ["Island"]),
            new Seat(Battlefield: ["Storm Crow"]), new Seat(), new Seat());
    }
}
