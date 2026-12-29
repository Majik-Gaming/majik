using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Abilities;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every line of the Auras that can return themselves to hand, on the card a player's deck builds: cast onto a
/// creature (CR 303.4a, 702.5a), the printed change on it alone, and the Aura back in hand with the change gone
/// (CR 400.3, 611.3a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("the Aura back in hand takes its change off the creature it left")]
public sealed class ReturnSourceInAGameTests
{
    // The Aura's cost, its return cost, and what it makes of a 2/2.
    private static readonly IReadOnlyDictionary<string, (string Cost, string Return, int Power, int Toughness, string? Keyword)>
        Auras = new Dictionary<string, (string, string, int, int, string?)>(StringComparer.Ordinal)
        {
            ["Agoraphobia"] = ("1U", "2U", -3, 2, null),
            ["Conviction"] = ("1W", "W", 3, 5, null),
            ["Mourning"] = ("1B", "B", 0, 2, null),
            ["Shimmering Wings"] = ("U", "U", 2, 2, "Flying"),
            ["Viscerid Armor"] = ("1U", "1U", 3, 3, null),
            ["Whip Silk"] = ("G", "G", 2, 2, "Reach"),
            ["Wingspan Stride"] = ("U", "2U", 3, 3, "Flying"),
        };

    /// <summary>The Auras whose enchant line is played here (see AttachedCombatRestrictionInAGameTests).</summary>
    internal static bool Selects(CardEntity card) => Auras.ContainsKey(card.Name);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Agoraphobia", 2)]
    [InlineData("Agoraphobia", 4)]
    [InlineData("Conviction", 2)]
    [InlineData("Conviction", 4)]
    [InlineData("Mourning", 2)]
    [InlineData("Mourning", 4)]
    [InlineData("Shimmering Wings", 2)]
    [InlineData("Shimmering Wings", 4)]
    [InlineData("Viscerid Armor", 2)]
    [InlineData("Viscerid Armor", 4)]
    [InlineData("Whip Silk", 2)]
    [InlineData("Whip Silk", 4)]
    [InlineData("Wingspan Stride", 2)]
    [InlineData("Wingspan Stride", 4)]
    public async Task TheAura_ChangesItsCreature_UntilItReturns(string name, int seats)
    {
        var (cost, returnCost, power, toughness, keyword) = Auras[name];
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
