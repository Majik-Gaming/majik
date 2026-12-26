using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A spell of several modes in a saved and rebuilt game: saved as the modes are asked, as each mode's target is
/// asked, and with the spell on the stack. Every rebuilt game ends as the first did (CR 601.2b, 601.2c, 700.2).</summary>
public sealed class ModalSeveralReplayTests
{
    private const int Seed = 7164;
    private const string Spell = "Crush Contraband";
    private static readonly string[] Exiled = ["Sol Ring", "Glorious Anthem"];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavedAtEachPoint_TheRebuiltGameDoesBothModes(int seats)
    {
        GameFacade Position()
        {
            var alice = new Seat(Hand: [Spell], Battlefield: [.. Enumerable.Repeat("Plains", 4)]);
            var foe = new Seat(Battlefield: [.. Exiled, "Mind Stone", "Hill Giant"]);
            return (seats == 2 ? LiveTable.Create(alice, foe) : LiveTable.Create(alice, foe, new Seat(), new Seat())).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var saved = new List<(string Point, GameSnapshot Snapshot)>();
        var expected = await Finish(live, prompts, await Next(prompts), point => saved.Add((point, Save(live))));

        Assert.Equal(["modes", "target", "target", "stack"], saved.Select(entry => entry.Point));
        foreach (var (point, snapshot) in saved)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => repeated.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var prompt = await Next(repeated);
            while (repeated.Reader.TryRead(out var later)) prompt = later;
            Assert.True(expected == await Finish(replay, repeated, prompt, _ => { }), $"rebuilt at {point}");
        }
    }

    // Alice casts the spell for both modes, announced last first; the game is played until it has resolved.
    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, Action<string> at)
    {
        var cards = game.Bob.Zones.Battlefield.CardsView.Concat(game.Bob.Zones.Exile.CardsView).OfType<Card>().ToList();
        while (!game.LiveStack.IsEmpty || prompt.LegalActions is null
            || !game.Alice.Zones.Graveyard.CardsView.Any(card => card.Name == Spell))
        {
            GameCommand command;
            if (prompt.ModeOptions is { Count: 2 })
            {
                at("modes");
                command = new ChoiceCommand(prompt.ChoiceView!.Kind, prompt.ChoiceOptions!.Reverse().Select(option => option.Id).ToArray());
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                at("target");
                command = new ChooseTargetsCommand([prompt.Candidates!.First(candidate => Exiled.Contains(candidate.Name)).InstanceId]);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else if (prompt.LegalActions?.CastOptions is { } options && prompt.PlayerId == game.Alice.Id && game.LiveStack.IsEmpty
                && options.FirstOrDefault(option => game.Alice.Zones.Hand.CardsView.Any(card => card.InstanceId == option.CardInstanceId)) is { } cast)
                command = new CastSpellCommand(cast.CardInstanceId, [], null, null, cast.Id);
            else
            {
                if (!game.LiveStack.IsEmpty && prompt.PlayerId == game.Alice.Id) at("stack");
                command = SnapshotReplayTests.NextCommand(game, prompt);
            }

            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        Assert.All(cards, card => Assert.Equal(Exiled.Contains(card.Name), game.Bob.Zones.Exile.CardsView.Contains(card)));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
