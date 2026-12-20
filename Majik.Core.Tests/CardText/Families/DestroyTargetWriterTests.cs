using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class DestroyTargetWriterTests
{
    private const string PaidSacrifice = "{1}, Sacrifice this creature: Destroy target artifact or enchantment.";
    private static readonly DestroyTargetFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    private static CardEntity Sorcery(string text) => new() { Name = "Fixture", TypeLine = "Sorcery", OracleText = text };

    [Fact]
    public void AnOrdinaryDestroyParagraphAndCyclingGenerateTogether()
    {
        const string text = "Destroy target artifact or land.";
        var card = new CardEntity { Name = "Cycling Destruction Fixture", TypeLine = "Sorcery", Layout = "normal",
            ManaCost = "{3}{R}", OracleText = text + "\nCycling {2}" };
        var generated = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(card).Card);
        Assert.Equal(2, generated.Lines.Count);
        Assert.Equal("artifact or land", Family.Read(card, text)!.Parameters);
        Assert.Equal(new EffectDef.Destroy(new Affected.Target(0)), generated.Definition.Faces[0].Spell!.Effect);
        Assert.IsType<CyclingDef>(Assert.Single(generated.Definition.Faces[0].Abilities));
    }

    [Theory]
    [InlineData("Choose one —\n• Destroy target artifact.\n• Draw a card.")]
    [InlineData("Station\n8+ | Destroy target artifact.")]
    [InlineData("This spell gains \"Draw a card.\nDestroy target artifact.\"")]
    [InlineData("Destroy target artifact.\nThis spell gains \"Draw a card.\nDestroy target artifact.\"")]
    public void ATextOnlyReadRefusesDetachedOrAmbiguousDestruction(string text) =>
        Assert.Null(Family.Read(Sorcery(text), "Destroy target artifact."));

    [Fact]
    public void AnOrdinaryParagraphBesideDifferentQuotedTextCanStillBeRead() =>
        Assert.NotNull(Family.Read(Sorcery("Destroy target artifact.\nThis spell gains \"Draw a card.\""), "Destroy target artifact."));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheOwnedOccurrenceIsReadBesideAnIdenticalGrant(bool grantFirst)
    {
        const string text = "Destroy target artifact.";
        const string grant = "This spell gains \"Draw a card.\nDestroy target artifact.\"";
        var card = Sorcery(grantFirst ? grant + "\n" + text : text + "\n" + grant);
        var owned = PrintedLines.Of(card).Single(line => line.RecordText == text && LineText.IsUnconditional(line));
        Assert.Null(Family.Read(card, text));
        Assert.Equal("artifact", Family.Read(card, owned)!.Parameters);
        Assert.Single(PrintedLines.Of(card), line => Family.Read(card, line) is not null);
    }

    [Fact]
    public void PaidSacrificeRoundTripsAsAnActivation()
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature — Dinosaur", OracleText = PaidSacrifice };
        var reading = Assert.IsType<LineReading>(Family.Read(card, PaidSacrifice));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        Assert.Equal(PaidSacrifice, Family.TryRender(reading));
        Assert.Null(Family.DefineSpell(reading));
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(PaidSacrifice, Writer.TryPrintAbility(frame));
        Assert.Equal(Seq.Of<CostDef>(new CostDef.Mana("{1}"), CostDef.SacrificeSelf.ThisCreature), frame.Costs);
        Assert.Equal("target artifact or enchantment", Assert.Single(frame.Targets).Description);
        Assert.Equal(new EffectDef.Destroy(new Affected.Target(0)), frame.Effect);
        Assert.NotNull(Writer.TryWriteAbility(frame, card.Name));
        Assert.Null(Writer.TryWriteAbility(frame with { ActivatedFrom = Majik.Core.Zones.ZoneType.Graveyard }, card.Name));
        Assert.Null(Writer.TryWriteAbility(new ActivatedAbilityDef(frame.Costs, frame.Targets,
            new EffectDef.Destroy(new Affected.Target(0)) { CantBeRegenerated = true }, frame.Timing), card.Name));
    }

    [Theory]
    [InlineData("", ": Detached text")]
    [InlineData("Station\n8+ | ", "")]
    [InlineData("Max speed — ", "")]
    [InlineData("This creature has \"", "\"")]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    [InlineData("", " Activate only as a sorcery.")]
    public void ADetachedOrScopedActivationIsNotRead(string prefix, string suffix)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Creature — Dinosaur", OracleText = prefix + PaidSacrifice + suffix };
        Assert.Null(Family.Read(card, PaidSacrifice));
        foreach (var line in PrintedLines.Of(card).Where(line => line.Number > 0))
            Assert.Null(Family.Read(card, line.RecordText));
    }

    [Theory]
    [InlineData("Destroy target permanent.", "TargetSpec.Permanent()")]
    [InlineData("Destroy target nonland permanent.", "TargetSpec.NonlandPermanent()")]
    [InlineData("Destroy target creature.", "TargetSpec.CreaturePermanent")]
    [InlineData("Destroy target land.", "DestroyTargetFamily.OfTypes(CardType.Land)")]
    [InlineData("Destroy target artifact.", "DestroyTargetFamily.OfTypes(CardType.Artifact)")]
    [InlineData("Destroy target battle.", "DestroyTargetFamily.OfTypes(CardType.Battle)")]
    [InlineData("Destroy target creature or land.", "DestroyTargetFamily.OfTypes(CardType.Creature, CardType.Land)")]
    [InlineData("Destroy target artifact, enchantment, or planeswalker.",
        "DestroyTargetFamily.OfTypes(CardType.Artifact, CardType.Enchantment, CardType.Planeswalker)")]
    [InlineData("Destroy target artifact, battle, creature, enchantment, or planeswalker.",
        "DestroyTargetFamily.OfTypes(CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Planeswalker)")]
    [InlineData("Destroy target artifact, battle, creature, enchantment, land, or planeswalker.",
        "DestroyTargetFamily.OfTypes(CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Land, CardType.Planeswalker)")]
    public void AReadingRoundTripsAndIsWritten(string text, string filter)
    {
        var card = Sorcery(text);
        var reading = Family.Read(card, text).Should().NotBeNull().And.Subject.As<LineReading>();
        Family.TryRender(reading).Should().Be(text);
        Family.Uncite(Family.Cite(reading)).Should().Be(reading);
        var spell = Family.DefineSpell(reading)!;
        var source = Writer.TryWriteSpell(spell, card.Name);
        source.Should().NotBeNull($"{text} is written");
        source!.Value.Call.Should().Contain(filter).And.Contain("new EffectDef.Destroy(new Affected.Target(0))");
        source.Value.Namespaces.Should().NotBeEmpty();
        spell.Targets.Should().ContainSingle().Which.Description.Should().Be(text["Destroy ".Length..^1]);
    }

    [Theory]
    [InlineData("permanent", true)]
    [InlineData("nonland permanent", false)]
    [InlineData("artifact, battle, creature, enchantment, or planeswalker", true)]
    public async Task TheFilterDistinguishesAnExplicitListFromNonland(string phrase, bool takesArtifactLand)
    {
        using var game = new TestGame();
        var land = game.Place(game.Bob, "Darksteel Citadel");
        var battle = await game.EnterAsync(game.Bob, "Invasion of Gobakhan // Lightshield Array");
        var text = $"Destroy target {phrase}.";
        var spell = Family.DefineSpell(Family.Read(Sorcery(text), text)!)!;
        var offered = TargetEvaluator.Candidates(spell.Targets.Single(), game.Context(), new TargetChooser(game.Alice));
        offered.Any(p => ReferenceEquals(p, battle)).Should().BeTrue("CR 110.4");
        offered.Any(p => ReferenceEquals(p, land)).Should().Be(takesArtifactLand, "CR 205.2b");
    }

    [Theory]
    [InlineData("Destroy target nonblack creature.")]
    [InlineData("Destroy target tapped creature.")]
    [InlineData("Destroy target creature with flying.")]
    [InlineData("Destroy target creature an opponent controls.")]
    [InlineData("Destroy target creature. It can't be regenerated.")]
    [InlineData("Destroy target creature. You gain 3 life.")]
    [InlineData("Destroy target land and target creature.")]
    [InlineData("Destroy target artifact, target creature, target enchantment, and target land.")]
    [InlineData("Destroy target creature or creature.")]
    [InlineData("Destroy target creature, land.")]
    [InlineData("Destroy target instant.")]
    [InlineData("Destroy all creatures.")]
    [InlineData("Destroy up to one target creature.")]
    public void AnUnsupportedLineIsNotRead(string text) => Family.Read(Sorcery(text), text).Should().BeNull();

    [Fact]
    public void APermanentCardsLineIsNotASpell() =>
        Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature — Bird" }, "Destroy target creature.").Should().BeNull();

    [Fact]
    public void TheWriterRefusesEveryOtherSpell()
    {
        var destroy = new EffectDef.Destroy(new Affected.Target(0));
        var creature = TargetSpec.CreaturePermanent;
        EffectDef gain = new EffectDef.GainLife(new QuantityDef.Fixed(1));
        SpellDef[] others =
        [
            new(Seq.Of(creature), new EffectDef.Destroy(new Affected.Target(1))),
            new(Seq.Of(creature), new EffectDef.Destroy(new Affected.ThisObject())),
            new(Seq.Of(creature), new EffectDef.Sequence(Seq.Of<EffectDef>(destroy, gain))),
            new(Seq.Of(creature, creature), destroy),
            new(Seq.Of(creature.UpTo(1)), destroy),
            new(Seq.Of(creature.Exactly(2)), destroy),
            new(Seq.Of(creature.Another()), destroy),
            new(Seq.Of(TargetSpec.CreatureYouControl()), destroy),
            new(Seq.Of(TargetSpec.AnyTarget()), destroy),
            new(Seq.Of(DestroyTargetFamily.OfTypes(CardType.Instant)), destroy),
            new(Seq.Of(new TargetSpec(Selector.Permanents(!ObjectFilter.Is(CardType.Land)), 1, 1, new())), destroy),
            new(Seq.Of(new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardType.Land)),
                1, 1, new()) { Description = "target creature or land" }), destroy),
            new(Seq.Of(new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Creature)),
                1, 1, new()) { Description = "target creature or creature" }), destroy),
        ];
        foreach (var spell in others) Writer.TryWriteSpell(spell, "Fixture").Should().BeNull($"{spell} is not a destroy line");
    }
}
