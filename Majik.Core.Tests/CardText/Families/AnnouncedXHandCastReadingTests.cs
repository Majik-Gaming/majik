using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("Category", "Guard")]
public sealed class AnnouncedXHandCastReadingTests
{
    private const string Source = "Fixture";
    private const string Cost = "{X}{R}{R}";
    private const string Damage = "Fixture deals X damage to any target.";
    private const string Cast = "You may cast a spell with mana value X or less from your hand without paying its mana cost.";
    private static readonly OrderedStepsSpellFamily Family = new();

    [Fact]
    public void TwoInstructionsKeepTheirTargetAndTheAnnouncedXWhenCitedForTheCard()
    {
        var text = $"{Damage} {Cast}";
        var card = Spell(text, Cost);
        var reading = Family.Read(card, text);
        reading.Should().NotBeNull();

        Family.Uncite(Family.Cite(reading!), card).Should().Be(reading);
        Family.TryRender(reading!).Should().Be(text);
        var spell = Family.DefineSpell(reading!)!;
        spell.Targets.Should().ContainSingle();
        var steps = spell.Effect.Should().BeOfType<EffectDef.Instructions>().Subject;
        steps.Steps.Should().Equal(new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.AnnouncedX),
            new EffectDef.CastFromHandForFree(QuantityDef.AnnouncedX));
        steps.ReadsAnnouncedX.Should().BeTrue();
    }

    [Theory]
    [InlineData(Damage, Cost)]
    [InlineData(Cast, Cost)]
    [InlineData(Damage + " " + Cast, "{3}{R}{R}")]
    [InlineData(Damage + " " + Cast + " X is the number of attacking creatures.", Cost)]
    [InlineData(Damage + " " + Cast + " Draw a card.", Cost)]
    [InlineData("You draw a card. " + Cast, Cost)]
    [InlineData("Another spell deals X damage to any target. " + Cast, Cost)]
    public void TheJoinedShapeRequiresTheSpellsOwnAnnouncedX(string text, string cost) =>
        Family.Read(Spell(text, cost), text).Should().BeNull();

    [Fact]
    public void ASeparateDefinitionOfXDoesNotBecomeAnAnnouncement()
    {
        var text = $"{Damage} {Cast}";
        var card = Spell(text + "\nX is the number of attacking creatures.", Cost);

        Family.Read(card, text).Should().BeNull();
    }

    [Fact]
    public void LocallyDefinedAttackerCountIsStillUnread()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Epistolary Librarian")!;
        var line = PrintedLines.Of(card).Single(part => part.Text.Contains("mana value X", StringComparison.Ordinal));
        new InstructionSpellFamily().Read(card, line).Should().BeNull();
        Family.Read(card, line).Should().BeNull();
        CardImplementation.RefusalOf(card.Name).Should().NotBeNull();
    }

    private static CardEntity Spell(string text, string cost) =>
        new() { Name = Source, TypeLine = "Instant", ManaCost = cost, OracleText = text };
}
