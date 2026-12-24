using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The token copy spells in a saved and rebuilt game: saved while the target is being chosen, with the spell on
/// the stack, and once the token is there, by the printed cost and by flashback. Every rebuilt game ends as the first
/// did (CR 601.2c, 702.34a, 707.2).</summary>
[OwnCardRows("save and replay while targeting, on the stack and by flashback")]
public sealed class TokenCopySpellReplayTests
{
    private const int Seed = 7002;
    private const string Original = "Isamaru, Hound of Konda";

    [Theory]
    [InlineData("Self-Reflection", 2, true)]
    [InlineData("Self-Reflection", 4, true)]
    [InlineData("Multiversal Recruitment", 2, true)]
    [InlineData("Multiversal Recruitment", 4, true)]
    [InlineData("Cackling Counterpart", 2, true)]
    [InlineData("Cackling Counterpart", 4, true)]
    [InlineData("Irenicus's Vile Duplication", 2, false)]
    [InlineData("Irenicus's Vile Duplication", 4, false)]
    public async Task SavedAtEachPoint_TheRebuiltGameMakesTheSameTokens(string name, int seats, bool flashback)
    {
        GameFacade Position()
        {
            var alice = new Seat(Hand: [name], Battlefield: [Original, .. Enumerable.Repeat("Island", 13)]);
            var foe = new Seat(Battlefield: ["Hill Giant"]);
            return (seats == 2 ? LiveTable.Create(alice, foe) : LiveTable.Create(alice, foe, new Seat(), new Seat())).Facade;
        }

        var casts = flashback ? 2 : 1;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var saved = new List<(string Point, GameSnapshot Snapshot)>();
        var expected = await Finish(live, prompts, await Next(prompts), name, casts, point => saved.Add((point, Save(live))));

        // Each cast is saved as its target is chosen and on the stack; the last entry is the finished position.
        Assert.Equal(casts * 2 + 1, saved.Count);
        Assert.Contains($"legends {(name is "Multiversal Recruitment" ? 3 : name.StartsWith('I') ? 2 : 1)}", expected);

        foreach (var (point, snapshot) in saved)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => repeated.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var prompt = await Next(repeated);
            while (repeated.Reader.TryRead(out var later)) prompt = later;
            Assert.True(expected == await Finish(replay, repeated, prompt, name, casts, _ => { }), $"rebuilt at {point}");
        }
    }

    /// <summary>Alice casts the spell from her hand, then from her graveyard; the game is played until the last of them has
    /// resolved. Returns the position.</summary>
    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, string name,
        int casts, Action<string> at)
    {
        Card Spell() => game.Alice.Zones.Hand.CardsView.Concat(game.Alice.Zones.Graveyard.CardsView)
            .Concat(game.Alice.Zones.Exile.CardsView).OfType<Card>().Single(card => card.Name == name);
        bool Done() => game.LiveStack.IsEmpty && prompt.LegalActions is not null
            && (casts == 2 ? game.Alice.Zones.Exile : game.Alice.Zones.Graveyard).CardsView.Any(card => card.Name == name);
        var onStack = !game.LiveStack.IsEmpty;
        while (!Done())
        {
            GameCommand command;
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                at("target");
                command = new ChooseTargetsCommand([game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .First(card => card.Name == Original).InstanceId]);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else if (prompt.LegalActions is { } legal && prompt.PlayerId == game.Alice.Id && game.LiveStack.IsEmpty
                && legal.CastableCardIds.Contains(Spell().InstanceId))
                command = new CastSpellCommand(Spell().InstanceId, [], null, null,
                    legal.CastOptions?.SingleOrDefault(option => option.CardInstanceId == Spell().InstanceId
                        && option.Kind == "Flashback")?.Id);
            else if (prompt.LegalActions is { CastOptions: { } options } && prompt.PlayerId == game.Alice.Id
                && game.LiveStack.IsEmpty && options.SingleOrDefault(option => option.Kind == "Flashback") is { } again)
                command = new CastSpellCommand(again.CardInstanceId, [], null, null, again.Id);
            else command = SnapshotReplayTests.NextCommand(game, prompt);

            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
            if (!onStack && !game.LiveStack.IsEmpty && prompt.LegalActions is not null) at("stack");
            onStack = !game.LiveStack.IsEmpty;
        }

        at("finished");
        var legends = game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == Original);
        return $"legends {legends}\n"
            + StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
