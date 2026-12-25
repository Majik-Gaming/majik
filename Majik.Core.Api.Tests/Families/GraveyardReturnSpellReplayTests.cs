using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A graveyard return spell in a saved game: the log saved at the target prompt is played again to the same offer,
/// the same returned card and the same state (CR 601.2c, 608.2b).</summary>
[OwnCardRows("snapshot replay at the target prompt for each destination with the same offered cards and final fingerprint")]
public sealed class GraveyardReturnSpellReplayTests
{
    private const int Seed = 348809445;

    [Theory]
    [InlineData("Disentomb", ZoneType.Hand)]
    [InlineData("Reclaim", ZoneType.Library)]
    [InlineData("Zombify", ZoneType.Battlefield)]
    public async Task SavedAtTheTargetPrompt_TheSameCardReturns(string name, ZoneType to)
    {
        GameFacade Position() => LiveTable.Create(new Seat(Hand: [name], Battlefield: ["Forest", "Swamp", "Swamp", "Swamp"],
            Graveyard: ["Grizzly Bears", "Hill Giant"]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var spell = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == name);

        var asked = await Next(prompts);
        while (!asked.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            asked = await Answer(live, prompts, asked,
                asked.PlayerId == live.Alice.Id && asked.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, asked));
        var snapshot = Save(live);
        var expected = await Resolve(live, prompts, asked, to);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var again = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => again.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(again);
        while (again.Reader.TryRead(out var later)) restored = later;
        restored.ExpectedKinds.Should().Equal(asked.ExpectedKinds);
        (restored.Candidates ?? []).Select(c => c.InstanceId).Should().Equal((asked.Candidates ?? []).Select(c => c.InstanceId));
        (await Resolve(replay, again, restored, to)).Should().Be(expected);
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, ZoneType to)
    {
        var chosen = game.Alice.Zones.Graveyard.GetCards().Single(c => c.Name == "Hill Giant");
        while (game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([chosen.InstanceId]) : new ChooseManaCommand([]));
        while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());

        chosen.Zone.Should().Be(to);
        game.Alice.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Contain("Grizzly Bears");
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
