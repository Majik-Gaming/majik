using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class SpellCastTriggerFamilyTests
{
    [Theory]
    [InlineData("an artifact", CardType.Artifact)]
    [InlineData("a creature", CardType.Creature)]
    [InlineData("an enchantment", CardType.Enchantment)]
    public void TheThreeSupportedPhrasesRoundTrip(string subject, CardType type)
    {
        var text = $"Whenever you cast {subject} spell";
        var family = new SpellCastTriggerFamily();
        var parsed = family.Read(new Phrase(text), null!);
        parsed.Should().Be(new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(type)));
        family.Render(parsed!, null!).Should().Be(text);
    }

    [Theory]
    [InlineData("Whenever you cast a spell", TriggerPlayer.You)]
    [InlineData("Whenever an opponent casts a spell", TriggerPlayer.AnOpponent)]
    [InlineData("Whenever a player casts a spell", TriggerPlayer.APlayer)]
    public void TheUnfilteredPhrasesRoundTrip(string text, TriggerPlayer who)
    {
        var family = new SpellCastTriggerFamily();
        var parsed = family.Read(new Phrase(text), null!);
        parsed.Should().NotBeNull();
        parsed.Should().Be(new TriggerDef.SpellCast(who, null));
        family.Render(parsed!, null!).Should().Be(text);
    }

    [Theory]
    [InlineData("Whenever an opponent casts a creature spell", TriggerPlayer.AnOpponent, CardType.Creature)]
    [InlineData("Whenever a player casts an artifact spell", TriggerPlayer.APlayer, CardType.Artifact)]
    public void OtherCastersUseTheSameTypeFilter(string text, TriggerPlayer who, CardType type)
    {
        var family = new SpellCastTriggerFamily();
        var parsed = family.Read(new Phrase(text), null!);
        parsed.Should().Be(new TriggerDef.SpellCast(who, new CostSpellFilter.Type(type)));
        family.Render(parsed!, null!).Should().Be(text);
    }

    [Fact]
    public void AnOpponentsInstantOrSorceryRoundTripsAsAnAlternativeBetweenTwoSpellTypes()
    {
        const string text = "Whenever an opponent casts an instant or sorcery spell";
        var family = new SpellCastTriggerFamily();
        var parsed = family.Read(new Phrase(text), null!);
        var either = new CostSpellFilter.Either(new CostSpellFilter.Type(CardType.Instant),
            new CostSpellFilter.Type(CardType.Sorcery), UsesAnd: false);
        parsed.Should().Be(new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, either));
        family.Render(parsed!, null!).Should().Be(text);
    }

    [Theory]
    [InlineData("Whenever you cast your first instant or sorcery spell each turn", TriggerPlayer.You, 1, "instant or sorcery")]
    [InlineData("Whenever an opponent casts their second spell each turn", TriggerPlayer.AnOpponent, 2, null)]
    [InlineData("Whenever a player casts their third spell each turn", TriggerPlayer.APlayer, 3, null)]
    [InlineData("Whenever you cast your fourth noncreature spell each turn", TriggerPlayer.You, 4, "noncreature")]
    public void OrdinalHeadsRoundTrip(string text, TriggerPlayer who, int nth, string? kind)
    {
        var family = new SpellCastTriggerFamily();
        var parsed = family.Read(new Phrase(text), null!);
        var filter = kind is null ? null : SpellCastTriggerFamily.ReadKind(kind);
        parsed.Should().Be(new TriggerDef.SpellCast(who, filter, nth));
        family.Render(parsed!, null!).Should().Be(text);
    }

    [Theory]
    [InlineData("Whenever you cast spell")]
    [InlineData("Whenever an opponent casts an instant and sorcery spell")]
    [InlineData("Whenever an opponent casts an creature spell")]
    [InlineData("Whenever a player casts a instant or sorcery spell")]
    [InlineData("Whenever a player casts a creature spell from exile")]
    [InlineData("Whenever a player casts your second spell each turn")]
    [InlineData("Whenever you cast their first spell each turn")]
    [InlineData("Whenever you cast your first enchantment spell each turn")]
    [InlineData("Whenever you cast your first instant spell each turn")]
    [InlineData("Whenever you cast your fifth spell each turn")]
    [InlineData("Whenever you cast your second spell this turn")]
    [InlineData("Whenever you cast your second spell")]
    [InlineData("Whenever you cast a spell each turn")]
    [InlineData("Whenever spell")]
    [InlineData("Whenever you cast or copy a creature spell")]
    [InlineData("Whenever you cast an creature spell")]
    public void OtherPhrasesRemainUnrecognized(string text) =>
        new SpellCastTriggerFamily().Read(new Phrase(text), null!).Should().BeNull();
}
