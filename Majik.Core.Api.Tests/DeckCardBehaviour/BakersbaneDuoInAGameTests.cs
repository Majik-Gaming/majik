using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class BakersbaneDuoInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FoodAndExpend_ResolveSeparatelyOnTheSameCard(bool fourSeats)
    {
        var addedSeat = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: addedSeat, dave: addedSeat, playersGame: true);
        var duo = (Creature)game.Place(game.Alice, "Bakersbane Duo", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");

        (await game.CastAsync(game.Alice, duo)).Should().BeTrue();
        await game.ResolveAsync();
        (duo.Power, duo.Toughness).Should().Be((2, 2));
        var food = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Should().ContainSingle(p => p.IsToken).Which;
        food.Name.Should().Be(PredefinedToken.Food.TokenName);
        food.Owner.Should().BeSameAs(game.Alice);
        food.Controller.Should().BeSameAs(game.Alice);
        food.IsTapped.Should().BeFalse();

        var firstElf = game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, firstElf)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(3);

        game.AddMana(game.Alice, "2");
        var life = game.Alice.LifeTotal;
        var eat = food.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, eat)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(life + 3);
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(3, "CR 700.14 counts mana spent casting spells");
        (duo.Power, duo.Toughness).Should().Be((2, 2));

        var secondElf = game.Place(game.Alice, "Elvish Mystic", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, secondElf)).Should().BeTrue();
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(4);
        (duo.Power, duo.Toughness).Should().Be((2, 2), "the Expend trigger waits for resolution");
        await game.ResolveAsync();
        (duo.Power, duo.Toughness).Should().Be((3, 3));

        await game.RunTurnAsync(game.Alice, turn: 1);
        (duo.Power, duo.Toughness).Should().Be((2, 2), "CR 514.2 ends the effect at cleanup");
    }
}
