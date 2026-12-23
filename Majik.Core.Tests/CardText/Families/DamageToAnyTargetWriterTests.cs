using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("Category", "Guard")]
public sealed class DamageToAnyTargetWriterTests
{
    private static readonly WholeLineFamily Family = new DamageToAnyTargetFamily();

    [Fact]
    public void CinderStorm_WritesOneFixedDamageEffectForOneAnyTarget()
    {
        var generated = Written(Pool("Cinder Storm"));
        var line = generated.Lines.Should().ContainSingle().Subject;
        line.Line.Should().Be(1);
        line.Citation.Should().Be("family:damage-to-any-target(7)");
        line.Spell.Should().Be(new SpellDef(Seq.Of(TargetSpec.AnyTarget()), Damage(0, new QuantityDef.Fixed(7))));
        generated.Definition.Faces[0].Spell.Should().Be(line.Spell);
        DefinitionSource.Write(generated).Should().Contain("CardDefinition.Sorcery(CardName, \"{6}{R}\")")
            .And.Contain("targets.Target(TargetSpec.AnyTarget())")
            .And.Contain("new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(7))");
    }

    [Theory]
    [InlineData("Fixture Spark deals X damage to any target.")]
    [InlineData("Fixture Spark deals 2 damage to any target, then draw a card.")]
    [InlineData("Fixture Spark deals 2 damage to any target. Draw a card.")]
    [InlineData("Fixture Spark deals 2 damage to any target.\nZz unread rules line.")]
    [InlineData("Fixture Spark deals 2147483648 damage to any target.")]
    public void UnsupportedWordingHasNoDefinition(string text) =>
        Refused(Row("Fixture Spark", "Sorcery", text, power: null, toughness: null)).Should().NotBeEmpty();

    [Fact]
    public void AnIndependentSecondParagraphIsTheSameSpellInPrintedOrder()
    {
        const string text = "Fixture Spark deals 2 damage to any target.\nDraw a card.";
        var spell = Written(Row("Fixture Spark", "Sorcery", text, power: null, toughness: null)).Definition.Faces[0].Spell!;

        spell.Targets.Should().Equal([TargetSpec.AnyTarget()], "the two paragraphs are one spell (CR 608.2c)");
        var steps = spell.Effect.Should().BeOfType<EffectDef.Instructions>().Which.Steps;
        steps.Should().HaveCount(2);
        steps[0].Should().Be(Damage(0, new QuantityDef.Fixed(2)));
    }

    [Fact]
    public void TheWriterRequiresTheExactTargetAndEffect()
    {
        var writer = (IAbilitySourceWriter)Family;
        var target = TargetSpec.AnyTarget();
        var effect = Damage(0, new QuantityDef.Fixed(2));
        foreach (var targets in new[] { Seq<TargetSpec>.Empty, Seq.Of(target, target), Seq.Of(TargetSpec.CreaturePermanent),
                     Seq.Of(target.UpTo(1)), Seq.Of(target.Exactly(2)), Seq.Of(target.Another()) })
            writer.TryWriteSpell(new SpellDef(targets, effect), "Fixture").Should().BeNull();

        foreach (var changed in new EffectDef[] { Damage(1, new QuantityDef.Fixed(2)), Damage(0, new QuantityDef.X()),
                     Damage(0, new QuantityDef.Fixed(0)),
                     new EffectDef.Sequence(Seq.Of<EffectDef>(effect, new EffectDef.Draw(new QuantityDef.Fixed(1)))) })
            writer.TryWriteSpell(new SpellDef(Seq.Of(target), changed), "Fixture").Should().BeNull();
    }

    private static EffectDef.DealDamage Damage(int slot, QuantityDef amount) => new(new Affected.Target(slot), amount);
}
