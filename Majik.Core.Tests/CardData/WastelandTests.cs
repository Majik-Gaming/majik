using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>"{T}, Sacrifice this land: Destroy target nonbasic land." in a real game (CR 115.1, 602.2b, 701.8a).</summary>
public sealed class WastelandTests
{
    private static ActivatedAbility Destruction(Card wasteland) => wasteland.Abilities.OfType<ActivatedAbility>().Single();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DestroysANonbasicLandOfEitherPlayer_AndSacrificesItself(bool own)
    {
        using var game = new TestGame();
        var wasteland = game.Place(game.Alice, "Wasteland");
        var owner = own ? game.Alice : game.Bob;
        var target = game.Place(owner, "Karakas");

        (await game.ActivateAsync(game.Alice, Destruction(wasteland), target)).Should().BeTrue();
        await game.ResolveAsync();

        owner.Zones.Graveyard.GetCards().Should().Contain(target);
        owner.Zones.Battlefield.GetCards().Should().NotContain(target);
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(wasteland);
        // CR 400.7: in the graveyard it is a new object, which is not tapped.
        ((Permanent)wasteland).IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task CannotTargetABasicLand()
    {
        using var game = new TestGame();
        var wasteland = game.Place(game.Alice, "Wasteland");
        var mountain = game.Place(game.Bob, "Mountain");
        game.Place(game.Bob, "Karakas");

        (await game.ActivateAsync(game.Alice, Destruction(wasteland), mountain)).Should().BeFalse();

        mountain.Zone.Should().Be(ZoneType.Battlefield);
        wasteland.Zone.Should().Be(ZoneType.Battlefield);
    }
}
