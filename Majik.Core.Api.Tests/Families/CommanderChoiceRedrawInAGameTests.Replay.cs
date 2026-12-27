using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CommanderChoiceRedrawInAGameTests
{
    [Fact]
    public async Task AReplayDuringTheRedrawKeepsBothModesAfterAPlayerLeaves()
    {
        const int seed = 348766651;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = Assert.Single(live.Alice.Zones.Hand.CardsView, card => card.Name == Will);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        for (var i = 0; prompt.YesNoView?.SourceCardName != Will && i < 64; i++)
        {
            var command = prompt.ChoiceView?.Kind == "PickN"
                ? new ChoiceCommand("PickN", prompt.ChoiceOptions!.Select(o => o.Id).Reverse().ToArray())
                : prompt.PlayerId == live.Alice.Id && spell.Zone == ZoneType.Hand
                    && live.CurrentPhase == StepStateType.PreCombatMain
                    && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand))
                    ? LiveTable.Cast(spell)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? new ChooseManaCommand(live.Alice.Zones.Battlefield.CardsView
                            .Where(card => card.Name == "Mountain").Select(card => card.InstanceId).ToArray())
                        : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        Assert.Equal(Will, prompt.YesNoView?.SourceCardName);
        Assert.Equal(live.Alice.Id, prompt.PlayerId);
        var bob = await Answer(live, prompts, prompt, new ChooseYesNoCommand(true));
        Assert.Equal(live.Bob.Id, bob.PlayerId);
        Assert.Contains(live.Alice.Name + " accepted.", bob.YesNoView!.Question);
        Assert.DoesNotContain(Instant, bob.YesNoView.Question);
        Assert.Contains(live.Alice.Zones.Hand.CardsView, card => card.Name == Instant);

        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(save, Position, f =>
            f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(bob.YesNoView, restored.YesNoView);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        Assert.Equal(await Finish(live, prompts, bob), await Finish(replay, replayPrompts, restored));
    }

    private static GameFacade Position() => WireTable.Commander(
        new WireSeat(Commander, ZoneType.Battlefield, Hand: [Will, Instant],
            Battlefield: Enumerable.Repeat("Mountain", 4).ToArray()),
        new WireSeat(Commander, Hand: ["Lightning Bolt"]),
        new WireSeat(Commander), new WireSeat(Commander)).Facade;

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto bob)
    {
        var carol = await Answer(game, prompts, bob, new ChooseYesNoCommand(true));
        Assert.Equal(game.Seats[2].Id, carol.PlayerId);
        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);
        var renewed = await Next(prompts);
        Assert.Equal(carol.PlayerId, renewed.PlayerId);
        Assert.DoesNotContain(game.Bob.Name + " accepted.", renewed.YesNoView!.Question);
        var dave = await Answer(game, prompts, renewed, new ChooseYesNoCommand(false));
        Assert.Equal(game.Seats[3].Id, dave.PlayerId);
        await Answer(game, prompts, dave, new ChooseYesNoCommand(false));

        Assert.True(game.Bob.HasLost);
        Assert.Equal(5, game.Alice.Zones.Hand.Count);
        var instant = Assert.IsAssignableFrom<Card>(Assert.Single(game.Alice.Zones.Graveyard.CardsView, card => card.Name == Instant));
        Assert.True(instant.RuntimeFlashbackChargesItsManaCost);
        return Fingerprint(game);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
