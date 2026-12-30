using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "{T}: Add …. [This land] deals N damage to you." for one colour, two colours, any colour and {C} (CR 605.1a,
/// 120.3): the cards are generated from their text, so the line is read by the shared family.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TapForManaAndDamageLinesInAGameTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    [Fact]
    public async Task OneColor_AddsItAndDealsOne()
    {
        using var game = new TestGame();
        var card = Generated(game, "Barbarian Ring");
        var ability = card.Abilities.OfType<ManaAbility>().Should().ContainSingle().Subject;
        var damage = game.Record<DamageDealtEvent>();

        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, ability));

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("R")));
        var dealt = damage.Should().ContainSingle().Subject;
        dealt.SourceCard.Should().BeSameAs(card);
        dealt.TargetPlayer.Should().Be(game.Alice);
        dealt.Amount.Should().Be(1);
        game.Alice.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task ManaSpentInTheMiddleOfACast_StillDealsItsDamage()
    {
        using var game = new TestGame();
        var ring = Generated(game, "Barbarian Ring");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);

        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((19, 17));
        ring.IsTapped.Should().BeTrue();
    }

    // CR 704.5a: the damage is no payment, so the last point of life may go; the player loses at the next check.
    [Fact]
    public async Task AtOneLife_TheSpellIsPaidAndItsCasterLoses()
    {
        using var game = new TestGame();
        Generated(game, "Barbarian Ring");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.Alice.LoseLife(19);

        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        (game.Alice.HasLost, game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((true, 0, 20));
    }

    // CR 120.3, 614, 615: the source is the land, so what changes damage from a source changes this.
    [Theory]
    [InlineData("Furnace of Rath", 2)]
    [InlineData("Solitary Confinement", 0)]
    public async Task TheDamageIsDoubledOrPreventedLikeAnyOther(string other, int dealt)
    {
        using var game = new TestGame();
        var ring = Generated(game, "Barbarian Ring");
        game.Place(game.Alice, other);

        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(
            ring, ring.Abilities.OfType<ManaAbility>().Single()));

        game.Alice.LifeTotal.Should().Be(20 - dealt);
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("R")));
    }

    private static Permanent Generated(TestGame game, string name)
    {
        var generation = DefinitionGenerator.GenerateReplacing(Repo.GetByName(name)!);
        generation.Refusals.Should().BeEmpty();
        return (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(generation.Card!.Definition, game.Alice));
    }
}
