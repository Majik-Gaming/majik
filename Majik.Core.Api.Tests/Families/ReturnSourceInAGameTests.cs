using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Abilities;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every line of the Auras that can return themselves to hand, on the card a player's deck builds: cast onto a
/// creature (CR 303.4a, 702.5a), the printed change on it alone, and the Aura back in hand with the change gone
/// (CR 400.3, 611.3a).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ReturnSourceInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Cage of Hands", 1)]
    [Validates("Cage of Hands", 2)]
    public async Task CageOfHands_StopsItsCreature_UntilItReturns(int seats)
    {
        using var game = NewGame("Cage of Hands", seats);
        var (aura, bearer, other) = await Enchant(game, "2W");
        var challenger = Creature(game, game.Alice);
        Assert.False(BlockLegality.CanAttack(bearer, out _));
        Assert.False(BlockLegality.CanBlock(bearer, challenger, out _));
        Assert.True(BlockLegality.CanAttack(other, out _));

        await Return(game, aura, "1W");

        Assert.True(BlockLegality.CanAttack(bearer, out _));
        Assert.True(BlockLegality.CanBlock(bearer, challenger, out _));
    }

    [Theory]
    [InlineData("Conviction", "1W", "W", 3, 5, null, 2)]
    [InlineData("Conviction", "1W", "W", 3, 5, null, 4)]
    [InlineData("Shimmering Wings", "U", "U", 2, 2, "Flying", 2)]
    [InlineData("Shimmering Wings", "U", "U", 2, 2, "Flying", 4)]
    [InlineData("Viscerid Armor", "1U", "1U", 3, 3, null, 2)]
    [InlineData("Viscerid Armor", "1U", "1U", 3, 3, null, 4)]
    [InlineData("Whip Silk", "G", "G", 2, 2, "Reach", 2)]
    [InlineData("Whip Silk", "G", "G", 2, 2, "Reach", 4)]
    [InlineData("Wingspan Stride", "U", "2U", 3, 3, "Flying", 2)]
    [InlineData("Wingspan Stride", "U", "2U", 3, 3, "Flying", 4)]
    [Validates("Conviction", 1)]
    [Validates("Shimmering Wings", 1)]
    [Validates("Viscerid Armor", 1)]
    [Validates("Whip Silk", 1)]
    [Validates("Wingspan Stride", 1)]
    public async Task TheAura_ChangesItsCreature_UntilItReturns(string name, string cost, string returnCost, int power,
        int toughness, string? keyword, int seats)
    {
        using var game = NewGame(name, seats);
        var (aura, bearer, other) = await Enchant(game, cost);
        Assert.Equal((power, toughness), (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()));
        if (keyword is not null) Assert.True(bearer.HasEffectiveKeyword(keyword));
        Assert.Equal((2, 2), (other.GetEffectivePower(), other.GetEffectiveToughness()));

        await Return(game, aura, returnCost);

        Assert.Equal((2, 2), (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()));
        if (keyword is not null) Assert.False(bearer.HasEffectiveKeyword(keyword));
    }

    private static TestGame NewGame(string aura, int seats) =>
        new(alice: new(Deck: [aura]), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);

    private static Permanent Creature(TestGame game, Majik.Core.Players.Player player)
    {
        var creature = (Permanent)game.Place(player, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }

    private static async Task<(Permanent Aura, Permanent Bearer, Permanent Other)> Enchant(TestGame game, string cost)
    {
        var aura = (Permanent)Assert.Single(game.Alice.Zones.Library.GetCards());
        Assert.True(CardImplementation.IsPlayable(aura, out var refusal), refusal);
        game.Services.Zones.MoveCard(aura, ZoneType.Library, ZoneType.Hand);
        var bearer = Creature(game, game.Players[^1]);
        var other = Creature(game, game.Alice);
        game.AddMana(game.Alice, cost);
        Assert.True(await game.CastAsync(game.Alice, aura, bearer));
        await game.ResolveAsync();
        Assert.Same(bearer, aura.AttachedTo);
        return (aura, bearer, other);
    }

    private static async Task Return(TestGame game, Permanent aura, string cost)
    {
        game.AddMana(game.Alice, cost);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Contains(aura, game.Alice.Zones.Hand.GetCards());
    }
}
