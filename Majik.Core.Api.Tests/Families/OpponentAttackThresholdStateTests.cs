using System.Diagnostics;
using System.Text.Json;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.OpponentAttackThresholdInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class OpponentAttackThresholdStateTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheBotAttacksEvenWhenTheDefenderGetsACard(int seats)
    {
        using var game = Table(seats);
        Listener(game, game.Bob);
        var attackers = new[] { Creature(game), Creature(game) };
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", Strategy: "heuristic", RandomSeed: 7)));
        game.SetTurn(game.Alice, turn: 5);
        var declarations = game.Record<CreatureAttacksEvent>();
        var draws = game.Record<CardDrawnEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.All(attackers, creature => Assert.Single(declarations, attack => attack.Attacker == creature));
        var attacksOnBob = declarations.Count(attack => attack.DefendingPlayerOrPlaneswalker == game.Bob);
        Assert.Equal(attacksOnBob >= 2 ? 1 : 0, draws.Count(draw => draw.Player == game.Bob));
        Assert.Empty(faults.Faults);
    }

    [Fact]
    public async Task AnAdditionalCombatHasItsOwnDeclaration()
    {
        using var game = Table(2);
        Listener(game, game.Bob);
        var celebrant = (Permanent)game.Place(game.Alice, "Combat Celebrant");
        celebrant.ClearSummoningSickness();
        var one = Creature(game);
        var two = Creature(game);
        var attacks = game.Record<AttackersDeclaredEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(celebrant, game.Bob), new(one, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(one, game.Bob), new(two, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, attacks.Count);
        Assert.Equal(2, draws.Count(draw => draw.Player == game.Bob));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 1)]
    [InlineData(100, 1)]
    [InlineData(1, 20)]
    [InlineData(20, 20)]
    [InlineData(100, 20)]
    public void PreviewScalesWithTheDeclarationAndKeepsTheLiveGameUntouched(int attackers, int watchers)
    {
        using var game = Table(4);
        var listeners = Enumerable.Range(0, watchers)
            .Select(_ => Listener(game, game.Bob).Abilities.OfType<TriggeredAbility>().Single()).ToArray();
        var plan = new CombatPlan([.. Enumerable.Range(0, attackers).Select(_ => new AttackerDeclaration(Creature(game), game.Bob))]);
        using var scope = game.Game.EnterScope();
        var manager = game.Services.Triggers;
        int Preview()
        {
            var occurrence = CombatState.PreviewDeclaration(game.Alice, plan).OfType<AttackersDeclaredEvent>().Single();
            return listeners.Count(listener => manager.PreviewCombatTrigger(listener, occurrence) is not null);
        }

        for (var warmup = 0; warmup < 5; warmup++) Preview();
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var sample = 0; sample < 10; sample++) Assert.Equal(attackers >= 2 ? watchers : 0, Preview());
        output.WriteLine($"{attackers} attackers and {watchers} watchers, ten previews: {process.TotalProcessorTime - cpu:g} CPU, "
            + $"{GC.GetAllocatedBytesForCurrentThread() - allocated:N0} bytes.");
        Assert.Null(game.Game.Combat);
        Assert.Equal(0, manager.PendingCount);
        Assert.All(listeners, listener => Assert.Empty(listener.TriggeringObjects));
    }

    [Fact]
    public async Task SavingAndReplayingTheAttackGivesTheSameDraw()
    {
        const int seed = 5083;
        static LiveTable Position()
        {
            var made = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Savannah Lions"]),
                new Seat(Battlefield: [MangaraInAGameTests.Name, "Karn, the Great Creator"]));
            made.KeepOpeningHands = true;
            ((Permanent)made.In(made.Alice, ZoneType.Battlefield, "Grizzly Bears")).ClearSummoningSickness();
            ((Permanent)made.In(made.Alice, ZoneType.Battlefield, "Savannah Lions")).ClearSummoningSickness();
            return made;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var lions = table.In(table.Alice, ZoneType.Battlefield, "Savannah Lions");
        var walker = table.In(table.Bob, ZoneType.Battlefield, "Karn, the Great Creator");
        table.AttackAnswer = prompt => prompt.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new(bears.InstanceId, table.Bob.Id), new(lions.InstanceId, walker.InstanceId)])
            : null;
        GameSnapshot? checkpoint = null;
        string? fingerprint = null;
        var draws = new List<Guid>();
        facade.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Player == table.Bob && facade.CurrentPhase == StepStateType.DeclareAttackers)
                draws.Add(draw.Card.InstanceId);
        });
        table.Observe = _ =>
        {
            if (checkpoint is null && draws.Count == 1 && facade.CurrentPhase == StepStateType.DeclareAttackers)
            {
                checkpoint = facade.SaveSnapshot();
                fingerprint = Fingerprint(facade);
            }
        };
        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        Assert.Single(draws);
        Assert.NotNull(checkpoint);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(checkpoint))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayedDraws = new List<Guid>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade, onFacadeCreated: copy =>
            copy.EventBus.Subscribe<CardDrawnEvent>(draw =>
            {
                if (draw.Player.Id == table.Bob.Id && copy.CurrentPhase == StepStateType.DeclareAttackers)
                    replayedDraws.Add(draw.Card.InstanceId);
            })).WaitAsync(HangGuard.Bound);
        Assert.Equal(draws, replayedDraws);
        Assert.Equal(fingerprint, Fingerprint(replay));

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }
}
