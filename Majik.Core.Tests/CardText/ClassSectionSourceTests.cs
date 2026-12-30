using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// CR 717. The generator writes a Class only when every printed line is read once in its own section, and of the pool's
/// Classes it writes Alchemist's Talent and Innkeeper's Talent.
/// </summary>
[Trait("NotAGuard", "unit tests of the Class reading of the generator")]
public sealed class ClassSectionSourceTests
{
    private const string Entry = "When this Class enters, create two tapped Treasure tokens.";
    private const string Bar2 = "{1}{R}: Level 2";
    private const string Grant = "Treasures you control have \"{T}, Sacrifice this artifact: Add two mana of any one color.\"";
    private const string Bar3 = "{4}{R}: Level 3";
    private const string Cast = "Whenever you cast a spell, if mana from a Treasure was spent to cast it, "
        + "this Class deals damage equal to that spell's mana value to each opponent.";

    [Fact]
    public void AClassReadWholeIsWritten() =>
        Refusals(Entry, Bar2, Grant, Bar3, Cast).Should().BeEmpty();

    [Theory]
    [InlineData("line 1 is not read whole", Entry + " Draw a card.", Bar2, Grant, Bar3, Cast)]
    [InlineData("line 3 is not read whole", Entry, Bar2, "Creatures you control have trample.", Bar3, Cast)]
    [InlineData("line 5 is not read whole", Entry, Bar2, Grant, Bar3, "Whenever you cast a spell, draw a card.")]
    [InlineData("line 6 is not read whole", Entry, Bar2, Grant, Bar3, Cast, "You have no maximum hand size.")]
    [InlineData("levels in order", Entry, Bar3, Cast, Bar2, Grant)]
    [InlineData("levels in order", Entry, Bar3, Cast)]
    [InlineData("levels in order", Entry, Bar2, Grant, Bar2, Grant)]
    public void AClassWithAnUnreadLineOrLevelsOutOfOrderIsRefused(string reason, params string[] lines) =>
        Refusals(lines).Should().Contain(refusal => refusal.Contains(reason));

    [Fact]
    public void ACardOfTheClassLayoutThatIsNoClassIsRefused() =>
        DefinitionGenerator.Generate(Row("Enchantment", Entry)).Refusals.Should().Contain("a card of the class layout is not a Class");

    [Fact]
    public void TheTwoFullyReadClassesAreWritten()
    {
        var classes = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Layout == "class").ToArray();
        classes.Should().HaveCountGreaterThanOrEqualTo(34);

        classes.Where(row => DefinitionGenerator.Generate(row).Card is not null).Select(row => row.Name)
            .Should().BeEquivalentTo(new[] { "Alchemist's Talent", "Innkeeper's Talent" });
    }

    private static IReadOnlyList<string> Refusals(params string[] lines) =>
        DefinitionGenerator.Generate(Row("Enchantment — Class", lines)).Refusals;

    private static CardEntity Row(string type, params string[] lines) => new()
    {
        Name = "Zz Fixture Class",
        TypeLine = type,
        ManaCost = "{3}{R}",
        OracleText = string.Join('\n', lines),
        Layout = "class",
        JoinedPool = "2026-12-07",
    };
}
