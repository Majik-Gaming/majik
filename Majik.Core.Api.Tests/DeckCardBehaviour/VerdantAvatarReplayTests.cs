using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class VerdantAvatarReplayTests
{
    [Theory]
    [InlineData(false, 25)]
    [InlineData(true, 27)]
    public async Task PriorityReplayRestoresTheLiveAndBlinkedCreatureReferences(bool blink, int finalLife)
    {
        var table = Position();
        using var game = table.Facade;
        var bear = (Permanent)table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        var growth = table.In(table.Alice, ZoneType.Hand, "Giant Growth");
        var shift = table.In(table.Alice, ZoneType.Hand, "Cloudshift");
        table.PreferTargets.Add(bear.InstanceId);
        GameSnapshot? beforePump = null, afterPump = null, afterBlink = null;

        await table.RunAsync(prompt =>
        {
            if (prompt.LegalActions?.CastableCardIds.Contains(bear.InstanceId) == true && beforePump is null)
                return LiveTable.Cast(bear);
            if (game.LiveStack.Top is not TriggeredAbility) return null;
            var firings = game.LiveStack.GetAll().OfType<TriggeredAbility>().ToArray();
            if (growth.Zone == ZoneType.Hand)
            {
                beforePump ??= game.SaveSnapshot();
                return LiveTable.Cast(growth);
            }
            if (shift.Zone == ZoneType.Hand)
            {
                afterPump ??= game.SaveSnapshot();
                return blink ? LiveTable.Cast(shift) : null;
            }
            if (firings.Length == 2) afterBlink ??= game.SaveSnapshot();
            return null;
        });

        Assert.Empty(table.Problems);
        Assert.Equal(finalLife, table.Alice.LifeTotal);
        Assert.Equal(20, table.Bob.LifeTotal);
        var unpumpedPrompts = Channel.CreateUnbounded<PromptDto>();
        using (var restored = await Replay(Assert.IsType<GameSnapshot>(beforePump), unpumpedPrompts))
        {
            var firing = Assert.IsType<TriggeredAbility>(restored.LiveStack.Top);
            var named = Assert.IsType<TriggeringObject>(firing.TriggeringObject);
            Assert.Equal(named.Card.Ref, named.Object);
            Assert.Equal(2, Assert.IsAssignableFrom<Permanent>(named.Card).GetEffectiveToughness());
            await PassUntilResolved(restored, unpumpedPrompts, 22);
        }
        var pumpedPrompts = Channel.CreateUnbounded<PromptDto>();
        using (var restored = await Replay(Assert.IsType<GameSnapshot>(afterPump), pumpedPrompts))
        {
            var firing = Assert.IsType<TriggeredAbility>(restored.LiveStack.Top);
            var named = Assert.IsType<TriggeringObject>(firing.TriggeringObject);
            Assert.Equal(named.Card.Ref, named.Object);
            Assert.Equal(5, Assert.IsAssignableFrom<Permanent>(named.Card).GetEffectiveToughness());
            await PassUntilResolved(restored, pumpedPrompts, 25);
        }
        if (blink)
        {
            var blinkedPrompts = Channel.CreateUnbounded<PromptDto>();
            using var restored = await Replay(Assert.IsType<GameSnapshot>(afterBlink), blinkedPrompts);
            var firings = restored.LiveStack.GetAll().OfType<TriggeredAbility>().Select(a => a.TriggeringObject!).ToArray();
            Assert.Equal(2, firings.Length);
            var old = Assert.Single(firings, a => a.Object != a.Card.Ref);
            var current = Assert.Single(firings, a => a.Object == a.Card.Ref);
            Assert.Same(current.Card, old.Card);
            Assert.Equal(5, restored.Game.LastKnown(old.Object)!.Status.Toughness);
            Assert.Equal(2, Assert.IsAssignableFrom<Permanent>(current.Card).GetEffectiveToughness());
            await PassUntilResolved(restored, blinkedPrompts, 27);
        }

        using var finished = await Replay(game.SaveSnapshot());
        Assert.Equal(finalLife, finished.Alice.LifeTotal);
        Assert.Empty(finished.LiveStack.GetAll());
    }

    private static LiveTable Position()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Grizzly Bears", "Giant Growth", "Cloudshift"],
                Battlefield: [VerdantSunsAvatarInAGameTests.Avatar, "Forest", "Forest", "Forest", "Plains"]),
            new Seat());
        table.KeepOpeningHands = true;
        return table;
    }

    private static Task<GameFacade> Replay(GameSnapshot snapshot, Channel<PromptDto>? prompts = null) =>
        GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
            () => Position().Facade, prompts is null ? null : game => game.SubscribePrompts(p => prompts.Writer.TryWrite(p)))
            .WaitAsync(HangGuard.Bound);

    private static async Task PassUntilResolved(GameFacade game, Channel<PromptDto> prompts, int expectedLife)
    {
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        while (game.LiveStack.Count > 0)
        {
            Assert.Contains(nameof(PassPriorityCommand), current.ExpectedKinds);
            await game.SubmitAsync(new PassPriorityCommand { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(expectedLife, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
    }
}
