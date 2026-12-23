using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>"Destroy" and "exile" with chosen battlefield targets (CR 115.1, 701.8, 701.13): every accepted phrase reads,
/// prints back exactly and keeps one target slot; what another reading owns stays unread.</summary>
public sealed class RemovalPhraseReaderTests
{
    private static (EffectDef? Effect, IReadOnlyList<TargetSpec> Targets, Grammar.Session Session) Read(string text)
    {
        var session = Grammar.Engine.Start();
        var effect = session.Read<EffectDef>(NodeKind.Effect, new Phrase(text));
        return (effect, session.Targets, session);
    }

    [Theory]
    [InlineData("destroy target creature")]
    [InlineData("exile target creature")]
    [InlineData("destroy target artifact or enchantment")]
    [InlineData("exile target nonland permanent")]
    [InlineData("destroy target nonartifact creature")]
    [InlineData("destroy target noncreature permanent")]
    [InlineData("destroy target nonenchantment permanent")]
    [InlineData("destroy target nontoken creature")]
    [InlineData("destroy target nonlegendary creature")]
    [InlineData("destroy target nonblack creature")]
    [InlineData("destroy target nonwhite creature")]
    [InlineData("destroy target nonblue creature")]
    [InlineData("destroy target nonred creature")]
    [InlineData("destroy target nongreen creature")]
    [InlineData("exile target multicolored permanent")]
    [InlineData("exile target monocolored permanent")]
    [InlineData("exile target permanent with mana value 4 or greater")]
    [InlineData("destroy target creature with mana value 3 or less")]
    [InlineData("destroy target creature with mana value 3")]
    [InlineData("destroy target creature with toughness 4 or greater")]
    [InlineData("destroy target creature with toughness 2 or less")]
    [InlineData("destroy target creature with power 4 or greater")]
    [InlineData("destroy target creature or planeswalker with mana value 3 or less")]
    [InlineData("destroy target creature or planeswalker you don't control")]
    [InlineData("exile target permanent you don't control")]
    [InlineData("destroy target creature an opponent controls")]
    [InlineData("destroy up to two target creatures")]
    [InlineData("destroy another target creature")]
    [InlineData("destroy target creature. It can't be regenerated")]
    [InlineData("destroy up to two target creatures. They can't be regenerated")]
    public void AnAcceptedPhrase_PrintsBackExactly_WithOneSlot(string text)
    {
        var (effect, targets, session) = Read(text);

        effect.Should().NotBeNull();
        targets.Should().ContainSingle();
        session.Render(NodeKind.Effect, effect!).Should().Be(text);
    }

    [Theory]
    [InlineData("destroy all creatures your opponents control")]
    [InlineData("exile target creature until this creature leaves the battlefield")]
    [InlineData("destroy target creature if it's tapped")]
    [InlineData("destroy target creature unless its controller pays {2}")]
    [InlineData("exile target card from a graveyard")]
    [InlineData("exile target spell")]
    [InlineData("destroy target player")]
    [InlineData("destroy target artifact or creature with mana value 3 or less")]
    [InlineData("destroy target artifact or creature with toughness 3 or less")]
    [InlineData("destroy target creature. They can't be regenerated")]
    [InlineData("destroy up to two target creatures. It can't be regenerated")]
    [InlineData("exile target creature. It can't be regenerated")]
    public void AnotherReading_StaysUnread(string text) => Read(text).Effect.Should().BeNull();

    [Fact]
    public void YouDontControl_AndAnOpponentControls_AreDifferentFilters()
    {
        var mine = Read("destroy target creature you don't control").Targets.Single();
        var theirs = Read("destroy target creature an opponent controls").Targets.Single();

        mine.Filter.Should().NotBe(theirs.Filter);
    }

    [Fact]
    public void UpToTwo_NamesEveryPickOfItsSlot() =>
        Read("destroy up to two target creatures").Effect
            .Should().Be(new EffectDef.Destroy(new Affected.Target(0, Distributive: true)));

    // A trigger or an activation with this effect is read by its frame and claimed by no one until it has its own games.
    [Theory]
    [InlineData("When this creature enters, destroy target creature.")]
    [InlineData("When this creature dies, exile target permanent.")]
    public void ATargetedRemovalTrigger_IsNotClaimedYet(string line)
    {
        var card = new Majik.Core.CardData.CardEntity { Name = "Source", TypeLine = "Creature", OracleText = line };

        new TriggeredLineFamily().Read(card, line).Should().BeNull();
    }
}
