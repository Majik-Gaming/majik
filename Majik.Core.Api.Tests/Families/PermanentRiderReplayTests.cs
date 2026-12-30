using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PermanentRiderReplayTests
{
    [Fact]
    public async Task AStackedSpellReplaysItsOneChoiceAndBothChanges()
    {
        const int seed = 4761;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, "Burst of Strength");
        var target = Target(live);
        table.PreferTargets.Add(target.InstanceId);
        GameSnapshot? save = null;
        table.Observe = prompt =>
        {
            if (save is not null || live.LiveStack.IsEmpty
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            Assert.True(target.IsTapped);
            Assert.Equal(0, target.Counters.Count(CounterType.PlusOnePlusOne));
            save = live.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.Single(table.Prompts, prompt => prompt.TargetsView is not null);
        AssertResolved(live);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(save)))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        Assert.False(replay.LiveStack.IsEmpty);
        Assert.Equal(target.InstanceId, Target(replay).InstanceId);
        Assert.True(Target(replay).IsTapped);
        var prompt = await Read();
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        while (!replay.LiveStack.IsEmpty)
        {
            Assert.Contains(nameof(PassPriorityCommand), prompt.ExpectedKinds);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Read();
        }

        AssertResolved(replay);

        Task<PromptDto> Read() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    private static LiveTable Position()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Burst of Strength"], Battlefield: ["Forest"]),
            new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]), new Seat());
        table.KeepOpeningHands = true;
        Target(table.Facade).Tap();
        return table;
    }

    private static Permanent Target(GameFacade game) =>
        (Permanent)game.Bob.Zones.Battlefield.GetCards().Single(card => card.Name == "Grizzly Bears");

    private static void AssertResolved(GameFacade game)
    {
        var target = Target(game);
        var bystander = (Permanent)game.Bob.Zones.Battlefield.GetCards().Single(card => card.Name == "Hill Giant");
        Assert.False(target.IsTapped);
        Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, bystander.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
