using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class SearingBlazeTests
{
    [Fact]
    public void SearingBlaze_IsInstant_AtCostRR()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var card = NamedCardFactory.Create("Searing Blaze", alice);

        card.Should().BeOfType<Instant>();
        card.Name.Should().Be("Searing Blaze");
        card.ManaCost.Should().Be("{R}{R}");
        card.HasType(CardType.Instant).Should().BeTrue();
        card.Owner.Should().BeSameAs(alice);
        card.Controller.Should().BeSameAs(alice);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 3)]
    [InlineData(true, true, 3)]
    public async Task SearingBlazeDealsItsDamageToBothTargets(bool landfall, bool planeswalker, int damage)
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var walker = planeswalker ? (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated") : null;
        var loyalty = walker?.GetEffectiveLoyalty();
        var blaze = game.Place(game.Alice, "Searing Blaze", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        (await game.CastAsync(game.Alice, blaze, (object?)walker ?? game.Bob, wall)).Should().BeTrue();
        blaze.Zone.Should().Be(ZoneType.Stack);

        // Enter under the caster's control after the spell was cast (CR 608.2c).
        game.Enter(landfall ? game.Alice : game.Bob, "Mountain");
        await game.ResolveAsync();

        wall.MarkedDamage.Should().Be(damage);
        game.Bob.LifeTotal.Should().Be(planeswalker ? 20 : 20 - damage);
        if (walker is not null) walker.GetEffectiveLoyalty().Should().Be(loyalty - damage);
    }

    [Fact]
    public void IsLandfallActive_NoTurnStateWired_ReturnsFalse()
    {
        var alice = new Player("Alice", 20);
        var spell = (Card)NamedCardFactory.Create("Searing Blaze", alice);
        new ConditionDef.LandEnteredUnderYourControl().HoldsFor(alice, spell).Should().BeFalse();
    }

    [Fact]
    public void TurnState_Reset_ClearsLandfallTally()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var turn = new TurnState();
        turn.RecordLandEnteredBattlefield(alice);
        turn.LandEnteredThisTurn(alice).Should().BeTrue();

        turn.Reset();
        turn.LandEnteredThisTurn(alice).Should().BeFalse();
        turn.LandsEnteredByController(alice).Should().Be(0);
    }
}
