using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class BlockingPairWriterTests
{
    private static readonly BlockingPairFamily Family = new();
    private readonly IAbilitySourceWriter _writer = Family;

    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    [Theory]
    [InlineData("This creature can't be blocked by Walls.",
        "CantBeBlockedBy(Selector.Source, (ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardSubtype.Wall)))")]
    [InlineData("This creature can't be blocked except by black creatures.",
        "CantBeBlockedExceptBy(Selector.Source, (ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(ManaColor.Black)))")]
    [InlineData("This creature can't block creatures with power 2 or greater.",
        "CantBlockCreatures(Selector.Source, (ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(2)))")]
    [InlineData("Creatures with power less than this creature's power can't block it.",
        "CantBeBlockedBy(Selector.Source, (ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerLessThanSource))")]
    [InlineData("Creatures with power greater than this creature's power can't block it.",
        "CantBeBlockedBy(Selector.Source, (ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerGreaterThanSource))")]
    public void WritesEachShapeOfTheLine(string line, string call)
    {
        var reading = Family.Read(Row("Fixture Bird", text: line), line)!;
        var ability = Family.Define(reading)!.Value.Single();
        _writer.TryWriteAbility(ability, "Fixture Bird")!.Value.Call.Should().Be($"WithAbility(RuleEffects.{call})");
    }

    [Fact]
    public void CantBlockOrBeBlockedByIsTwoRulesWrittenInPrintedOrder()
    {
        const string line = "This creature can't block or be blocked by creatures with power 2 or greater.";
        var abilities = Family.Define(Family.Read(Row("Fixture Bird", text: line), line)!)!.Value;
        abilities.Select(a => _writer.TryWriteAbility(a, "Fixture Bird")!.Value.Call).Should().Equal(
            "WithAbility(RuleEffects.CantBlockCreatures(Selector.Source, (ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(2))))",
            "WithAbility(RuleEffects.CantBeBlockedBy(Selector.Source, (ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(2))))");
    }

    // Every pair line of the pool: the definition (read without a card) is what the text binder gives the card, and it is written.
    [Fact]
    public void EveryReadingOfThePoolIsDefinedAsTheBinderReadsItAndWritten()
    {
        var hits = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .SelectMany(card => PrintedLines.Of(card).Where(line => line.Number > 0)
                .Select(line => (Card: card, Reading: Family.Read(card, line.RecordText))))
            .Where(hit => hit.Reading is not null)
            .ToList();
        hits.Should().HaveCountGreaterThan(90);
        foreach (var (card, reading) in hits)
        {
            var defined = Family.Define(reading!);
            defined.Should().NotBeNull(card.Name);
            defined!.Value.Should().Equal(BlockingPairFamily.Frames(reading!, card)!.Cast<AbilityDef>(), card.Name);
            foreach (var ability in defined.Value)
                _writer.TryWriteAbility(ability, card.Name).Should().NotBeNull($"{card.Name}: {reading!.Parameters}");
        }
    }

    [Fact]
    public void RefusesAnotherSubjectAndAnotherLifetime()
    {
        var walls = Creature & ObjectFilter.Is(CardSubtype.Wall);
        _writer.TryWriteAbility(
            RuleEffects.CantBeBlockedBy(Selector.AttachedToMatching(Creature), walls), "Fixture").Should().BeNull();
        var frame = (RuleEffects.BlockPairRule)RuleEffects.CantBeBlockedBy(Selector.Source, walls);
        var until = new ContinuousEffectDef(Selector.Source, frame.Definition.Parts, DurationDef.UntilEndOfTurn);
        _writer.TryWriteAbility(new RuleEffects.BlockPairRule(until), "Fixture").Should().BeNull();
        _writer.TryWriteAbility(new AbilityDef.Keyword("Flying"), "Fixture").Should().BeNull();
    }

    [Theory]
    [InlineData("Amrou Kithkin")]
    [InlineData("Treetop Scout")]
    [InlineData("Sacred Knight")]
    [InlineData("Orcish Veteran")]
    public void TheGeneratedDefinitionHasNoDrift(string name)
    {
        using var folder = new GeneratedFolder();
        var run = folder.Run("--card", name);
        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        var file = Directory.GetFiles(folder.Path).Select(Path.GetFileName).Single()!;
        var committed = Path.Combine(Ratchet.RepoRoot(), "Majik.Core", "CardData", "Defined", "Generated", file);
        folder.Read(file).Should().Be(File.ReadAllText(committed).ReplaceLineEndings("\n"));
    }
}
