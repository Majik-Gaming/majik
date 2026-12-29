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

public sealed class CounterUnlessPaidReplayTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGameSavedAtTheTaxRestoresTheQuestionAndItsOutcome(bool pay)
    {
        const int seed = 360519430;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = NewTable();
        using var live = table.Facade;
        GameSnapshot? saved = null;
        YesNoViewDto? question = null;
        string? pending = null, resolved = null;
        table.YesNoAnswer = pay;
        table.Observe = prompt =>
        {
            if (prompt.YesNoView is { } offer)
            {
                Assert.Equal(table.Alice.Id, prompt.PlayerId);
                Assert.Contains("{1}", offer.Question);
                saved = live.SaveSnapshot();
                question = offer;
                pending = Fingerprint(live);
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved ??= Fingerprint(live);
        };
        var bears = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        var spike = table.In(table.Bob, ZoneType.Hand, "Force Spike");
        await table.RunAsync(table.InMain(() => LiveTable.Cast(bears)),
            _ => spike.Zone == ZoneType.Hand && live.LiveStack.Top is Majik.Core.Spells.ISpell cast && cast.Card == bears
                ? LiveTable.Cast(spike) : null);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(resolved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, () => NewTable().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var next = await Read();
        Assert.Equal(question, next.YesNoView);
        Assert.Equal(pending, Fingerprint(replay));
        await replay.SubmitAsync(new ChooseYesNoCommand(pay) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        next = await Read();
        if (pay)
        {
            Assert.Contains(nameof(ChooseManaCommand), next.ExpectedKinds);
            await replay.SubmitAsync(new ChooseManaCommand([]) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
            next = await Read();
        }
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Equal(resolved, Fingerprint(replay));

        async Task<PromptDto> Read()
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) prompt = later;
            return prompt;
        }
    }

    private static LiveTable NewTable()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Forest", "Forest", "Forest"]),
            new Seat(Hand: ["Force Spike"], Battlefield: ["Island"]), new Seat(), new Seat());
        table.KeepOpeningHands = true;
        return table;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
