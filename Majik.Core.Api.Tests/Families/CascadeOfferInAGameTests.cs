using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The free cast of a cascade while its question is open: saved, copied from the save, replayed, and the asked
/// player gone (CR 608.2g, 702.85a, 800.4a).</summary>
public sealed class CascadeOfferInAGameTests
{
    private const int Seed = 348707829;
    private const string Elf = "Bloodbraid Elf";
    private const string Bears = "Grizzly Bears";

    private static GameFacade Position(int seats)
    {
        var caster = new Seat(Hand: [Elf], Battlefield: ["Mountain", "Forest", "Mountain", "Forest"],
            Library: [Bears, Bears, Bears, Bears, Bears, Bears]);
        return (seats == 2 ? LiveTable.Create(caster, new Seat())
            : LiveTable.Create(caster, new Seat(), new Seat(), new Seat())).Facade;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveCopyAndReplayAtTheFreeCastOffer(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await ToOffer(live, prompts);

        var copyPrompts = Channel.CreateUnbounded<PromptDto>();
        using var copy = await Restore(live, copyPrompts);
        var copyOffer = await Current(copyPrompts);
        Assert.Equal(offer.YesNoView, copyOffer.YesNoView);

        var childPrompts = Channel.CreateUnbounded<PromptDto>();
        using var child = await Restore(copy, childPrompts);
        var cast = await Answer(child, childPrompts, await Current(childPrompts), cast: true);

        await Answer(copy, copyPrompts, copyOffer, cast: false);
        Assert.Equal(cast, await Answer(live, prompts, offer, cast: true));

        Task<GameFacade> Restore(GameFacade source, Channel<PromptDto> channel)
        {
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(source.SaveSnapshot()))!;
            return GameFacade.FromSnapshot(saved, () => Position(seats),
                facade => facade.SubscribePrompts(prompt => channel.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        }
    }

    // CR 800.4a. The caster leaves with everything they own; the others play on.
    [Fact]
    public async Task ThePlayerAskedLeavesAndTheOthersPlayOn()
    {
        using var game = Position(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await ToOffer(game, prompts);
        var exiled = game.Alice.Zones.Exile.CardsView.ToArray();
        Assert.Contains(exiled, card => card.Name == Bears);

        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);

        Assert.True(game.Alice.HasLost);
        Assert.NotEqual(game.Alice.Id, next.PlayerId);
        Assert.True(game.LiveStack.IsEmpty);
        Assert.DoesNotContain(game.Seats.Skip(1), seat => seat.HasLost);
        Assert.DoesNotContain(game.Seats.SelectMany(seat => seat.Zones.Battlefield.CardsView), card => card.Name == Bears);
    }

    // CR 401.4, 702.85a. What the other seats and a spectator are sent is the same whichever way the cards went back.
    [Fact]
    public async Task TheOrderAtTheBottomIsToldToNobody()
    {
        using var game = Position(4);
        var sent = new List<string>();
        using var events = game.SubscribeEnvelopes(envelope =>
        {
            lock (sent)
            {
                sent.Add(JsonSerializer.Serialize(envelope.Spectator ?? envelope.Public));
                foreach (var seat in game.Seats)
                    sent.Add(JsonSerializer.Serialize(envelope.PerPlayer?.GetValueOrDefault(seat.Id) ?? envelope.Public));
            }
        });
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var offer = await ToOffer(game, prompts);
        var exiled = game.Alice.Zones.Exile.CardsView.Select(card => card.InstanceId).ToArray();
        lock (sent) sent.Clear();
        await Answer(game, prompts, offer, cast: false);

        var bottom = game.Alice.Zones.Library.CardsView.TakeLast(exiled.Length).Select(card => card.InstanceId).ToArray();
        Assert.True(exiled.Length > 3, "the seed exiles several cards");
        Assert.Equal(exiled.Order(), bottom.Order());
        Assert.NotEqual(exiled, bottom);
        lock (sent)
        {
            foreach (var text in sent)
            {
                var named = bottom.Where(id => text.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))
                    .OrderBy(id => text.IndexOf(id.ToString(), StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.True(named.Length < 3 || !named.SequenceEqual(bottom), text);
            }
        }
    }

    private static GameCommand Plain(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);

    private static async Task<PromptDto> ToOffer(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.YesNoView is null)
        {
            var elf = game.Alice.Zones.Hand.CardsView.FirstOrDefault(card => card.Name == Elf);
            var command = elf is not null && prompt.PlayerId == game.Alice.Id && game.CurrentPhase == StepStateType.PreCombatMain
                && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand))
                    ? LiveTable.Cast(elf) : Plain(game, prompt);
            Assert.NotEqual(StepStateType.DeclareBlockers, game.CurrentPhase);
            prompt = await Submit(game, prompts, prompt, command);
        }
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        Assert.Equal(Bears, prompt.YesNoView.SourceCardName);
        return prompt;
    }

    private static async Task<string> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, bool cast)
    {
        var next = await Submit(game, prompts, offer, new ChooseYesNoCommand(cast));
        while (!game.LiveStack.IsEmpty)
            next = await Submit(game, prompts, next, Plain(game, next));
        Assert.Empty(game.Alice.Zones.Exile.CardsView);
        Assert.Equal(cast ? 1 : 0, game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == Bears));
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, card => card.Name == Elf);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> prompts)
    {
        var current = await Next(prompts);
        while (prompts.Reader.TryRead(out var newer)) current = newer;
        return current;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Submit(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
