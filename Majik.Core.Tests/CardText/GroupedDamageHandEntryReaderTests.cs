using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class GroupedDamageHandEntryReaderTests
{
    private const string Trigger = "Whenever one or more Dragons you control deal combat damage to a player";
    private const string Effect = "you may put a permanent card with mana value less than or equal to that damage from your hand onto the battlefield";
    private const string Line = Trigger + ", " + Effect + ".";

    [Fact]
    public void ThePrintedFrameReadsRendersWritesAndInstalls()
    {
        var row = Row(Line);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, Line));
        Assert.Equal(Line, family.TryRender(reading));
        var frame = Assert.Single(family.Define(reading)!.Value);
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name));
        Assert.True(OracleTriggeredAbilityBinder.InstallsFrame(row, Line));
    }

    [Fact]
    public void LegacyBindingKeepsThePrivateHandChoiceAsTheOnlyOffer()
    {
        using var game = new TestGame();
        var row = Row(Line);
        var generated = DefinitionGenerator.Generate(row);
        Assert.Empty(generated.Refusals);
        var definition = Assert.IsType<GeneratedCard>(generated.Card).Definition;
        var card = DefinitionBuild.Build(definition, game.Alice);
        var trigger = Assert.Single(card.Abilities.OfType<TriggeredAbility>());
        Assert.True(OptionalTriggerBinder.Covers(row.Name, row.OracleText));
        Assert.Equal(0, OptionalTriggerBinder.Bind(card, row.OracleText));
        Assert.Null(trigger.OptionalPrompt);
    }

    [Theory]
    [InlineData("one or more Dragons", "a Dragon")]
    [InlineData("to a player", "to an opponent")]
    [InlineData("combat damage", "damage")]
    [InlineData("you may put", "put")]
    [InlineData("permanent card", "creature card")]
    [InlineData("less than or equal to", "less than")]
    [InlineData("your hand", "your graveyard")]
    [InlineData("that damage", "its power")]
    [InlineData(Effect, "you may draw a card")]
    public void UnsupportedVariantsStayUnread(string words, string replacement)
    {
        var line = Line.Replace(words, replacement, StringComparison.Ordinal);
        var row = Row(line);
        Assert.Null(Grammar.Engine.Start(row).Read<TriggeredAbilityDef>(NodeKind.Ability, new Phrase(line, row)));
        Assert.Null(new TriggeredLineFamily().Read(row, line));
        Assert.False(OracleTriggeredAbilityBinder.InstallsFrame(row, line));
        var generated = DefinitionGenerator.Generate(row);
        Assert.Null(generated.Card);
        Assert.Contains(generated.Refusals, refusal => refusal.StartsWith("line 1 ", StringComparison.Ordinal));
    }

    private static CardEntity Row(string line) => new()
    {
        Name = "Fixture Dragon", TypeLine = "Creature — Dragon", Layout = "normal",
        ManaCost = "{5}{G}{G}", Power = "5", Toughness = "7", OracleText = line,
    };
}
