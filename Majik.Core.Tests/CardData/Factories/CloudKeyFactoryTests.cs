using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Artifact = Majik.Core.Cards.Artifact;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// <see cref="CloudKeyFactory"/>: Cloud Key, {3} artifact. "As this artifact enters, choose artifact,
/// creature, enchantment, instant, or sorcery. Spells you cast of the chosen type cost {1} less to cast."
/// The priced matrix through the facade, control changes and copies is in Majik.Core.Api.Tests.
/// </summary>
public class CloudKeyFactoryTests
{
    [Fact]
    public void CloudKey_Identity_AndHasNoChoiceBeforeItEnters()
    {
        var alice = new Player("Alice", 20);
        var key = (Artifact)NamedCardFactory.Create("Cloud Key", alice);

        key.Name.Should().Be("Cloud Key");
        key.ManaCost.Should().Be("{3}");
        key.HasType(CardType.Artifact).Should().BeTrue();
        key.Owner.Should().BeSameAs(alice);
        CloudKeyFactory.GetChosenType(key).Should().BeNull("the type is chosen as it enters (CR 614.12)");
    }

    // CR 614.12, 607.2d — the five printed types and no other are offered, and the answer is this object's.
    [Fact]
    public async Task EnteringAsksForOneOfTheFivePrintedTypes_AndLeavingForgetsIt()
    {
        using var game = new TestGame();
        var offered = new List<object>();
        game.Script(game.Alice).QueueChoice(options =>
        {
            offered.AddRange(options);
            return [options.Single(o => o is CardType.Instant)];
        });

        var key = (Artifact)await game.EnterAsync(game.Alice, "Cloud Key");

        offered.Should().Equal(CardType.Artifact, CardType.Creature, CardType.Enchantment, CardType.Instant,
            CardType.Sorcery);
        CloudKeyFactory.GetChosenType(key).Should().Be(CardType.Instant);
        game.Leave(key, ZoneType.Graveyard);
        CloudKeyFactory.GetChosenType(key).Should().BeNull("a card in a graveyard is a new object (CR 400.7)");
    }

    // CR 601.2f, 118.7a — two Keys naming different types each discount only their own, and {1} floors at {0}.
    [Fact]
    public async Task TwoKeys_EachDiscountOnlyTheirOwnType_AndNeverBelowZero()
    {
        using var game = new TestGame();
        foreach (var chosen in new[] { CardType.Artifact, CardType.Instant })
        {
            game.Script(game.Alice).QueueChoice(options => [options.Single(o => o is CardType type && type == chosen)]);
            await game.EnterAsync(game.Alice, "Cloud Key");
        }
        game.SetTurn(game.Alice);

        var ring = game.Place(game.Alice, "Sol Ring", ZoneType.Hand);
        (await game.CastAsync(game.Alice, ring)).Should().BeTrue("{1} less {1} is {0}");
        await game.ResolveAsync();

        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        game.AddMana(game.Alice, "1");
        (await game.CastAsync(game.Alice, stone)).Should().BeTrue("one artifact Key, not two reductions");
        game.Alice.ManaPool.Total.Should().Be(0);
    }
}
