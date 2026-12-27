using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.TestSupport;
using Majik.Core.Random;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A live game with a generated Saga on Alice's battlefield since before it, its first chapter waiting.</summary>
internal sealed class PlacedTable : IDisposable
{
    internal const int Seed = 6064;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<PromptDto> _prompts = Channel.CreateUnbounded<PromptDto>();
    private readonly IDisposable _subscription;

    internal PlacedTable(string text, int seats) : this(seats, game => ChapterSagaGame.Build(text, game.Alice)) { }

    internal PlacedTable(int seats, Func<GameFacade, Permanent> setup)
    {
        var table = seats == 2 ? LiveTable.Create(new Seat(), new Seat()) : LiveTable.Create(new Seat(), new Seat(), new Seat());
        Facade = table.Facade;
        Saga = setup(Facade);
        StartingPosition.Put(Facade, Facade.Alice, Saga, ZoneType.Battlefield);
        _subscription = Facade.SubscribePrompts(p => _prompts.Writer.TryWrite(p));
    }

    internal GameFacade Facade { get; }
    internal Permanent Saga { get; }

    /// <summary>Runs the game until Alice has priority with the chapter on the stack.</summary>
    internal async Task StartAsync(Func<PromptDto, GameCommand?>? answer = null)
    {
        await Facade.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(Seed), ct: _stop.Token);
        var prompt = await Read();
        while (Facade.LiveStack.Count == 0)
        {
            var command = answer?.Invoke(prompt) ?? SnapshotReplayTests.NextCommand(Facade, prompt);
            await Facade.SubmitAsync(command with
            {
                PlayerId = prompt.PlayerId,
            }).WaitAsync(HangGuard.Bound);
            prompt = await Read();
        }
        Facade.LiveStack.Count.Should().Be(1);
        _last = prompt;
    }

    private PromptDto? _last;

    /// <summary>Passes priority until the game asks a question <paramref name="until"/> accepts.</summary>
    internal async Task<PromptDto> Pass(Func<PromptDto, bool> until)
    {
        var prompt = _last!;
        while (!until(prompt))
        {
            await Facade.SubmitAsync(Majik.Core.Api.Tests.SnapshotReplayTests.NextCommand(Facade, prompt) with
            {
                PlayerId = prompt.PlayerId,
            }).WaitAsync(HangGuard.Bound);
            prompt = await Read();
        }

        return prompt;
    }

    /// <summary>The next question the game asks.</summary>
    internal Task<PromptDto> Read() => _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    public void Dispose()
    {
        _stop.Cancel();
        _subscription.Dispose();
        _stop.Dispose();
    }
}
