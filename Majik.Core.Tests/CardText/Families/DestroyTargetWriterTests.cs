using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class DestroyTargetWriterTests
{
    private static readonly DestroyTargetFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    private static CardEntity Sorcery(string text) => new() { Name = "Fixture", TypeLine = "Sorcery", OracleText = text };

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
    public void AReadingRoundTripsAndIsWritten(string text, string filter)
    {
        var card = Sorcery(text);
        var reading = Family.Read(card, text).Should().NotBeNull().And.Subject.As<LineReading>();
        Family.TryRender(reading).Should().Be(text);
        var spell = Family.DefineSpell(reading)!;
        var source = Writer.TryWriteSpell(spell, card.Name);
        source.Should().NotBeNull($"{text} is written");
        source!.Value.Call.Should().Contain(filter).And.Contain("new EffectDef.Destroy(new Affected.Target(0))");
        source.Value.Namespaces.Should().NotBeEmpty();
        spell.Targets.Should().ContainSingle().Which.Description.Should().Be(text["Destroy ".Length..^1]);
    }

    [Theory]
    [InlineData("Destroy target nonblack creature.")]
    [InlineData("Destroy target tapped creature.")]
    [InlineData("Destroy target creature with flying.")]
    [InlineData("Destroy target creature an opponent controls.")]
    [InlineData("Destroy target creature. It can't be regenerated.")]
    [InlineData("Destroy target creature. You gain 3 life.")]
    [InlineData("Destroy target land and target creature.")]
    [InlineData("Destroy target creature or creature.")]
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
            new(Seq.Of(new TargetSpec(Selector.Permanents(!ObjectFilter.Is(CardType.Land)), 1, 1, new())), destroy),
            new(Seq.Of(new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardType.Land)),
                1, 1, new()) { Description = "target creature or land" }), destroy),
            new(Seq.Of(new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Creature)),
                1, 1, new()) { Description = "target creature or creature" }), destroy),
        ];
        foreach (var spell in others) Writer.TryWriteSpell(spell, "Fixture").Should().BeNull($"{spell} is not a destroy line");
    }
}
