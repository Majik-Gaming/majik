using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>The lines of the mill and surveil activation cards that name other players, at three seats (CR 701.17,
/// 603.3d).</summary>
public sealed class LibraryActivationThreeSeatTests
{
    private static TestGame Game() => new(new TestSeat(Deck: ["Island", "Island", "Island"]),
        new TestSeat(Deck: ["Island", "Island", "Island"]), new TestSeat(Deck: ["Island", "Island", "Island"]));

    [Fact]
    [ThreeSeatProof("Ghoulcaller's Bell", 1, OpponentWordings.EachPlayer)]
    public async Task GhoulcallersBell_EachOfTheThreeMillsACard() => await EachMills("Ghoulcaller's Bell", 1);

    [Fact]
    [ThreeSeatProof("Whetstone", 1, OpponentWordings.EachPlayer)]
    public async Task Whetstone_EachOfTheThreeMillsTwo() => await EachMills("Whetstone", 2);

    [Fact]
    [ThreeSeatProof("Vantress Gargoyle", 4, OpponentWordings.EachPlayer)]
    public async Task VantressGargoyle_EachOfTheThreeMillsACard() => await EachMills("Vantress Gargoyle", 1);

    [Fact]
    [ThreeSeatProof("Grim Bauble", 1, OpponentWordings.AnOpponent)]
    public async Task GrimBauble_ShrinksOnlyTheThirdSeatsCreature()
    {
        using var game = Game();
        var bobs = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var carols = (Creature)game.Place(game.Carol, "Hill Giant");
        game.Script(game.Alice).QueueTargets([carols]);

        game.Enter(game.Alice, "Grim Bauble");
        await game.ResolveAsync();

        (carols.GetEffectivePower(), carols.GetEffectiveToughness()).Should().Be((1, 1));
        (bobs.GetEffectivePower(), bobs.GetEffectiveToughness()).Should().Be((2, 2));
    }

    private static async Task EachMills(string name, int number)
    {
        using var game = Game();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.AddMana(game.Alice, "{3}");

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        game.Players.Should().HaveCount(3);
        foreach (var player in game.Players)
        {
            player.Zones.Graveyard.GetCards().Should().HaveCount(number);
            player.Zones.Library.GetCards().Should().HaveCount(3 - number);
        }
    }
}
