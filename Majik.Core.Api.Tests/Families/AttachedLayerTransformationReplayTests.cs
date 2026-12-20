using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttachedLayerTransformationReplayTests
{
    private const int Seed = 602;
    private const string Transformation = "Kenrith's Transformation";

    [Fact]
    public async Task TheStackedAuraAndItsPendingEntryDrawReplayToTheSamePosition()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Transformation], Battlefield: ["Forest", "Forest"], Library: ScenarioKit.Library),
            new Seat(Battlefield: ["Ornithopter"], Library: ScenarioKit.Library)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var aura = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Transformation);
        var prompt = await Next(prompts);
        while (live.LiveStack.IsEmpty)
        {
            GameCommand command = prompt.TargetsView is not null ? new ChooseTargetsCommand([Host(live).InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : prompt.LegalActions?.CastableCardIds.Contains(aura.InstanceId) == true ? LiveTable.Cast(aura)
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var drawn = live.Alice.Zones.Library.CardsView[0].InstanceId;
        var stacked = Save(live);
        while (live.LiveStack.Top is not TriggeredAbility)
            prompt = await Answer(live, prompts, prompt, new PassPriorityCommand());
        Assert.DoesNotContain(live.Alice.Zones.Hand.CardsView, card => card.InstanceId == drawn);
        AssertHost(live);
        var pending = Save(live);
        var expected = await Resolve(live, prompts, prompt, drawn);

        foreach (var snapshot in new[] { stacked, pending })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            Assert.Equal(expected, await Resolve(replay, replayPrompts, restored, drawn));
        }
    }

    private static void AssertHost(GameFacade game)
    {
        var source = Assert.IsAssignableFrom<Permanent>(game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Transformation));
        var host = Host(game);
        Assert.Same(host, source.AttachedTo);
        var row = game.Game.Services.Effects.Compute(host);
        Assert.Equal(CardType.Creature, Assert.Single(row.Types));
        Assert.Equal(CardSubtype.Elk, Assert.Single(row.Subtypes));
        Assert.Equal(ManaColor.Green, Assert.Single(row.Colors));
        Assert.Equal((3, 3), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        Assert.False(host.HasEffectiveKeyword("Flying"));
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, Guid drawn)
    {
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        AssertHost(game);
        Assert.Single(game.Alice.Zones.Hand.CardsView, card => card.InstanceId == drawn);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Permanent Host(GameFacade game) =>
        (Permanent)game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Ornithopter");

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
