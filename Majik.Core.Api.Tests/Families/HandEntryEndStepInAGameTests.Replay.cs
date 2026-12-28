using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryEndStepInAGameTests
{
    private const string ReplayShip = "U.S.S. Farragut, Bold Explorer";
    private const int Seed = 352984521;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGameForkUsesItsOwnEntrantAndSource(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = PlaceWatcher(game);
        var entrant = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.Script(you).QueueFromHand(entrant);
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        game.Leave(source, ZoneType.Exile);

        var fork = SandboxGame.From(game.Players, new GameRandom(10),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        var forkPlayer = fork.State.PlayerFor(you);
        var forkEntrant = fork.State.CardMap[entrant.InstanceId];
        var delayed = Assert.IsType<DelayedTriggeredAbility>(Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(fork.State.CardMap[source.InstanceId], delayed.Source);
        Assert.Same(forkEntrant, Assert.Single(delayed.About.StillThere));
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(forkPlayer, 1, StepStateType.PostCombatMain);
            fork.Driver.BeginStep(StepStateType.End);
            await fork.Driver.PriorityRoundAsync();
        }

        Assert.Same(forkEntrant, forkPlayer.Zones.Library.CardsView[^1]);
        Assert.Single(forkPlayer.Zones.Hand.CardsView);
        Assert.True(entrant.IsPresentOnBattlefield);
        Assert.Empty(you.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingAtThePrivateChoiceCanReplayOrDeclineThroughTheEndStep(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = ReplayTable(seats);
        using var live = table.Facade;
        var liveMoves = Moves(live);
        GameSnapshot? snapshot = null;
        PromptDto? original = null;
        string? pending = null, afterDraw = null;
        table.ChoiceAnswer = prompt => IsEntryChoice(prompt) ? Answer(prompt, take: true) : null;
        table.Observe = prompt =>
        {
            if (IsEntryChoice(prompt))
            {
                original = prompt;
                pending = Fingerprint(live);
                snapshot = live.SaveSnapshot();
            }
            if (live.CurrentPhase == StepStateType.End && liveMoves.Count == 2 && live.LiveStack.Top is null)
                afterDraw ??= Fingerprint(live);
        };

        await table.RunAsync(table.InMain(() => new PlayLandCommand(table.In(table.Alice, ZoneType.Hand, "Forest").InstanceId)));
        Assert.Empty(table.Problems);
        Assert.NotNull(snapshot);
        Assert.NotNull(original);
        Assert.NotNull(afterDraw);
        Assert.Equal(2, liveMoves.Count);
        var parent = Fingerprint(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;

        foreach (var take in new[] { true, false })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            List<(ObjectRef?, ZoneType)> replayMoves = [];
            using var replay = await GameFacade.FromSnapshot(saved, () => ReplayTable(seats).Facade, facade =>
            {
                replayMoves = Moves(facade);
                facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            }).WaitAsync(HangGuard.Bound);
            Assert.Equal(pending, Fingerprint(replay));
            var question = await Next();
            Assert.Equal(original.Label, question.Label);
            Assert.Equal(original.ChoiceOptions!.Select(option => (option.Id, option.Label)),
                question.ChoiceOptions!.Select(option => (option.Id, option.Label)));
            await replay.SubmitAsync(Answer(question, take) with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);

            for (var pass = 0; ; pass++)
            {
                var prompt = await Next();
                if (replay.CurrentPhase == StepStateType.End && replay.LiveStack.Top is null)
                    break;
                Assert.True(pass < 100, "the replay reaches Alice's end step");
                GameCommand next = prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                    ? new DeclareAttackersCommand([])
                    : prompt.ExpectedKinds.Contains(nameof(DeclareBlockersCommand))
                        ? new DeclareBlockersCommand([])
                        : new PassPriorityCommand();
                Assert.Contains(next.GetType().Name, prompt.ExpectedKinds);
                await replay.SubmitAsync(next with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }

            if (take) Assert.Equal(afterDraw, Fingerprint(replay));
            Assert.Equal(take ? liveMoves : [], replayMoves);
            Assert.Equal(parent, Fingerprint(live));

            async Task<PromptDto> Next()
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                while (prompts.Reader.TryRead(out var later)) prompt = later;
                return prompt;
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConcedingAtThePrivateChoiceCreatesNoDelayedAbility(int seats)
    {
        var table = ReplayTable(seats);
        using var live = table.Facade;
        var entrant = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        Task? concession = null;
        table.CancelPrompt = IsEntryChoice;
        table.Observe = prompt =>
        {
            if (IsEntryChoice(prompt)) concession = live.ConcedeAsync(live.Alice.Id);
        };

        await table.RunAsync(table.InMain(() => new PlayLandCommand(table.In(table.Alice, ZoneType.Hand, "Forest").InstanceId)));

        Assert.Empty(table.Problems);
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);
        Assert.True(live.Alice.HasLost);
        Assert.False(entrant.IsPresentOnBattlefield);
        Assert.Empty(live.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
    }

    private static LiveTable ReplayTable(int seats)
    {
        var mine = new Seat(Hand: ["Grizzly Bears", "Forest"], Battlefield: [ReplayShip]);
        var other = new Seat();
        var table = seats == 2 ? LiveTable.Create(mine, other) : LiveTable.Create(mine, other, other, other);
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        return table;
    }

    private static bool IsEntryChoice(PromptDto prompt) =>
        prompt.ChoiceView is not null && prompt.Label?.Contains("That creature gains haste", StringComparison.Ordinal) == true;

    private static ChoiceCommand Answer(PromptDto prompt, bool take) =>
        new(prompt.ChoiceView!.Kind, take ? [Assert.Single(prompt.ChoiceOptions!).Id] : []);

    private static List<(ObjectRef?, ZoneType)> Moves(GameFacade game)
    {
        var moves = new List<(ObjectRef?, ZoneType)>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card.Name == "Grizzly Bears" && move is { FromZone: ZoneType.Hand or ZoneType.Battlefield, ToZone: var zone })
                moves.Add((move.ObjectThatLeft, zone));
        });
        return moves;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
