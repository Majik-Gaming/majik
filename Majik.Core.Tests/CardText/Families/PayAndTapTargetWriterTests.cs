using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of "{cost}, {T}: Tap target creature." (CR 602.2, 701.26a): a valid mana cost, the tap of
/// the source, and the target creature the frame names.</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class PayAndTapTargetWriterTests
{
    private static ActivatedAbilityDef Frame(string mana, Seq<CostDef>? costs = null, Seq<TargetSpec>? targets = null, EffectDef? effect = null) =>
        new(costs ?? Seq.Of<CostDef>(new CostDef.Mana(mana), new CostDef.TapSelf()), targets ?? Seq.Of(TargetSpec.Creature()),
            effect ?? new EffectDef.Tap(new Affected.Target(0)), TimingDef.AnyTime);

    [Fact]
    public void AkroanJailer_IsWrittenAsItsCommittedFile()
    {
        var text = FileOf(Pool("Akroan Jailer"));

        text.Should().Contain(".Activated(static costs => costs.Mana(\"{2}{W}\").Tap(), static targets => targets.Target(\"target creature\"), new EffectDef.Tap(new Affected.Target(0)));")
            .And.NotContain("Layers").And.NotContain("Targeting");
    }

    [Fact]
    public void AHybridCost_IsWrittenAsPrinted()
    {
        var text = DefinitionSource.Write(Hand(Frame("{1}{W/U}")));

        text.Should().Contain("costs.Mana(\"{1}{W/U}\").Tap()");
    }

    [Fact]
    public void AChangedCost_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Frame("{X}")));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Fact]
    public void AMissingTap_HasNoWriter()
    {
        var noTap = Frame("{1}", costs: Seq.Of<CostDef>(new CostDef.Mana("{1}")));

        var write = () => DefinitionSource.Write(Hand(noTap));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AWrongTarget_HasNoWriter()
    {
        var wrong = Frame("{1}", targets: Seq.Of(TargetSpec.CreatureYouControl()));

        var write = () => DefinitionSource.Write(Hand(wrong));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void ABoastAbility_IsNotRead_AndWritesNothing() =>
        Refused(Row("Zz Fixture Boaster", text: "Boast — {1}{W}: Tap target creature. (Activate only if this creature attacked this turn and only once each turn.)"))
            .Should().ContainSingle().Which.Should().Contain("not read whole");
}
