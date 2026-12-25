using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A game saved while Time Wipe asks which creature to return (CR 608.2d), and replayed.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class OrderedObjectStepsReplayTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavedAtTheChoice_ItIsAskedAgain_AndBothStepsAreDoneOnce(int seats)
    {
        const int seed = 7050;
        GameFacade Position()
        {
            var alice = new Seat(Hand: ["Time Wipe"], Battlefield: ["Savannah Lions", "Thragtusk", "Plains", "Plains", "Plains", "Island", "Island"]);
            var bob = new Seat(Battlefield: ["Grizzly Bears"]);
            return (seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, bob, bob)).Facade;
        }
        static string Print(GameFacade g) => StateFingerprint.Of(g.Seats, g.LiveStack, g.Triggers.PendingCount, includeStackIdentity: true);
        static bool Pick(PromptDto p) => p.ChoiceView?.Kind is { } && p.ChoiceOptions is { Count: 2 } o && o.Any(x => x.Label.Contains("Thragtusk"));

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        async Task<PromptDto> Next(Channel<PromptDto> c) => await c.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        var prompt = await Next(prompts);
        while (!Pick(prompt))
        {
            GameCommand cmd;
            var spell = live.Alice.Zones.Hand.CardsView.FirstOrDefault(c => c.Name == "Time Wipe");
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) cmd = new ChooseManaCommand([]);
            else if (spell is not null && prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true) cmd = LiveTable.Cast(spell);
            else cmd = SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(cmd with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var again = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => again.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(again);
        while (!Pick(restored)) restored = await Next(again);
        restored.PlayerId.Should().Be(live.Alice.Id);
        restored.ChoiceOptions!.Select(o => o.Label).Should().Equal(prompt.ChoiceOptions!.Select(o => o.Label));
        Print(replay).Should().Be(Print(live));

        GameCommand Choose(PromptDto p) => new ChoiceCommand(p.ChoiceView!.Kind, [p.ChoiceOptions!.Single(o => o.Label.Contains("Thragtusk")).Id]) { PlayerId = p.PlayerId };
        await live.SubmitAsync(Choose(prompt)).WaitAsync(HangGuard.Bound);
        await replay.SubmitAsync(Choose(restored)).WaitAsync(HangGuard.Bound);
        await Next(prompts); await Next(again);
        foreach (var g in new[] { live, replay })
        {
            g.Alice.Zones.Hand.CardsView.Select(c => c.Name).Should().Contain("Thragtusk");
            g.Alice.Zones.Graveyard.CardsView.Select(c => c.Name).Should().Contain("Savannah Lions").And.NotContain("Thragtusk");
            g.Seats.Skip(1).Should().OnlyContain(s => s.Zones.Graveyard.CardsView.Any(c => c.Name == "Grizzly Bears"));
        }
        Print(replay).Should().Be(Print(live));
        // Saved after the answer: the choice is in the log and is not asked again.
        var later = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var laterIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var answered = await GameFacade.FromSnapshot(later, Position).WaitAsync(HangGuard.Bound);
        Print(answered).Should().Be(Print(live));
    }
}
