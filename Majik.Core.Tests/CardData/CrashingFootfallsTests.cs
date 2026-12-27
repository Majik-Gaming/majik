using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class CrashingFootfallsTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void CascadeAtMV4_FindsFirstNonlandWithLesserManaValue()
    {
        // Library setup: Mountain on top (will be bottomed), then Lava Spike
        // (MV 1, eligible). Cascade sees Mountain → not eligible (land);
        // exiles Spike → eligible (MV 1 < 4).
        var mountain = NamedCardFactory.Create("Mountain", _alice);
        var spike = new Sorcery("Lava Spike", "{R}");
        spike.SetOwner(_alice);
        _alice.Zones.Library.AddCard(mountain);
        mountain.SetZone(ZoneType.Library);
        _alice.Zones.Library.AddCard(spike);
        spike.SetZone(ZoneType.Library);

        var captured = CascadeAction.Cascade(_alice, sourceManaValue: 4, willCast: _ => true);

        captured.Should().NotBeNull();
        captured!.Eligible.Should().BeSameAs(spike);
        captured.Exiled.Should().HaveCount(2);
        captured.Bottomed.Should().ContainSingle().Which.Should().BeSameAs(mountain);

        // Spike sitting in exile, ready for the caller to drive a
        // CastFromExileAlternativeCost cast.
        spike.Zone.Should().Be(ZoneType.Exile);
        mountain.Zone.Should().Be(ZoneType.Library);
    }

    [Fact]
    public void CascadeFindingNothing_BottomsAll()
    {
        // Library has only lands + a too-expensive spell. Cascade exiles
        // everything, finds no eligible card, and bottoms them all in random order.
        var m1 = NamedCardFactory.Create("Mountain", _alice);
        var m2 = NamedCardFactory.Create("Forest", _alice);
        var heavy = new Sorcery("Big Spell", "{5}");
        heavy.SetOwner(_alice);

        foreach (var c in new ICard[] { m1, m2, heavy })
        {
            _alice.Zones.Library.AddCard(c);
            c.SetZone(ZoneType.Library);
        }

        var captured = CascadeAction.Cascade(_alice, sourceManaValue: 4);

        captured.Should().NotBeNull();
        captured!.Eligible.Should().BeNull();
        captured.Exiled.Should().HaveCount(3);
        captured.Bottomed.Should().HaveCount(3);
        _alice.Zones.Library.Count.Should().Be(3);
        _alice.Zones.Exile.Count.Should().Be(0);
    }

    [Fact]
    public void CascadeTrigger_Condition_MatchesOnlyThisCardsSpellCastEvent()
    {
        // Sanity — a cascade trigger is keyed on its own card's SpellCastEvent
        // (not on any cast of any spell, which would be a Snapcaster-shaped
        // bug). Violent Outburst is the cascade card Footfalls decks use.
        var card = ViolentOutburstFactory.Create(_alice);
        var trigger = card.Abilities.OfType<TriggeredAbility>().Single();
        trigger.Condition.Should().BeOfType<EventTriggerCondition<SpellCastEvent>>();

        var other = new Sorcery("Other Spell", "{R}");
        other.SetOwner(_alice);
        var otherSpell = new Majik.Core.Spells.Spell(other, _alice);

        var selfSpell = new Majik.Core.Spells.Spell(card, _alice);

        // The condition should match for `card` but not for an unrelated
        // SpellCastEvent.
        var cond = (EventTriggerCondition<SpellCastEvent>)trigger.Condition;
        cond.Matches(new SpellCastEvent(selfSpell), trigger).Should().BeTrue();
        cond.Matches(new SpellCastEvent(otherSpell), trigger).Should().BeFalse();
    }
}
