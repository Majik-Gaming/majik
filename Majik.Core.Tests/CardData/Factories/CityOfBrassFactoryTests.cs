using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "C")]
public sealed class CityOfBrassTests
{
    [Theory]
    [InlineData("W")]
    [InlineData("U")]
    [InlineData("B")]
    [InlineData("R")]
    [InlineData("G")]
    public async Task EachManaColorPaysATap_AndTheDamageWaits(string color)
    {
        using var game = new TestGame(alice: new(Life: 1));
        var you = game.Alice;
        var land = (Permanent)game.Place(you, "City of Brass");
        Assert.True(land.HasType(CardType.Land));
        Assert.False(land.HasSupertype(CardSupertype.Basic));
        Assert.False(land.HasSupertype(CardSupertype.Legendary));
        var modes = land.EffectiveAbilities.OfType<IManaAbility>().ToArray();
        Assert.Equal(5, modes.Length);
        var mana = ManaCost.Parse(color);
        var ability = Assert.Single(modes, mode => mode.ManaGenerated == mana);

        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, ability)));
        Assert.True(land.IsTapped);
        Assert.Equal(1, you.LifeTotal);
        Assert.False(ability.CanActivate());
        await game.ResolveAsync();
        Assert.Equal(0, you.LifeTotal);
    }
}
