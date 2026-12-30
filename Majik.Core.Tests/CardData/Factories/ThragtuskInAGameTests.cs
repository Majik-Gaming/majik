using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "G")]
public sealed class ThragtuskInAGameTests
{
    // CR 603.10a, 702.26b, 800.4a: its last controller makes the token; a permanent that phases out or leaves with its
    // controller makes none.
    [Fact]
    public async Task ItsLastControllerMakesTheBeast()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var stolen = (Permanent)game.Place(game.Alice, "Thragtusk");
        stolen.ChangeController(game.Bob);
        stolen.SetPhasedStatus(new(game.Bob.Id));
        await game.ResolveAsync();
        Beasts().Should().BeEmpty();
        stolen.SetPhasedStatus(null);

        game.Leave(stolen, ZoneType.Hand);
        await game.ResolveAsync();
        Beasts().Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Bob);

        game.Place(game.Carol, "Thragtusk");
        using (game.Game.EnterScope()) game.Game.Leave(game.Carol, Majik.Core.Game.LeaveReason.Conceded);
        await game.ResolveAsync();
        Beasts().Should().ContainSingle();

        IEnumerable<Creature> Beasts() => game.Players.SelectMany(player => player.Zones.Battlefield.GetCards()).OfType<Creature>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Beast));
    }

    [Theory]
    [InlineData(2, ZoneType.Graveyard)]
    [InlineData(4, ZoneType.Exile)]
    public async Task ItGainsLifeOnEntryAndMakesOneBeastWhenItLeaves(int seats, ZoneType destination)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var life = game.Alice.LifeTotal;
        var thragtusk = Assert.IsType<Creature>(await game.EnterAsync(game.Alice, "Thragtusk"));
        await game.ResolveAsync();

        thragtusk.ManaCost.Should().Be("{4}{G}");
        thragtusk.HasSubtype(CardSubtype.Beast).Should().BeTrue();
        (thragtusk.BasePower, thragtusk.BaseToughness).Should().Be((5, 3));
        thragtusk.Owner.Should().BeSameAs(game.Alice);
        thragtusk.Controller.Should().BeSameAs(game.Alice);
        thragtusk.Abilities.OfType<TriggeredAbility>().Should().HaveCount(2)
            .And.OnlyContain(trigger => trigger.ActiveZones.Contains(ZoneType.Battlefield));
        game.Alice.LifeTotal.Should().Be(life + 5);

        game.Leave(game.Place(game.Bob, "Grizzly Bears"), destination);
        await game.ResolveAsync();
        Beasts().Should().BeEmpty();

        game.Leave(thragtusk, destination);
        await game.ResolveAsync();
        var beast = Beasts().Should().ContainSingle().Which;
        (beast.BasePower, beast.BaseToughness).Should().Be((3, 3));
        beast.Controller.Should().BeSameAs(game.Alice);
        CardColors.GetColors(beast).Should().Equal(ManaColor.Green);

        IEnumerable<Creature> Beasts() => game.Alice.Zones.Battlefield.GetCards().OfType<Creature>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Beast));
    }
}
