using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class KrenkoMobBossTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    public async Task CountsOnlyGoblinsControlledByTheActivator(int otherGoblins, bool opponentHasGoblin)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var krenko = Assert.IsType<Creature>(game.Place(you, "Krenko, Mob Boss"));
        krenko.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        krenko.HasSubtype(CardSubtype.Goblin).Should().BeTrue();
        krenko.HasSubtype(CardSubtype.Warrior).Should().BeTrue();
        (krenko.BasePower, krenko.BaseToughness).Should().Be((3, 3));
        krenko.ManaCost.Should().Be("{2}{R}{R}");
        krenko.Owner.Should().BeSameAs(you);
        krenko.ClearSummoningSickness();

        for (var i = 0; i < otherGoblins; i++) game.Place(you, "Mogg Fanatic");
        if (opponentHasGoblin) game.Place(game.Bob, "Mogg Fanatic");
        var ability = Assert.Single(krenko.Abilities.OfType<ActivatedAbility>());
        ability.Costs.OfType<ManaCostCost>().Should().BeEmpty();
        Assert.Single(ability.Costs.OfType<AdditionalCost>()).CostType.Should().Be(AdditionalCostType.Tap);

        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        await game.ResolveAsync();

        var tokens = you.Zones.Battlefield.CardsView.OfType<Creature>().Where(card => card.IsToken).ToArray();
        tokens.Should().HaveCount(1 + otherGoblins);
        foreach (var token in tokens)
        {
            token.Name.Should().Be("Goblin Token");
            token.HasSubtype(CardSubtype.Goblin).Should().BeTrue();
            (token.BasePower, token.BaseToughness).Should().Be((1, 1));
            CardColors.GetColors(token).Should().Equal(ManaColor.Red);
        }
    }
}
