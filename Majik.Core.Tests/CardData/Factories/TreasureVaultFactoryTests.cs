using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "C")]
public class TreasureVaultFactoryTests
{
    [Fact]
    public async Task IsAnArtifactLandThatTapsForColorless()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var land = Assert.IsType<Land>(game.Place(you, "Treasure Vault"));
        land.HasType(CardType.Artifact).Should().BeTrue();
        land.HasSupertype(CardSupertype.Basic).Should().BeFalse();
        land.Owner.Should().BeSameAs(you);
        land.Controller.Should().BeSameAs(you);
        var mana = Assert.Single(land.Abilities.OfType<ManaAbility>());

        (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, mana))).Should().BeTrue();

        you.ManaPool.Total.Should().Be(1);
        land.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task PaysXTwiceAndSacrificesTheLandToCreateXTokens(int x)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var land = Assert.IsType<Land>(game.Place(you, "Treasure Vault"));
        var ability = Assert.Single(land.Abilities.OfType<ActivatedAbility>());
        Assert.Single(ability.Costs.OfType<ManaCostCost>()).Cost.XSymbols.Should().Be(2);
        game.Script(you).QueueX(x);
        if (x > 0) game.AddMana(you, new string('C', 2 * x));

        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        you.ManaPool.Total.Should().Be(0);
        land.Zone.Should().Be(ZoneType.Graveyard);
        you.Zones.Battlefield.CardsView.Should().BeEmpty();
        await game.ResolveAsync();

        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray();
        tokens.Should().HaveCount(x);
        tokens.Should().OnlyContain(token => token.IsToken && token.HasSubtype(CardSubtype.Treasure));
    }
}
