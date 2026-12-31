using System.Text.Json;
using System.Text.RegularExpressions;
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
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>Lost Mine of Phandelver, Dungeon of the Mad Mage and Tomb of Annihilation (CR 309, 701.49)
/// through the facade at three seats: a restored save at every question their rooms ask, and three
/// bots.</summary>
public sealed class PrintedDungeonReplayTests
{
    private const int Seed = 5782;

    [Fact]
    public async Task ASaveAtEveryQuestionOfTheMadMageRestores()
    {
        // Every card of Alice's deck is one she can cast, so the Lair always has one to offer.
        var asked = await WalkSavingAtEveryQuestion(() => MadMageTable("Lightning Bolt"), completions: 1,
            dungeons: ["Dungeon of the Mad Mage"], rooms: ["Twisted Caverns", "Runestone Caverns"]);

        Assert.Superset(
            new HashSet<string>
            {
                nameof(ChooseModeCommand), nameof(ChooseScryCommand), nameof(ChooseTargetsCommand),
                nameof(ChooseFromRevealedCommand),
            },
            asked);
    }

    /// <summary>A land is not something the Lair can cast (CR 305.9): nothing is asked, and no card is
    /// reported as unsupported.</summary>
    [Fact]
    public async Task TheMadWizardsLairThatDrawsOnlyLandsAsksNothing()
    {
        var asked = await WalkSavingAtEveryQuestion(() => MadMageTable("Wastes"), completions: 1,
            dungeons: ["Dungeon of the Mad Mage"], rooms: ["Twisted Caverns", "Runestone Caverns"]);

        Assert.DoesNotContain(nameof(ChooseFromRevealedCommand), asked);
    }

    /// <summary>Both ways down the Tomb, so the completed dungeon is chosen again (owner decision on
    /// #5691).</summary>
    [Fact]
    public async Task ASaveAtEveryQuestionOfBothWaysDownTheTombRestores()
    {
        var asked = await WalkSavingAtEveryQuestion(TombTable, completions: 2,
            dungeons: ["Tomb of Annihilation", "Tomb of Annihilation"], rooms: ["Veils of Fear", "Oubliette"]);

        Assert.Superset(new HashSet<string> { nameof(ChooseModeCommand), nameof(ChoiceCommand) }, asked);
    }

    [Fact]
    public async Task ThreeBotsAnswerEveryQuestionOfThePrintedDungeonsLegally()
    {
        using var game = BotTable();
        foreach (var seat in game.Seats)
            game.ReplaceAgent(seat.Id, new BotPlayerAgent(seat,
                new BotConfig("Burn", RandomSeed: Seed, Strategy: "heuristic")));
        var completed = new HashSet<string>();
        var all = new TaskCompletionSource();
        game.EventBus.Subscribe<DungeonCompletedEvent>(e =>
        {
            completed.Add(e.Player.Name);
            if (completed.Count == 3) all.TrySetResult();
        });
        using var play = new Play(game);

        var running = play.Start();
        await all.Task.WaitAsync(HangGuard.Bound);
        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);
        await running.WaitAsync(HangGuard.Bound);

        Assert.Equal(0, game.Game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }

    /// <summary>Plays until Alice has completed <paramref name="completions"/> dungeons. At every question
    /// a resolving ability asks, a restored save must ask the same one from the same position.</summary>
    private static async Task<HashSet<string>> WalkSavingAtEveryQuestion(
        Func<GameFacade> table, int completions, string[] dungeons, string[] rooms)
    {
        using var game = table();
        var done = new List<string>();
        game.EventBus.Subscribe<DungeonCompletedEvent>(e => done.Add(e.Dungeon.Definition.Name));
        using var play = new Play(game);
        await play.Start();
        var asked = new HashSet<string>();
        var chosen = 0;

        while (true)
        {
            var prompt = await play.Next();
            var priority = prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
            if (priority && done.Count == completions && game.GetState().Stack.Count == 0) break;
            if (prompt.ExpectedKinds[0] is not (nameof(MulliganCommand) or nameof(DeclareAttackersCommand)
                    or nameof(DeclareBlockersCommand) or nameof(OrderTriggersCommand)) && !priority)
            {
                asked.Add(prompt.ExpectedKinds[0]);
                using var restored = await GameFacade.FromSnapshot(Save(game), table).WaitAsync(HangGuard.Bound);
                Assert.Equal(Question(game, prompt.PlayerId), Question(restored, SameSeat(game, restored, prompt)));
                AssertSamePosition(game, restored);
            }

            var command = Answer(prompt, rooms);
            if (command is ChooseModeCommand && prompt.ModeOptions!.Any(o => IsNamed(o.Text, dungeons[0])))
            {
                var wanted = dungeons[chosen++];
                command = new ChooseModeCommand(prompt.ModeOptions!.Single(o => IsNamed(o.Text, wanted)).Index);
            }

            await play.Answer(prompt, command);
        }

        Assert.Equal(dungeons, done);
        using var finished = await GameFacade.FromSnapshot(Save(game), table).WaitAsync(HangGuard.Bound);
        AssertSamePosition(game, finished);
        return asked;
    }

    private static bool IsNamed(string text, string name) => text.StartsWith(name + " — ", StringComparison.Ordinal);

    private static GameCommand Answer(PromptDto prompt, string[] rooms)
    {
        switch (prompt.ExpectedKinds[0])
        {
            case nameof(MulliganCommand): return new MulliganCommand(true);
            case nameof(DeclareAttackersCommand): return new DeclareAttackersCommand([]);
            case nameof(DeclareBlockersCommand): return new DeclareBlockersCommand([]);
            case nameof(OrderTriggersCommand):
                return new OrderTriggersCommand(prompt.TriggerOptions!.Select(o => o.TriggerId).ToArray());
            case nameof(ChooseModeCommand):
                return new ChooseModeCommand((prompt.ModeOptions!
                    .FirstOrDefault(o => rooms.Any(room => IsNamed(o.Text, room))) ?? prompt.ModeOptions![0]).Index);
            case nameof(ChooseScryCommand):
                return new ChooseScryCommand([], prompt.ScryView!.Select(c => c.InstanceId).ToArray());
            case nameof(ChooseFromRevealedCommand):
                return new ChooseFromRevealedCommand(prompt.RevealView!.EligibleInstanceIds.First());
            case nameof(ChooseTargetsCommand):
                var opponent = prompt.PlayerCandidates?.FirstOrDefault(p => p.Id != prompt.PlayerId);
                return new ChooseTargetsCommand([opponent?.Id ?? prompt.Candidates![0].InstanceId]);
            case nameof(ChoiceCommand):
                // One pick where declining is allowed.
                var view = prompt.ChoiceView!;
                var picks = prompt.Candidates!.Take(Math.Max(view.Min, Math.Min(1, view.Max))).Select(c => c.InstanceId).ToArray();
                return new ChoiceCommand(view.Kind, picks);
            default:
                if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return new PassPriorityCommand();
                throw new InvalidOperationException(string.Join(", ", prompt.ExpectedKinds));
        }
    }

    private static string Question(GameFacade game, Guid player)
    {
        var p = game.RemoteAgentOf(player).PendingPayload;
        Assert.NotNull(p);
        static string Names(IEnumerable<CardSnapshotDto>? cards) =>
            string.Join(",", cards?.Select(c => c.Name) ?? []);
        return $"{p.Label}|{Names(p.Candidates)}|{Names(p.ScryView)}|{Names(p.RevealView?.Revealed)}"
            + $"|{p.RevealView?.EligibleInstanceIds.Count}|{p.ChoiceView?.Min}-{p.ChoiceView?.Max}"
            + $"|{string.Join(",", p.ModeOptions?.Select(o => o.Text) ?? [])}|{p.PlayerCandidates?.Count}";
    }

    private static Guid SameSeat(GameFacade game, GameFacade restored, PromptDto prompt) =>
        restored.Seats[game.Seats.ToList().FindIndex(s => s.Id == prompt.PlayerId)].Id;

    /// <summary>A table whose Alice has a library of one card only.</summary>
    private static GameFacade MadMageTable(string card)
    {
        var table = LiveTable.Create(
            new Seat(Library: Enumerable.Repeat(card, 30).ToArray(), Wastes: 0), new Seat(), new Seat());
        Venture(table.Facade, table.Alice);
        return table.Facade;
    }

    private static GameFacade TombTable()
    {
        var seat = new Seat(
            Hand: ["Grizzly Bears", "Runeclaw Bear"],
            Battlefield: ["Grizzly Bears", "Runeclaw Bear", "Ornithopter", "Sol Ring", "Wastes", "Wastes"]);
        var table = LiveTable.Create(seat, seat, seat);
        Venture(table.Facade, table.Alice);
        return table.Facade;
    }

    /// <summary>One printed dungeon outside the game for each seat, so the three bots walk all three.</summary>
    private static GameFacade BotTable()
    {
        var seat = new Seat(
            Hand: ["Grizzly Bears"], Battlefield: ["Grizzly Bears", "Sol Ring", "Wastes"], Wastes: 60);
        var table = LiveTable.Create(seat, seat, seat);
        DungeonDefinition[] dungeons = [DungeonCatalog.LostMine, DungeonCatalog.MadMage, DungeonCatalog.Tomb];
        for (var i = 0; i < dungeons.Length; i++)
        {
            table.Facade.Seats[i].Venture.SetOutsideTheGame([dungeons[i]]);
            Venture(table.Facade, table.Facade.Seats[i]);
        }

        return table.Facade;
    }

    /// <summary>An enchantment of <paramref name="player"/>, which no room can take from them, that has its
    /// controller venture into the dungeon in the upkeep, first main phase and end step of their own
    /// turns.</summary>
    private static void Venture(GameFacade game, Core.Players.Player player)
    {
        var source = new Enchantment("Venturer", "{1}");
        game.Place(player, source, ZoneType.Battlefield);
        foreach (var step in new[] { StepStateType.Upkeep, StepStateType.PreCombatMain, StepStateType.End })
        {
            var trigger = new TriggeredAbility(source, player,
                new EventTriggerCondition<StepStartedEvent>((e, _) =>
                    e.StepType == step && ReferenceEquals(game.Game.Services.Effects.ActivePlayer, player)),
                effects:
                [
                    new Effect("Venture", context => context.Controller.Game!
                        .VentureAsync(context.Controller, VentureQuality.AnyDungeon, context.Ct)),
                ]);
            source.AddAbility(trigger);
            game.Triggers.RegisterTriggeredAbility(trigger);
        }
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static void AssertSamePosition(GameFacade expected, GameFacade actual)
    {
        static string Of(GameFacade game) => Regex.Replace(
                StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), "#[a-f0-9]{6}", "")
            + string.Join(";", game.Seats.Select(s =>
                $"{s.Venture.Current?.Definition.Name} {s.Venture.Current?.Room} [{string.Join(",", s.Venture.Completed)}]"));
        Assert.Equal(Of(expected), Of(actual));
    }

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

        internal Task<PromptDto> Next() => _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        internal Task Answer(PromptDto prompt, GameCommand command) =>
            _game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        public void Dispose() => _subscription.Dispose();
    }
}
