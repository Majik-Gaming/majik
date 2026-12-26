using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class LookAndDistributePromptTests
{
    private const string Name = "Moment of Truth";
    private const int Seed = 7229;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ThePrivateQuestionCanBeSavedReplayedAndForked(int question)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position().Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = live.Alice.Zones.Hand.CardsView.Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var offer = await Next(prompts);
        for (var step = 0; !IsPick(offer) && step < 60; step++)
        {
            var command = spell.Zone == ZoneType.Hand && offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, offer);
            await Submit(live, offer, command);
            offer = await Next(prompts);
        }
        Assert.True(IsPick(offer));
        var top = live.Alice.Zones.Library.CardsView.Take(3).ToArray();
        CheckOffer(0, offer, top);
        var firstPick = offer.Candidates![2].InstanceId;
        if (question == 1)
        {
            await Submit(live, offer, new ChooseLibraryPickCommand(firstPick));
            offer = await Next(prompts);
        }
        CheckOffer(question, offer, top);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(live, offer,
            new ChooseLibraryPickCommand(question == 0 ? null : firstPick)));
        var before = Fingerprint(live);
        foreach (var card in top)
            foreach (var opponent in live.Seats.Skip(1))
                HiddenZoneReveals.GrantsSight(card, opponent).Should().BeFalse();

        var fork = GameStateCloner.Clone(live.Seats, live.LiveStack);
        var nested = GameStateCloner.Clone(fork.Players);
        var forkGame = nested.Players[0].Game!;
        var departure = forkGame.ConcedeWhenNextChecked(nested.Players[2]);
        await forkGame.SettleConcessionsAsync();
        await departure.WaitAsync(HangGuard.Bound);
        nested.Players[2].HasLost.Should().BeTrue();
        fork.Players[2].HasLost.Should().BeFalse();
        Fingerprint(live).Should().Be(before);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); }
        while (!IsPick(restored) || restored.Candidates?.Count != 3 - question);
        CheckOffer(question, restored, top);
        Fingerprint(replay).Should().Be(before);

        foreach (var (game, flow, choice) in new[] { (live, prompts, offer), (replay, replayPrompts, restored) })
        {
            var final = choice;
            if (question == 0)
            {
                await Submit(game, final, new ChooseLibraryPickCommand(firstPick));
                final = await Next(flow);
                CheckOffer(1, final, top);
            }
            var moves = new List<CardMovedEvent>();
            game.EventBus.Subscribe<CardMovedEvent>(moves.Add);
            await Submit(game, final, new ChooseLibraryPickCommand(final.Candidates![0].InstanceId));
            IsPick(await Next(flow)).Should().BeFalse("the sole remaining card is automatically bottomed");

            var fromLibrary = moves.Where(move => move.FromZone == ZoneType.Library).ToArray();
            fromLibrary.Select(move => move.ToZone).Should().Equal(ZoneType.Hand, ZoneType.Graveyard);
            foreach (var viewer in game.Seats.Skip(1).Append(game.Game.Spectator!))
            {
                var hidden = EventPayloadBuilder.Build(fromLibrary[0], viewer, null);
                hidden.GetProperty("hidden").GetBoolean().Should().BeTrue();
                hidden.TryGetProperty("cardName", out _).Should().BeFalse();
                var publicMove = EventPayloadBuilder.Build(fromLibrary[1], viewer, null);
                publicMove.GetProperty("cardName").GetString().Should().Be(top[0].Name);
            }
        }
        Fingerprint(replay).Should().Be(Fingerprint(live));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ConcedingLeavesNoPendingQuestionOrPlacement(int question)
    {
        var table = Position(seats: 3);
        using var facade = table.Facade;
        Task? concession = null;
        var seen = 0;
        var looked = new HashSet<Guid>();
        var moves = new List<CardMovedEvent>();
        facade.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        table.CancelPrompt = prompt =>
        {
            if (!IsPick(prompt)) return false;
            looked.UnionWith(prompt.LibraryView!.Select(card => card.InstanceId));
            if (++seen != question) return false;
            concession = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, Name))));
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Alice.HasLost.Should().BeTrue();
        seen.Should().Be(question);
        moves.Should().NotContain(move => move.FromZone == ZoneType.Library
            && (move.ToZone == ZoneType.Hand || move.ToZone == ZoneType.Graveyard) && looked.Contains(move.ArrivedCard.InstanceId));
        facade.AliceAgent().HasPending.Should().BeFalse();
        facade.LiveStack.GetAll().Should().BeEmpty();
    }

    private static LiveTable Position(int seats = 4)
    {
        var caster = new Seat(Hand: [Name], Battlefield: ["Island", "Island"], Library: ScenarioKit.Library);
        return seats == 3 ? LiveTable.Create(caster, new Seat(), new Seat())
            : LiveTable.Create(caster, new Seat(), new Seat(), new Seat());
    }

    private static bool IsPick(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand));

    private static void CheckOffer(int question, PromptDto prompt, ICard[] top)
    {
        IsPick(prompt).Should().BeTrue();
        prompt.ChoiceView!.Min.Should().Be(1);
        prompt.Label.Should().Contain(question == 0 ? "into your hand" : "into your graveyard");
        prompt.SearchedLibraryOf.Should().BeNull();
        var expected = top.Take(3 - question).Select(card => card.InstanceId);
        prompt.LibraryView!.Select(card => card.InstanceId).Should().Equal(expected);
        prompt.Candidates!.Select(card => card.InstanceId).Should().Equal(expected);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
