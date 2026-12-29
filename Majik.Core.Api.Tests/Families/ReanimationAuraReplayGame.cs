using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReanimationAuraReplayGame
{
    private const int Seed = 6446;

    [Fact]
    public async Task AReplayedGameCreatesTheSameSacrificeAfterTheAuraLeaves()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var aura = Named(original.Alice, ZoneType.Hand, "Animate Dead");
        var creature = Named(original.Bob, ZoneType.Graveyard, "Grizzly Bears");
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));

        var current = await Next(prompts.Reader);
        while (!creature.IsPresentOnBattlefield)
        {
            var command = current.TargetsView is not null ? new ChooseTargetsCommand([creature.InstanceId])
                : current.LegalActions?.CastableCardIds.Contains(aura.InstanceId) == true ? LiveTable.Cast(aura)
                : Default(original, current);
            current = await Answer(original, prompts.Reader, current, command);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var expected = await RemoveAuraAndResolve(original, prompts.Reader, current);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var resumed = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var later)) resumed = later;

        Assert.Equal(expected, await RemoveAuraAndResolve(replay, replayPrompts.Reader, resumed));
    }

    private static async Task<(Guid Firing, string Fingerprint)> RemoveAuraAndResolve(
        GameFacade game, ChannelReader<PromptDto> prompts, PromptDto current)
    {
        var aura = Named(game.Alice, ZoneType.Battlefield, "Animate Dead");
        var creature = Assert.IsAssignableFrom<Card>(Assert.IsType<Enchantment>(aura).Enchanted);
        var removal = Named(game.Bob, ZoneType.Hand, "Disenchant");
        while (game.LiveStack.Top is not DelayedTriggeredAbility)
        {
            var command = current.TargetsView is not null ? new ChooseTargetsCommand([aura.InstanceId])
                : current.LegalActions?.CastableCardIds.Contains(removal.InstanceId) == true ? LiveTable.Cast(removal)
                : Default(game, current);
            current = await Answer(game, prompts, current, command);
        }

        var firing = Assert.IsType<DelayedTriggeredAbility>(game.LiveStack.Top);
        Assert.Same(game.Alice, firing.Controller);
        Assert.Same(aura, firing.Source);
        Assert.Equal(creature.Ref, Assert.Single(firing.About.Named).Ref);
        do
        {
            current = await Answer(game, prompts, current, new PassPriorityCommand());
        } while (!game.LiveStack.IsEmpty);

        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        return (firing.Id, StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: ["Animate Dead"], Battlefield: ["Swamp", "Swamp"]),
        new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Plains"], Graveyard: ["Grizzly Bears"]),
        new Seat(), new Seat()).Facade;

    private static Card Named(Majik.Core.Players.Player seat, ZoneType zone, string name) =>
        Assert.IsAssignableFrom<Card>(Assert.Single(seat.Zones.GetZone(zone).CardsView, card => card.Name == name));

    private static GameCommand Default(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(game, prompt);

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(
        GameFacade game, ChannelReader<PromptDto> prompts, PromptDto current, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
