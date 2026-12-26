using FluentAssertions;
using Majik.Core.Mana;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class SnowSourceLastKnownInAGameTests
{
    [Theory]
    [InlineData("Snow-Covered Forest", true, 2)]
    [InlineData("Snow-Covered Forest", true, 4)]
    [InlineData("Forest", false, 2)]
    [InlineData("Forest", false, 4)]
    public async Task ManaFromAVesuvaThatLeftUsesItsFormerSupertype(string model, bool snow, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var original = game.Place(game.Bob, model);
        var vesuva = game.Place(game.Alice, "Vesuva", ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(original);
        game.Script(game.Alice).QueueYesNo(true);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(vesuva))).Should().BeTrue();
        var former = vesuva.Ref;

        game.SetTurn(game.Bob);
        var removal = game.Place(game.Bob, "Stone Rain", ZoneType.Hand);
        game.AddMana(game.Bob, "2R");
        (await game.CastAsync(game.Bob, removal, vesuva)).Should().BeTrue();
        await game.ResolveAsync();
        vesuva.Zone.Should().Be(ZoneType.Graveyard);
        vesuva.Ref.Should().NotBe(former);

        // A resolving ability can add mana after the permanent that made it left (CR 113.7a, 608.2h).
        game.Alice.AddManaToPool(ManaCost.Parse("G"), former, ManaDuration.Step)
            .Should().ContainSingle().Which.Snow.Should().Be(snow);
    }
}
