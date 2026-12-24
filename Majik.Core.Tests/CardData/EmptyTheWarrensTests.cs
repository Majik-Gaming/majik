using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Empty the Warrens (Time Spiral, {3}{R}, Sorcery).
///
/// Oracle: "Create two 1/1 red Goblin creature tokens. Storm (When you
/// cast this spell, copy it for each spell cast before it this turn.)"
///
/// Coverage:
/// - Identity (name, type, cost, colour) + NamedCardFactory dispatch.
/// - Structural Storm trigger attached (CR 702.40).
/// - Two 1/1 red Goblin tokens enter on resolution.
/// - The storm copies are proved in real games (<c>StormInAGameTests</c>).
/// </summary>
public class EmptyTheWarrensTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    // ---------------------------------------------------------------
    // Identity / dispatch
    // ---------------------------------------------------------------

    [Fact]
    public void Create_HasSorceryShape_RedFourMana()
    {
        var card = (Sorcery)_game.Game.CreateCard(_alice, "Empty the Warrens");

        card.Name.Should().Be("Empty the Warrens");
        card.HasType(CardType.Sorcery).Should().BeTrue();
        card.ManaCost.Should().Be("{3}{R}");
        card.ManaCostValue.TotalValue.Should().Be(4);
        CardColors.GetColors(card).Should().Contain(ManaColor.Red);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchByName_ReturnsEmptyTheWarrensShape()
    {
        var dispatched = NamedCardFactory.Create("Empty the Warrens", _alice);

        dispatched.Should().BeOfType<Sorcery>();
        dispatched.Name.Should().Be("Empty the Warrens");
        dispatched.HasType(CardType.Sorcery).Should().BeTrue();
        dispatched.ManaCost.Should().Be("{3}{R}");
    }

    // ---------------------------------------------------------------
    // Structural shape — Storm trigger attached
    // ---------------------------------------------------------------

    [Fact]
    public void Card_HasStructuralStormTrigger()
    {
        var card = (Sorcery)_game.Game.CreateCard(_alice, "Empty the Warrens");

        var triggers = card.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1, "Empty the Warrens prints one triggered ability — Storm.");

        var storm = triggers[0];
        storm.Source.Should().BeSameAs(card);
        storm.Controller.Should().BeSameAs(_alice);
        storm.ActiveZones.Should().Contain(ZoneType.Stack,
            "Storm functions on the stack (CR 702.40a).");
        storm.Condition.EventType.Should().Be(typeof(SpellCastEvent));
    }

    [Fact]
    public void StormTrigger_Condition_MatchesOnlyThisCardsSpellCastEvent()
    {
        var card = (Sorcery)_game.Game.CreateCard(_alice, "Empty the Warrens");
        var trigger = card.Abilities.OfType<TriggeredAbility>().Single();

        var other = new Sorcery("Other Spell", "{R}");
        other.SetOwner(_alice);
        var otherSpell = new Majik.Core.Spells.Spell(other, _alice);
        var selfSpell = new Majik.Core.Spells.Spell(card, _alice);

        var cond = trigger.Condition;
        cond.Matches(new SpellCastEvent(selfSpell), trigger).Should().BeTrue();
        cond.Matches(new SpellCastEvent(otherSpell), trigger).Should().BeFalse();
    }

    // ---------------------------------------------------------------
    // Resolution — two 1/1 red Goblin tokens
    // ---------------------------------------------------------------

    [Fact]
    public void BuildResolveEffect_CreatesTwoOneOneRedGoblinTokens()
    {
        var effects = EmptyTheWarrensFactory.BuildResolveEffect(_alice);
        foreach (var e in effects) e.Execute();

        var bf = _alice.Zones.Battlefield.GetCards().OfType<Creature>().ToList();
        bf.Should().HaveCount(2, "Empty the Warrens creates exactly 2 tokens.");

        foreach (var tok in bf)
        {
            tok.Name.Should().Be("Goblin Token");
            tok.BasePower.Should().Be(1);
            tok.BaseToughness.Should().Be(1);
            tok.IsToken.Should().BeTrue();
            tok.Subtypes.Should().Contain(CardSubtype.Goblin);
            CardColors.GetColors(tok).Should().Contain(ManaColor.Red);
            CardColors.GetColors(tok).Should().HaveCount(1,
                "1/1 RED Goblin tokens — single colour stamp.");
            tok.Controller.Should().BeSameAs(_alice);
            tok.Owner.Should().BeSameAs(_alice);
        }
    }

    [Fact]
    public void BuildDefinition_HasNoTargets_ResolvesToTwoTokens()
    {
        var def = EmptyTheWarrensFactory.BuildDefinition(_alice);

        def.TargetRequests.Should().BeEmpty("Empty the Warrens has no printed targets.");
        def.Modes.Should().BeEmpty();
        def.HasVariableX.Should().BeFalse();

        var effects = def.EffectFactory(new ChosenSpellParams(
            ModeIndex: null, X: null,
            Targets: Array.Empty<IReadOnlyList<object>>(),
            Mana: PaymentPlan.Empty));

        foreach (var e in effects) e.Execute();

        _alice.Zones.Battlefield.GetCards().OfType<Creature>()
            .Should().HaveCount(2);
    }
}
