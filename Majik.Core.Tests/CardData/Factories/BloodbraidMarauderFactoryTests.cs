using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>CR 702.85a. Delirium determines whether the spell triggers cascade on cast.</summary>
[Trait("Color", "R")]
public class BloodbraidMarauderFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    private static TriggeredAbility GetCascadeTrigger(Creature c) =>
        c.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Condition is EventTriggerCondition<SpellCastEvent>);

    /// <summary>
    /// Seed <paramref name="owner"/>'s graveyard with cards spanning four
    /// distinct card types so delirium (CR 702.105) is satisfied.
    /// </summary>
    private void SeedDelirium(Player owner)
    {
        var creature = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        var instant = new Instant("Lightning Bolt", "{R}");
        var sorcery = new Sorcery("Cleansing Wildfire", "{R}");
        var artifact = new Artifact("Ornithopter", "{0}");
        foreach (var card in new ICard[] { creature, instant, sorcery, artifact })
        {
            card.SetOwner(owner);
            _game.Place(owner, card, ZoneType.Graveyard);
        }

        Majik.Core.Rules.CardTypeCount.Distinct(owner.Zones.Graveyard.CardsView).Should().Be(4,
            "the graveyard now holds four distinct card types — delirium is on.");
    }

    // ── Identity ─────────────────────────────────────────────────────────

    [Fact]
    public void Identity_NameTypeSubtypesCostBody()
    {
        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodbraid Marauder");

        card.Name.Should().Be("Bloodbraid Marauder");
        card.ManaCost.Should().Be("{1}{R}");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Human).Should().BeTrue();
        card.HasSubtype(CardSubtype.Berserker).Should().BeTrue();

        var creature = card.Should().BeOfType<Creature>().Subject;
        creature.BasePower.Should().Be(3);
        creature.BaseToughness.Should().Be(1);
        creature.ManaCostValue.TotalValue.Should().Be(2);
        creature.Owner.Should().BeSameAs(_alice);
        creature.Controller.Should().BeSameAs(_alice);
    }
    // ── Cascade trigger shape ────────────────────────────────────────────

    [Fact]
    public void HasSingleCascadeTriggeredAbility()
    {
        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodbraid Marauder");

        card.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "Bloodbraid Marauder prints one triggered ability — the "
            + "delirium-gated Cascade.");
    }

    [Fact]
    public void CascadeTrigger_ActiveZones_IncludesStack()
    {
        // Cascade fires while the cascading spell is on the stack.
        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodbraid Marauder");
        var trigger = GetCascadeTrigger(card);

        trigger.ActiveZones.Should().Contain(ZoneType.Stack);
    }

    // ── Delirium gate on cascade ─────────────────────────────────────────

    [Fact]
    public void Cascade_DeliriumOff_TriggerDoesNotMatch()
    {
        // CR 702.105 — with fewer than 4 card types in the graveyard the
        // spell has no cascade; the trigger must NOT match its own cast.
        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodbraid Marauder");
        var trigger = GetCascadeTrigger(card);

        var spell = new Majik.Core.Spells.Spell(card, _alice);
        var cond = (EventTriggerCondition<SpellCastEvent>)trigger.Condition;

        cond.Matches(new SpellCastEvent(spell), trigger).Should().BeFalse(
            "delirium is off (empty graveyard) — the spell has no cascade.");
    }

    [Fact]
    public void Cascade_DeliriumOn_TriggerMatchesOwnCast()
    {
        // CR 702.105 — with 4+ card types in the graveyard the spell has
        // cascade; the trigger matches its own cast.
        SeedDelirium(_alice);

        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodbraid Marauder");
        var trigger = GetCascadeTrigger(card);

        var spell = new Majik.Core.Spells.Spell(card, _alice);
        var cond = (EventTriggerCondition<SpellCastEvent>)trigger.Condition;

        cond.Matches(new SpellCastEvent(spell), trigger).Should().BeTrue(
            "delirium is on (4 card types) — the spell has cascade.");
    }

    [Fact]
    public void Cascade_DeliriumOn_DoesNotMatchOtherSpell()
    {
        SeedDelirium(_alice);

        var card = (Creature)_game.Game.CreateCard(_alice, "Bloodbraid Marauder");
        var trigger = GetCascadeTrigger(card);

        var other = new Sorcery("Other Spell", "{R}");
        other.SetOwner(_alice);
        var otherSpell = new Majik.Core.Spells.Spell(other, _alice);
        var cond = (EventTriggerCondition<SpellCastEvent>)trigger.Condition;

        cond.Matches(new SpellCastEvent(otherSpell), trigger).Should().BeFalse(
            "cascade is keyed to Bloodbraid Marauder's own cast.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CastingMarauderCascadesOnlyWithDelirium(bool delirious)
    {
        if (delirious) SeedDelirium(_alice);
        var hit = _game.Place(_alice, "Ornithopter", ZoneType.Library);
        var marauder = _game.Place(_alice, "Bloodbraid Marauder", ZoneType.Hand);
        _game.Script(_alice).QueueYesNo(true);
        _game.AddMana(_alice, "1R");
        Assert.True(await _game.CastAsync(_alice, marauder));
        await _game.ResolveAsync();
        Assert.Equal(delirious ? ZoneType.Battlefield : ZoneType.Library, hit.Zone);
    }
}
