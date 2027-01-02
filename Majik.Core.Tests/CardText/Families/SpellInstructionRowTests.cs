using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The rows of <see cref="InstructionSpellFamily"/>: each reads its closed set of printed instructions, cites and
/// prints them back, and refuses the wordings one word away.</summary>
[Trait("Category", "Guard")]
public sealed class SpellInstructionRowTests
{
    private static readonly InstructionSpellFamily Family = new();

    private static CardEntity Spell(string text) =>
        Row("Zz Fixture Spell", "Instant", text, cost: "{X}{U}", power: null, toughness: null);

    [Theory]
    [InlineData("gain-life", "You gain 5 life.")]
    [InlineData("gain-life", "Target player gains 5 life.")]
    [InlineData("gain-life", "Each player gains 5 life.")]
    [InlineData("counted", "You gain life equal to target creature's power.")]
    [InlineData("counted", "You gain life equal to target creature's toughness.")]
    [InlineData("draw-discard", "Draw two cards, then discard a card.")]
    [InlineData("draw-discard", "Draw four cards, then discard two cards.")]
    [InlineData("return-to-hand", "Return target creature to its owner's hand.")]
    [InlineData("return-target-spell", "Return target spell to its owner's hand.")]
    [InlineData("return-target-spell", "Return target spell or permanent to its owner's hand.")]
    [InlineData("return-target-spell", "Return target spell or creature to its owner's hand.")]
    [InlineData("return-target-spell", "Return target spell or permanent with mana value 1 or greater to its owner's hand.")]
    [InlineData("return-target-spell", "Return target spell or nonland permanent an opponent controls to its owner's hand.")]
    [InlineData("copy-then-return-spell", "Copy target instant or sorcery spell, then return it to its owner's hand. You may choose new targets for the copy.")]
    [InlineData("return-to-hand", "Return target creature or Vehicle to its owner's hand.")]
    [InlineData("return-to-hand", "Return target nonland permanent to its owner's hand.")]
    [InlineData("return-to-hand", "Return target permanent to its owner's hand.")]
    [InlineData("return-to-hand", "Return target permanent you control to its owner's hand.")]
    [InlineData("return-to-hand", "Return target creature or enchantment an opponent controls to its owner's hand.")]
    [InlineData("return-to-hand", "Return target tapped creature to its owner's hand.")]
    [InlineData("return-to-hand", "Return target enchanted permanent to its owner's hand.")]
    [InlineData("return-to-hand", "Return target artifact to its owner's hand.")]
    [InlineData("return-to-hand", "Return two target creatures to their owners' hands.")]
    [InlineData("return-to-hand", "Return up to two target creatures to their owners' hands.")]
    [InlineData("return-to-hand", "Return up to three target creatures to their owners' hands.")]
    [InlineData("return-group", "Return all attacking creatures to their owner's hand.")]
    [InlineData("return-group", "Return all nonland permanents to their owners' hands.")]
    [InlineData("return-group", "Return all nonland permanents with mana value X or less to their owners' hands.")]
    [InlineData("return-group", "Return all creatures to their owners' hands.")]
    [InlineData("return-group", "Return all green permanents to their owners' hands.")]
    [InlineData("return-group", "Return all nonblue creatures to their owners' hands.")]
    [InlineData("return-group", "Return all creatures you control to their owner's hand.")]
    [InlineData("return-group", "Return all artifacts to their owners' hands.")]
    [InlineData("return-group", "Return all artifacts and enchantments to their owners' hands.")]
    [InlineData("return-group", "Return all artifacts you control to their owner's hand.")]
    [InlineData("return-group", "Return all lands to their owners' hands.")]
    [InlineData("return-group", "Return all permanents to their owners' hands.")]
    [InlineData("tap", "Tap target creature.")]
    [InlineData("tap", "Tap X target creatures.")]
    [InlineData("tap", "Tap up to X target creatures.")]
    [InlineData("tap", "Tap up to two target creatures.")]
    [InlineData("tap", "Tap up to three target creatures.")]
    [InlineData("tap", "Tap up to three target creatures without flying.")]
    [InlineData("tap-group", "Tap all creatures.")]
    [InlineData("tap-group", "Tap all lands target player controls.")]
    [InlineData("prevent-combat-damage", "Prevent all combat damage that would be dealt this turn.")]
    [InlineData("end-turn", "End the turn.")]
    [InlineData("untap-group", "Untap all creatures you control.")]
    [InlineData("untap-group", "Untap all nonland permanents you control.")]
    [InlineData("untap-group", "Untap all artifacts.")]
    [InlineData("untap-group", "Untap all lands you control.")]
    [InlineData("regenerate", "Regenerate target creature.")]
    [InlineData("regenerate", "Regenerate target permanent.")]
    [InlineData("regenerate", "Regenerate each creature you control.")]
    [InlineData("draw-discard", "Draw two cards, then discard two cards at random.")]
    [InlineData("target-draws", "Target player draws a card.")]
    [InlineData("target-draws", "Target player draws three cards.")]
    [InlineData("target-draws", "Target player draws X cards.")]
    [InlineData("opponent-draws", "Target opponent draws a card.")]
    [InlineData("each-draws", "Each player draws two cards.")]
    [InlineData("each-draws", "Each player draws X cards.")]
    [InlineData("you-and-opponent-draw", "You and target opponent each draw three cards.")]
    [InlineData("counted-for-drawer", "Each player draws a card for each creature card in their graveyard.")]
    public void AnInstructionOfARow_IsReadCitedAndPrintedBack(string row, string paragraph)
    {
        var reading = Family.Read(Spell(paragraph), paragraph);

        reading.Should().NotBeNull();
        InstructionSpellFamily.PartitionOf(reading!).Should().Be(row);
        Family.TryRender(reading!).Should().Be(paragraph);
        Family.Uncite(Family.Cite(reading!)).Should().Be(reading);
        Family.DefineSpell(reading!).Should().NotBeNull("the reading has a definition");
    }

    [Theory]
    [InlineData("You gain 0 life.")]
    [InlineData("You gain X life.")]
    [InlineData("Gain 5 life.")]
    [InlineData("Each player gain 5 life.")]
    [InlineData("Draw two cards, then discard your hand.")]
    [InlineData("Draw a card, then you may discard a card.")]
    [InlineData("Draw two cards then discard a card.")]
    [InlineData("Discard a card, then draw a card.")]
    [InlineData("Return target creature to your hand.")]
    [InlineData("Return target creature card to its owner's hand.")]
    [InlineData("Return two target creatures to their owner's hand.")]
    [InlineData("Return X target creatures to their owners' hands.")]
    [InlineData("Return one or more target creatures to their owners' hands.")]
    [InlineData("Return all creatures to your hand.")]
    [InlineData("Return all creatures to their owner's hand.")]
    [InlineData("Return all red creature cards to their owners' hands.")]
    [InlineData("Return all creature cards from your graveyard to your hand.")]
    [InlineData("Return all cards exiled with this artifact to their owners' hands.")]
    [InlineData("Return it to its owner's hand.")]
    [InlineData("Return up to one target creature to its owner's hand.")]
    [InlineData("Return target creature to its owner's hand. Draw a card.")]
    [InlineData("Tap target creature and put a stun counter on it.")]
    [InlineData("Tap X target creature.")]
    [InlineData("Tap all creature cards.")]
    [InlineData("Untap target creature. It gains haste until end of turn.")]
    [InlineData("Prevent all combat damage that would be dealt to them this turn.")]
    [InlineData("Prevent all damage that would be dealt next turn.")]
    [InlineData("Regenerate target creature. You gain 3 life.")]
    [InlineData("Regenerate all creatures.")]
    [InlineData("Each opponent draws a card.")]
    [InlineData("End the combat phase.")]
    [InlineData("If it's a combat phase, you may end the combat phase.")]
    [InlineData("You may end the combat phase.")]
    [InlineData("If it's your turn, you may end the combat phase.")]
    [InlineData("Untap all creatures.")]
    [InlineData("Untap all creatures you control that attacked this turn.")]
    [InlineData("Untap all attacking creatures.")]
    [InlineData("The player whose turn it is may end the turn.")]
    [InlineData("If it's your turn, end the turn.")]
    [InlineData("You may end the turn.")]
    [InlineData("You and target player each draw three cards.")]
    [InlineData("Each player draws a card for each creature card in your graveyard.")]
    [InlineData("Target player draws a card for each basic land type among lands they control.")]
    [InlineData("Each player draws a card for each creature card in their hand.")]
    [InlineData("Target player draws a card and loses 1 life.")]
    public void AWordingOneWordAway_IsReadByNoRow(string paragraph) =>
        Family.Read(Spell(paragraph), paragraph).Should().BeNull();

    [Fact]
    public void Fog_PreventsFromEveryCreature_AndKeepsItsExceptionWhereAPrintingHasOne()
    {
        var paragraph = "Prevent all combat damage that would be dealt this turn.";

        Family.DefineSpell(Family.Read(Spell(paragraph), paragraph)!)!.Effect
            .Should().Be(new EffectDef.PreventAllDamageThisTurn(new DamageMatch(DamageEndpoint.Any, DamageEndpoint.Any, DamageKind.Combat)));
    }

    [Fact]
    public void Tap_AsksOneSlotAndActsOnEveryChoiceOfIt()
    {
        var paragraph = "Tap up to two target creatures.";
        var spell = Family.DefineSpell(Family.Read(Spell(paragraph), paragraph)!)!;

        spell.Targets.Should().ContainSingle().Which.Should().Match<TargetSpec>(t => t.Min == 0 && t.Max == 2);
        spell.Effect.Should().Be(new EffectDef.Tap(new Affected.Target(0, Distributive: true)));
    }
}
