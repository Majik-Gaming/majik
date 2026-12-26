using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>CR 722.2 — the station sections of a card: which symbol a paragraph is under, and which symbol makes the
/// permanent a creature.</summary>
public sealed class StationSectionsTests
{
    private static CardEntity Pool(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    private static CardEntity Row(string text, string? power = "3", string? toughness = "4") => new()
    {
        Name = "Zz Fixture Ship",
        TypeLine = "Artifact — Spacecraft",
        ManaCost = "{3}",
        Power = power,
        Toughness = toughness,
        Layout = "normal",
        OracleText = text,
    };

    // CR 722.2b: the creature symbol is not always the highest.
    [Fact]
    public void TheCreatureNumberIsTheRemindersEvenWhenAHigherSymbolFollows()
    {
        var sections = StationSections.Of(Pool("U.S.S. Prometheus, Prototype"), out var reason)!;

        reason.Should().BeNull();
        sections.CreatureAt.Should().Be(4);
        sections.Lines.Select(line => line.Counters).Distinct().Should().Equal(4, 8);
        sections.BoxOf(4).Should().Be(new StationCreature(6, 6));
        sections.BoxOf(8).Should().BeNull();
    }

    [Theory]
    [InlineData("Borg Cube", 12)]
    [InlineData("H.M.S. Bounty, Unlikely Timeship", 8)]
    [InlineData("Romulan Bird-of-Prey", 8)]
    [InlineData("S.S. Botany Bay", 8)]
    [InlineData("U.S.S. Defiant, Mirror Migrant", 8)]
    [InlineData("U.S.S. Discovery, at Black Alert", 6)]
    public void WithoutAReminderTheOnlySymbolIsTheCreatures(string name, int at)
    {
        var sections = StationSections.Of(Pool(name), out var reason);

        reason.Should().BeNull();
        sections!.CreatureAt.Should().Be(at);
        sections.Lines.Should().OnlyContain(line => line.Counters == at);
    }

    [Theory]
    [InlineData("Class-4 Tactical Cube", 7)]
    [InlineData("Debris Field Crusher", 8)]
    public void AParagraphAfterASymbolIsUnderIt(string name, int counters)
    {
        var sections = StationSections.Of(Pool(name), out _)!;

        sections.Lines.Should().HaveCount(2);
        sections.Lines.Should().OnlyContain(line => line.Counters == counters);
        sections.Lines.Select(line => line.IsSymbol).Should().Equal(true, false);
    }

    [Theory]
    [InlineData("Station (It's an artifact creature at 7+.)\n5+ | Flying", "3", "no such station symbol")]
    [InlineData("Station\n3+ | Flying\n8+ | Haste", "3", "no reminder that names the number")]
    [InlineData("Station (It's an artifact creature at 5+.)\n5+ | Flying", null, "no power and toughness")]
    [InlineData("Station\n5+ | Flying\n5+ | Haste", "3", "a second time")]
    [InlineData("Station\n5+ | Flying", "*", "not numbers")]
    public void ARowThatDoesNotFitIsRefusedWithTheReason(string text, string? power, string why)
    {
        var row = Row(text, power, power is null ? null : "4");

        StationSections.Of(row, out var reason).Should().BeNull();

        reason.Should().Contain(why);
        DefinitionGenerator.Generate(row).Refusals.Should().Contain(r => r == reason);
    }

    // A card waits only for the families: a line no family reads under a symbol refuses it, and nothing but a
    // reader is missing from it.
    [Fact]
    public void ACardWithAnUnreadLineUnderASymbolIsRefused()
    {
        var unread = DefinitionGenerator.Generate(Row("Station\n5+ | Zz no family reads this."));

        unread.Card.Should().BeNull();
        unread.Refusals.Should().Contain(r => r.Contains("line 2", StringComparison.Ordinal));
        DefinitionGenerator.Generate(Row("Station\n5+ | Flying")).Card.Should().NotBeNull();
        DefinitionGenerator.Generate(Pool("Class-4 Tactical Cube"),
                [.. DefinitionGenerator.Readers.Where(f => f.Name is not "station-symbol")])
            .Card.Should().BeNull();
    }

    // CR 605, 702, 722.2: admission needs materialized keywords and typed, proved nonmana abilities.
    [Theory]
    [InlineData("Prowess")]
    [InlineData("Flying, exalted")]
    [InlineData("Undying")]
    [InlineData("Changeling")]
    [InlineData("{T}: Draw a card. Then lizards sing.")]
    [InlineData("{T}: Add {C}.")]
    [InlineData("Whenever you tap a land for mana, add {G}.")]
    [InlineData("Whenever this creature attacks, draw a card. When it dies, draw a card.")]
    public void AnUnsupportedAbilityUnderASymbolIsRefused(string body)
    {
        DefinitionGenerator.Generate(Row("Station\n5+ | " + body)).Card.Should().BeNull();
        DefinitionGenerator.Generate(Row("Station\n5+ | Flying\n" + body)).Card.Should().BeNull();
    }

    [Theory]
    [InlineData("Shuttlecraft Galileo")]
    [InlineData("Dawnsire, Sunstar Dreadnought")]
    [InlineData("Sledge-Class Seedship")]
    [InlineData("Type-03 Borg Vessel")]
    [InlineData("Starship Enterprise")]
    [InlineData("Debris Field Crusher")]
    public void AProvedStationAbilityWritesAndMatchesTheCompiledDefinition(string name)
    {
        var result = DefinitionGenerator.Generate(Pool(name));
        result.Refusals.Should().BeEmpty();
        var generated = result.Card!;
        DefinitionSource.WriteBytes(generated).Should().NotBeEmpty();
        generated.Definition.Should().Be(NamedCardFactory.DeclaredDefinitionOf(name));
    }

    [Theory]
    [InlineData("S.S. Botany Bay")]
    [InlineData("Transwarp Hub")]
    public void CardsWaitingOnOtherMechanismsAreStillRefused(string name)
    {
        CardImplementation.RefusalOf(name).Should().NotBeNull();
    }
}
