using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FaceDownExileInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DrakeCountsOnlyItsControllersFaceUpInstantsAndSorceries(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Opt", "Forest", "Island", "Mountain"]));
        var you = game.Alice;
        var opponent = game.Players[^1];
        var hidden = (Card)you.Zones.Library.CardsView[1];
        var drake = (Permanent)await ScenarioKit.Cast(game, you, "Crackling Drake", "UURR");
        await game.ResolveAsync();
        Assert.Equal("Island", Assert.Single(you.Zones.Hand.CardsView).Name);
        Assert.True(drake.HasEffectiveKeyword("Flying"));
        Assert.Equal(4, drake.GetEffectiveToughness());
        Assert.Null(CardImplementation.NotProved("Watcher for Tomorrow"));
        AssertDrakePower(0);

        game.Script(you).QueueFromRevealed(hidden);
        var watcher = await ScenarioKit.Cast(game, you, "Watcher for Tomorrow", "1U");
        await game.ResolveAsync();

        Assert.True(hidden.IsExiledFaceDown);
        Assert.True(hidden.MayLookAtFaceDownExile(you));
        AssertDrakePower(0);
        AssertLinkedExile(game, watcher);
        foreach (var viewer in game.Players)
        {
            var state = StateSnapshotter.Snapshot(Guid.Empty, 1, null, you, game.Players, game.Services.Stack, viewer);
            var exile = Assert.Single(state.Players.Single(player => player.Id == you.Id).Exile.Cards);
            Assert.True(exile.IsFaceDown);
            Assert.Empty(exile.Types);
            Assert.Null(exile.ManaValue);
            if (viewer == you) Assert.Equal("Opt", exile.FaceDownCard?.Name);
            else
            {
                Assert.Null(exile.FaceDownCard);
                Assert.NotEqual(hidden.InstanceId, exile.InstanceId);
            }
        }

        var fork = SandboxGame.From(game.Players, new GameRandom(179), _ => new ScriptedAgent(),
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        Assert.True(((Card)fork.State.CardMap[hidden.InstanceId]).IsExiledFaceDown);
        Assert.Equal(0, ((Permanent)fork.State.CardMap[drake.InstanceId]).GetEffectivePower());

        var theirs = game.Place(opponent, "Lightning Bolt", ZoneType.Hand);
        game.Services.Zones.MoveCard(theirs, ZoneType.Hand, ZoneType.Exile);
        AssertDrakePower(0);

        // Watcher's linked instruction puts the original card in hand. Put that same card into exile face up.
        game.Services.Zones.MoveCard(watcher, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, hidden.Zone);
        game.Services.Zones.MoveCard(hidden, ZoneType.Hand, ZoneType.Exile);
        Assert.False(hidden.IsExiledFaceDown);
        AssertDrakePower(1);
        drake.ChangeController(opponent);
        Assert.Equal(1, drake.GetEffectivePower());
        game.Services.Zones.MoveCard(theirs, ZoneType.Exile, ZoneType.Hand);
        Assert.Equal(0, drake.GetEffectivePower());

        void AssertDrakePower(int expected)
        {
            Assert.Equal(expected, drake.GetEffectivePower());
            foreach (var viewer in game.Players)
            {
                var state = StateSnapshotter.Snapshot(Guid.Empty, 1, null, you, game.Players, game.Services.Stack, viewer);
                var battlefield = state.Players.Single(player => player.Id == you.Id).Battlefield.Cards;
                Assert.Equal(expected, Assert.Single(battlefield, card => card.InstanceId == drake.InstanceId).Power);
            }
        }
    }
}
