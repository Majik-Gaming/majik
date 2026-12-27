using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DestroyThenExileUntilInAGameTests
{
    [Fact]
    public async Task AQueuedSpellForkOffersTheNewObjectsOwnControllerTheirOwnDecision()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Mind Stone");
        var hit = OnTop(game, game.Bob, "Hill Giant");
        await ScenarioKit.Cast(game, game.Alice, Flourish, "2R", target);
        var fork = SandboxGame.From(game.Players, new GameRandom(108), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(false);
            return script;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

        fork.State.IsComplete.Should().BeTrue();
        var forkHit = fork.State.CardMap[hit.InstanceId];
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        forkHit.Zone.Should().Be(ZoneType.Exile);
        hit.Zone.Should().Be(ZoneType.Library);

        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Bob).QueueYesNo(true);
        await game.ResolveAsync();

        hit.Zone.Should().Be(ZoneType.Battlefield);
        forkHit.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task AReplayedOfferKeepsItsSeatAndObjectAndCanBeAcceptedDeclinedOrAbandoned()
    {
        const int seed = 108;
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: [Flourish], Battlefield: ["Mountain", "Mountain", "Mountain"]),
            new Seat(Battlefield: ["Mind Stone"], Library: Enumerable.Repeat("Hill Giant", 12).ToArray(), Wastes: 0),
            new Seat(), new Seat());

        static bool IsOffer(PromptDto prompt) => prompt.YesNoView?.Question == "Cast Hill Giant without paying its mana cost?";

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, Flourish);
        var target = table.In(table.Bob, ZoneType.Battlefield, "Mind Stone");
        table.TargetOrder.Enqueue(target.InstanceId);
        GameSnapshot? saved = null;
        PromptDto? observed = null;
        ObjectRef exiled = default;
        table.Observe = prompt =>
        {
            table.YesNoAnswer = IsOffer(prompt);
            if (!IsOffer(prompt)) return;
            Assert.Equal(live.Bob.Id, prompt.PlayerId);
            var hit = Assert.IsAssignableFrom<Card>(Assert.Single(live.Bob.Zones.Exile.CardsView));
            hit.MayLookAtFaceDownExile(live.Seats[2]).Should().BeTrue();
            exiled = hit.Ref;
            observed = prompt;
            saved = live.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));
        table.Problems.Should().BeEmpty();
        Assert.NotNull(saved);
        Assert.Contains(live.Bob.Zones.Battlefield.CardsView, card => card.Name == "Hill Giant");
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;

        string? acceptedFingerprint = null;
        (string, ZoneType, ZoneType, ObjectRef?)[]? acceptedMoves = null;
        foreach (var response in new bool?[] { true, true, false, null })
        {
            var channel = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var moves = new List<(string, ZoneType, ZoneType, ObjectRef?)>();
            using var branch = await GameFacade.FromSnapshot(snapshot, () => Position().Facade, facade =>
            {
                facade.SubscribePrompts(prompt => channel.Writer.TryWrite(prompt));
                facade.EventBus.Subscribe<CardMovedEvent>(move =>
                    moves.Add((move.Card.Name, move.FromZone, move.ToZone, (move.Card as Card)?.Ref)));
            }).WaitAsync(HangGuard.Bound);
            var hit = Assert.IsAssignableFrom<Card>(Assert.Single(branch.Bob.Zones.Exile.CardsView));
            hit.Ref.Should().Be(exiled);
            PromptDto offer;
            do { offer = await channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
            while (!IsOffer(offer));
            offer.PlayerId.Should().Be(observed!.PlayerId);
            offer.YesNoView.Should().Be(observed.YesNoView);

            moves.Clear();
            if (response is { } accept)
                await branch.SubmitAsync(new ChooseYesNoCommand(accept) { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            else
                await branch.ConcedeAsync(offer.PlayerId).WaitAsync(HangGuard.Bound);
            PromptDto next;
            do { next = await channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
            while (!next.ExpectedKinds.Contains(nameof(PassPriorityCommand)));

            if (response is true)
            {
                hit.Zone.Should().Be(ZoneType.Stack);
                var fingerprint = StateFingerprint.Of(branch.Seats, branch.LiveStack, branch.Triggers.PendingCount, includeStackIdentity: true);
                if (acceptedFingerprint is null)
                {
                    acceptedFingerprint = fingerprint;
                    acceptedMoves = moves.ToArray();
                }
                else
                {
                    fingerprint.Should().Be(acceptedFingerprint);
                    moves.Should().Equal(acceptedMoves!);
                }
                moves.Should().Contain(move => move.Item1 == "Hill Giant" && move.Item2 == ZoneType.Exile && move.Item3 == ZoneType.Stack);
            }
            else if (response is false)
            {
                hit.Zone.Should().Be(ZoneType.Exile);
                hit.Ref.Should().Be(exiled);
            }
            else
            {
                branch.Bob.HasLost.Should().BeTrue();
                hit.HasLeftTheGame.Should().BeTrue();
                next.PlayerId.Should().NotBe(branch.Bob.Id);
            }
        }
    }
}
