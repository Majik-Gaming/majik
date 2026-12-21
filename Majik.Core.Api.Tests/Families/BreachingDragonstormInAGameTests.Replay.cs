using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BreachingDragonstormInAGameTests
{
    [Fact]
    public async Task CancellingTheCastAtTargetsPutsTheExiledCardIntoHand()
    {
        var table = LiveTable.Create(new Seat(Hand: [Breaching],
            Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"],
            Library: Enumerable.Repeat("Lightning Bolt", 12).ToArray(), Wastes: 0), new Seat());
        table.KeepOpeningHands = true;
        using var facade = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, Breaching);
        Card? found = null;
        table.CancelAt = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return false;
            found = Assert.IsAssignableFrom<Card>(Assert.Single(table.Alice.Zones.Exile.CardsView));
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));

        table.Problems.Should().BeEmpty();
        Assert.NotNull(found);
        found.Zone.Should().Be(ZoneType.Hand);
        table.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task AQueuedEntryAbilityCanBeForkedAndAnsweredIndependently()
    {
        using var game = new TestGame();
        var found = PlaceOnTop(game, game.Alice, "Hill Giant");
        var land = PlaceOnTop(game, game.Alice, "Forest");
        await game.EnterAsync(game.Alice, Breaching);
        var fork = SandboxGame.From(game.Players, new GameRandom(348838268), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(false);
            return script;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var copied = fork.State.CardMap[found.InstanceId];

        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        copied.Zone.Should().Be(ZoneType.Hand);
        fork.State.CardMap[land.InstanceId].Zone.Should().Be(ZoneType.Exile);
        found.Zone.Should().Be(ZoneType.Library);

        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        found.Zone.Should().Be(ZoneType.Battlefield);
        land.Zone.Should().Be(ZoneType.Exile);
        copied.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task AReplayAtTheCastOfferRetainsTheExactExiledIncarnationAndAllowsEitherAnswer()
    {
        const int seed = 348838268;
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Hand: [Breaching],
                Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"],
                Library: Enumerable.Repeat("Hill Giant", 12).ToArray(), Wastes: 0), new Seat());
        }

        static bool IsCastOffer(PromptDto prompt) =>
            prompt.YesNoView?.Question == "Cast Hill Giant without paying its mana cost?";

        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, Breaching);
        GameSnapshot? saved = null;
        PromptDto? savedOffer = null;
        Card? found = null;
        ObjectRef exiled = default;
        table.Observe = prompt =>
        {
            if (!IsCastOffer(prompt)) return;
            Assert.Null(saved);
            savedOffer = prompt;
            found = Assert.IsAssignableFrom<Card>(Assert.Single(live.Alice.Zones.Exile.CardsView));
            found.MayLookAtFaceDownExile(live.Bob).Should().BeTrue();
            exiled = found.Ref;
            saved = live.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));
        table.Problems.Should().BeEmpty();
        found.Should().NotBeNull();
        found!.Zone.Should().Be(ZoneType.Battlefield);

        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        foreach (var accept in new[] { true, false })
        {
            var channel = Channel.CreateUnbounded<PromptDto>();
            using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
                facade => facade.SubscribePrompts(offer => channel.Writer.TryWrite(offer))).WaitAsync(HangGuard.Bound);
            var replayed = Assert.IsAssignableFrom<Card>(Assert.Single(restored.Alice.Zones.Exile.CardsView));
            replayed.Ref.Should().Be(exiled);
            PromptDto prompt;
            do { prompt = await channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
            while (!IsCastOffer(prompt));
            prompt.YesNoView.Should().Be(savedOffer!.YesNoView);
            await restored.SubmitAsync(new ChooseYesNoCommand(accept) { PlayerId = prompt.PlayerId })
                .WaitAsync(HangGuard.Bound);
            while (!(await channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound))
                .ExpectedKinds.Contains(nameof(PassPriorityCommand))) { }
            replayed.Zone.Should().Be(accept ? ZoneType.Stack : ZoneType.Hand);
        }
    }
}
