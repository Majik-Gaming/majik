using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Factory shape and the two independent trigger conditions (CR 603.1).</summary>
public class SheoldredTheApocalypseTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Sheoldred_Identity()
    {
        var c = SheoldredTheApocalypseFactory.Create(_alice);

        c.Name.Should().Be("Sheoldred, the Apocalypse");
        c.ManaCost.Should().Be("{2}{B}{B}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue("Sheoldred is Legendary");
        c.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        c.HasSubtype(CardSubtype.Praetor).Should().BeTrue();
        c.BasePower.Should().Be(4);
        c.BaseToughness.Should().Be(5);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Sheoldred_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Sheoldred, the Apocalypse", _alice);

        c.Should().BeOfType<Creature>();
        c.Name.Should().Be("Sheoldred, the Apocalypse");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        c.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        c.HasSubtype(CardSubtype.Praetor).Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Deathtouch (CR 702.2)
    // -----------------------------------------------------------------------

    [Fact]
    public void Sheoldred_HasDeathtouchKeyword()
    {
        var c = SheoldredTheApocalypseFactory.Create(_alice);

        var keywords = c.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword).ToList();
        keywords.Should().Contain("Deathtouch",
            "CR 702.2 — Deathtouch is printed on Sheoldred, the Apocalypse");

        CombatAbilities.HasDeathtouch(c).Should().BeTrue();
    }

    [Fact]
    public void Sheoldred_ControllerAndOpponentDrawsMatchDifferentAbilities()
    {
        var sheoldred = SheoldredTheApocalypseFactory.Create(_alice);
        sheoldred.SetZone(ZoneType.Battlefield);
        var triggers = sheoldred.Abilities.OfType<TriggeredAbility>().ToArray();
        triggers.Should().HaveCount(2);
        triggers.Should().OnlyContain(trigger => trigger.ActiveZones.SetEquals(new[] { ZoneType.Battlefield }));

        var aliceDraw = new CardDrawnEvent(new Card("Swamp", ""), _alice, 1);
        var bobDraw = new CardDrawnEvent(new Card("Swamp", ""), _bob, 1);
        var gain = triggers.Single(trigger => trigger.IsTriggered(aliceDraw));
        var loss = triggers.Single(trigger => trigger.IsTriggered(bobDraw));
        loss.Should().NotBeSameAs(gain);
        loss.TriggeringPlayer.Should().BeSameAs(_bob);
    }
}
