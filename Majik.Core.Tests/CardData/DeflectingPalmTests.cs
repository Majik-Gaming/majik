using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class DeflectingPalmTests
{
    [Fact]
    public void TheNamedInstantHasItsPrintedPriceTypeAndColors()
    {
        using var game = new TestGame();
        var card = NamedCardFactory.Create("Deflecting Palm", game.Alice);

        card.Should().BeOfType<Instant>();
        card.Name.Should().Be("Deflecting Palm");
        card.ManaCost.Should().Be("{R}{W}");
        card.HasType(CardType.Instant).Should().BeTrue();
        CardColors.GetColors(card).Should().BeEquivalentTo(new[] { ManaColor.Red, ManaColor.White });
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);
        var definition = NamedCardFactory.DeclaredDefinitionOf(card.Name)!.Faces[0].Spell!.ToSpellDefinition(card, card.Name, card.ManaCost);
        definition.HasVariableX.Should().BeFalse();
        definition.Modes.Should().BeEmpty();
        definition.TargetRequests.Should().BeEmpty();
        definition.AdditionalCostsOrEmpty.Should().BeEmpty();
    }
}
