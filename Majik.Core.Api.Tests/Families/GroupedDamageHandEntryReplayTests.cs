using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GroupedDamageHandEntryReplayTests
{
    private const int Seed = 349453202;
    private const string Scourge = GroupedDamageHandEntryInAGameTests.Scourge;
    private const string AtCap = "Craw Wurm";
    private const string AboveCap = "Verdant Force";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGroupedHitAndItsPrivateChoiceReplayAtFourSeats(bool atChoice)
    {
        static GameFacade Table() => LiveTable.Create(
            new Seat(Hand: [AtCap, AboveCap], Battlefield: [Scourge, "Universal Automaton", "Grizzly Bears"]),
            new Seat(), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        foreach (var seat in live.Seats) live.GetStateFor(seat.Id);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(Seed));

        var defenders = live.Seats;
        var source = OnBattlefield(live, Scourge);
        var second = OnBattlefield(live, "Universal Automaton");
        var other = OnBattlefield(live, "Grizzly Bears");
        var pick = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == AtCap);
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == source.InstanceId) == true
                ? new DeclareAttackersCommand([
                    new(source.InstanceId, defenders[3].Id), new(second.InstanceId, defenders[3].Id),
                    new(other.InstanceId, defenders[1].Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(source.Ref, firing.SourceObject);
        Assert.Equal(6, firing.TriggeringAmount);
        Assert.Same(defenders[3], firing.TriggeringPlayer);
        Assert.Equal(14, defenders[3].LifeTotal);
        Assert.Equal(18, defenders[1].LifeTotal);
        if (atChoice) offer = await UntilChoice(live, prompts, offer);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(saved, Table, facade =>
        {
            foreach (var seat in facade.Seats) facade.GetStateFor(seat.Id);
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        if (!atChoice)
        {
            var reconstructed = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            Assert.Equal((firing.Id, firing.SourceObject, firing.TriggeringAmount, firing.TriggeringPlayer!.Id),
                (reconstructed.Id, reconstructed.SourceObject, reconstructed.TriggeringAmount, reconstructed.TriggeringPlayer!.Id));
            offer = await UntilChoice(live, prompts, offer);
            restored = await UntilChoice(replay, replayPrompts, restored);
        }

        Assert.Equal(await Choose(live, prompts, offer), await Choose(replay, replayPrompts, restored));

        async Task<string> Choose(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            Assert.Equal(facade.Alice.Id, prompt.PlayerId);
            Assert.Equal(0, prompt.ChoiceView!.Min);
            Assert.Contains(prompt.ChoiceOptions!, option => option.Id == pick.InstanceId);
            Assert.DoesNotContain(prompt.ChoiceOptions!, option => option.Label == AboveCap);
            foreach (var opponent in facade.Seats.Skip(1))
            {
                var json = JsonSerializer.Serialize(facade.GetStateFor(opponent.Id));
                Assert.DoesNotContain(AtCap, json, StringComparison.Ordinal);
                Assert.DoesNotContain(AboveCap, json, StringComparison.Ordinal);
            }
            await Answer(facade, queue, prompt, new ChoiceCommand(prompt.ChoiceView.Kind, [pick.InstanceId]));
            Assert.Equal(pick.InstanceId, OnBattlefield(facade, AtCap).InstanceId);
            Assert.Contains(facade.Alice.Zones.Hand.CardsView, card => card.Name == AboveCap);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static Card OnBattlefield(GameFacade game, string name) =>
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Card>(), card => card.Name == name);

    private static async Task<PromptDto> UntilChoice(GameFacade game, Channel<PromptDto> prompts, PromptDto offer)
    {
        while (offer.ChoiceView?.Kind != "PickOne")
            offer = await Answer(game, prompts, offer, new PassPriorityCommand());
        return offer;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
