using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 727. A saved game with the initiative in it, rebuilt.</summary>
public sealed class InitiativeReplayTests
{
    private const int Seed = 725;

    [Fact]
    public async Task ATakeoverOrderedWithTheMonarchsFiringsReplays()
    {
        using var original = CombatTable();
        using var play = new Play(original);
        await play.Start();
        var ordering = await play.Until(p => p.TriggerOptions is not null);
        Assert.Equal(original.Bob.Id, ordering.PlayerId);
        // Two monarch transfers (one per creature) and one takeover (one per player).
        Assert.Equal(3, ordering.TriggerOptions!.Count);
        AssertHolders(original, original.Bob.Id, original.Bob.Id);

        using (var waiting = await GameFacade.FromSnapshot(Save(original), CombatTable).WaitAsync(HangGuard.Bound))
        {
            AssertHolders(waiting, waiting.Bob.Id, waiting.Bob.Id);
            var recovered = waiting.BobAgent().PendingPayload!.TriggerOptions!;
            Assert.Equal(ordering.TriggerOptions.Select(o => o.Text), recovered.Select(o => o.Text));
            // A fresh wire id: the saved order must find the takeover by what it is.
            Assert.NotEqual(Takeover(ordering.TriggerOptions), Takeover(recovered));
        }

        await play.Answer(ordering, new OrderTriggersCommand(
            ordering.TriggerOptions!.Select(o => o.TriggerId).ToArray()));
        var priority = await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        Assert.Equal(3, original.GetState().Stack.Count);
        var saved = Save(original);
        var takeover = Assert.Single(saved.Log.Single(a => a.Command is OrderTriggersCommand).TriggerEntries!,
            entry => entry.InherentKind == "InitiativeTakeover");
        Assert.Equal(1, takeover.ControllerSeat);
        Assert.Null(takeover.ExactId);
        using (var stacked = await GameFacade.FromSnapshot(saved, CombatTable).WaitAsync(HangGuard.Bound))
        {
            Assert.Equal(original.GetState().Stack.Select(o => o.Description),
                stacked.GetState().Stack.Select(o => o.Description));
            AssertHolders(stacked, stacked.Bob.Id, stacked.Bob.Id);
            Assert.Equal(Position(original), Position(stacked));
        }

        await play.Answer(priority, new PassPriorityCommand());
        await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
            && original.GetState().Stack.Count == 0);
        AssertHolders(original, original.Alice.Id, original.Alice.Id);
        using var resolved = await GameFacade.FromSnapshot(Save(original), CombatTable).WaitAsync(HangGuard.Bound);
        AssertHolders(resolved, resolved.Alice.Id, resolved.Alice.Id);
        Assert.Equal(Position(original), Position(resolved));
    }

    [Fact]
    public async Task AHolderWhoConcedesPassesItInTheReplayToo()
    {
        using var game = SuccessionTable();
        using var play = new Play(game);
        await play.Start();
        var priority = await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        Assert.Equal(game.Alice.Id, priority.PlayerId);

        var departure = game.ConcedeAsync(game.Seats[2].Id);
        var refreshed = await play.Next();
        AssertHolders(game, game.Alice.Id, null);
        await play.Answer(refreshed, new PassPriorityCommand());
        await departure.WaitAsync(HangGuard.Bound);

        var saved = Save(game);
        Assert.Single(saved.Log, a => a.Command is LoggedDeparture);
        using var copy = await GameFacade.FromSnapshot(saved, SuccessionTable).WaitAsync(HangGuard.Bound);
        AssertHolders(copy, copy.Alice.Id, null);
        Assert.Equal(Position(game), Position(copy));
    }

    private static Guid Takeover(IReadOnlyList<TriggerOptionDto> options) =>
        Assert.Single(options, o => o.Text == "The attacking player takes the initiative").TriggerId;

    private static GameFacade CombatTable()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]), new Seat(), new Seat());
        table.Facade.Game.BecomeMonarch(table.Bob);
        table.Facade.Game.TakeInitiative(table.Bob);
        return table.Facade;
    }

    private static GameFacade SuccessionTable()
    {
        var table = LiveTable.Create(new Seat(), new Seat(), new Seat()).Facade;
        table.Game.TakeInitiative(table.Seats[2]);
        return table;
    }

    private static void AssertHolders(GameFacade game, Guid initiative, Guid? monarch)
    {
        Assert.Equal(initiative, game.Game.Initiative?.Id);
        Assert.Equal(monarch, game.Game.Monarch?.Id);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static string Position(GameFacade game) =>
        System.Text.RegularExpressions.Regex.Replace(
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), "#[a-f0-9]{6}", "");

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

        internal Task Start() => _game.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);

        internal Task<PromptDto> Next() => _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        internal Task Answer(PromptDto prompt, GameCommand command) =>
            _game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        internal async Task<PromptDto> Until(Func<PromptDto, bool> stop)
        {
            while (true)
            {
                var prompt = await Next();
                if (stop(prompt)) return prompt;
                GameCommand command = prompt.ExpectedKinds[0] switch
                {
                    nameof(MulliganCommand) => new MulliganCommand(true),
                    nameof(DeclareAttackersCommand) => new DeclareAttackersCommand(
                        _game.Alice.Zones.Battlefield.GetCards().Where(c => c.Name is "Grizzly Bears" or "Hill Giant")
                            .Select(c => new AttackerDeclarationDto(c.InstanceId, _game.Bob.Id)).ToArray()),
                    nameof(DeclareBlockersCommand) => new DeclareBlockersCommand([]),
                    // The holder's venture into Undercity searches for a basic land (CR 727.2).
                    nameof(ChooseLibraryPickCommand) => new ChooseLibraryPickCommand(prompt.Candidates![0].InstanceId),
                    _ when prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) => new PassPriorityCommand(),
                    _ => throw new InvalidOperationException(string.Join(", ", prompt.ExpectedKinds)),
                };
                await Answer(prompt, command);
            }
        }

        public void Dispose() => _subscription.Dispose();
    }
}
