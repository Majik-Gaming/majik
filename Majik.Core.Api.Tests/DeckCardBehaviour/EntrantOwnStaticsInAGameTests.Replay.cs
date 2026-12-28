using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class EntrantOwnStaticsInAGameTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task AGameSavedAtEntryOrderingCanReplayOrForkTheChoice(int answer, bool fork)
    {
        const int seed = 61412;
        const string spellName = "Refurbish";
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => livePrompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.GetCards().Single(card => card.Name == spellName);
        var entrant = live.Alice.Zones.Graveyard.GetCards().Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var choice = await AtReplacement(livePrompts, live, spell, entrant);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (restored.ModeOptions is null) restored = await Next(replayPrompts);
        Assert.Equal(choice.PlayerId, restored.PlayerId);
        Assert.Equal(choice.ModeOptions!.ToArray(), restored.ModeOptions!.ToArray());
        foreach (var (branch, prompts) in new[] { (live, livePrompts), (replay, replayPrompts) })
        {
            var selected = fork && branch == replay ? 1 - answer : answer;
            var exile = choice.ModeOptions![selected].Text.Contains(Priest, StringComparison.Ordinal);
            await branch.SubmitAsync(new ChooseModeCommand(selected) { PlayerId = branch.Alice.Id }).WaitAsync(HangGuard.Bound);
            await Next(prompts);
            var destination = exile ? ZoneType.Exile : ZoneType.Battlefield;
            var arrived = (Permanent)Assert.Single(branch.Alice.Zones.GetZone(destination).GetCards(),
                card => card.InstanceId == entrant.InstanceId);
            Assert.Equal(exile ? 0 : 1, arrived.Counters.Count(CounterType.PlusOnePlusOne));
        }

        static GameFacade Position()
        {
            var table = LiveTable.Create(new Seat(Hand: [spellName],
                Battlefield: [Grumgully, "Plains", "Plains", "Plains", "Plains"]),
                new Seat(Battlefield: [Priest]));
            var fixture = DefinitionBuild.Build(Animator(!ObjectFilter.HasCounters(CounterType.PlusOnePlusOne)), table.Alice);
            StartingPosition.Put(table.Facade, table.Alice, fixture, ZoneType.Graveyard);
            return table.Facade;
        }

        static async Task<PromptDto> AtReplacement(Channel<PromptDto> prompts, GameFacade game, ICard spell, ICard entrant)
        {
            var prompt = await Next(prompts);
            while (prompt.ModeOptions is null)
            {
                Assert.Equal(ZoneType.Graveyard, entrant.Zone);
                var command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true ? LiveTable.Cast(spell)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([entrant.InstanceId])
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : SnapshotReplayTests.NextCommand(game, prompt);
                await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Next(prompts);
            }
            return prompt;
        }

        static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
            prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }
}
