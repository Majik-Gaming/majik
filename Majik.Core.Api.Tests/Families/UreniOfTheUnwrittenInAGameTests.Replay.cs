using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class UreniOfTheUnwrittenInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayRestoresTheFourthSeatsPrivateLookAndItsExactBottomOrder(bool decline)
    {
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: [Ureni], Battlefield: ["Forest", "Forest", "Forest", "Forest", "Forest", "Island", "Mountain"],
                Library: [.. Enumerable.Repeat(Changeling, 20), "Forest", "Island", "Mountain", "Plains"], Wastes: 0)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(OrderSeed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var caster = live.Seats[3];
        var source = Assert.Single(caster.Zones.Hand.CardsView, card => card.Name == Ureni);
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(OrderSeed));
        var prompt = await Next(prompts);
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)))
        {
            var command = prompt.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true
                ? LiveTable.Cast(source)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var look = CheckPrivateLook(live, prompt);
        var checkpoint = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var ninth = caster.Zones.Library.CardsView[8];
        await Assert.ThrowsAsync<InvalidOperationException>(() => live.SubmitAsync(
            new ChooseLibraryPickCommand(ninth.InstanceId) { PlayerId = caster.Id }));
        var result = await Finish(live, prompts, prompt, decline);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(OrderSeed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(checkpoint, Position,
            facade => facade.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var following)) restored = following;
        Assert.Equal(look, CheckPrivateLook(replay, restored));
        var repeatedResult = await Finish(replay, repeated, restored, decline);
        Assert.Equal(result.State, repeatedResult.State);
        Assert.Equal(result.Bottom, repeatedResult.Bottom);
    }

    private static Guid[] CheckPrivateLook(GameFacade game, PromptDto prompt)
    {
        var chooser = game.Seats[3];
        var top = chooser.Zones.Library.CardsView.Take(8).ToArray();
        Assert.Equal(8, top.Length);
        Assert.Equal(chooser.Id, prompt.PlayerId);
        Assert.Equal((0, 1), (prompt.ChoiceView!.Min, prompt.ChoiceView.Max));
        Assert.Null(prompt.SearchedLibraryOf);
        Assert.IsType<TriggeredAbility>(game.LiveStack.CurrentlyResolving);
        var expected = top.Select(card => card.InstanceId).ToArray();
        Assert.Equal(expected, prompt.LibraryView!.Select(card => card.InstanceId));
        Assert.Equal(top.Where(card => CurrentCharacteristics.HasType(card, CardType.Creature) && CurrentCharacteristics.HasSubtype(card, CardSubtype.Dragon))
            .Select(card => card.InstanceId), prompt.Candidates!.Select(card => card.InstanceId));

        foreach (var seat in game.Seats)
            Assert.All(LibraryOf(game.GetStateFor(seat.Id)!, chooser.Id), card => Assert.Equal(Guid.Empty, card.InstanceId));
        Assert.All(LibraryOf(game.GetState()!, chooser.Id), card => Assert.Equal(Guid.Empty, card.InstanceId));
        return expected;
    }

    private static IReadOnlyList<CardSnapshotDto> LibraryOf(GameStateDto state, Guid owner) =>
        state.Players.Single(seat => seat.Id == owner).Library.Cards;

    private static async Task<(string State, Guid[] Bottom)> Finish(
        GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, bool decline)
    {
        var chooser = game.Seats[3];
        var unlooked = chooser.Zones.Library.CardsView.Skip(8).Select(card => card.InstanceId).ToArray();
        var chosen = decline ? null : prompt.Candidates!.FirstOrDefault();
        if (!decline) Assert.NotNull(chosen);
        var looked = prompt.LibraryView!.Where(card => card.InstanceId != chosen?.InstanceId)
            .Select(card => card.InstanceId).ToArray();
        prompt = await Answer(game, prompts, prompt, new ChooseLibraryPickCommand(chosen?.InstanceId));
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        if (chosen is not null) Assert.Contains(chooser.Zones.Battlefield.CardsView, card => card.InstanceId == chosen.InstanceId);

        Assert.Equal(unlooked, chooser.Zones.Library.CardsView.Take(unlooked.Length).Select(card => card.InstanceId));
        var bottom = chooser.Zones.Library.CardsView.Skip(unlooked.Length).Select(card => card.InstanceId).ToArray();
        Assert.Equal(looked.Order(), bottom.Order());
        Assert.All(LibraryOf(game.GetStateFor(chooser.Id)!, chooser.Id), card => Assert.Equal(Guid.Empty, card.InstanceId));
        return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true), bottom);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
