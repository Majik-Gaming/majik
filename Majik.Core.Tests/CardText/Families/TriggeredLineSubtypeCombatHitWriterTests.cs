using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class TriggeredLineSubtypeCombatHitWriterTests
{
    private const string Printed = "Whenever a Dinosaur you control deals combat damage to a player, draw a card.";
    private static readonly TriggeredLineFamily Family = new();

    [Fact]
    public void TheCompleteCardWritesTheSingularTriggerAndBothKeywords()
    {
        var row = Pool("Curious Altisaur");
        var card = Written(row);
        var expected = new TriggeredAbilityDef(new TriggerDef.YourCreatureSubtypeHitsAPlayer(CardSubtype.Dinosaur),
            new EffectDef.Draw(QuantityDef.Of(1)));
        card.Definition.Faces[0].Abilities.OfType<TriggeredAbilityDef>().Should().ContainSingle().Which.Should().Be(expected);
        card.Definition.Faces[0].Abilities.OfType<Majik.Core.Layers.AbilityDef.Keyword>().Select(keyword => keyword.Name)
            .Should().BeEquivalentTo(new[] { "Reach", "Vigilance" });
        var reading = Family.Read(row, Printed)!;
        Family.TryRender(reading).Should().Be(Printed);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        DefinitionSource.Write(card).Should().Contain("new TriggerDef.YourCreatureSubtypeHitsAPlayer(CardSubtype.Dinosaur)");
    }

    [Theory]
    [InlineData("Whenever another Dinosaur you control deals combat damage to a player, draw a card.")]
    [InlineData("Whenever a Dinosaur an opponent controls deals combat damage to a player, draw a card.")]
    [InlineData("Whenever another creature you control deals combat damage to a player, draw a card.")]
    [InlineData("Whenever one or more other creatures you control deal combat damage to a player, draw a card.")]
    [InlineData("Whenever a creature deals combat damage to a player, draw a card.")]
    [InlineData("Whenever a creature an opponent controls deals combat damage to a player, draw a card.")]
    [InlineData("Whenever an equipped creature you control deals combat damage to a player, draw a card.")]
    [InlineData("Whenever a creature you control deals combat damage to a player or planeswalker, draw a card.")]
    [InlineData("Whenever a creature you control deals combat damage to one of your opponents, draw a card.")]
    [InlineData("Whenever a creature you control deals combat damage to a player, untap that creature.")]
    [InlineData("Whenever a creature you control deals combat damage to a player, you gain twice that much life.")]
    public void UnprovedTriggerOrEffectShapesHaveNoWholeLineClaim(string text) =>
        Family.Read(Row("Fixture", "Creature — Dinosaur", text), text).Should().BeNull();

    [Theory]
    [InlineData("Whenever a Dinosaur you control deals damage to a player, draw a card.")]
    [InlineData("Whenever a Dinosaur you control deals combat damage to a creature, draw a card.")]
    public void OtherRecipientsAndKindsOfDamageUseTheSharedWatcher(string text)
    {
        var reading = Family.Read(Row("Fixture", "Creature — Dinosaur", text), text);
        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be(text);
        TriggeredLineFamily.Frame(reading!)!.When.Should().BeOfType<TriggerDef.WatchedDamage>();
    }

    [Theory]
    [InlineData("it")]
    [InlineData("that creature")]
    public void TheCounterNamesTheCreatureThatDealtTheDamage(string recipient)
    {
        var text = $"Whenever a creature you control deals combat damage to a player, put a +1/+1 counter on {recipient}.";
        var reading = Family.Read(Row("Fixture", "Creature — Dinosaur", text), text);
        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be(text);
    }

    [Fact]
    public void TheLifeGainUsesTheAmountOfTheCombatHit()
    {
        const string text = "Whenever a creature you control deals combat damage to a player, you gain that much life.";
        var reading = Family.Read(Row("Fixture", "Creature — Dinosaur", text), text);
        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be(text);
        TriggeredLineFamily.Frame(reading!)!.Effect.Should().Be(new EffectDef.GainLife(new QuantityDef.TriggeringCombatDamage()));
    }

    [Fact]
    public void TheOwnedOccurrenceSurvivesAnIdenticalQuotedCopy()
    {
        var row = Row("Fixture", "Creature — Dinosaur", $"{Printed}\nIt has “Flying\n{Printed}\nHaste.”");
        Family.Read(row, Printed).Should().BeNull();
        PrintedLines.Of(row).Where(line => line.Text == Printed).Select(line => Family.Read(row, line)).OfType<LineReading>()
            .Should().ContainSingle();
    }
}
