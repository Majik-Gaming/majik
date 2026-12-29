using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class TriggeredLineCountedDamageWriterTests
{
    private const string Head = "Whenever a Dragon you control enters";
    private const string Effect = "it deals X damage to any target, where X is the number of Dragons you control.";
    private const string Line = Head + ", " + Effect;
    private static readonly TriggeredLineFamily Family = new();

    [Theory]
    [InlineData(Head, false)]
    [InlineData("Whenever this creature or another Dragon you control enters", true)]
    public void WritesTheTriggeringObjectAndExactTargetAndCount(string head, bool orSelf)
    {
        var row = Row("Zz Fixture Dragon", "Creature — Dragon", $"{head}, {Effect}");
        var card = Written(row);
        var kind = ObjectFilter.Is(CardSubtype.Dragon);
        var expected = new TriggeredAbilityDef(
            new TriggerDef.ObjectEnters(TriggerPlayer.You, kind, Another: orSelf, OrSelf: orSelf,
                PrintedReference: orSelf ? "this creature" : null),
            new EffectDef.DealDamage(new Affected.Target(0),
                new QuantityDef.CountOf(new Affected.Each(Selector.Permanents(kind & ObjectFilter.YouControl))),
                new Affected.TriggeringPermanent()),
            Seq.Of(TargetSpec.AnyTarget()));
        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(expected);
        DefinitionSource.Write(card).Should().Contain("new Affected.TriggeringPermanent()")
            .And.Contain("new QuantityDef.CountOf(new Affected.Each(Selector.Permanents((ObjectFilter.Is(CardSubtype.Dragon) & ObjectFilter.YouControl))))")
            .And.Contain("Seq.Of(TargetSpec.AnyTarget())");
    }

    [Theory]
    [InlineData(Head + ", it deals X damage to any target.")]
    [InlineData(Head + ", it deals X damage to target creature, where X is the number of Dragons you control.")]
    [InlineData(Head + ", it deals X damage to any target, where X is the number of Dragons on the battlefield.")]
    [InlineData(Head + ", it deals X damage to any target, where X is the number of Wurms you control.")]
    [InlineData(Head + ", it deals twice X damage to any target, where X is the number of Dragons you control.")]
    [InlineData(Head + ", it deals X damage to any target, where X is the number of Dragons you control with flying.")]
    [InlineData(Head + ", it deals 2 damage to any target, where X is the number of Dragons you control.")]
    [InlineData("Whenever one or more Dragons you control enter, " + Effect)]
    [InlineData("Whenever a Dragon an opponent controls enters, " + Effect)]
    [InlineData("Whenever a Dragon you control enters, if you control an artifact, " + Effect)]
    public void DoesNotClaimUnsupportedFrames(string line) =>
        Family.Read(Row("Zz Fixture Dragon", "Creature — Dragon", line), line).Should().BeNull();

    // "It" is the creature that entered, so the damage has no other dealer (CR 603.2, 608.2h).
    [Fact]
    public void ReadsItsOwnEntryWithTheSourceAsTheDealer()
    {
        var row = Row("Zz Fixture Dragon", "Creature — Dragon", "When this creature enters, " + Effect);
        var expected = new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"),
            new EffectDef.WhereX(
                new QuantityDef.InView(Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardSubtype.Dragon) & ObjectFilter.YouControl))),
                new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.AnnouncedX) { PrintedSource = "it" })
            { AmountPlacement = CountedSentence.Placement.DefinedX },
            Seq.Of(TargetSpec.AnyTarget()));
        Written(row).Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(expected);
    }

    [Theory]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("STATION 3\n", "")]
    [InlineData("LEVEL 2-3\n", "")]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    public void DoesNotReadTheTriggerExtractedFromASection(string prefix, string suffix)
    {
        var row = Row("Zz Fixture", "Legendary Artifact — Spacecraft", prefix + Line + suffix);
        Family.Read(row, Line).Should().BeNull();
    }

    [Fact]
    public void DoesNotReadADetachedTrigger()
    {
        var row = Row("Zz Fixture", "Enchantment", "Creatures you control have flying.");
        Family.Read(row, Line).Should().BeNull();
    }

    [Theory]
    [InlineData("Dragon Tempest")]
    [InlineData("Scourge of Valkas")]
    public void ReadsTheCardsActualCountedDamageParagraph(string name)
    {
        var row = Pool(name);
        var printed = PrintedLines.Of(row).Single(line => line.RecordText.EndsWith(Effect, StringComparison.Ordinal));
        var reading = Family.Read(row, printed.RecordText).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(CountedEntryDamagePartition.Name + ";");
        Family.TryRender(reading).Should().Be(printed.RecordText);
        Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>();
    }

    [Fact]
    public void BothCardsComposeTheirIndependentPrintedLines()
    {
        FileOf(Pool("Dragon Tempest")).Should().Contain("new EffectDef.GrantKeywords").And.Contain("new EffectDef.DealDamage");
        FileOf(Pool("Scourge of Valkas")).Should().Contain("Flying").And.Contain("new EffectDef.DealDamage")
            .And.Contain("new EffectDef.ModifyPt");
    }

    [Fact]
    public void AnUnprovedExplicitDealerCannotUseTheGenericTriggerWriter()
    {
        var row = Pool("Dragon Tempest");
        var printed = PrintedLines.Of(row).Single(line => line.RecordText.EndsWith(Effect, StringComparison.Ordinal));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(Family.Read(row, printed)!)!.Value));
        var damage = Assert.IsType<EffectDef.DealDamage>(frame.Effect);
        var otherSubtype = new QuantityDef.CountOf(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardSubtype.Bird) & ObjectFilter.YouControl)));
        var writer = (IAbilitySourceWriter)Family;

        var wrongCount = new TriggeredAbilityDef(frame.When,
            new EffectDef.DealDamage(damage.Recipient!, otherSubtype, damage.Dealer), frame.Targets);
        Assert.IsType<CountedEntryDamagePartition>(TriggeredLinePartition.OwnerOf(wrongCount));
        Assert.Null(writer.TryWriteAbility(wrongCount, row.Name));

        var fixedDamage = new TriggeredAbilityDef(frame.When,
            new EffectDef.DealDamage(damage.Recipient!, QuantityDef.Of(2), damage.Dealer), frame.Targets);
        Assert.Null(TriggeredLinePartition.OwnerOf(fixedDamage));
        Assert.Null(writer.TryWriteAbility(fixedDamage, row.Name));
    }
}
