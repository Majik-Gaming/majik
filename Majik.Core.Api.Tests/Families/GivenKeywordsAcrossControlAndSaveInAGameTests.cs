using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Keywords given to a group keep up with the creature's controller and with a saved game (CR 113.8, 611.3a).</summary>
public sealed class GivenKeywordsAcrossControlAndSaveInAGameTests
{
    private static int Instances(Permanent permanent, string keyword) =>
        permanent.EffectiveAbilities.OfType<TriggeredAbility>().Count(ability => ability.KeywordName == keyword);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachGiverAddsAProwessAndAStolenCreatureServesItsNewController(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        game.Place(game.Alice, "Bria, Riptide Rogue");
        var sokka = (Permanent)game.Place(game.Alice, "Sokka, Tenacious Tactician");
        Assert.Equal(2, Instances(sokka, "Prowess"));

        game.SetTurn(game.Alice);
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, shock, game.Bob));
        game.Script(game.Alice).QueueTargets([sokka]);
        await game.ResolveAsync();
        Assert.Equal((5, 5), (sokka.GetEffectivePower(), sokka.GetEffectiveToughness()));

        // The Ally made as the triggers resolve joins both groups.
        var ally = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), permanent => permanent.IsToken);
        Assert.Equal(2, Instances(ally, "Prowess"));

        game.Place(game.Bob, "Bria, Riptide Rogue");
        using (game.Game.EnterScope()) ally.ChangeController(game.Bob);
        Assert.Equal(1, Instances(ally, "Prowess"));
        shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        Assert.True(await game.CastAsync(game.Bob, shock, game.Alice));
        game.Script(game.Bob).QueueTargets([ally]);
        await game.ResolveAsync();
        Assert.Equal((2, 2), (ally.GetEffectivePower(), ally.GetEffectiveToughness()));
        Assert.Equal((5, 5), (sokka.GetEffectivePower(), sokka.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ASavedGameGoesOnWithTheGivenWardAndProwessOnTheStack(int seats, bool pay)
    {
        string[] forests = [.. Enumerable.Repeat("Forest", 14)];
        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Shock"],
                Battlefield: ["Bria, Riptide Rogue", "Monastery Swiftspear", "Mountain", "Mountain", "Mountain"], Library: forests, Wastes: 0);
            var bob = new Seat(Battlefield: ["Giant Ankheg", "Siege Mastodon"], Library: forests, Wastes: 0);
            return seats == 4 ? LiveTable.Create(alice, bob, new Seat(Library: forests), new Seat(Library: forests))
                : LiveTable.Create(alice, bob);
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(77));
        var table = Position();
        using var facade = table.Facade;
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, "Siege Mastodon").InstanceId);
        table.KeepOpeningHands = true;
        table.YesNoAnswer = pay;
        GameSnapshot? snapshot = null;
        string? then = null;
        table.Observe = prompt =>
        {
            // Shock, a printed and a given prowess on Swiftspear, Bria's two triggers and the given ward.
            if (snapshot is not null || facade.LiveStack.Count < 6 || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            snapshot = facade.SaveSnapshot();
            then = StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(shock)), maxTurns: seats);
        Assert.Empty(table.Problems);
        Assert.NotNull(snapshot);

        using (DeterministicIdScope.Push(new DeterministicIdSource(77)))
        {
            using var restored = await Restore(snapshot);
            Assert.Equal(then, StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount));
            Assert.Equal(6, restored.LiveStack.Count);
            Assert.Equal(2, Instances(restored.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Single(permanent => permanent.Name == "Monastery Swiftspear"), "Prowess"));
        }

        using (DeterministicIdScope.Push(new DeterministicIdSource(77)))
        {
            using var replayed = await Restore(facade.SaveSnapshot());
            Assert.Equal(StateFingerprint.Of(facade.Seats, facade.LiveStack, 0), StateFingerprint.Of(replayed.Seats, replayed.LiveStack, 0));
        }

        Task<GameFacade> Restore(GameSnapshot saved) => GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!, () => Position().Facade).WaitAsync(HangGuard.Bound);
    }
}
