using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>State-based actions for a permanent that became a copy, or stopped being one, on the battlefield (CR 704.5i,
/// 704.5n, 704.5p), with playable cards at two and four seats.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class CopyMadeOnTheBattlefieldInAGameTests
{
    /// <summary>CR 306.5b, 306.5c, 704.5i: The Mycosynth Gardens did not enter as the planeswalker, so it has no loyalty
    /// counters and is put into the graveyard, also when its controller would keep it under the legend rule (CR 704.3, 704.5j).</summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    public async Task GardensThatBecomesAPlaneswalkerHasOnlyTheLoyaltyCountersItHad(int seats, int counters)
    {
        using var game = Table(seats);
        var gardens = Put(game, game.Alice, "The Mycosynth Gardens");
        var coating = Put(game, game.Alice, "Liquimetal Coating");
        var domri = (Permanent)await game.EnterAsync(game.Alice, "Domri, Anarch of Bolas");
        if (counters > 0) using (game.Game.EnterScope()) gardens.Counters.Add(CounterType.Loyalty, counters);
        (await game.ActivateAsync(game.Alice, coating.Abilities.OfType<ActivatedAbility>().Single(), domri)).Should().BeTrue();
        await game.ResolveAsync();

        game.AddMana(game.Alice, "3");
        var copying = gardens.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1);
        game.Script(game.Alice).QueueX(3);
        game.Script(game.Alice).QueueChoice(_ => [gardens]);
        (await game.ActivateAsync(game.Alice, copying, domri)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        gardens.Zone.Should().Be(counters == 0 ? ZoneType.Graveyard : ZoneType.Battlefield);
        domri.Zone.Should().Be(ZoneType.Graveyard, "the legend rule");
        if (counters > 0) gardens.GetEffectiveLoyalty().Should().Be(counters);
    }

    /// <summary>CR 704.5p: Cursed Mirror equips a creature as a copy of an animated Equipment, and comes off when it is
    /// no Equipment again.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CursedMirrorComesOffAsItsCopyOfAnEquipmentEnds(int seats)
    {
        using var game = Table(seats);
        var splitter = Put(game, game.Game.PlayersAsSetUp[seats - 1], "Bonesplitter");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "1UB");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Tezzeret's Touch", ZoneType.Hand), splitter)).Should().BeTrue();
        await game.ResolveAsync();
        splitter.IsEffectivelyCreature().Should().BeTrue();
        var mirror = (Permanent)game.Place(game.Alice, "Cursed Mirror", ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(_ => splitter);
        game.AddMana(game.Alice, "2R");
        (await game.CastAsync(game.Alice, mirror)).Should().BeTrue();
        await game.ResolveAsync();
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, mirror.Abilities.OfType<ActivatedAbility>().Single(), bear)).Should().BeTrue();
        await game.ResolveAsync();
        (mirror.AttachedTo, bear.GetEffectivePower()).Should().Be((bear, 4));

        await game.RunTurnAsync(game.Alice);

        game.Services.Effects.Compute(mirror).Name.Should().Be("Cursed Mirror");
        mirror.AttachedTo.Should().BeNull();
        mirror.Zone.Should().Be(ZoneType.Battlefield);
        bear.GetEffectivePower().Should().Be(2);
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"]);
        var game = seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }
}
