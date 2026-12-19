using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class TriggeredLineCountedDamageWriterTests
{
    private const string Head = "Whenever a Dragon you control enters";
    private const string Effect = "it deals X damage to any target, where X is the number of Dragons you control.";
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
    [InlineData("When this creature enters, " + Effect)]
    [InlineData("Whenever a Dragon you control enters, if you control an artifact, " + Effect)]
    public void DoesNotClaimUnsupportedFrames(string line) =>
        Family.Read(Row("Zz Fixture Dragon", "Creature — Dragon", line), line).Should().BeNull();

    [Fact]
    public void OnlyTheCardsWithAllTheirLinesGetAGeneratedDefinition()
    {
        FileOf(Pool("Dragon Tempest")).Should().Contain("new EffectDef.GrantKeywords").And.Contain("new EffectDef.DealDamage");
        Refused(Pool("Scourge of Valkas")).Should().ContainSingle().Which.Should().Contain("line 3");
    }
}
