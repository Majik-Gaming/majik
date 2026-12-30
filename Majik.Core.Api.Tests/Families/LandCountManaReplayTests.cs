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

public sealed class LandCountManaReplayTests
{
    private const int Seed = 348941405;

    [Theory]
    [InlineData(LandCountManaInAGameTests.Temple, 2)]
    [InlineData("Urza's Tower", 3)]
    public async Task ReplayOffersAndExecutesTheConditionalLandActivationAtPriority(string name, int amount)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(name);
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var liveLand = Land(live, name);

        var offered = await ReachPriority(live, livePrompts);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(name),
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); } while (!OffersMana(replay, restored));
        Assert.Equal(offered.PlayerId, restored.PlayerId);
        var replayLand = Land(replay, name);
        Assert.Equal(liveLand.InstanceId, replayLand.InstanceId);

        Assert.Equal(await Activate(live, livePrompts, offered, liveLand, amount),
            await Activate(replay, replayPrompts, restored, replayLand, amount));
    }

    private static bool OffersMana(GameFacade game, PromptDto prompt) => prompt.PlayerId == game.Alice.Id
        && prompt.ExpectedKinds.Contains(nameof(ActivateManaAbilityCommand));

    private static async Task<PromptDto> ReachPriority(GameFacade game, Channel<PromptDto> prompts)
    {
        for (var step = 0; step < 20; step++)
        {
            var prompt = await Next(prompts);
            if (OffersMana(game, prompt)) return prompt;
            var action = SnapshotReplayTests.NextCommand(game, prompt);
            await game.SubmitAsync(action with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        throw new InvalidOperationException("The opening did not reach a mana activation prompt.");
    }

    private static async Task<string> Activate(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, Permanent land, int amount)
    {
        await game.SubmitAsync(new ActivateManaAbilityCommand(land.InstanceId, "C") { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);
        await Next(prompts);
        Assert.True(land.IsTapped);
        Assert.Equal(amount, game.Alice.ManaPool.Colorless);
        Assert.Equal(amount, game.Alice.ManaPool.Total);
        Assert.True(game.LiveStack.IsEmpty);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameFacade Position(string name) => LiveTable.Create(
        new Seat(Battlefield: name == LandCountManaInAGameTests.Temple
            ? [name, "Mountain", "Mountain", "Mountain", "Mountain"]
            : [name, "Urza's Mine", "Urza's Power Plant"]),
        new Seat()).Facade;

    private static Permanent Land(GameFacade game, string name) => Assert.IsAssignableFrom<Permanent>(
        game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == name));

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
