using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PrintedSacrificeInAGameTests
{
    [Fact]
    public async Task AReplayAtThePaymentCanTakeADifferentPermanent()
    {
        const int seed = 73401;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var rite = table.In(table.Alice, ZoneType.Hand, Rite);
        var first = table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var second = table.In(table.Alice, ZoneType.Battlefield, "Ornithopter");
        var target = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(target.InstanceId);
        GameSnapshot? atPayment = null;
        table.ChoiceAnswer = prompt =>
        {
            if (!SacrificePrompt(prompt)) return null;
            Assert.Equal(1, prompt.ChoiceView!.Min);
            Assert.Equal(1, prompt.ChoiceView.Max);
            atPayment = live.SaveSnapshot();
            return new ChoiceCommand(prompt.ChoiceView.Kind, [first.InstanceId]);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(rite)));

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Equal(ZoneType.Exile, target.Zone);

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var resumed = await Replay(Assert.IsType<GameSnapshot>(atPayment), prompts);
        PromptDto payment;
        do
        {
            payment = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        } while (!SacrificePrompt(payment));
        Assert.Equal(1, payment.ChoiceView!.Min);
        Assert.Contains(resumed.Alice.Zones.Battlefield.GetCards(), c => c.InstanceId == first.InstanceId);
        Assert.Contains(resumed.Alice.Zones.Battlefield.GetCards(), c => c.InstanceId == second.InstanceId);
        await resumed.SubmitAsync(new ChoiceCommand(payment.ChoiceView!.Kind, [second.InstanceId])
            { PlayerId = payment.PlayerId }).WaitAsync(HangGuard.Bound);

        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        if (next.ManaPayment is not null)
        {
            await resumed.SubmitAsync(new ChooseManaCommand([]) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
            await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        Assert.Contains(resumed.Alice.Zones.Graveyard.GetCards(), c => c.InstanceId == second.InstanceId);
        Assert.Contains(resumed.Alice.Zones.Battlefield.GetCards(), c => c.InstanceId == first.InstanceId);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);

        using var finished = await Replay(live.SaveSnapshot());
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(finished.Seats, finished.LiveStack, finished.Triggers.PendingCount));

        static bool SacrificePrompt(PromptDto prompt) =>
            prompt.ChoiceView is not null && prompt.Label?.Contains("sacrifice", StringComparison.OrdinalIgnoreCase) == true;

        static LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: [Rite], Battlefield: ["Plains", "Swamp", "Memnite", "Ornithopter"]),
                new Seat(Battlefield: ["Grizzly Bears"]), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            table.Seed = seed;
            return table;
        }

        static async Task<GameFacade> Replay(GameSnapshot saved, Channel<PromptDto>? prompts = null)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
            return await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
                prompts is null ? null : game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt)))
                .WaitAsync(HangGuard.Bound);
        }
    }
}
