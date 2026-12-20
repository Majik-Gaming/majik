using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class CommanderLifelinkWriterTests
{
    private const string Line = "{2}, {T}: Target commander gains lifelink until end of turn.";

    [Fact]
    public void TheWrittenDefinitionMatchesTheTypedActivationThatTheDeckBinderReads()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Witch's Clinic")!;
        var printed = PrintedLines.Of(row).Single(line => line.Text == Line);
        var family = new CommanderLifelinkFamily();
        var reading = family.Read(row, printed).Should().BeOfType<LineReading>().Which;
        family.TryRender(reading).Should().Be(Line);

        var generated = DefinitionGenerator.Generate(row).Card!;
        var frame = generated.Lines.Single(line => line.Line == printed.Number).Abilities.Single();
        Grammar.Engine.ReadLine<ActivatedAbilityDef>(printed, row, out _).Should().Be(frame);
        DefinitionSource.Write(generated).Should().Contain("new ObjectFilter.IsCommander()");
        ((IAbilitySourceWriter)family).TryWriteAbility(((ActivatedAbilityDef)frame) with { Boast = true }, row.Name).Should().BeNull();
    }

    [Theory]
    [InlineData("{X}, {T}: Target commander gains lifelink until end of turn.")]
    [InlineData("{2}: Target commander gains lifelink until end of turn.")]
    [InlineData("{T}, {2}: Target commander gains lifelink until end of turn.")]
    [InlineData("{2}, {T}: Target commander you control gains lifelink until end of turn.")]
    [InlineData("{2}, {T}: Target legendary creature gains lifelink until end of turn.")]
    [InlineData("{2}, {T}: Target commander gains flying until end of turn.")]
    [InlineData("{2}, {T}: Target commander gains lifelink until end of turn. Activate only once each turn.")]
    public void TheFamilyRefusesChangedCostsTargetsKeywordsAndTiming(string changed)
    {
        var row = Host(changed);
        new CommanderLifelinkFamily().Read(row, changed).Should().BeNull();
    }

    [Fact]
    public void TheLifelinkGrantBindsOnItsOwn()
    {
        using var game = new TestGame();
        var land = game.Place(game.Alice, "Wastes");
        OracleActivatedAbilityBinder.BindPrinted(land, Host(Line), game.Alice);
        land.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(ability => ability.TargetRequests.Count == 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheGenuineParagraphSuppliesTheAbilityWhenAnIdenticalQuoteIsPresent(bool genuine)
    {
        const string quote = "Enchanted land has \u201cFlying\n" + Line + "\nTrample.\u201d";
        var row = Host("{T}: Add {C}.\n" + quote + (genuine ? "\n" + Line : ""));
        var family = new CommanderLifelinkFamily();
        family.Read(row, Line).Should().BeNull("a detached string cannot establish ownership");
        PrintedLines.Of(row).Where(line => family.Read(row, line) is not null).Should().HaveCount(genuine ? 1 : 0);

        using var game = new TestGame();
        var land = game.Place(game.Alice, "Wastes");
        OracleActivatedAbilityBinder.BindPrinted(land, row, game.Alice);
        land.Abilities.OfType<ActivatedAbility>().Where(ability => ability.TargetRequests.Count == 1)
            .Should().HaveCount(genuine ? 1 : 0);
    }

    private static CardEntity Host(string text) => new() { Name = "Land Fixture", TypeLine = "Land", OracleText = text };
}
