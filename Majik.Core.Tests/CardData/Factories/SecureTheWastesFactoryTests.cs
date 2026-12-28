using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "W")]
public class SecureTheWastesFactoryTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    public async Task CreatesOneWarriorPerAnnouncedX(int x)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Secure the Wastes", ZoneType.Hand);
        card.HasType(CardType.Instant).Should().BeTrue();
        card.ManaCost.Should().Be("{X}{W}");
        CardColors.GetColors(card).Should().Equal(ManaColor.White);
        card.Owner.Should().BeSameAs(you);
        game.Script(you).QueueX(x);
        game.AddMana(you, x > 0 ? $"{{{x}}}{{W}}" : "W");

        (await game.CastAsync(you, card)).Should().BeTrue();
        await game.ResolveAsync();

        var tokens = you.Zones.Battlefield.CardsView.OfType<Creature>().ToArray();
        tokens.Should().HaveCount(x);
        foreach (var token in tokens)
        {
            token.IsToken.Should().BeTrue();
            token.Name.Should().Be("Warrior Token");
            token.Controller.Should().BeSameAs(you);
            (token.BasePower, token.BaseToughness).Should().Be((1, 1));
            token.HasSubtype(CardSubtype.Warrior).Should().BeTrue();
            CardColors.GetColors(token).Should().Equal(ManaColor.White);
        }
    }
}
