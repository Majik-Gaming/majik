using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class StaticDoesNotUntapFamilyWriterTests
{
    private static readonly IAbilitySourceWriter Writer = new StaticDoesNotUntapFamily();

    [Theory]
    [InlineData("Choke", "Selector.Permanents(ObjectFilter.Is(CardSubtype.Island))")]
    [InlineData("Ice Over", "Selector.AttachedTo")]
    [InlineData("Inertia Bubble", "Selector.AttachedToMatching(ObjectFilter.Is(CardType.Artifact))")]
    public void TheGeneratedSelectorHasThePrintedScope(string card, string selector) =>
        Assert.Contains($"WithAbility(RuleEffects.StaticDoesNotUntap({selector}))", FileOf(Pool(card)));

    [Fact]
    public void TheExceptionIsWrittenOnlyOnTheSupportedHost()
    {
        var host = Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature));
        var rule = RuleEffects.StaticDoesNotUntap(host, ObjectFilter.YouAreTheMonarch);
        Assert.Equal("WithAbility(RuleEffects.StaticDoesNotUntap(Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature)), ObjectFilter.YouAreTheMonarch))",
            Writer.TryWriteAbility(rule, "Fixture")?.Call);
        Assert.Null(Writer.TryWriteAbility(rule with { Affects = Selector.Source }, "Fixture"));
        Assert.Null(Writer.TryWriteAbility(rule with { Affects = Selector.AttachedTo }, "Fixture"));
        var positive = new RuleChange.CantUntapDuringStep(ObjectFilter.YouAreTheMonarch);
        Assert.Null(Writer.TryWriteAbility(rule with { Changes = Seq.Of<RuleChange>(positive) }, "Fixture"));
        Assert.Null(Writer.TryWriteAbility(rule with { Changes = Seq.Of<RuleChange>(positive, new RuleChange.CantBlock()) }, "Fixture"));
    }
}
