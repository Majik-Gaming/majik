using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ManaGeyserInAGameTests
{
    [Fact]
    public async Task AStackedFourthSeatGeyserReplaysTheSameMana()
    {
        const int seed = 349152073;
        static GameFacade Position()
        {
            var land = new Seat(Battlefield: ["Mountain"]);
            var table = LiveTable.Create(land, land, land,
                new Seat(Hand: [Geyser], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]));
            foreach (var opponent in table.Facade.Seats.Take(3))
                ((Permanent)opponent.Zones.Battlefield.CardsView.Single()).Tap();
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watchingLive = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var caster = live.Seats[3];
        var card = Assert.Single(caster.Zones.Hand.CardsView, candidate => candidate.Name == Geyser);
        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not Spell)
        {
            var answer = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([])
                : prompt.PlayerId == caster.Id && prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                    ? LiveTable.Cast(card)
                    : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, answer);
        }

        var original = Assert.IsType<Spell>(live.LiveStack.Top);
        var source = original.SourceObject!.Value;
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Resolve(live, prompts, prompt, source);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(next => repeated.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        var replayed = Assert.IsType<Spell>(replay.LiveStack.Top);
        Assert.Equal((original.Id, original.SourceObject), (replayed.Id, replayed.SourceObject));
        Assert.Same(replay.Seats[3], replayed.Controller);
        Assert.Equal(expected, await Resolve(replay, repeated, restored, source));
    }

    private static async Task<ManaUnit[]> Resolve(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt,
        ObjectRef source)
    {
        while (facade.LiveStack.Count != 0)
            prompt = await Answer(facade, prompts, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
        var caster = facade.Seats[3];
        AssertMana(caster, source, 3);
        var units = caster.ManaPool.Units.ToArray();
        var step = facade.CurrentPhase;
        while (facade.CurrentPhase == step)
            prompt = await Answer(facade, prompts, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
        Assert.Empty(caster.ManaPool.Units);
        return units;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand answer)
    {
        await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
