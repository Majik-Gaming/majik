using System.Text.Json;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FaceDownExileInAGameTests
{
    [Fact]
    public void ExileQueriesReadCharacteristicsOnlyWhileTheCardsAreFaceUp()
    {
        using var game = new TestGame();
        string[] names = ["Sol Ring", "Air Elemental", "Pacifism", "Opt", "Forest", "Jace Beleren", "Divination",
            "Nameless Inversion", "Invasion of Zendikar"];
        var you = game.Alice;
        var cards = names.Select(name => game.Place(you, name, ZoneType.Hand)).ToArray();
        ObjectFilter[] filters = [.. Enum.GetValues<CardType>().Select(ObjectFilter.Is),
            ObjectFilter.Is(CardSubtype.Elemental), ObjectFilter.Is(CardSupertype.Legendary),
            ObjectFilter.Is(ManaColor.Blue), ObjectFilter.Named("Opt"), ObjectFilter.CardManaValueAtMost(0),
            ObjectFilter.HasKeyword("Flying"), ObjectFilter.PowerAtLeast(4), !ObjectFilter.Is(CardType.Land)];

        foreach (var card in cards) game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile);
        CheckCounts(faceDown: false);
        foreach (var card in cards)
        {
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Hand);
            game.Services.Zones.ExileFaceDown(card, ZoneType.Hand, [you], you);
        }
        CheckCounts(faceDown: true);

        void CheckCounts(bool faceDown)
        {
            var view = LegacyBoard.Capture(game.Game).Compute();
            var live = new LiveScope(null, you, game.Services.Effects);
            var projected = new EffectScope(view, default, you.Ref);
            foreach (var filter in filters)
            {
                var count = Count(filter);
                Assert.True(faceDown ? count == 0 : count > 0, $"{filter}: {count}, face down {faceDown}");
            }
            Assert.Equal(cards.Length, Count(ObjectFilter.Any));
            Assert.Equal(cards.Length, Count(ObjectFilter.OwnedByYou));
            Assert.Equal(cards.Length, Count(ObjectFilter.OwnedByYou | ObjectFilter.Is(CardType.Instant)));
            var landTypes = Quantity.BasicLandTypesAmong(Selector.CardsIn(ZoneType.Exile, ObjectFilter.Any));
            Assert.Equal(faceDown ? 0 : 1, LiveDefinition.Evaluate(landTypes, live));
            Assert.Equal(faceDown ? 0 : 1, landTypes.Evaluate(projected, default));

            int Count(ObjectFilter filter)
            {
                var count = Quantity.Count(Selector.CardsIn(ZoneType.Exile, filter));
                var result = LiveDefinition.Evaluate(count, live);
                Assert.Equal(result, count.Evaluate(projected, default));
                return result;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommanderExiledFaceDownIsStillEligibleToReturn(bool returnToCommand)
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, format: GameFormat.Commander);
        var you = game.Alice;
        var commander = game.CommandersOf(you).Single();
        game.Script(you).QueueYesNo(false);
        game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Library);
        game.Script(you).QueueFromRevealed(commander);
        game.Script(you).QueueYesNo(returnToCommand);
        await ScenarioKit.Cast(game, you, "Watcher for Tomorrow", "1U");
        await game.ResolveAsync();

        Assert.True(game.Game.Commanders.IsCommander(commander));
        Assert.Equal(returnToCommand ? ZoneType.Command : ZoneType.Exile, commander.Zone);
        var count = Quantity.Count(Selector.CardsIn(ZoneType.Exile, new ObjectFilter.IsCommander() & ObjectFilter.OwnedByYou));
        Assert.Equal(returnToCommand ? 0 : 1, LiveDefinition.Evaluate(count, new LiveScope(null, you, game.Services.Effects)));
        Assert.Equal(returnToCommand ? 1 : 0, LiveDefinition.Evaluate(Quantity.YourGreatestCommanderManaValue,
            new LiveScope(null, you, game.Services.Effects)));
    }

    private static void AssertLinkedExile(TestGame game, Card watcher)
    {
        var live = new LiveScope((Permanent)watcher, game.Alice, game.Services.Effects);
        var view = LegacyBoard.Capture(game.Game).Compute();
        var projected = new EffectScope(view, watcher.Ref, game.Alice.Ref);
        var row = view.Board.Find(watcher.Ref)!;
        var any = new ObjectFilter.ExiledWithIt(ObjectFilter.Any);
        var instant = new ObjectFilter.ExiledWithIt(ObjectFilter.Is(CardType.Instant));
        Assert.True(LiveDefinition.Matches(any, live, watcher));
        Assert.True(any.Matches(projected, row, view[watcher.Ref]));
        Assert.False(LiveDefinition.Matches(instant, live, watcher));
        Assert.False(instant.Matches(projected, row, view[watcher.Ref]));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingAndReplayingKeepsEachSeatsViewOfTheHiddenCardAndTheDrake(int seats)
    {
        const int seed = 72832;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var watcher = table.In(table.Alice, ZoneType.Hand, "Watcher for Tomorrow");
        GameSnapshot? saved = null;
        string[]? views = null;
        await table.RunAsync(table.InMain(() => LiveTable.Cast(watcher), () =>
        {
            views = Views(live);
            saved = live.SaveSnapshot();
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(views);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(views, Views(restored));

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Watcher for Tomorrow"], Battlefield: ["Crackling Drake", "Island", "Island"],
                Library: [.. Enumerable.Repeat("Opt", 12)], Wastes: 0);
            var position = seats == 2 ? LiveTable.Create(alice, new Seat())
                : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            position.Seed = seed;
            position.KeepOpeningHands = true;
            return position;
        }

        static string[] Views(GameFacade facade)
        {
            return facade.Seats.Select(viewer =>
            {
                var state = StateSnapshotter.Snapshot(facade.GameId, 1, facade.CurrentPhase, facade.Alice,
                    facade.Seats, facade.LiveStack, viewer);
                var player = state.Players.Single(seat => seat.Id == facade.Alice.Id);
                var drake = Assert.Single(player.Battlefield.Cards, card => card.Name == "Crackling Drake");
                var hidden = Assert.Single(player.Exile.Cards);
                Assert.Equal(0, drake.Power);
                Assert.Equal(viewer == facade.Alice ? "Opt" : null, hidden.FaceDownCard?.Name);
                return JsonSerializer.Serialize(new { drake.Power, Hidden = hidden });
            }).ToArray();
        }
    }
}
