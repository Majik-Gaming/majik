using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TemporaryCreatureEntryCopyReplayTests
{
    private const int Seed = 5223;

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ReplayRestoresBothTheEntryChoiceAndTheAnnouncedCopyBeforeCleanup(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats);
        using var live = table.Facade;
        var mirror = (Permanent)table.In(table.Alice, ZoneType.Hand, TemporaryCreatureEntryCopyInAGameTests.Mirror);
        GameSnapshot? choice = null, priority = null;
        ObjectRef? entered = null;

        table.ChoiceAnswer = prompt =>
        {
            if (prompt.Label?.EndsWith("choose what to enter as a copy of", StringComparison.Ordinal) != true) return null;
            var offered = Offered(prompt);
            Assert.Equal(0, prompt.ChoiceView!.Min);
            Assert.Equal(1, prompt.ChoiceView.Max);
            choice = live.SaveSnapshot();
            return new ChoiceCommand(prompt.ChoiceView.Kind, [offered]);
        };
        await table.RunAsync(prompt =>
        {
            if (mirror.Zone == ZoneType.Battlefield && priority is null)
            {
                AssertCopy(live, mirror);
                entered = mirror.Ref;
                priority = live.SaveSnapshot();
            }
            return prompt.LegalActions?.CastableCardIds.Contains(mirror.InstanceId) == true ? LiveTable.Cast(mirror) : null;
        });

        Assert.Empty(table.Problems);
        AssertPrinted(live, mirror);
        Assert.Equal(entered, mirror.Ref);

        var copiedPrompts = Channel.CreateUnbounded<PromptDto>();
        using (var restored = await Replay(Assert.IsType<GameSnapshot>(choice), seats, copiedPrompts))
        {
            var pending = await Current(copiedPrompts);
            Assert.Equal(restored.Alice.Id, pending.PlayerId);
            var offered = Offered(pending);
            Assert.Equal(0, pending.ChoiceView!.Min);
            await restored.SubmitAsync(new ChoiceCommand(pending.ChoiceView.Kind, [offered])
                { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
            await Current(copiedPrompts);
            var replayed = BattlefieldMirror(restored, mirror.InstanceId);
            AssertCopy(restored, replayed);
            Assert.Equal(entered, replayed.Ref);
        }

        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using (var restored = await Replay(Assert.IsType<GameSnapshot>(priority), seats, restoredPrompts))
        {
            var pending = await Current(restoredPrompts);
            Assert.Null(pending.ChoiceView);
            var replayed = BattlefieldMirror(restored, mirror.InstanceId);
            AssertCopy(restored, replayed);
            Assert.Equal(entered, replayed.Ref);
            Assert.Single(restored.SaveSnapshot().Log, action => action.Command is ChoiceCommand);
        }

        using var finished = await Replay(live.SaveSnapshot(), seats);
        var expired = BattlefieldMirror(finished, mirror.InstanceId);
        AssertPrinted(finished, expired);
        Assert.Equal(entered, expired.Ref);
    }

    private static LiveTable Position(int seats)
    {
        var caster = new Seat(Hand: [TemporaryCreatureEntryCopyInAGameTests.Mirror],
            Battlefield: ["Mountain", "Wastes", "Wastes"]);
        var creature = new Seat(Battlefield: ["Llanowar Elves"]);
        var table = seats == 4 ? LiveTable.Create(caster, new Seat(), new Seat(), creature)
            : LiveTable.Create(caster, new Seat(), creature);
        table.KeepOpeningHands = true;
        return table;
    }

    private static async Task<GameFacade> Replay(GameSnapshot saved, int seats, Channel<PromptDto>? prompts = null)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!,
            () => Position(seats).Facade, prompts is null ? null : game => game.SubscribePrompts(p => prompts.Writer.TryWrite(p)))
            .WaitAsync(HangGuard.Bound);
    }

    private static Guid Offered(PromptDto prompt)
    {
        var (id, name) = Assert.Single(prompt.ChoiceOptions?.Select(choice => (choice.Id, choice.Label))
            ?? prompt.Candidates!.Select(card => (card.InstanceId, card.Name)));
        Assert.Equal("Llanowar Elves", name);
        return id;
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> prompts)
    {
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        return prompt;
    }

    private static Permanent BattlefieldMirror(GameFacade game, Guid id) =>
        Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.InstanceId == id));

    private static void AssertCopy(GameFacade game, Permanent mirror)
    {
        var actual = game.Game.Services.Effects.Compute(mirror);
        Assert.Equal("Llanowar Elves", actual.Name);
        Assert.Contains(CardType.Creature, actual.Types);
        Assert.True(mirror.HasEffectiveKeyword("Haste"));
    }

    private static void AssertPrinted(GameFacade game, Permanent mirror)
    {
        var actual = game.Game.Services.Effects.Compute(mirror);
        Assert.Equal(TemporaryCreatureEntryCopyInAGameTests.Mirror, actual.Name);
        Assert.Equal(CardType.Artifact, Assert.Single(actual.Types));
        Assert.False(mirror.HasEffectiveKeyword("Haste"));
    }
}
