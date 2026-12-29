using FluentAssertions;
using FluentAssertions.Execution;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the entry trigger reader and writer")]
public sealed class DragonstormEntryReaderTests
{
    private const string Name = "Encroaching Dragonstorm";
    private const string Search = "When this enchantment enters, search your library for up to two basic land cards, put them onto the battlefield tapped, then shuffle.";
    private const string Return = "When a Dragon you control enters, return this enchantment to its owner's hand.";

    [Fact]
    public void TheOwnedOccurrencesGenerateExactlyTheirTwoFramesAndTheBinderDoesNotRepeatThem()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Name)!;
        var family = new TriggeredLineFamily();
        var readings = PrintedLines.Of(card).Skip(1).Select(line => family.Read(card, line)!).ToArray();
        readings.Select(family.TryRender).Should().Equal(Search, Return);
        var search = new TriggeredAbilityDef(new TriggerDef.EntersSelf("this enchantment"),
            new EffectDef.SearchForLands(ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic),
                FoundLandsGo.OntoTheBattlefieldTapped) { Count = 2, UpTo = true });
        var bounce = new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon))
            { SaysWhen = true }, new EffectDef.ReturnSelfToOwnersHand("this enchantment"));
        readings.Select(TriggeredLineFamily.Frame).Should().Equal(search, bounce);
        NamedCardFactory.DeclaredDefinitionOf(Name)!.Faces[0].Abilities.Should().Equal(search, bounce);

        using var game = new TestGame();
        var host = game.Place(game.Alice, "Forest");
        OracleTriggeredAbilityBinder.Bind(host, card, game.Alice).Should().HaveCount(2);
    }

    [Theory]
    [InlineData(Search, "up to two basic land cards", "a basic land card")]
    [InlineData(Search, "up to two", "two")]
    [InlineData(Search, ", then shuffle", "")]
    [InlineData(Search, "enters, search", "enters, you may search")]
    [InlineData(Return, "a Dragon", "another Dragon")]
    [InlineData(Return, "a Dragon", "a Dragon creature")]
    [InlineData(Return, "a Dragon", "a Dinosaur")]
    [InlineData(Return, "you control", "an opponent controls")]
    [InlineData(Return, "this enchantment", "target enchantment")]
    [InlineData(Return, "its owner's", "your")]
    public void OtherSearchTermsAndReturnConditionsStayUnclaimed(string line, string original, string alternative)
    {
        var text = line.Replace(original, alternative, StringComparison.Ordinal);
        new TriggeredLineFamily().Read(Host(text), text).Should().BeNull();
    }

    [Theory]
    [InlineData("basic land cards", "land cards")]
    [InlineData("battlefield tapped", "battlefield")]
    public void TheGeneralSearchRowOwnsTheOtherUpToTwoShapes(string original, string alternative)
    {
        var text = Search.Replace(original, alternative, StringComparison.Ordinal);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(Host(text), text));
        Assert.StartsWith(WatchedEventPartition.Name + ";", reading.Parameters);
        Assert.Equal(text, family.TryRender(reading));
    }

    [Theory]
    [InlineData(Search)]
    [InlineData(Return)]
    public void NeitherReaderClaimsQuotedThresholdOrDetachedCopies(string line)
    {
        var family = new TriggeredLineFamily();
        var nested = "Equipped creature has “{T}: Create a Dragon token with “Flying\n" + line + "””";
        foreach (var scoped in new[] { nested, "Station\n7+| Flying\n" + line })
        {
            var scopedOnly = Host(scoped);
            family.Read(scopedOnly, line).Should().BeNull();
            Grammar.Engine.ReadLine<LineReading>(line, scopedOnly, out _).Should().BeNull();
        }

        foreach (var text in new[] { line + "\n" + nested, nested + "\n" + line })
        {
            var card = Host(text);
            family.Read(card, line).Should().BeNull();
            Grammar.Engine.ReadLine<LineReading>(line, card, out _).Should().BeNull();
            var owned = Assert.Single(PrintedLines.Of(card), printed => printed.Text == line);
            family.Read(card, owned).Should().NotBeNull();
            Grammar.Engine.ReadLine<LineReading>(owned, card, out _).Should().NotBeNull();
        }
    }

    [Fact]
    public void ADragonEntryTriggerDoesNotAlsoOwnTheRevealLandEffect()
    {
        var frame = new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon))
            { SaysWhen = true }, new EffectDef.RevealFirstLandTapped());

        var owner = Assert.IsType<EntryRevealFirstLandPartition>(TriggeredLinePartition.OwnerOf(frame));
        Assert.False(owner.Accepts(frame));
        Assert.Null(((IAbilitySourceWriter)new TriggeredLineFamily()).TryWriteAbility(frame, Name));
    }

    [Theory]
    [InlineData("When a Dragon enters, you may draw a card.")]
    [InlineData("When another nontoken creature you control enters, you may draw a card.")]
    [InlineData("When a creature you control with power 4 or greater enters, you may draw a card.")]
    public void UnprovedWhenDrawsHaveNoFrameBinderOrGeneratedDefinition(string text)
    {
        var card = Host(text);
        var head = text[..text.IndexOf(", ", StringComparison.Ordinal)];
        var trigger = Assert.IsType<TriggerDef.ObjectEnters>(
            Grammar.Engine.Start(card).Read<TriggerDef>(NodeKind.Trigger, new Phrase(head, card)));
        var frame = new TriggeredAbilityDef(trigger, new EffectDef.Draw(QuantityDef.Of(1))) { Optional = true };
        CheckUnclaimedFrame(card, text, frame);
    }

    [Fact]
    public void OrderedEntrantCounterAndHasteNeedsItsOriginalWheneverWording()
    {
        const string recurring = "Whenever another nontoken creature you control enters, "
            + "put a +1/+1 counter on it. It gains haste until end of turn.";
        var original = Assert.IsType<TriggeredAbilityDef>(
            Grammar.Engine.ReadLine<TriggeredAbilityDef>(recurring, Host(recurring), out _));
        var trigger = Assert.IsType<TriggerDef.ObjectEnters>(original.When);
        var text = "When " + recurring["Whenever ".Length..];
        var changed = new TriggeredAbilityDef(trigger with { SaysWhen = true }, original.Effect, original.Targets);
        CheckUnclaimedFrame(Host(text), text, changed);
    }

    private static void CheckUnclaimedFrame(CardEntity card, string text, TriggeredAbilityDef frame)
    {
        var family = new TriggeredLineFamily();
        using var game = new TestGame();
        var host = game.Place(game.Alice, "Forest");

        using var assertions = new AssertionScope();
        Grammar.Engine.ReadLine<TriggeredAbilityDef>(text, card, out _).Should().BeNull();
        family.Read(card, text).Should().BeNull();
        OracleTriggeredAbilityBinder.Bind(host, card, game.Alice).Should().BeEmpty();
        ((IAbilitySourceWriter)family).TryWriteAbility(frame, card.Name).Should().BeNull();
        var generated = DefinitionGenerator.Generate(card);
        generated.Card.Should().BeNull();
        generated.Refusals.Should().Equal("line 1 is not read whole by any family");
    }

    private static CardEntity Host(string oracle) => new()
    {
        Name = "Fixture Dragonstorm", TypeLine = "Enchantment", Layout = "normal", ManaCost = "{2}{G}", OracleText = oracle,
    };
}
