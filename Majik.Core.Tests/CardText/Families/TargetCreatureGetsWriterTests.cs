using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("Category", "Guard")]
public sealed class TargetCreatureGetsWriterTests
{
    private static readonly WholeLineFamily Family = new TargetCreatureGetsFamily();

    [Theory]
    [InlineData("Dark Deed", "-4/-4", -4, -4)]
    [InlineData("Feral Ferocity", "+4/+4", 4, 4)]
    [InlineData("Howling Fury", "+4/+0", 4, 0)]
    [InlineData("Qilin's Blessing", "+2/+2", 2, 2)]
    [InlineData("Shrink", "-5/-0", -5, 0)]
    [InlineData("Wielding the Green Dragon", "+4/+4", 4, 4)]
    public void APoolCard_IsOneSignedPumpOfOneTargetCreature(string name, string printed, int power, int toughness)
    {
        var generated = Written(Pool(name));
        var line = generated.Lines.Should().ContainSingle().Subject;
        line.Line.Should().Be(1);
        line.Citation.Should().Be($"family:target-creature-gets({printed})");
        line.Spell.Should().Be(Pump(power, toughness));
        generated.Definition.Faces[0].Spell.Should().Be(line.Spell);
        generated.Definition.Faces[0].Abilities.Should().BeEmpty();
        DefinitionSource.Write(generated).Should()
            .Contain("targets.Target(TargetSpec.CreaturePermanent)")
            .And.Contain($"new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed({power}), "
                + $"new QuantityDef.Fixed({toughness}), DurationDef.UntilEndOfTurn)")
            .And.Contain("using Majik.Core.Layers;").And.Contain("using Majik.Core.Targeting;");
    }

    [Fact]
    public void IronWill_KeepsItsPumpAndItsCycling()
    {
        var generated = Written(Pool("Iron Will"));

        generated.Lines.Select(l => l.Citation).Should().Equal(
            "family:target-creature-gets(+0/+4)", "family:cycling({2})");
        generated.Definition.Faces[0].Spell.Should().Be(Pump(0, 4));
        generated.Definition.Faces[0].Abilities.Should().Equal(new CyclingDef(new CostDef.Mana("{2}")));
    }

    [Theory]
    [InlineData("Agony Warp", 2, "-0/-3", 0, -3)]
    [InlineData("Auger Spree", 1, "+4/-4", 4, -4)]
    [InlineData("Flowstone Infusion", 1, "+2/-2", 2, -2)]
    [InlineData("Lash of Malice", 1, "+2/-2", 2, -2)]
    [InlineData("Overkill", 1, "-0/-9999", 0, -9999)]
    [InlineData("Spatial Contortion", 1, "+3/-3", 3, -3)]
    public void APrintedMixedOrNegativeZeroLine_KeepsBothSigns(string name, int line, string printed, int power, int toughness)
    {
        var card = Pool(name);
        var text = PrintedLines.Of(card).Single(l => l.Number == line).RecordText;
        var read = Family.Read(card, text);

        read.Should().NotBeNull();
        read!.Parameters.Should().Be(printed);
        Family.DefineSpell(read).Should().Be(Pump(power, toughness));
    }

    // Sudden Strength's second paragraph is a second spell ability: it waits for #4625's step X.
    [Fact]
    public void ASecondSpellParagraph_IsStillRefused() =>
        Refused(Pool("Sudden Strength")).Should().ContainSingle().Which.Should().Contain("a second spell ability");

    [Theory]
    [InlineData("Target creature gets +X/+X until end of turn.")]
    [InlineData("Target creature gets -X/-0 until end of turn.")]
    [InlineData("Up to one target creature gets +1/+1 until end of turn.")]
    [InlineData("Two target creatures each get +1/+1 until end of turn.")]
    [InlineData("Target creature gets +1/+1 until end of turn. Draw a card.")]
    [InlineData("Target creature gets +1/+1 until end of turn.\nTarget creature gets -1/-1 until end of turn.")]
    [InlineData("Target creature gets +01/+1 until end of turn.")]
    [InlineData("Target creature gets +2147483648/+1 until end of turn.")]
    [InlineData("Target creature gets -1/-2147483649 until end of turn.")]
    public void UnsupportedWordingHasNoDefinition(string text) =>
        Refused(Row("Fixture Surge", "Instant", text, power: null, toughness: null)).Should().NotBeEmpty();

    [Fact]
    public void TheWriterRequiresTheExactTargetEffectAndDuration()
    {
        var writer = (IAbilitySourceWriter)Family;
        var target = TargetSpec.CreaturePermanent;
        var effect = Pump(2, 2).Effect;
        writer.TryWriteSpell(new SpellDef(Seq.Of(target), effect), "Fixture").Should().NotBeNull();

        foreach (var targets in new[] { Seq<TargetSpec>.Empty, Seq.Of(target, target), Seq.Of(TargetSpec.AnyTarget()),
                     Seq.Of(target.UpTo(1)), Seq.Of(target.Exactly(2)), Seq.Of(target.Another()) })
            writer.TryWriteSpell(new SpellDef(targets, effect), "Fixture").Should().BeNull();

        var fixedTwo = new QuantityDef.Fixed(2);
        var conditional = new DurationDef.Conditional([new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)]);
        foreach (var changed in new EffectDef[]
                 {
                     new EffectDef.ModifyPt(new Affected.Target(1), fixedTwo, fixedTwo, DurationDef.UntilEndOfTurn),
                     new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.X(), fixedTwo, DurationDef.UntilEndOfTurn),
                     new EffectDef.ModifyPt(new Affected.Target(0), fixedTwo, new QuantityDef.X(), DurationDef.UntilEndOfTurn),
                     new EffectDef.ModifyPt(new Affected.Target(0), fixedTwo, fixedTwo, conditional),
                     EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn(2, 2),
                     new EffectDef.Sequence(Seq.Of<EffectDef>(effect, new EffectDef.Draw(new QuantityDef.Fixed(1)))),
                 })
            writer.TryWriteSpell(new SpellDef(Seq.Of(target), changed), "Fixture").Should().BeNull();
    }

    private static SpellDef Pump(int power, int toughness) => new(Seq.Of(TargetSpec.CreaturePermanent),
        new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness),
            DurationDef.UntilEndOfTurn));
}
