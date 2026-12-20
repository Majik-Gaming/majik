using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Definitions;

[Trait("Color", "G")]
public sealed class GarruksUprisingGameTests
{
    private const string Name = "Garruk's Uprising";

    [Fact]
    public void TheGeneratedEnchantmentHasBothDrawTriggers()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, Name);
        card.ManaCost.Should().Be("{2}{G}");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.Controller.Should().BeSameAs(game.Alice);
        card.Owner.Should().BeSameAs(game.Alice);
        var triggers = card.Abilities.OfType<TriggeredAbility>().ToArray();
        triggers.Should().HaveCount(2);
        triggers.Should().OnlyContain(trigger => trigger.ActiveZones.Contains(ZoneType.Battlefield));
        triggers.Should().ContainSingle(trigger => trigger.InterveningIf != null);
    }

    [Fact]
    public void TrampleFollowsTheBattlefieldGrant()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var foe = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = game.Place(game.Alice, Name);

        CombatAbilities.HasTrample(bear).Should().BeTrue();
        CombatAbilities.HasTrample(elf).Should().BeTrue();
        CombatAbilities.HasTrample(foe).Should().BeFalse();
        game.Leave(source, ZoneType.Graveyard);
        CombatAbilities.HasTrample(bear).Should().BeFalse();
    }

    [Theory]
    [InlineData("Hill Giant", false, 0)]
    [InlineData("Craw Wurm", true, 0)]
    [InlineData("Rumbling Baloth", false, 1)]
    public async Task RecurringDrawChecksTheEnteringCreaturesPowerAndController(string name, bool opponent, int draws)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.Place(game.Alice, Name);

        game.Enter(opponent ? game.Bob : game.Alice, name);
        game.Services.Triggers.PendingCount.Should().Be(draws);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(draws);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }
}
