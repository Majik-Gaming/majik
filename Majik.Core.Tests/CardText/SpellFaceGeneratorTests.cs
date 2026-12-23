using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #5990 — the generator's rules for a spell ability (CR 113.3a, 608.2c), tested with families of the test's own so no
/// family of the engine is needed: a reading gives abilities or one spell, never both; a face has one spell; a spell
/// is the ability of an instant or a sorcery; every refusal of an ability-only card stays as it was. Nothing here is
/// discovered: the families are private to this class and handed to the generator.
/// </summary>
[Trait("NotAGuard", "unit tests of the generator over families of its own; the guards over the pool are ReaderGuardTests and GeneratedDefinitionGuardTests")]
public sealed class SpellFaceGeneratorTests
{
    private const string LandPermission = "You may play an additional land this turn.";
    private static readonly SpellDef Draws = new(Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(1)));
    private static readonly Seq<AbilityDef> Flying = Seq.Of<AbilityDef>(new AbilityDef.Keyword("Flying"));

    /// <summary>A family that reads one phrase as one reading and defines it as the test says.</summary>
    private sealed class Fixture(string name, string phrase, Seq<AbilityDef>? abilities, SpellDef? spell, string parameters = "1")
        : WholeLineFamily(name, "CR 113.3a")
    {
        protected override LineReading? ReadLine(string text, CardEntity? card) =>
            text == phrase ? new LineReading(Name, parameters) : null;

        protected override string? PrintLine(LineReading reading) => phrase;

        public override Seq<AbilityDef>? Define(LineReading reading) => abilities;

        public override SpellDef? DefineSpell(LineReading reading) => spell;
    }

    private static CardEntity Sorcery(string text) =>
        Row("Zz Fixture Insight", "Sorcery", text, cost: "{2}{U}", power: null, toughness: null);

    private static GenerationResult Generate(CardEntity row, params WholeLineFamily[] families) =>
        DefinitionGenerator.Generate(row, families);

    [Fact]
    public void AReadingWithOneSpell_IsAFaceWithThatSpell_AndNoAbility()
    {
        var result = Generate(Sorcery("Zz spell line."), new Fixture("zz-a", "Zz spell line.", null, Draws));

        result.Refusals.Should().BeEmpty();
        var face = result.Card!.Definition.Faces[0];
        face.Spell.Should().Be(Draws);
        face.Abilities.Should().BeEmpty();
        result.Card.Lines.Should().ContainSingle().Which.Spell.Should().Be(Draws);
    }

    [Fact]
    public void AnInstantOrASorceryIsTheOnlyFaceThatTakesASpell()
    {
        var instant = Row("Zz Fixture Insight", "Instant", "Zz spell line.", cost: "{U}", power: null, toughness: null);

        Generate(instant, new Fixture("zz-a", "Zz spell line.", null, Draws)).Card!.Definition.Faces[0].Spell.Should().Be(Draws);
    }

    [Theory]
    [InlineData("Creature — Bird", "1", "1")]
    [InlineData("Enchantment", null, null)]
    [InlineData("Artifact", null, null)]
    [InlineData("Land", null, null)]
    public void ASpellOnAPermanent_IsRefused_ByItsLineNumber(string typeLine, string? power, string? toughness)
    {
        var cost = typeLine == "Land" ? null : "{1}";
        var row = Row("Zz Fixture Bird", typeLine, "Zz spell line.", cost, power, toughness);

        var result = Generate(row, new Fixture("zz-a", "Zz spell line.", null, Draws));

        result.Card.Should().BeNull();
        result.Refusals.Should().ContainSingle().Which.Should().Contain("line 1").And.Contain("spell ability").And.Contain("not an instant or a sorcery");
    }

    [Fact]
    public void ATemporaryLandPlayAndTrailingDrawComposeInPrintedOrder()
    {
        var row = Sorcery("You may play an additional land this turn.\nDraw a card.");

        var generated = DefinitionGenerator.Generate(row);
        generated.Refusals.Should().BeEmpty();
        var card = generated.Card!;
        card.Lines.Select(line => line.Line).Should().Equal(1, 2);
        var assembled = card.Definition.Faces[0].Spell!;
        assembled.Targets.Should().BeEmpty();
        assembled.Effect.Should().BeOfType<EffectDef.Sequence>().Which.Steps
            .Should().Equal(card.Lines.Select(line => line.Spell!.Effect));
        card.Lines[1].Spell.Should().Be(Draws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuotedLandPermissionDoesNotHideTheOwnedSpellParagraph(bool quoteFirst)
    {
        var family = new AdditionalLandPlaySpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(Sorcery(LandPermission), LandPermission));
        var citation = family.Cite(reading);
        var grant = $"Target spell gains “{LandPermission}”";
        var row = Sorcery(quoteFirst ? $"{grant}\n{LandPermission}" : $"{LandPermission}\n{grant}");
        var lines = PrintedLines.Of(row);
        var owned = lines[quoteFirst ? 2 : 1];
        var quoted = lines[quoteFirst ? 1 : 2];

        Assert.Null(family.Read(row, LandPermission));
        Assert.Null(family.Uncite(citation, row));
        Assert.Null(Grammar.Engine.ReadLine<LineReading>(LandPermission, row, out _));
        Assert.Null(family.Read(row, quoted));
        Assert.Null(family.Uncite(citation, row, quoted));
        Assert.Null(Grammar.Engine.ReadLine<LineReading>(quoted, row, out _));
        Assert.Equal(reading, family.Read(row, owned));
        Assert.Equal(reading, family.Uncite(citation, row, owned));
        Assert.Equal(reading, Grammar.Engine.ReadLine<LineReading>(owned, row, out _));

        var result = DefinitionGenerator.Generate(row);
        Assert.Null(result.Card);
        Assert.Equal($"line {quoted.Number} is not read whole by any family", Assert.Single(result.Refusals));
    }

    [Fact]
    public void AQuotedTrailingDrawDoesNotHideTheOwnedDraw()
    {
        var row = Sorcery($"Target spell gains “Draw a card.”\n{LandPermission}\nDraw a card.");
        var family = new DrawCardsFamily();
        var lines = PrintedLines.Of(row);

        Assert.Null(family.Read(row, "Draw a card."));
        Assert.Null(family.Read(row, lines[1]));
        Assert.Equal(Draws, family.DefineSpell(Assert.IsType<LineReading>(family.Read(row, lines[3]))));
        Assert.Equal("line 1 is not read whole by any family", Assert.Single(DefinitionGenerator.Generate(row).Refusals));
    }

    [Theory]
    [InlineData("You may play an additional land this turn.\nTarget creature gets +3/+3 until end of turn.")]
    [InlineData("Choose one —\n• You may play an additional land this turn.\n• Draw a card.")]
    public void OtherSpellParagraphCombinationsRemainUnread(string text)
    {
        var result = DefinitionGenerator.Generate(Sorcery(text));
        result.Card.Should().BeNull();
        result.Refusals.Should().NotBeEmpty();
    }

    // CR 608.2c: paragraphs that declare no target and lean on none are one spell, in printed order.
    [Theory]
    [InlineData("Draw a card.\nYou may play an additional land this turn.", 2)]
    [InlineData("You may play an additional land this turn.\nDraw two cards.", 2)]
    [InlineData("You may play an additional land this turn.\nDraw a card.\nDraw a card.", 3)]
    public void ParagraphsOfOneSpell_AreComposedInPrintedOrder(string text, int count)
    {
        var spell = DefinitionGenerator.Generate(Sorcery(text)).Card!.Definition.Faces[0].Spell!;

        var steps = spell.Effect.Should().BeOfType<EffectDef.Instructions>().Subject.Steps;
        steps.Should().HaveCount(count);
        (steps[0] is EffectDef.Draw).Should().Be(text.StartsWith("Draw", StringComparison.Ordinal));
    }

    [Fact]
    public void ASecondSpell_OnTheFace_IsComposedAfterTheFirst_AndTheFirstIsNeverOverwritten()
    {
        var other = new SpellDef(Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(2)));
        var row = Sorcery("Zz first.\nZz second.\nZz third.");

        var result = Generate(row, new Fixture("zz-a", "Zz first.", null, Draws), new Fixture("zz-b", "Zz second.", null, other),
            new Fixture("zz-c", "Zz third.", null, Draws));

        result.Refusals.Should().BeEmpty();
        result.Card!.Definition.Faces[0].Spell!.Effect.Should().BeOfType<EffectDef.Instructions>()
            .Which.Steps.Should().Equal(Draws.Effect, other.Effect, Draws.Effect);
    }

    [Fact]
    public void TheSameFamilyReadingTwoLines_GivesTwoSteps()
    {
        var row = Sorcery("Zz line.\nZz line.");

        Generate(row, new Fixture("zz-a", "Zz line.", null, Draws)).Card!.Definition.Faces[0].Spell!.Effect
            .Should().BeOfType<EffectDef.Instructions>().Which.Steps.Should().Equal(Draws.Effect, Draws.Effect);
    }

    [Fact]
    public void AReadingWithAbilitiesAndASpell_IsAFaultOfTheFamily_NotARefusalOfTheCard()
    {
        var generate = () => Generate(Sorcery("Zz line."), new Fixture("zz-a", "Zz line.", Flying, Draws));

        generate.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("zz-a").And.Contain("both").And.Contain("line 1");
    }

    [Fact]
    public void AReadingWithNeitherAbilitiesNorASpell_IsRefused_ForHavingNoDefinitionForm()
    {
        foreach (var none in new[] { Nothing(null, null), Nothing(Seq<AbilityDef>.Empty, null) })
        {
            var result = Generate(Sorcery("Zz line."), none);

            result.Card.Should().BeNull();
            result.Refusals.Should().ContainSingle().Which.Should().Contain("line 1").And.Contain("zz-a").And.Contain("no definition form");
        }

        static WholeLineFamily Nothing(Seq<AbilityDef>? abilities, SpellDef? spell) => new Fixture("zz-a", "Zz line.", abilities, spell);
    }

    [Fact]
    public void ALineReadTwoWays_IsRefused_EvenWhenOneOfThemHasASpell()
    {
        var result = Generate(Sorcery("Zz line."), new Fixture("zz-a", "Zz line.", null, Draws, "1"), new Fixture("zz-b", "Zz line.", Flying, null, "2"));

        result.Card.Should().BeNull();
        result.Refusals.Should().ContainSingle().Which.Should().Contain("line 1").And.Contain("read two ways").And.Contain("zz-a").And.Contain("zz-b");
    }

    [Fact]
    public void ALineNoFamilyReads_StaysRefused_BesideASpell()
    {
        var result = Generate(Sorcery("Zz spell line.\nZz stranger."), new Fixture("zz-a", "Zz spell line.", null, Draws));

        result.Card.Should().BeNull();
        result.Refusals.Should().ContainSingle().Which.Should().Contain("line 2").And.Contain("not read whole");
    }

    [Fact]
    public void AnAbilityAndASpell_OnOneFace_AreBothKept_AbilitiesInPrintedOrder()
    {
        var result = Generate(Sorcery("Zz ability line.\nZz spell line."), new Fixture("zz-a", "Zz ability line.", Flying, null),
            new Fixture("zz-b", "Zz spell line.", null, Draws));

        result.Refusals.Should().BeEmpty();
        var face = result.Card!.Definition.Faces[0];
        face.Abilities.Should().Equal(Flying[0]);
        face.Spell.Should().Be(Draws);
        result.Card.Lines.Select(l => (l.Line, l.Spell is not null)).Should().Equal((1, false), (2, true));
    }

    [Fact]
    public void ACardOfAbilitiesOnly_IsUnchanged_NoSpellAndNoSpellCall()
    {
        var row = Row("Zz Fixture Flyer", text: "Zz ability line.");

        var result = Generate(row, new Fixture("zz-a", "Zz ability line.", Flying, null));

        result.Refusals.Should().BeEmpty();
        result.Card!.Definition.Faces[0].Spell.Should().BeNull();
        result.Card.Lines.Should().ContainSingle().Which.Spell.Should().BeNull();
        result.Card.Lines[0].Abilities.Should().Equal(Flying[0]);
        DefinitionSource.Write(result.Card, [new("line.a", typeof(Fixture), new KeywordWriter())]).Should().NotContain(".Spell(");
    }

    private sealed class KeywordWriter : IAbilitySourceWriter
    {
        public AbilitySourceCall? TryWriteAbility(AbilityDef ability, string cardName) => new("WithKeyword(\"Flying\")");
    }

    [Fact]
    public void ASpellTheBuilderRefuses_IsNeverSilentlyReplaced()
    {
        var builder = CardDefinition.Sorcery("Zz Fixture Insight", "{U}").WithSpell(Draws);

        var again = () => builder.WithSpell(Draws);

        again.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("already has a spell ability");
    }

    [Fact]
    public void TheGeneratedSpellCannotBeOverwrittenByTheFluentSpellCall()
    {
        var builder = CardDefinition.Sorcery("Zz Fixture Insight", "{U}").WithSpell(Draws);

        var again = () => builder.Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(2)));

        again.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("already has a spell ability");
        builder.Build().Faces[0].Spell.Should().Be(Draws);
    }

    [Fact]
    public void ASpellWithATargetOfAFamily_IsKeptWithItsTargets_InTheMaterializedFace()
    {
        var targeted = new SpellDef(Seq.Of(TargetSpec.Target("target player")), new EffectDef.Draw(new QuantityDef.Fixed(1)));

        var result = Generate(Sorcery("Zz line."), new Fixture("zz-a", "Zz line.", null, targeted));

        result.Card!.Definition.Faces[0].Spell!.Targets.Should().ContainSingle();
    }
}
