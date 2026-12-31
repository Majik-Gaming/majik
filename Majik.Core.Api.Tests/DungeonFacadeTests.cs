using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Dungeons;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>The venture questions (CR 701.49) through the facade: a person, a bot, a restored save and
/// a player who leaves while being asked.</summary>
public sealed class DungeonFacadeTests
{
    private const int Seed = 5780;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APersonAnswersBothQuestionsAndASaveRestoresTheDungeon(int seats)
    {
        using var game = VentureTable(seat: 0, seats);
        using var play = new Play(game);
        await play.Start();

        var dungeon = await play.Until(p => p.ModeOptions is not null);
        Assert.Equal(game.Alice.Id, dungeon.PlayerId);
        string[] entrances = ["Test Halls — Entrance: You gain 1 life.", "Test Crypt — Door: You gain 7 life."];
        Assert.Equal(entrances, dungeon.ModeOptions!.Select(o => o.Text));

        using (var asked = await GameFacade.FromSnapshot(Save(game), () => VentureTable(seat: 0, seats)).WaitAsync(HangGuard.Bound))
            Assert.Equal(entrances,
                asked.AliceAgent().PendingPayload!.ModeOptions!.Select(o => o.Text));

        await play.Answer(dungeon, new ChooseModeCommand(0));
        var room = await play.Until(p => p.ModeOptions is not null);
        Assert.Equal(game.Alice.Id, room.PlayerId);
        Assert.Collection(room.ModeOptions!,
            o => Assert.Equal("Left — You gain 3 life.", o.Text),
            o => Assert.Equal("Right — You gain 4 life.", o.Text));
        await play.Answer(room, new ChooseModeCommand(1));
        await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
            && game.Alice.Venture.Current?.Room == 3 && game.GetState().Stack.Count == 0);

        Assert.Equal(3, game.Alice.Venture.VenturesThisTurn);
        using var copy = await GameFacade.FromSnapshot(Save(game), () => VentureTable(seat: 0, seats)).WaitAsync(HangGuard.Bound);
        var restored = Assert.IsType<Dungeon>(copy.Alice.Venture.Current);
        Assert.Equal("Test Halls", restored.Definition.Name);
        Assert.Equal(3, restored.Room);
        Assert.Equal(3, copy.Alice.Venture.VenturesThisTurn);
        Assert.Equal(game.Alice.LifeTotal, copy.Alice.LifeTotal);
    }

    [Fact]
    public async Task ABotAnswersBothQuestionsLegally()
    {
        using var game = VentureTable(seat: 0);
        game.ReplaceAgent(game.Alice.Id, new BotPlayerAgent(game.Alice,
            new BotConfig("Burn", RandomSeed: Seed, Strategy: "heuristic")));
        var asked = new List<ChooseOption>();
        game.Game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is ChooseOption { Context.Reason: DecisionReason.Venture } choice) asked.Add(choice);
        };
        var moved = new List<int>();
        game.EventBus.Subscribe<VentureMarkerMovedEvent>(e => moved.Add(e.Room));
        using var play = new Play(game);
        await play.Start();

        await play.Until(p => game.Alice.Venture.VenturesThisTurn == 3 && game.GetState().Stack.Count == 0);

        Assert.Equal(2, asked.Count);
        Assert.Equal([0, 1, 3], moved);
        Assert.Equal(0, game.Game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }

    [Fact]
    public async Task APlayerWhoConcedesWhileAskedWhichDungeonGetsNone()
    {
        using var game = VentureTable(seat: 1);
        var moved = new List<VentureMarkerMovedEvent>();
        game.EventBus.Subscribe<VentureMarkerMovedEvent>(moved.Add);
        using var play = new Play(game);
        await play.Start();
        var question = await play.Until(p => p.ModeOptions is not null);
        Assert.Equal(game.Bob.Id, question.PlayerId);

        var departure = game.ConcedeAsync(game.Bob.Id);
        await play.Until(p => p.PlayerId == game.Alice.Id
            && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
            && game.CurrentPhase == StepStateType.PreCombatMain);
        await departure.WaitAsync(HangGuard.Bound);

        Assert.True(game.Bob.HasLost);
        Assert.Null(game.Bob.Venture.Current);
        Assert.Empty(game.Bob.Venture.Completed);
        Assert.Empty(moved);
        Assert.Empty(game.GetState().Stack);
    }

    /// <summary>Three seats; a creature of seat <paramref name="seat"/> has its controller venture in
    /// each of Alice's upkeep, first main phase and end step.</summary>
    private static GameFacade VentureTable(int seat, int seats = 3)
    {
        var table = seats switch
        {
            2 => LiveTable.Create(new Seat(), new Seat()),
            4 => LiveTable.Create(new Seat(), new Seat(), new Seat(), new Seat()),
            _ => LiveTable.Create(new Seat(), new Seat(), new Seat()),
        };
        var player = table.Facade.Seats[seat];
        player.Venture.SetOutsideTheGame([Halls(), Crypt()]);
        var observer = new Creature("Venturer", "{1}", 1, 3);
        table.Facade.Place(player, observer, ZoneType.Battlefield);
        foreach (var step in new[] { StepStateType.Upkeep, StepStateType.PreCombatMain, StepStateType.End })
        {
            var trigger = new TriggeredAbility(observer, player,
                new EventTriggerCondition<StepStartedEvent>((e, _) => e.StepType == step),
                effects:
                [
                    new Effect("Venture", context => context.Controller.Game!
                        .VentureAsync(context.Controller, VentureQuality.AnyDungeon, context.Ct)),
                ]);
            observer.AddAbility(trigger);
            table.Facade.Triggers.RegisterTriggeredAbility(trigger);
        }

        return table.Facade;
    }

    private static DungeonDefinition Halls() => new("Test Halls", false,
    [
        Gain("Entrance", 1, 1),
        Gain("Gallery", 2, 2, 3),
        Gain("Left", 3, 4),
        Gain("Right", 4, 4),
        Gain("Throne", 5),
    ]);

    private static DungeonDefinition Crypt() => new("Test Crypt", false, [Gain("Door", 7, 1), Gain("Vault", 11)]);

    private static DungeonRoomDefinition Gain(string name, int life, params int[] leadsTo) =>
        new(name, $"You gain {life} life.", leadsTo, [], context =>
        {
            Fx.GainLife(context.Controller, life);
            return ValueTask.CompletedTask;
        }) { Reward = DungeonReward.Life, RewardValue = life == 7 ? 0 : life };

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private sealed class Play : IDisposable
    {
        private readonly GameFacade _game;
        private readonly Channel<PromptDto> _prompts = Channel.CreateUnbounded<PromptDto>();
        private readonly IDisposable _subscription;

        internal Play(GameFacade game)
        {
            _game = game;
            _subscription = game.SubscribePrompts(p => _prompts.Writer.TryWrite(p));
        }

        internal Task Start() =>
            _game.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);

        internal Task Answer(PromptDto prompt, GameCommand command) =>
            _game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        /// <summary>Keep every hand and pass until a prompt <paramref name="stop"/> accepts.</summary>
        internal async Task<PromptDto> Until(Func<PromptDto, bool> stop)
        {
            while (true)
            {
                var prompt = await _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (stop(prompt)) return prompt;
                GameCommand command = prompt.ExpectedKinds[0] switch
                {
                    nameof(MulliganCommand) => new MulliganCommand(true),
                    nameof(DeclareAttackersCommand) => new DeclareAttackersCommand([]),
                    nameof(DeclareBlockersCommand) => new DeclareBlockersCommand([]),
                    _ when prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) => new PassPriorityCommand(),
                    _ => throw new InvalidOperationException(string.Join(", ", prompt.ExpectedKinds)),
                };
                await Answer(prompt, command);
            }
        }

        public void Dispose() => _subscription.Dispose();
    }
}
