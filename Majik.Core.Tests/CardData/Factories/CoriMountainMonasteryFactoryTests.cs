using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "R")]
public class CoriMountainMonasteryFactoryTests
{
    [Theory]
    [InlineData(null, false, true)]
    [InlineData("Plains", false, false)]
    [InlineData("Island", false, false)]
    [InlineData("Plains", true, true)]
    public async Task EntryChecksTheControllersLandTypes(string? basic, bool opponentControlsIt, bool tapped)
    {
        using var game = new TestGame();
        if (basic is not null) game.Place(opponentControlsIt ? game.Bob : game.Alice, basic);

        var land = (Land)await game.EnterAsync(game.Alice, "Cori Mountain Monastery");

        land.HasSupertype(CardSupertype.Basic).Should().BeFalse();
        land.Subtypes.Should().BeEmpty();
        land.IsTapped.Should().Be(tapped);
        land.Abilities.OfType<ManaAbility>().Should().ContainSingle().Which.ManaGenerated.Red.Should().Be(1);
    }

    [Theory]
    [InlineData("Mountain")]
    [InlineData("Lightning Bolt")]
    [InlineData(null)]
    public async Task ThePaidTapAbilityOpensTheWindowForTheTopCard(string? name)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var land = (Land)game.Place(you, "Cori Mountain Monastery");
        var top = name is null ? null : game.Place(you, name, ZoneType.Library);
        var ability = land.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(you, "2R");
        Assert.False(await game.ActivateAsync(you, ability));
        game.AddMana(you, "1");

        Assert.True(await game.ActivateAsync(you, ability));
        Assert.True(land.IsTapped);
        await game.ResolveAsync();

        Assert.True(you.IsInGame);
        if (top is null)
        {
            Assert.Empty(you.Zones.Exile.CardsView);
            return;
        }
        Assert.Equal(ZoneType.Exile, top.Zone);
        Assert.Same(you, top.RuntimeExileCastAllowedCaster);
        Assert.Equal(ExilePlayExpiry.EndOfYourNextTurn, top.RuntimeExilePlayWindow?.Expiry);
    }
}
