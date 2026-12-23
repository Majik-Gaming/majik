using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>
/// CR 702.34a — the flashback line read into one frame: its mana and the rows of its other costs. A cost with no row
/// leaves the line unread.
/// </summary>
public sealed class FlashbackKeywordFamilyTests
{
    private static readonly FlashbackKeywordFamily Family = new();

    private static CardEntity Card(string line, string type = "Sorcery") =>
        new() { Name = "Fixture", TypeLine = type, Layout = "normal", ManaCost = "{U}", OracleText = line };

    private static FlashbackDef? Define(string line, string type = "Sorcery") =>
        Family.Read(Card(line, type), line) is { } reading ? Family.Define(reading)!.Value[0] as FlashbackDef : null;

    [Theory]
    [InlineData("Flashback {2}{U}", 1)]
    [InlineData("Flashback {X}{R}{R}", 1)]
    [InlineData("Flashback—{1}{U}, Pay 3 life.", 2)]
    [InlineData("Flashback—Sacrifice a creature.", 1)]
    [InlineData("Flashback—Sacrifice three creatures.", 1)]
    [InlineData("Flashback—Sacrifice a Mountain.", 1)]
    [InlineData("Flashback—Tap three untapped white creatures you control.", 1)]
    [InlineData("Flashback—Tap an untapped white creature you control.", 1)]
    [InlineData("Flashback—{1}{U/R}{U/R}, Discard a card.", 2)]
    public void APrintedShapeIsReadAndPrintedBack(string line, int parts)
    {
        var card = Card(line);
        var reading = Family.Read(card, line);

        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be(line);
        ((FlashbackDef)Family.Define(reading!)!.Value[0]).Costs.Count.Should().Be(parts);
    }

    [Fact]
    public void TheReminderTextIsNotPartOfTheCost() =>
        Define("Flashback {2}{R} (You may cast this card from your graveyard for its flashback cost. Then exile it.)")!
            .Costs.Should().Equal([new CostDef.Mana("{2}{R}")]);

    [Theory]
    [InlineData("Flashback—{R}{R}, Discard X cards.")]
    [InlineData("Flashback—{R}{R}, Sacrifice X Mountains.")]
    [InlineData("Flashback—{1}{U}, Exile X blue cards from your graveyard.")]
    [InlineData("Flashback—{1}{R}, Behold three Elementals.")]
    [InlineData("Flashback—{3}{R}, Remove X loyalty counters from among planeswalkers you control. If you cast this spell this way, X can't be 0.")]
    [InlineData("Flashback {8}{G}{G}. This spell costs {X} less to cast this way, where X is the greatest mana value of a commander you own on the battlefield or in the command zone.")]
    [InlineData("Flashback—{T}.")]
    [InlineData("Flashback—Pay 3 life, {1}{U}.")]
    [InlineData("Flashback—{1}{U}, {2}.")]
    [InlineData("Flashback costs you pay cost {2} less.")]
    public void ACostWithNoRowIsRefused(string line) => Define(line).Should().BeNull();

    [Theory]
    [InlineData("Creature — Wizard")]
    [InlineData("Artifact")]
    public void OnlyAnInstantOrSorceryHasIt(string type) => Define("Flashback {2}{U}", type).Should().BeNull();
}
